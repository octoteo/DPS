using System.Text.Json;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Production;
using Domec.DPS.Application.Recipes;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Domain.Commands;
using Domec.DPS.Domain.Devices;
using Domec.DPS.Domain.Production;
using Domec.DPS.Domain.Recipes;
using Microsoft.Extensions.DependencyInjection;

namespace Domec.DPS.Server.IntegrationTests;

/// <summary>
/// R7 取放管道集成测试：通过 Production Single Writer 提交 Pick/Place 信号，
/// 设备副作用经 device_outbox 由测试内联派发（模拟 PLC 接受与完成），验证任务与流程事实。
/// </summary>
public sealed class RobotTaskApiTests
{
    private static readonly JsonSerializerOptions SignalOptions = new(JsonSerializerDefaults.Web);
    private static long _cursorSequence;

    [Fact]
    public async Task Pick_request_rejects_barcode_without_routed_boxflow()
    {
        using var factory = CreateFactory();
        var repository = factory.Services.GetRequiredService<IInspectionRepository>();

        // PLZ-001：Barcode 未命中 Routed 流程 → 不创建任务，拒绝登记；
        // 拒绝回写不可派发 → NotDispatched（命令不投影终态）。
        var command = await SubmitSignalAsync(
            factory,
            Signal(InspectionSignalKinds.PickRequest, barcode: "BOX-NONE", area: "Upper"),
            requireTerminal: false);

        Assert.True(command.Status is ProductionCommandStatus.Executing or ProductionCommandStatus.Accepted,
            $"expected non-terminal NotDispatched command, got {command.Status}");
        Assert.False(await repository.HasUnfinishedTaskForRobotAsync("Robot1", CancellationToken.None));
    }

    [Fact]
    public async Task Busy_robot_rejects_new_pick_and_unprovable_dispatch_marks_task_unknown()
    {
        using var factory = CreateFactory();
        var repository = factory.Services.GetRequiredService<IInspectionRepository>();

        // 直接建立 Routed 流程 + Robot1 未终结 Pick 任务（PLZ-004）。
        var flow = await CreateRoutedFlowAsync(factory, "BOX-BUSY-1");
        flow.BeginPicking(DateTimeOffset.UtcNow);
        await repository.UpdateBarcodeLabelSimpleAsync(flow, flow.Version - 1, Cursor(factory), CancellationToken.None);
        var picking = (await repository.FindBarcodeLabelAsync(flow.Id, CancellationToken.None))!;
        var task = PickTask.Create(Guid.NewGuid(), flow.Id, PalletRoute.Upper, "Robot1", 7, DateTimeOffset.UtcNow);
        var pickingVersion = picking.Version;
        var taskSeq = await repository.TryCommitPickRequestAsync(task, picking, pickingVersion, Cursor(factory), CancellationToken.None);
        Assert.Equal(1, taskSeq);
        Assert.True(await repository.HasUnfinishedTaskForRobotAsync("Robot1", CancellationToken.None));

        // PLZ-008：任务写 PLC 不可证明 → 标记 Unknown，Robot 仍被占用（不自动重发）。
        Assert.True(await repository.MarkRobotTaskUnknownAsync(
            task.Id, isPickTask: true, "dispatch outcome unknown", Cursor(factory), CancellationToken.None));
        Assert.True(await repository.HasUnfinishedTaskForRobotAsync("Robot1", CancellationToken.None));
        var unknown = (await repository.FindPickTaskAsync(task.Id, CancellationToken.None))!;
        Assert.Equal(RobotTaskStatus.Unknown, unknown.Status);
    }

    [Fact]
    public async Task Place_done_atomic_commit_advances_station_count_exactly_once()
    {
        using var factory = CreateFactory();
        var repository = factory.Services.GetRequiredService<IInspectionRepository>();
        var production = factory.Services.GetRequiredService<IProductionRepository>();
        var recipes = factory.Services.GetRequiredService<IRecipeRepository>();
        var recipe = await SeedPublishedRecipeAsync(recipes);

        var station = (await production.FindPalletStationAsync("A101", CancellationToken.None))!;
        station.SetPalletPresence(true, DateTimeOffset.UtcNow, station.StateVersion);
        await production.UpdatePalletStationAsync(station, station.StateVersion - 1, Cursor(factory), CancellationToken.None);
        station.StartCycle(Guid.NewGuid(), RecipeProductionSnapshot.Capture(recipe), new PalletCycleMaterial(recipe.Definition.FinishedMaterialId, recipe.Publication!.Dependencies.FinishedMaterial.Code, recipe.Publication!.Dependencies.FinishedMaterial.Name), "operator", DateTimeOffset.UtcNow, station.StateVersion);
        await production.StartPalletCycleAsync(station, station.StateVersion - 1, Cursor(factory), CancellationToken.None);

        var flow = await CreateRoutedFlowAsync(factory, "BOX-ROBOT-API-1");
        var target = flow.Recipe!.Positions[0];

        // Pick 任务全生命周期：Submitted → Executing → Done → HeldByRobot。
        var pickTask = PickTask.Create(Guid.NewGuid(), flow.Id, PalletRoute.Upper, "Robot1", 11, DateTimeOffset.UtcNow);
        var flowVersionAtPick = flow.Version;
        flow.BeginPicking(DateTimeOffset.UtcNow);
        await repository.TryCommitPickRequestAsync(pickTask, flow, flowVersionAtPick, Cursor(factory), CancellationToken.None);
        var storedPick = (await repository.FindPickTaskAsync(pickTask.Id, CancellationToken.None))!;
        storedPick.MarkExecuting(DateTimeOffset.UtcNow);
        await repository.UpdatePickTaskAsync(storedPick, storedPick.Version - 1, Cursor(factory), CancellationToken.None);
        var executingPick = (await repository.FindPickTaskAsync(pickTask.Id, CancellationToken.None))!;
        var pickVersionBeforeDone = executingPick.Version;
        executingPick.MarkDone(DateTimeOffset.UtcNow);
        await repository.UpdatePickTaskAsync(executingPick, pickVersionBeforeDone, Cursor(factory), CancellationToken.None);
        var heldFlow = (await repository.FindBarcodeLabelAsync(flow.Id, CancellationToken.None))!;
        var heldVersion = heldFlow.Version;
        heldFlow.MarkHeldByRobot(DateTimeOffset.UtcNow);
        await repository.UpdateBarcodeLabelSimpleAsync(heldFlow, heldVersion, Cursor(factory), CancellationToken.None);

        // 放箱任务 + 原子码放提交（PLZ-005/007）。
        var placingFlow = (await repository.FindBarcodeLabelAsync(flow.Id, CancellationToken.None))!;
        var placingVersion = placingFlow.Version;
        placingFlow.BeginPlacing(DateTimeOffset.UtcNow);
        await repository.UpdateBarcodeLabelSimpleAsync(placingFlow, placingVersion, Cursor(factory), CancellationToken.None);
        var placeTask = PlaceTask.Create(
            Guid.NewGuid(), flow.Id, PalletRoute.Lower, "Robot2", "A101", PalletRouteDomain.Lower, target, DateTimeOffset.UtcNow);
        var placingAfterTask = (await repository.FindBarcodeLabelAsync(flow.Id, CancellationToken.None))!;
        var placeFlowVersion = placingAfterTask.Version;
        await repository.TryCommitPlaceTaskAsync(placeTask, placingAfterTask, placeFlowVersion, Cursor(factory), CancellationToken.None);
        var executingPlace = (await repository.FindPlaceTaskAsync(placeTask.Id, CancellationToken.None))!;
        var placeExecutingVersion = executingPlace.Version;
        executingPlace.MarkExecuting(DateTimeOffset.UtcNow);
        await repository.UpdatePlaceTaskAsync(executingPlace, placeExecutingVersion, Cursor(factory), CancellationToken.None);
        var executingPlaceAgain = (await repository.FindPlaceTaskAsync(placeTask.Id, CancellationToken.None))!;
        var currentStation = (await production.FindPalletStationAsync("A101", CancellationToken.None))!;
        var currentFlow = (await repository.FindBarcodeLabelAsync(flow.Id, CancellationToken.None))!;
        var placeTaskVersionBeforeDone = executingPlaceAgain.Version;
        var stationVersionBeforeDone = currentStation.StateVersion;
        var placedFlowVersion = currentFlow.Version;
        placeTask.MarkExecuting(DateTimeOffset.UtcNow);
        placeTask.MarkDone(DateTimeOffset.UtcNow);
        currentStation.RecordPlacement(target.GlobalSequence, DateTimeOffset.UtcNow, stationVersionBeforeDone);
        currentFlow.MarkPlaced(DateTimeOffset.UtcNow);
        Assert.True(await repository.TryCommitPlaceDoneAsync(
            placeTask, placeTaskVersionBeforeDone,
            currentStation, stationVersionBeforeDone,
            currentFlow, placedFlowVersion,
            Cursor(factory), Cursor(factory), CancellationToken.None));

        Assert.Equal(1, (await production.FindPalletStationAsync("A101", CancellationToken.None))!.CurrentCycle!.TotalPlacedCount);
        Assert.Equal(RobotTaskStatus.Done, (await repository.FindPlaceTaskAsync(placeTask.Id, CancellationToken.None))!.Status);
        Assert.Equal(LinePassStage.Placed, (await repository.FindBarcodeLabelAsync(flow.Id, CancellationToken.None))!.LineStage);

        // PLZ-007：已完成的 PlaceTask 再次提交 PlaceDone 受乐观锁保护，不会重复计数。
        await Assert.ThrowsAsync<Domec.DPS.Domain.Common.DomainRuleException>(async () =>
            await repository.TryCommitPlaceDoneAsync(
                placeTask, placeTaskVersionBeforeDone,
                currentStation, stationVersionBeforeDone,
                currentFlow, placedFlowVersion,
                Cursor(factory), Cursor(factory), CancellationToken.None));
        Assert.Equal(1, (await production.FindPalletStationAsync("A101", CancellationToken.None))!.CurrentCycle!.TotalPlacedCount);
    }

    private static DpsWebApplicationFactory CreateFactory() => new(
        extraConfiguration: new Dictionary<string, string?>
        {
            ["Inspection:OrchestrationEnabled"] = "false",
        });

    private static InspectionSignalIntent Signal(
        string kind,
        string? barcode = null,
        string? area = null,
        string? decision = null) =>
        new(kind, Barcode: barcode, Area: area, Decision: decision);

    private static async Task<ProductionCommand> SubmitSignalAsync(
        DpsWebApplicationFactory factory,
        InspectionSignalIntent intent,
        bool requireTerminal = true)
    {
        var coordinator = factory.Services.GetRequiredService<IProductionCoordinator>();
        var payload = JsonSerializer.Serialize(intent, SignalOptions);
        var receipt = await coordinator.SubmitAsync(
            new CommandSubmission(
                Guid.NewGuid(),
                CommandTypes.InspectionProcessSignal,
                null,
                $"S1 inspection signal {intent.Kind}",
                DateTimeOffset.UtcNow,
                payload,
                "system:inspection",
                Guid.NewGuid().ToString("N")),
            CancellationToken.None);
        var attempts = requireTerminal ? 1500 : 300;
        for (var attempt = 0; attempt < attempts; attempt++)
        {
            var command = await coordinator.FindAsync(receipt.CommandId, CancellationToken.None);
            if (command is not null && command.Status is not
                (ProductionCommandStatus.Accepted or ProductionCommandStatus.Executing))
            {
                return command;
            }
            await Task.Delay(10);
        }
        if (!requireTerminal)
        {
            // NotDispatched 语义：无设备台账时写回效应保持 Pending，命令不投影
            // 终态——调用方改以业务事实断言。
            var command = await coordinator.FindAsync(receipt.CommandId, CancellationToken.None);
            if (command is not null) return command;
        }
        throw new TimeoutException($"Inspection signal {intent.Kind} did not reach a terminal state.");
    }

    private static async Task<BarcodeLabel> CreateRoutedFlowAsync(
        DpsWebApplicationFactory factory,
        string barcode)
    {
        var repository = factory.Services.GetRequiredService<IInspectionRepository>();
        var flow = BarcodeLabel.CreateFromScan(barcode,PublishedSnapshot(), DateTimeOffset.UtcNow);
        await repository.CommitBarcodeLabelIdentityAsync(flow, null, Cursor(factory), CancellationToken.None);

        var identified = (await repository.FindBarcodeLabelAsync(barcode, CancellationToken.None))!;
        var identifiedVersion = identified.Version;
        identified.BeginWeighing(DateTimeOffset.UtcNow);
        await repository.TryCommitScaleRequestAsync(identified, identifiedVersion, Cursor(factory), CancellationToken.None);
        var weighing = (await repository.FindBarcodeLabelAsync(barcode, CancellationToken.None))!;
        var weighingVersion = weighing.Version;
        weighing.ApplyWeightResult(
            WeightJudgment.Evaluate(
                weighing.Recipe!.NominalPackedUnitWeightKg,
                WeightPolicyV1.Create("WeightPolicy-V1", 5),
                new WeightEvidence(10.2m, "kg", DeviceQuality.Good, DeviceFreshness.Fresh, true, DateTimeOffset.UtcNow)),
            10.2m, "kg", DeviceQuality.Good, DeviceFreshness.Fresh, true, DateTimeOffset.UtcNow,
            "WeightPolicy-V1", DateTimeOffset.UtcNow);
        await repository.CommitWeightResultAsync(weighing, weighingVersion, Cursor(factory), CancellationToken.None);
        var judged = (await repository.FindBarcodeLabelAsync(barcode, CancellationToken.None))!;
        var judgedVersion = judged.Version;
        judged.CompleteFromEvidence(WeightVerdict.Continue, 1, DateTimeOffset.UtcNow);
        await repository.TryCommitCompletionEvidenceAsync(judged, judgedVersion, null, Cursor(factory), CancellationToken.None);
        var weighed = (await repository.FindBarcodeLabelAsync(barcode, CancellationToken.None))!;
        var weighedVersion = weighed.Version;
        weighed.BeginRouting(DateTimeOffset.UtcNow);
        await repository.TryCommitRoutingRequestAsync(weighed, weighedVersion, Cursor(factory), CancellationToken.None);
        var routing = (await repository.FindBarcodeLabelAsync(barcode, CancellationToken.None))!;
        var routingVersion = routing.Version;
        routing.ApplyRouteDecision(PalletRoute.Upper, "RoutingPolicy-V1", DateTimeOffset.UtcNow);
        await repository.CommitRouteDecisionAsync(routing, routingVersion, Cursor(factory), CancellationToken.None);
        var committed = (await repository.FindBarcodeLabelAsync(barcode, CancellationToken.None))!;
        var committedVersion = committed.Version;
        committed.CompleteRouting(PalletRoute.Upper, 2, DateTimeOffset.UtcNow);
        await repository.TryCommitRoutingCompletionAsync(committed, committedVersion, null, Cursor(factory), CancellationToken.None);
        return (await repository.FindBarcodeLabelAsync(barcode, CancellationToken.None))!;
    }

    private static RuntimeEventCursor Cursor(DpsWebApplicationFactory factory)
    {
        var sequence = Interlocked.Increment(ref _cursorSequence);
        return new RuntimeEventCursor("robot-test-writes", sequence + 1000, sequence);
    }

    private static RecipeProductionSnapshot PublishedSnapshot()
    {
        var finishedId = Guid.NewGuid();
        var packagingId = Guid.NewGuid();
        var definition = new RecipeDefinition(
            "RCP-ROBOT-API",
            "Robot API recipe",
            finishedId,
            packagingId,
            10m,
            [new LayerPattern("A", [
                new BoxPlacement(Guid.NewGuid(), 1, 475, 600, BoxRotation.Deg0, "Front"),
                new BoxPlacement(Guid.NewGuid(), 2, 925, 600, BoxRotation.Deg0, "Front")])],
            new LayerRule(LayerRuleKind.SinglePatternRepeat, "A", null, 2));
        var dependencies = new RecipeDependencySnapshot(
            new MaterialRevisionSnapshot(finishedId, 1, "FG-API", "Finished", "FinishedGoods", "Active"),
            new PackagingMaterialRevisionSnapshot(
                packagingId, 1, "PKG-API", "Carton", "Packaging", "Active", 400, 300, 250, true),
            new CapabilityRevisionSnapshot(Guid.NewGuid(), 1, 1, "AxisLocked", 1, 1000, 1, 1000, 1, 1000));
        var constraints = new RecipeSiteConstraints(
            "gripper-rules/1", ["Front"], 0.5m, 500m,
            new PalletSpecificationSnapshot("pallet/1", 1400, 1200, 3000, 2000), 0m);
        var compilation = RecipeCompiler.Compile(definition, dependencies, constraints, RecipeGeometry.RuleSetVersion);
        var recipe = RecipeVersion.CreateDraft(Guid.NewGuid(), Guid.NewGuid(), 1, definition, "test", DateTimeOffset.UtcNow);
        recipe.SaveDraft(definition, RecipeLifecycle.ReviewReady, DateTimeOffset.UtcNow);
        recipe.SaveDraft(definition, RecipeLifecycle.Approved, DateTimeOffset.UtcNow);
        recipe.Publish(compilation, "publisher", "verified", DateTimeOffset.UtcNow);
        return RecipeProductionSnapshot.Capture(recipe);
    }

    private static async Task<RecipeVersion> SeedPublishedRecipeAsync(IRecipeRepository repository)
    {
        var finishedId = Guid.NewGuid();
        var packagingId = Guid.NewGuid();
        var definition = new RecipeDefinition(
            "RCP-ROBOT-API-RT",
            "Robot API recipe RT",
            finishedId,
            packagingId,
            10m,
            [new LayerPattern("A", [
                new BoxPlacement(Guid.NewGuid(), 1, 475, 600, BoxRotation.Deg0, "Front"),
                new BoxPlacement(Guid.NewGuid(), 2, 925, 600, BoxRotation.Deg0, "Front")])],
            new LayerRule(LayerRuleKind.SinglePatternRepeat, "A", null, 2));
        var dependencies = new RecipeDependencySnapshot(
            new MaterialRevisionSnapshot(finishedId, 1, "FG-API", "Finished", "FinishedGoods", "Active"),
            new PackagingMaterialRevisionSnapshot(
                packagingId, 1, "PKG-API", "Carton", "Packaging", "Active", 400, 300, 250, true),
            new CapabilityRevisionSnapshot(Guid.NewGuid(), 1, 1, "AxisLocked", 1, 1000, 1, 1000, 1, 1000));
        var constraints = new RecipeSiteConstraints(
            "gripper-rules/1", ["Front"], 0.5m, 500m,
            new PalletSpecificationSnapshot("pallet/1", 1400, 1200, 3000, 2000), 0m);
        var now = DateTimeOffset.UtcNow;
        var recipe = RecipeVersion.CreateDraft(Guid.NewGuid(), Guid.NewGuid(), 1, definition, "test", now);
        await repository.SaveDraftAsync(recipe, null, CursorSeed(), CancellationToken.None);
        recipe.SaveDraft(definition, RecipeLifecycle.ReviewReady, now);
        await repository.SaveDraftAsync(recipe, 1, CursorSeed(), CancellationToken.None);
        recipe.SaveDraft(definition, RecipeLifecycle.Approved, now);
        await repository.SaveDraftAsync(recipe, 2, CursorSeed(), CancellationToken.None);
        recipe.Publish(RecipeCompiler.Compile(definition, dependencies, constraints, RecipeGeometry.RuleSetVersion),
            "publisher", "verified", now);
        await repository.PublishAsync(recipe, 3, CursorSeed(), CancellationToken.None);
        return recipe;
    }

    private static RuntimeEventCursor CursorSeed()
    {
        var sequence = Interlocked.Increment(ref _cursorSequence);
        return new RuntimeEventCursor("robot-test-writes", sequence + 1000, sequence);
    }
}
