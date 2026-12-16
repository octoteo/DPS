using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Pallets;
using Domec.DPS.Application.Production;
using Domec.DPS.Application.Recipes;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Domain.Commands;
using Domec.DPS.Domain.Production;
using Domec.DPS.Domain.Recipes;
using Microsoft.Extensions.DependencyInjection;
using SqlSugar;
using Xunit.Abstractions;

namespace Domec.DPS.Server.IntegrationTests;

/// <summary>
/// R11 全流程信号级闭环验收（Simulator 全流程）：
/// Recipe Publish → Pallet StartCycle → S1 身份/称重 → S2 路由 →
/// Pick（Submitted→Executing→Done→HeldByRobot）→ Place 前重规划 → PlaceDone 原子码放 →
/// 满托迁移 → 清托 fail-closed；以及派发不可证明 → Unknown → 恢复处置闭环。
/// 设备副作用经 device_outbox + 测试派发替身完成，不触碰真实设备。
/// </summary>
public sealed class ProductionFullFlowTests
{
    private static readonly JsonSerializerOptions IntentOptions = new(JsonSerializerDefaults.Web);
    private static long _cursorSequence;

    internal static Dictionary<string, string?> FlowConfiguration(string routingPriority) => new()
    {
        ["Inspection:OrchestrationEnabled"] = "false",
        ["Inspection:PlcDeviceId"] = "PLC-01",
        ["Inspection:WeightPolicy:PolicyVersion"] = "WeightPolicy-V1",
        ["Inspection:WeightPolicy:TolerancePercent"] = "10",
        ["Inspection:RoutingPolicy:PolicyVersion"] = "RoutingPolicy-V1",
        ["Inspection:RoutingPolicy:Priority"] = routingPriority,
    };

    [Fact]
    public async Task Full_chain_drives_two_boxes_to_a_full_pallet_then_keeps_clear_fail_closed()
    {
        using var factory = new DpsWebApplicationFactory(
            configureTestServices: services =>
                services.AddSingleton<IDeviceSideEffectDispatcher>(new ScriptedDeviceSideEffectDispatcher()),
            extraConfiguration: FlowConfiguration("Upper"));
        var production = factory.Services.GetRequiredService<IProductionRepository>();
        var inspection = factory.Services.GetRequiredService<IInspectionRepository>();
        var recipes = factory.Services.GetRequiredService<IRecipeRepository>();
        var pallets = factory.Services.GetRequiredService<IPalletRepository>();

        var activePallet = Domec.DPS.Domain.Pallets.Pallet.Create(
            Guid.NewGuid(), "PLT-FF-1210", "全流程标准托盘", "A",
            Domec.DPS.Domain.Pallets.PalletStatus.Active, 1200m, 1000m, 150m, 1500m, 2000m, null, DateTimeOffset.UtcNow);
        await pallets.SaveAsync(activePallet, null, CancellationToken.None);

        var recipe = await SeedPublishedRecipeAsync(recipes);
        var ready = (await production.FindPalletStationAsync("A101", CancellationToken.None))!;
        ready.SetPalletPresence(true, DateTimeOffset.UtcNow, ready.StateVersion, activePallet.Id);
        await production.UpdatePalletStationAsync(ready, ready.StateVersion - 1, Cursor(), CancellationToken.None);
        var firstLabel = BarcodeLabel.CreatePreRegistered("BOX-FF-1", LabelSource.Manual, DateTimeOffset.UtcNow,
            recipe: RecipeProductionSnapshot.Capture(recipe), grossWeightKg: 10m);
        await inspection.BatchUpsertBarcodeLabelsAsync([firstLabel], [], Cursor(), CancellationToken.None);

        // 箱 1：策略主域 Upper → Robot1 → 第一层；码放恰好一次。
        var box1 = await DriveBoxAsync(factory, production, inspection, "BOX-FF-1", 1000);
        Assert.Equal(PalletRoute.Upper, box1.Route);
        Assert.Equal(LinePassStage.Placed, box1.LineStage);
        var station1 = (await production.FindPalletStationAsync("A101", CancellationToken.None))!;
        Assert.Matches("^PO\\d{12}$", station1.CurrentCycle!.DocumentNo);
        Assert.Equal("PLT-FF-1210", station1.CurrentCycle.Pallet?.Code);
        var firstPosition = box1.Recipe!.Positions.Single(item => item.LayerNumber == 1).GlobalSequence;
        var placement1 = station1.CurrentCycle!.Placements.Single();
        Assert.Equal(firstPosition, placement1.GlobalSequence);
        Assert.Equal(1, placement1.LayerNumber);

        // 箱 2：同一工位继续码放第二层；两箱齐 → 周期 Completed、工位 Full。
        var box2 = await DriveBoxAsync(factory, production, inspection, "BOX-FF-2", 2000);
        Assert.Equal(PalletRoute.Upper, box2.Route);
        Assert.Equal(LinePassStage.Placed, box2.LineStage);
        var station2 = (await production.FindPalletStationAsync("A101", CancellationToken.None))!;
        Assert.Equal(PalletStationState.Full, station2.State);
        Assert.Equal(PalletCycleStatus.Completed, station2.CurrentCycle!.Status);
        Assert.Equal(2, station2.CurrentCycle.TotalPlacedCount);
        Assert.Single(station2.CurrentCycle.Placements, item => item.LayerNumber == 1);
        Assert.Single(station2.CurrentCycle.Placements, item => item.LayerNumber == 2);

        // 清托申请成功；无 Good/Fresh 物理托盘缺失证据时 ConfirmCleared fail-closed。
        await SubmitCommandAsync(
            factory, CommandTypes.PalletRequestClear,
            new { palletStationId = "A101" },
            expectedVersion: station2.StateVersion, reason: "测试清线");
        var clearing = (await production.FindPalletStationAsync("A101", CancellationToken.None))!;
        Assert.Equal(PalletStationState.Clearing, clearing.State);

        var confirm = await SubmitCommandAsync(
            factory, CommandTypes.PalletConfirmCleared,
            new { palletStationId = "A101", physicalPalletAbsentConfirmed = false, plcResult = "" },
            expectedVersion: clearing.StateVersion);
        Assert.Equal(ProductionCommandStatus.Failed, confirm.Status);
        var stillClearing = (await production.FindPalletStationAsync("A101", CancellationToken.None))!;
        Assert.Equal(PalletStationState.Clearing, stillClearing.State);
    }

    [Fact]
    public async Task Unprovable_task_write_marks_task_unknown_and_recovery_loop_keeps_all_facts()
    {
        // 派发替身：任务写 PLC 的回执不可证明（DispatchedButUnknown），其余副作用成功。
        using var factory = new DpsWebApplicationFactory(
            configureTestServices: services =>
                services.AddSingleton<IDeviceSideEffectDispatcher>(new ScriptedDeviceSideEffectDispatcher(unprovableTaskWrites: true)),
            extraConfiguration: FlowConfiguration("Upper"));
        var production = factory.Services.GetRequiredService<IProductionRepository>();
        var inspection = factory.Services.GetRequiredService<IInspectionRepository>();
        var recovery = factory.Services.GetRequiredService<IRecoveryRepository>();
        var recipes = factory.Services.GetRequiredService<IRecipeRepository>();

        var recipe = await SeedPublishedRecipeAsync(recipes);
        await StartCycleAsync(production, "A101", recipe);

        await DriveBoxToPickAsync(factory, production, inspection, "BOX-FF-UNKNOWN", 5000);

        // PLZ-008：任务写 PLC 不可证明 → 任务 Unknown（经 ISideEffectResultObserver），不自动重发。
        var unknownTask = await WaitForAsync(
            async () => (await recovery.ReadUnknownPickTasksAsync(CancellationToken.None)).SingleOrDefault(),
            "pick task becomes Unknown");
        Assert.Equal("BOX-FF-UNKNOWN", unknownTask.Barcode);

        // 启动对账等价事实：Open RecoveryCase（幂等目标）；恢复处置结案。
        var flow = (await inspection.FindBarcodeLabelAsync("BOX-FF-UNKNOWN", CancellationToken.None))!;
        var recoveryCase = RecoveryCase.Open(
            Guid.NewGuid(), RecoveryTargetKind.PickTask, unknownTask.Id.ToString("D"), flow.Id,
            RecoveryReason.RobotTaskUnknown, "pick dispatch outcome unknown", DateTimeOffset.UtcNow);
        await recovery.CreateCaseAsync(recoveryCase, Cursor(), CancellationToken.None);

        var resolve = await SubmitCommandAsync(
            factory, CommandTypes.RecoveryResolveTask,
            new { caseId = recoveryCase.Id, verdict = RecoveryVerdict.ConfirmedStillAtPickStation.Name() },
            reason: "operator reconciliation");
        Assert.True(
            resolve.Status == ProductionCommandStatus.Completed,
            $"resolve unexpected status {resolve.Status}: {resolve.FailureCode} / {resolve.FailureDetail}");

        var resolvedCase = (await recovery.FindCaseAsync(recoveryCase.Id, CancellationToken.None))!;
        Assert.Equal(RecoveryCaseStatus.Resolved, resolvedCase.Status);
        // 恢复不删除原任务与 Audit：任务行保留并进入 Failed 终态（处置结论：确认仍在抓取点）。
        var keptTask = await inspection.FindPickTaskAsync(unknownTask.Id, CancellationToken.None);
        Assert.NotNull(keptTask);
        Assert.Equal(RobotTaskStatus.Failed, keptTask!.Status);
        Assert.Contains("confirmed still at pick station", keptTask.FailureDetail, StringComparison.Ordinal);
        Assert.NotNull(await inspection.FindBarcodeLabelAsync("BOX-FF-UNKNOWN", CancellationToken.None));
    }

    [Fact]
    public async Task Pending_or_unmatched_recipe_box_routes_to_manual_bypass_and_completes_to_placed()
    {
        using var factory = new DpsWebApplicationFactory(
            configureTestServices: services =>
                services.AddSingleton<IDeviceSideEffectDispatcher>(new ScriptedDeviceSideEffectDispatcher()),
            extraConfiguration: FlowConfiguration("Upper"));
        var production = factory.Services.GetRequiredService<IProductionRepository>();
        var inspection = factory.Services.GetRequiredService<IInspectionRepository>();
        // 不启动任何工位（或无工位可用），模拟 20 个托盘工位均无匹配可用层
        const string barcode = "BOX-FF-MANUAL";
        const long baseSeq = 5000;

        var route = await DriveBoxToRoutedAsync(factory, production, inspection, barcode, baseSeq);
        Assert.Equal(PalletRoute.Manual, route);

        var placed = (await inspection.FindBarcodeLabelAsync(barcode, CancellationToken.None))!;
        Assert.Equal(LinePassStage.Placed, placed.LineStage);
        Assert.NotNull(placed.EndedAt);

        var inFlight = await inspection.ReadInFlightBarcodeLabelsAsync(CancellationToken.None);
        Assert.DoesNotContain(inFlight, item => item.Id == barcode);
    }

    // ---- 全流程驱动步骤 ----

    internal static async Task<BarcodeLabel> DriveBoxAsync(
        DpsWebApplicationFactory factory,
        IProductionRepository production,
        IInspectionRepository inspection,
        string barcode,
        long baseSeq)
    {
        var box = await DriveBoxToPickAsync(factory, production, inspection, barcode, baseSeq);

        // Pick：PLC 受理 → 完成（HeldByRobot）→ Place 前重规划 → 受理 → 码放。
        var route = box.Route!.Value;
        var pickAccepted = await SubmitSignalAsync(
            factory, Signal(InspectionSignalKinds.PickAccepted, baseSeq + 7, area: route.ToString()));
        Assert.True(
            pickAccepted.Status is ProductionCommandStatus.Completed or ProductionCommandStatus.Unknown,
            $"pick accepted unexpected status {pickAccepted.Status}: {pickAccepted.FailureCode} / {pickAccepted.FailureDetail}");
        var pickDone = await SubmitSignalAsync(
            factory, Signal(InspectionSignalKinds.PickDone, baseSeq + 8, area: route.ToString(), decision: "Ok"));
        Assert.True(
            pickDone.Status is ProductionCommandStatus.Completed or ProductionCommandStatus.Unknown,
            $"pick done unexpected status {pickDone.Status}: {pickDone.FailureCode} / {pickDone.FailureDetail}");
        var held = (await inspection.FindBarcodeLabelAsync(barcode, CancellationToken.None))!;
        Assert.True(
            held.LineStage == LinePassStage.Placing,
            $"pick done left stage {held.LineStage} (pickAccepted={pickAccepted.Status}/{pickAccepted.FailureCode}, pickDone={pickDone.Status}/{pickDone.FailureCode}: {pickDone.FailureDetail})");

        await SubmitSignalAsync(factory, Signal(InspectionSignalKinds.PlaceAccepted, baseSeq + 9, area: route.ToString()));
        var placeDone = await SubmitSignalAsync(
            factory, Signal(InspectionSignalKinds.PlaceDone, baseSeq + 10, area: route.ToString(), decision: "Ok"));
        var placed = (await inspection.FindBarcodeLabelAsync(barcode, CancellationToken.None))!;
        if (placed.LineStage != LinePassStage.Placed)
        {
            var client = factory.Services.GetRequiredService<ISqlSugarClient>();
            var placeRows = client.Ado.SqlQuery<string>(
                "SELECT robot_id || '|' || status || '|v' || version || '|gs' || global_sequence FROM place_tasks");
            var events = client.Ado.SqlQuery<string>(
                "SELECT kind || '|' || code FROM inspection_events ORDER BY rowid DESC LIMIT 5");
            var cursors = client.Ado.SqlQuery<string>(
                "SELECT cursor_key || '|' || last_seq FROM inspection_seq_cursors ORDER BY cursor_key");
            throw new InvalidOperationException(
                $"place done left stage {placed.LineStage} (placeDone={placeDone.Status}/{placeDone.FailureCode}: {placeDone.FailureDetail}) placeRows=[{string.Join("; ", placeRows)}] events=[{string.Join("; ", events)}] cursors=[{string.Join("; ", cursors)}]");
        }
        Assert.Equal(LinePassStage.Placed, placed.LineStage);
        return placed;
    }

    /// <summary>驱动单箱完成 S1 身份 → 称重 → S2 路由 → Pick 申请（进入 Picking）。</summary>
    internal static async Task<BarcodeLabel> DriveBoxToPickAsync(
        DpsWebApplicationFactory factory,
        IProductionRepository production,
        IInspectionRepository inspection,
        string barcode,
        long baseSeq)
    {
        var routeAvailable = await DriveBoxToRoutedAsync(factory, production, inspection, barcode, baseSeq);

        // 取料派发要求抓取位已按定位面确认，未确认时按设计 fail-closed。
        await ConfirmLocatingFacesAsync(factory);

        // Pick 申请：身份一致 + 路由域匹配才建任务；写 PLC 回执经测试派发替身。
        var pickRequest = await SubmitSignalAsync(
            factory, Signal(InspectionSignalKinds.PickRequest, baseSeq + 6, barcode: barcode, area: routeAvailable.ToString()));
        Assert.True(
            pickRequest.Status is ProductionCommandStatus.Completed or ProductionCommandStatus.Unknown,
            $"pick request unexpected status {pickRequest.Status}");
        var picking = (await inspection.FindBarcodeLabelAsync(barcode, CancellationToken.None))!;
        if (picking.LineStage != LinePassStage.Picking)
        {
            var client = factory.Services.GetRequiredService<ISqlSugarClient>();
            var events = client.Ado.SqlQuery<string>(
                "SELECT kind || '|' || code || '|' || barcode || '|' || detail FROM inspection_events ORDER BY rowid DESC LIMIT 4");
            var tasks = client.Ado.SqlQuery<string>(
                "SELECT 'P' || robot_id || '|' || status FROM pick_tasks UNION ALL SELECT 'L' || robot_id || '|' || status FROM place_tasks");
            throw new InvalidOperationException(
                $"{barcode}: pick request left stage {picking.LineStage} (status {pickRequest.Status}/{pickRequest.FailureCode}: {pickRequest.FailureDetail}, blocked={picking.BlockDetail}) events=[{string.Join("; ", events)}] tasks=[{string.Join("; ", tasks)}]");
        }
        return picking;
    }

    /// <summary>
    /// 现场验收前提：把两区抓取位标定确认为「定位面」语义。
    /// 未确认时取料派发会按设计 fail-closed，因此全流程测试必须先完成该步骤。
    /// </summary>
    internal static async Task ConfirmLocatingFacesAsync(DpsWebApplicationFactory factory)
    {
        var calibrations = factory.Services.GetRequiredService<IPalletStationCalibrationRepository>();
        foreach (var (area, inwardU, inwardV, approachR) in new[]
                 {
                     (PalletRoute.Upper, 0m, 90m, 0m),
                     (PalletRoute.Lower, 180m, 270m, 180m),
                 })
        {
            var baseline = (await calibrations.GetPickBaselineAsync(area, CancellationToken.None))!;
            if (baseline.PickBaseline.IsLocatingFrame)
            {
                continue;
            }
            baseline.ConfirmLocatingFaces(
                new PickBaseline(
                    baseline.X, baseline.Y, baseline.Z, baseline.R,
                    PickFrameKind.LocatingFaces, inwardU, inwardV, approachR),
                "test:fixture",
                DateTimeOffset.UtcNow);
            await calibrations.SaveAsync(baseline, baseline.Version - 1, CancellationToken.None);
        }
    }

    /// <summary>驱动单箱完成 S1 身份 → 称重判定 → 完成证据 → S2 路由判定与物理分流证据（Routed）。</summary>
    internal static async Task<PalletRoute> DriveBoxToRoutedAsync(
        DpsWebApplicationFactory factory,
        IProductionRepository production,
        IInspectionRepository inspection,
        string barcode,
        long baseSeq)
    {
        if (await inspection.FindBarcodeLabelAsync(barcode, CancellationToken.None) is null)
        {
            var stations = await production.ReadPalletStationsAsync(CancellationToken.None);
            var recipe = stations.FirstOrDefault(station => station.CurrentCycle is not null)?.CurrentCycle?.Recipe;
            var label = BarcodeLabel.CreatePreRegistered(barcode, LabelSource.Manual, DateTimeOffset.UtcNow,
                recipe: recipe, grossWeightKg: 10m);
            await inspection.BatchUpsertBarcodeLabelsAsync([label], [], Cursor(), CancellationToken.None);
        }

        // S1：读码结果建立身份（Good/Fresh 才有效）。
        var qr = await SubmitSignalAsync(
            factory, Signal(InspectionSignalKinds.QrResult, baseSeq + 1, code: barcode, quality: "Good", freshness: "Fresh"));
        Assert.True(
            qr.Status is ProductionCommandStatus.Completed or ProductionCommandStatus.Unknown,
            $"qr result unexpected status {qr.Status}");
        var identified = (await inspection.FindBarcodeLabelAsync(barcode, CancellationToken.None))!;
        Assert.Equal(LinePassStage.Identified, identified.LineStage);

        // S1：称重到位 → 重量证据（Good/Fresh/Stable）→ 判定 Continue → 完成证据。
        await SubmitSignalAsync(factory, Signal(InspectionSignalKinds.ScaleRequest, baseSeq + 2, barcode: barcode));
        await SubmitSignalAsync(
            factory,
            Signal(
                InspectionSignalKinds.ScaleResult,
                baseSeq + 2,
                barcode: barcode,
                weightKg: 10.1m,
                weightUnit: "kg",
                quality: "Good",
                freshness: "Fresh",
                stable: true));
        var judged = (await inspection.FindBarcodeLabelAsync(barcode, CancellationToken.None))!;
        Assert.Equal(WeightVerdict.Continue, judged.Verdict);
        await SubmitSignalAsync(
            factory, Signal(InspectionSignalKinds.CompletionEvidence, baseSeq + 3, decision: "Continue"));
        var weighed = (await inspection.FindBarcodeLabelAsync(barcode, CancellationToken.None))!;
        Assert.Equal(LinePassStage.Weighed, weighed.LineStage);

        // S2：路由到位 → CAM-02 身份一致 → 策略判定（层可用性）→ 物理分流证据一致才 Routed。
        await SubmitSignalAsync(factory, Signal(InspectionSignalKinds.RoutingRequest, baseSeq + 4, barcode: barcode));
        var routing = (await inspection.FindBarcodeLabelAsync(barcode, CancellationToken.None))!;
        Assert.Equal(LinePassStage.Routing, routing.LineStage);
        var routingResult = await SubmitSignalAsync(
            factory,
            Signal(
                InspectionSignalKinds.RoutingResult,
                baseSeq + 4,
                barcode: barcode,
                code: barcode,
                quality: "Good",
                freshness: "Fresh"));
        Assert.True(
            routingResult.Status == ProductionCommandStatus.Completed,
            $"routing result status={routingResult.Status}: {routingResult.FailureCode} / {routingResult.FailureDetail}");
        var committed = (await inspection.FindBarcodeLabelAsync(barcode, CancellationToken.None))!;
        if (committed.LineStage != LinePassStage.RouteCommitted)
        {
            var client = factory.Services.GetRequiredService<ISqlSugarClient>();
            var events = client.Ado.SqlQuery<string>(
                "SELECT kind || '|' || code || '|' || barcode || '|' || detail FROM inspection_events ORDER BY rowid DESC LIMIT 5");
            var cursors = client.Ado.SqlQuery<string>(
                "SELECT cursor_key || '|' || last_seq FROM inspection_seq_cursors ORDER BY cursor_key");
            throw new InvalidOperationException(
                $"routing stage={committed.LineStage} route={committed.Route} blocked={committed.BlockDetail} verdict={committed.Verdict} events=[{string.Join("; ", events)}] cursors=[{string.Join("; ", cursors)}]");
        }
        var decidedRoute = committed.Route
            ?? throw new InvalidOperationException("routing did not produce a route decision");

        if (decidedRoute != PalletRoute.Manual)
            Assert.NotNull(committed.ReservedPalletStationId);

        // 物理分流证据必须与判定路由一致（RTE-005）：不一致会 fail-closed 阻断。
        await SubmitSignalAsync(
            factory,
            Signal(InspectionSignalKinds.RoutingCompletionEvidence, baseSeq + 5, decision: decidedRoute.ToString()));
        var routed = (await inspection.FindBarcodeLabelAsync(barcode, CancellationToken.None))!;
        Assert.Equal(decidedRoute == PalletRoute.Manual ? LinePassStage.Placed : LinePassStage.Routed, routed.LineStage);
        Assert.Equal(decidedRoute, routed.Route);
        return decidedRoute;
    }

    // ---- 基础设施 ----

    internal static InspectionSignalIntent Signal(
        string kind,
        long _ = 0,
        string? barcode = null,
        string? code = null,
        string? quality = null,
        string? freshness = null,
        bool? stable = null,
        decimal? weightKg = null,
        string? weightUnit = null,
        string? decision = null,
        string? area = null) =>
        new(kind, Barcode: barcode, Code: code, Quality: quality, Freshness: freshness,
            Stable: stable, WeightKg: weightKg, WeightUnit: weightUnit, Decision: decision, Area: area);

    internal static async Task<ProductionCommand> SubmitSignalAsync(
        DpsWebApplicationFactory factory,
        InspectionSignalIntent intent)
    {
        var coordinator = factory.Services.GetRequiredService<IProductionCoordinator>();
        var payload = JsonSerializer.Serialize(intent, IntentOptions);
        var receipt = await coordinator.SubmitAsync(
            new CommandSubmission(
                Guid.NewGuid(),
                CommandTypes.InspectionProcessSignal,
                null,
                $"full-flow signal {intent.Kind}",
                DateTimeOffset.UtcNow,
                payload,
                "system:inspection",
                Guid.NewGuid().ToString("N")),
            CancellationToken.None);
        return await WaitForTerminalAsync(coordinator, receipt.CommandId, intent.Kind, 0);
    }

    internal static async Task<ProductionCommand> SubmitCommandAsync(
        DpsWebApplicationFactory factory,
        string commandType,
        object payload,
        long? expectedVersion = null,
        string? reason = null)
    {
        var coordinator = factory.Services.GetRequiredService<IProductionCoordinator>();
        var receipt = await coordinator.SubmitAsync(
            new CommandSubmission(
                Guid.NewGuid(),
                commandType,
                expectedVersion,
                reason ?? $"full-flow {commandType}",
                DateTimeOffset.UtcNow,
                JsonSerializer.Serialize(payload, IntentOptions),
                "system:inspection",
                Guid.NewGuid().ToString("N")),
            CancellationToken.None);
        return await WaitForTerminalAsync(coordinator, receipt.CommandId, commandType, 0);
    }

    private static async Task<ProductionCommand> WaitForTerminalAsync(
        IProductionCoordinator coordinator, Guid commandId, string label, long seq)
    {
        for (var attempt = 0; attempt < 1500; attempt++)
        {
            var command = await coordinator.FindAsync(commandId, CancellationToken.None);
            if (command is not null && command.Status is not
                (ProductionCommandStatus.Accepted or ProductionCommandStatus.Executing))
            {
                return command;
            }
            await Task.Delay(10);
        }
        throw new TimeoutException($"Command {label}/{seq} did not reach a terminal state.");
    }

    internal static async Task<RecipeVersion> SeedPublishedRecipeAsync(IRecipeRepository repository)
    {
        var finishedId = Guid.NewGuid();
        var packagingId = Guid.NewGuid();
        var definition = new RecipeDefinition(
            "RCP-FULL-FLOW",
            "Full flow recipe",
            finishedId,
            packagingId,
            10m,
            [new LayerPattern("A", [new BoxPlacement(Guid.NewGuid(), 1, 475, 600, BoxRotation.Deg0, "Front")])],
            new LayerRule(LayerRuleKind.SinglePatternRepeat, "A", null, 2));
        var dependencies = new RecipeDependencySnapshot(
            new MaterialRevisionSnapshot(finishedId, 1, "FG-FULL-FLOW", "Finished", "FinishedGoods", "Active"),
            new PackagingMaterialRevisionSnapshot(
                packagingId, 1, "PKG-FULL-FLOW", "Carton", "Packaging", "Active", 400, 300, 250, true),
            new CapabilityRevisionSnapshot(Guid.NewGuid(), 1, 1, "AxisLocked", 1, 1000, 1, 1000, 1, 1000));
        var constraints = new RecipeSiteConstraints(
            "gripper-rules/1", ["Front"], 0.5m, 500m,
            new PalletSpecificationSnapshot("pallet/1", 1400, 1200, 3000, 2000), 0m);
        var now = DateTimeOffset.UtcNow;
        var recipe = RecipeVersion.CreateDraft(Guid.NewGuid(), Guid.NewGuid(), 1, definition, "test", now);
        await repository.SaveDraftAsync(recipe, null, Cursor(), CancellationToken.None);
        recipe.SaveDraft(definition, RecipeLifecycle.ReviewReady, now);
        await repository.SaveDraftAsync(recipe, 1, Cursor(), CancellationToken.None);
        recipe.SaveDraft(definition, RecipeLifecycle.Approved, now);
        await repository.SaveDraftAsync(recipe, 2, Cursor(), CancellationToken.None);
        recipe.Publish(RecipeCompiler.Compile(definition, dependencies, constraints, RecipeGeometry.RuleSetVersion),
            "publisher", "verified", now);
        await repository.PublishAsync(recipe, 3, Cursor(), CancellationToken.None);
        return recipe;
    }

    internal static async Task StartCycleAsync(
        IProductionRepository production, string stationId, RecipeVersion recipe)
    {
        var station = (await production.FindPalletStationAsync(stationId, CancellationToken.None))!;
        station.SetPalletPresence(true, DateTimeOffset.UtcNow, station.StateVersion);
        await production.UpdatePalletStationAsync(station, station.StateVersion - 1, Cursor(), CancellationToken.None);
        station.StartCycle(Guid.NewGuid(), RecipeProductionSnapshot.Capture(recipe), new PalletCycleMaterial(recipe.Definition.FinishedMaterialId, recipe.Publication!.Dependencies.FinishedMaterial.Code, recipe.Publication!.Dependencies.FinishedMaterial.Name), "operator", DateTimeOffset.UtcNow, station.StateVersion);
        await production.StartPalletCycleAsync(station, station.StateVersion - 1, Cursor(), CancellationToken.None);
    }

    internal static RuntimeEventCursor Cursor()
    {
        // 直接仓储写入使用独立 epoch，避免与 Coordinator 的事件游标唯一索引冲突。
        var sequence = Interlocked.Increment(ref _cursorSequence);
        return new RuntimeEventCursor($"full-flow-writes-{sequence}", sequence + 3000, sequence);
    }

    private static async Task<T> WaitForAsync<T>(Func<Task<T?>> probe, string what) where T : class
    {
        for (var attempt = 0; attempt < 1500; attempt++)
        {
            var result = await probe();
            if (result is not null) return result;
            await Task.Delay(10);
        }
        throw new TimeoutException($"{what} timed out.");
    }
}

/// <summary>
/// 测试派发替身：默认所有设备副作用成功（模拟已配置且应答正常的 PLC/相机/秤）；
/// unprovableTaskWrites=true 时任务写 PLC（WritePickTask/WritePlaceTask）回执不可证明
/// （DispatchedButUnknown），用于验证派发不可证明语义与恢复闭环。
/// </summary>
internal sealed class ScriptedDeviceSideEffectDispatcher(bool unprovableTaskWrites = false) : IDeviceSideEffectDispatcher
{
    public ValueTask<SideEffectDispatchResult> DispatchAsync(
        DeviceSideEffectDispatch dispatch,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var unprovable = unprovableTaskWrites &&
            (string.Equals(dispatch.OperationKey, "PlcHandshake.V1:Operation.WritePickTask", StringComparison.Ordinal) || string.Equals(dispatch.OperationKey, "PalletizerRobot.V1:Operation.WritePickTask", StringComparison.Ordinal) ||
             string.Equals(dispatch.OperationKey, "PlcHandshake.V1:Operation.WritePlaceTask", StringComparison.Ordinal) || string.Equals(dispatch.OperationKey, "PalletizerRobot.V1:Operation.WritePlaceTask", StringComparison.Ordinal));
        return ValueTask.FromResult(new SideEffectDispatchResult(
            Guid.NewGuid(),
            dispatch.DispatchId,
            dispatch.EffectId,
            dispatch.CommandId,
            unprovable ? SideEffectOutcome.DispatchedButUnknown : SideEffectOutcome.Succeeded,
            DateTimeOffset.UtcNow,
            Detail: unprovable ? "scripted unprovable handshake" : null));
    }
}
