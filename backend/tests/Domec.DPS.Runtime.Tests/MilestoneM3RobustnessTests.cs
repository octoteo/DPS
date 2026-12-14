using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Materials;
using Domec.DPS.Application.Production;
using Domec.DPS.Application.Recipes;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Communication.Abstractions.Mes;
using Domec.DPS.Domain.Commands;
using Domec.DPS.Domain.Common;
using Domec.DPS.Domain.Devices;
using Domec.DPS.Domain.Materials;
using Domec.DPS.Domain.Pallets;
using Domec.DPS.Domain.Production;
using Domec.DPS.Domain.Recipes;
using Domec.DPS.Runtime.Commands;
using Domec.DPS.Runtime.Inspection;
using Domec.DPS.Runtime.Production;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace Domec.DPS.Runtime.Tests;

/// <summary>
/// Milestone M3 极端边界防御与 S2 旁路防死锁加固单元测试套件：
/// 覆盖 Feature 10 ~ Feature 13 的端到端与关键领域行为：
/// - Feature 10: CAM-01 畸形/超长/空码防御与 PLC 回写保底（超长 CodeTooLong、非法 Barcode 拦截、Universal Fail-Safe 确保 PLC 回写）；
/// - Feature 11: S2 在途容量感知与叉车安全防死锁（扣除在途已分流箱数、叉车安全离线联动、20 工位满垛 Manual 旁路溢流）；
/// - Feature 12: WeightJudgment 极值防溢出与 BoxFlowEntity decimal 同态；
/// - Feature 13: 箱体生命周期阶段防篡改防混料。
/// </summary>
[SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "Test mock implementations of interfaces and fixtures.")]
public sealed class MilestoneM3RobustnessTests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 26, 12, 0, 0, TimeSpan.Zero);
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    #region Feature 10: CAM-01 畸形/超长/空码防御与 PLC 回写保底

    [Fact]
    public async Task HandleQrResult_WhenRawCodeExceeds4096_EmitsWriteQrResultWithRejectReasonCodeTooLong()
    {
        var inspectionRepo = new M3MemoryInspectionRepository();
        var executor = CreateSignalExecutor(inspectionRepo);

        // 构造 > 4096 字符的超长扫码文本
        var oversizedCode = new string('X', 5000);
        var intent = new InspectionSignalIntent(
            Kind: InspectionSignalKinds.QrResult,
            Barcode: null,
            Code: oversizedCode,
            Quality: DeviceQuality.Good.ToString(),
            Freshness: DeviceFreshness.Fresh.ToString());

        var command = CreateCommand(intent);
        var result = await executor.ExecuteAsync(command, CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Executing, result.FinalState);
        Assert.NotNull(result.SideEffectPlan);
        Assert.Equal("PlcHandshake.V1:Operation.WriteQrResult", result.SideEffectPlan.SideEffect.OperationKey);

        using var doc = JsonDocument.Parse(result.SideEffectPlan.SideEffect.PayloadJson);
        var root = doc.RootElement;
        Assert.Equal("CodeTooLong", root.GetProperty("rejectReason").GetString());
    }

    [Fact]
    public async Task HandleQrResult_WhenBarcodeIsEmptyOrWhitespace_EmitsWriteQrResultWithRejectReasonInvalidBarcode()
    {
        var inspectionRepo = new M3MemoryInspectionRepository();
        var executor = CreateSignalExecutor(inspectionRepo);

        // 原始文本包含非空字符但全为分隔符，导致解析出的 Barcode 为空
        const string rawText = ",,,,;;;\t\r\n";
        var intent = new InspectionSignalIntent(
            Kind: InspectionSignalKinds.QrResult,
            Barcode: null,
            Code: rawText,
            Quality: DeviceQuality.Good.ToString(),
            Freshness: DeviceFreshness.Fresh.ToString());

        var command = CreateCommand(intent);
        var result = await executor.ExecuteAsync(command, CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Executing, result.FinalState);
        Assert.NotNull(result.SideEffectPlan);
        Assert.Equal("PlcHandshake.V1:Operation.WriteQrResult", result.SideEffectPlan.SideEffect.OperationKey);

        using var doc = JsonDocument.Parse(result.SideEffectPlan.SideEffect.PayloadJson);
        var root = doc.RootElement;
        Assert.Equal("InvalidBarcode", root.GetProperty("rejectReason").GetString());
    }

    [Fact]
    public async Task HandleQrResult_WhenBarcodeExceeds128Chars_EmitsWriteQrResultWithRejectReasonInvalidBarcode()
    {
        var inspectionRepo = new M3MemoryInspectionRepository();
        var executor = CreateSignalExecutor(inspectionRepo);

        // 构造合法的 200 字符无格式条码（超出 1..128 限制）
        var longBarcode = new string('B', 200);
        var intent = new InspectionSignalIntent(
            Kind: InspectionSignalKinds.QrResult,
            Barcode: null,
            Code: longBarcode,
            Quality: DeviceQuality.Good.ToString(),
            Freshness: DeviceFreshness.Fresh.ToString());

        var command = CreateCommand(intent);
        var result = await executor.ExecuteAsync(command, CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Executing, result.FinalState);
        Assert.NotNull(result.SideEffectPlan);
        Assert.Equal("PlcHandshake.V1:Operation.WriteQrResult", result.SideEffectPlan.SideEffect.OperationKey);

        using var doc = JsonDocument.Parse(result.SideEffectPlan.SideEffect.PayloadJson);
        var root = doc.RootElement;
        Assert.Equal("InvalidBarcode", root.GetProperty("rejectReason").GetString());
    }

    [Fact]
    public async Task HandleQrResult_WhenRepositoryThrowsException_EmitsWriteQrResultWithRejectReasonExecutionException()
    {
        var inspectionRepo = new FaultyInspectionRepository();
        var executor = CreateSignalExecutor(inspectionRepo);

        var intent = new InspectionSignalIntent(
            Kind: InspectionSignalKinds.QrResult,
            Barcode: null,
            Code: "VALID-BARCODE-01",
            Quality: DeviceQuality.Good.ToString(),
            Freshness: DeviceFreshness.Fresh.ToString());

        var command = CreateCommand(intent);
        var result = await executor.ExecuteAsync(command, CancellationToken.None);

        // Universal Fail-Safe 网关：捕获未处理异常并派发 WriteQrResult Reject 信号
        Assert.Equal(ProductionCommandStatus.Executing, result.FinalState);
        Assert.NotNull(result.SideEffectPlan);
        Assert.Equal("PlcHandshake.V1:Operation.WriteQrResult", result.SideEffectPlan.SideEffect.OperationKey);

        using var doc = JsonDocument.Parse(result.SideEffectPlan.SideEffect.PayloadJson);
        var root = doc.RootElement;
        Assert.Equal("ExecutionException", root.GetProperty("rejectReason").GetString());
    }

    #endregion

    #region Feature 11: S2 在途容量感知与叉车安全防死锁

    [Fact]
    public async Task ComputeRouteAvailability_WhenInFlightBoxesConsumeCapacity_RoutesToManualBypass()
    {
        var inspectionRepo = new M3MemoryInspectionRepository();
        var productionRepo = new M3MemoryProductionRepository();
        var recipe = CreatePublishedRecipe();
        var snapshot = RecipeProductionSnapshot.Capture(recipe);

        // 工位 B101 Active，配方为 recipe，Layer 1 总容量 2 箱，已放置 0 箱（空位 2 个）
        var station = PalletStation.Create("B101", TestStationConfig("B101"), Now);
        station.SetPalletPresence(true, Now, station.StateVersion);
        station.StartCycle(Guid.NewGuid(), RecipeProductionSnapshot.Capture(recipe), new PalletCycleMaterial(recipe.Definition.FinishedMaterialId, recipe.Publication!.Dependencies.FinishedMaterial.Code, recipe.Publication!.Dependencies.FinishedMaterial.Name), "tester", Now, station.StateVersion);
        productionRepo.Stations[station.Id] = station;

        // 构造 2 个在途箱体，均已分流至 Lower，占满了这 2 个空位
        var inFlight1 = BarcodeLabel.CreateFromScan("INFLIGHT-1", snapshot, Now);
        inFlight1.BeginWeighing(Now);
        inFlight1.ApplyWeightResult(
            new WeightJudgmentOutcome.Judged(WeightVerdict.Continue, 0, 0, "OK"),
            10m, "kg", DeviceQuality.Good, DeviceFreshness.Fresh, true, Now, "P1", Now);
        inFlight1.CompleteFromEvidence(WeightVerdict.Continue, 201, Now);
        inFlight1.BeginRouting(Now);
        inFlight1.ApplyRouteDecision(PalletRoute.Lower, "Policy", Now, "B101");
        inspectionRepo.Flows[inFlight1.Id] = inFlight1;

        var inFlight2 = BarcodeLabel.CreateFromScan("INFLIGHT-2", snapshot, Now);
        inFlight2.BeginWeighing(Now);
        inFlight2.ApplyWeightResult(
            new WeightJudgmentOutcome.Judged(WeightVerdict.Continue, 0, 0, "OK"),
            10m, "kg", DeviceQuality.Good, DeviceFreshness.Fresh, true, Now, "P1", Now);
        inFlight2.CompleteFromEvidence(WeightVerdict.Continue, 202, Now);
        inFlight2.BeginRouting(Now);
        inFlight2.ApplyRouteDecision(PalletRoute.Lower, "Policy", Now, "B101");
        inspectionRepo.Flows[inFlight2.Id] = inFlight2;

        // 当前新箱体到达 S2 申请路由（已进入 Routing 阶段）
        var newFlow = BarcodeLabel.CreateFromScan("BOX-NEW-ARRIVED", snapshot, Now);
        newFlow.BeginWeighing(Now);
        newFlow.ApplyWeightResult(
            new WeightJudgmentOutcome.Judged(WeightVerdict.Continue, 0, 0, "OK"),
            10m, "kg", DeviceQuality.Good, DeviceFreshness.Fresh, true, Now, "P1", Now);
        newFlow.CompleteFromEvidence(WeightVerdict.Continue, 203, Now);
        newFlow.BeginRouting(Now);
        inspectionRepo.Flows[newFlow.Id] = newFlow;

        var executor = CreateSignalExecutor(inspectionRepo, productionRepo);

        var intent = new InspectionSignalIntent(
            Kind: InspectionSignalKinds.RoutingResult,
            Barcode: newFlow.Id,
            Code: newFlow.Id,
            Quality: DeviceQuality.Good.ToString(),
            Freshness: DeviceFreshness.Fresh.ToString());

        var command = CreateCommand(intent);
        var result = await executor.ExecuteAsync(command, CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Executing, result.FinalState);
        Assert.NotNull(result.SideEffectPlan);
        Assert.Equal("PlcHandshake.V1:Operation.WriteRoutingResult", result.SideEffectPlan.SideEffect.OperationKey);

        // 实证：由于 2 个在途箱占满了 Lower 的 2 个空位且 Upper 无容量，自动决议为 Manual 旁路溢流防死锁！
        using var doc = JsonDocument.Parse(result.SideEffectPlan.SideEffect.PayloadJson);
        var root = doc.RootElement;
        Assert.Equal(PalletRoute.Manual.ToString(), root.GetProperty("route").GetString());
    }

    [Theory]
    [InlineData(false, "A101")]
    [InlineData(true, "A102")]
    public async Task RoutingDecision_OnEmptyStation_OpensPalletCycleAtS2(bool stationChanged, string expectedStationId)
    {
        // S2 定托：选中空工位时必须当场开单，使工位号与托盘周期在分流时即成对存在；
        // 否则换托发生在取料前无法被识别，容量预占也无处挂靠。
        var inspectionRepo = new M3MemoryInspectionRepository();
        var productionRepo = new M3MemoryProductionRepository();
        // 空工位须绑定托盘才能被自动调度选中（与现场台账一致）。
        productionRepo.SeedEmptyUpperStation("A101");
        productionRepo.SeedEmptyUpperStation("A102");
        var target = productionRepo.Stations[expectedStationId];
        var expectedStationVersion = target.StateVersion;

        var recipe = CreatePublishedRecipe();
        var snapshot = RecipeProductionSnapshot.Capture(recipe);
        BarcodeLabel CreateRoutingLabel()
        {
            var label = BarcodeLabel.CreateFromScan("BOX-S2-OPEN", snapshot, Now);
            label.BeginWeighing(Now);
            label.ApplyWeightResult(
                new WeightJudgmentOutcome.Judged(WeightVerdict.Continue, 0, 0, "OK"),
                10m, "kg", DeviceQuality.Good, DeviceFreshness.Fresh, true, Now, "P1", Now);
            label.CompleteFromEvidence(WeightVerdict.Continue, 301, Now);
            label.BeginRouting(Now);
            return label;
        }

        var flow = CreateRoutingLabel();
        inspectionRepo.Flows[flow.Id] = flow;
        Guid? rejectedCycleId = null;
        if (stationChanged)
        {
            inspectionRepo.BeforeCommitRouteDecision = cycleStart =>
            {
                if (cycleStart?.Station.Id != "A101")
                {
                    return;
                }
                // 模拟数据库回滚草拟周期，且并发更新使 A101 当前没有在位托盘。
                rejectedCycleId = cycleStart.Station.CurrentCycle!.Id;
                productionRepo.Stations["A101"] = PalletStation.Create("A101", cycleStart.Station.Configuration, Now);
                inspectionRepo.Flows[flow.Id] = CreateRoutingLabel();
                throw new DomainRuleException("PalletStationVersionConflict", "工位已更新，请重新筛选可用托盘。");
            };
        }

        var executor = CreateSignalExecutor(inspectionRepo, productionRepo);
        var result = await executor.ExecuteAsync(
            CreateCommand(new InspectionSignalIntent(
                Kind: InspectionSignalKinds.RoutingResult,
                Barcode: flow.Id,
                Code: flow.Id,
                Quality: DeviceQuality.Good.ToString(),
                Freshness: DeviceFreshness.Fresh.ToString())),
            CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Executing, result.FinalState);
        var routed = inspectionRepo.Flows["BOX-S2-OPEN"];
        Assert.Equal(expectedStationId, routed.ReservedPalletStationId);
        Assert.NotNull(routed.ReservedPalletCycleId);
        Assert.NotNull(target.CurrentCycle);
        Assert.Equal(target.CurrentCycle!.Id, routed.ReservedPalletCycleId);
        Assert.NotNull(inspectionRepo.RouteCycleStart);
        Assert.Equal(expectedStationVersion, inspectionRepo.RouteCycleStart.ExpectedStateVersion);
        Assert.Equal(routed.ReservedPalletCycleId, inspectionRepo.RouteCycleStart.Station.CurrentCycle!.Id);
        Assert.Equal(stationChanged, rejectedCycleId.HasValue);
        Assert.NotEqual(rejectedCycleId, routed.ReservedPalletCycleId);
        Assert.Single(productionRepo.Stations.Values, station => station.CurrentCycle is not null);
    }

    [Fact]
    public async Task ComputeRouteAvailability_WhenForkliftSafetyInterlocked_RoutesToManualBypass()
    {
        var inspectionRepo = new M3MemoryInspectionRepository();
        var productionRepo = new M3MemoryProductionRepository();
        var recipe = CreatePublishedRecipe();
        var snapshot = RecipeProductionSnapshot.Capture(recipe);

        // 工位 A101 Active，空位充足（无在途箱）
        var station = PalletStation.Create("A101", TestStationConfig("A101"), Now);
        station.SetPalletPresence(true, Now, station.StateVersion);
        station.StartCycle(Guid.NewGuid(), RecipeProductionSnapshot.Capture(recipe), new PalletCycleMaterial(recipe.Definition.FinishedMaterialId, recipe.Publication!.Dependencies.FinishedMaterial.Code, recipe.Publication!.Dependencies.FinishedMaterial.Name), "tester", Now, station.StateVersion);
        productionRepo.Stations[station.Id] = station;

        // 叉车进入 A101 换托作业，安全离线服务标记其为非 InService
        var forkliftService = new ForkliftOfflineSafetyService();
        forkliftService.RequestOffline("A101");
        Assert.False(forkliftService.CanRobotEnterStation("A101"));

        var flow = BarcodeLabel.CreateFromScan("BOX-FORKLIFT-TEST", snapshot, Now);
        flow.BeginWeighing(Now);
        flow.ApplyWeightResult(
            new WeightJudgmentOutcome.Judged(WeightVerdict.Continue, 0, 0, "OK"),
            10m, "kg", DeviceQuality.Good, DeviceFreshness.Fresh, true, Now, "P1", Now);
        flow.CompleteFromEvidence(WeightVerdict.Continue, 301, Now);
        flow.BeginRouting(Now);
        inspectionRepo.Flows[flow.Id] = flow;

        var executor = CreateSignalExecutor(inspectionRepo, productionRepo, forkliftService: forkliftService);

        var intent = new InspectionSignalIntent(
            Kind: InspectionSignalKinds.RoutingResult,
            Barcode: flow.Id,
            Code: flow.Id,
            Quality: DeviceQuality.Good.ToString(),
            Freshness: DeviceFreshness.Fresh.ToString());

        var command = CreateCommand(intent);
        var result = await executor.ExecuteAsync(command, CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Executing, result.FinalState);
        Assert.NotNull(result.SideEffectPlan);

        // 实证：A101 离线，无可用工位，自动回退 Manual 旁路溢流，杜绝空中夹箱死锁！
        using var doc = JsonDocument.Parse(result.SideEffectPlan.SideEffect.PayloadJson);
        var root = doc.RootElement;
        Assert.Equal(PalletRoute.Manual.ToString(), root.GetProperty("route").GetString());
    }

    [Fact]
    public async Task ComputeRouteAvailability_WhenAllStationsFull_RoutesToManualBypass()
    {
        var inspectionRepo = new M3MemoryInspectionRepository();
        var productionRepo = new M3MemoryProductionRepository();
        var recipe = CreatePublishedRecipe();
        var snapshot = RecipeProductionSnapshot.Capture(recipe);

        // 工位处于 Full 状态（放置 2 个箱体完成）
        var station = PalletStation.Create("A101", TestStationConfig("A101"), Now);
        station.SetPalletPresence(true, Now, station.StateVersion);
        station.StartCycle(Guid.NewGuid(), RecipeProductionSnapshot.Capture(recipe), new PalletCycleMaterial(recipe.Definition.FinishedMaterialId, recipe.Publication!.Dependencies.FinishedMaterial.Code, recipe.Publication!.Dependencies.FinishedMaterial.Name), "tester", Now, station.StateVersion);
        station.RecordPlacement(1, Now, station.StateVersion);
        station.RecordPlacement(2, Now, station.StateVersion);
        Assert.Equal(PalletStationState.Full, station.State);
        productionRepo.Stations[station.Id] = station;

        var flow = BarcodeLabel.CreateFromScan("BOX-FULL-TEST", snapshot, Now);
        flow.BeginWeighing(Now);
        flow.ApplyWeightResult(
            new WeightJudgmentOutcome.Judged(WeightVerdict.Continue, 0, 0, "OK"),
            10m, "kg", DeviceQuality.Good, DeviceFreshness.Fresh, true, Now, "P1", Now);
        flow.CompleteFromEvidence(WeightVerdict.Continue, 401, Now);
        flow.BeginRouting(Now);
        inspectionRepo.Flows[flow.Id] = flow;

        var executor = CreateSignalExecutor(inspectionRepo, productionRepo);

        var intent = new InspectionSignalIntent(
            Kind: InspectionSignalKinds.RoutingResult,
            Barcode: flow.Id,
            Code: flow.Id,
            Quality: DeviceQuality.Good.ToString(),
            Freshness: DeviceFreshness.Fresh.ToString());

        var command = CreateCommand(intent);
        var result = await executor.ExecuteAsync(command, CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Executing, result.FinalState);
        Assert.NotNull(result.SideEffectPlan);

        using var doc = JsonDocument.Parse(result.SideEffectPlan.SideEffect.PayloadJson);
        var root = doc.RootElement;
        Assert.Equal(PalletRoute.Manual.ToString(), root.GetProperty("route").GetString());
    }

    [Fact]
    public async Task ReplanPlaceTask_WhenStationCycleRecipeMismatched_SkipsStation()
    {
        var recoveryRepo = new M3MemoryRecoveryRepository();
        var inspectionRepo = new M3MemoryInspectionRepository();
        var productionRepo = new M3MemoryProductionRepository();

        var recipeA = CreatePublishedRecipe("RCP-A");
        var recipeB = CreatePublishedRecipe("RCP-B");
        var snapshotA = RecipeProductionSnapshot.Capture(recipeA);
        var snapshotB = RecipeProductionSnapshot.Capture(recipeB);

        // 工位 A101 Active，但执行的是 Recipe A
        var station = PalletStation.Create("A101", TestStationConfig("A101"), Now);
        station.SetPalletPresence(true, Now, station.StateVersion);
        station.StartCycle(Guid.NewGuid(), RecipeProductionSnapshot.Capture(recipeA), new PalletCycleMaterial(recipeA.Definition.FinishedMaterialId, recipeA.Publication!.Dependencies.FinishedMaterial.Code, recipeA.Publication!.Dependencies.FinishedMaterial.Name), "tester", Now, station.StateVersion);
        productionRepo.Stations[station.Id] = station;

        // 箱体持有的配方是 Recipe B
        var flow = BarcodeLabel.CreateFromScan("BOX-RECOVER-01", snapshotB, Now);
        flow.BeginWeighing(Now);
        flow.ApplyWeightResult(
            new WeightJudgmentOutcome.Judged(WeightVerdict.Continue, 0, 0, "OK"),
            10m, "kg", DeviceQuality.Good, DeviceFreshness.Fresh, true, Now, "P1", Now);
        flow.CompleteFromEvidence(WeightVerdict.Continue, 501, Now);
        flow.BeginRouting(Now);
        flow.ApplyRouteDecision(PalletRoute.Upper, "Policy", Now);
        flow.CompleteRouting(PalletRoute.Upper, 501, Now);
        flow.BeginPicking(Now);
        flow.MarkHeldByRobot(Now); // 进入 HeldByRobot
        inspectionRepo.Flows[flow.Id] = flow;
        // 恢复放料必须能关联已完成的取料任务与抓取位到位周期。
        SeedProvenDonePick(inspectionRepo, flow.Id);

        var recoveryCase = RecoveryCase.Open(
            Guid.NewGuid(),
            RecoveryTargetKind.BarcodeLabel,
            flow.Id,
            flow.Id,
            RecoveryReason.HeldByRobotStalled,
            "stalled",
            Now);
        recoveryRepo.CreatedCases.Add(recoveryCase);

        var executor = new RecoveryResolveTaskCommandExecutor(
            recoveryRepo,
            inspectionRepo,
            productionRepo,
            new M3TestVersionClock(),
            TimeProvider.System);

        var intent = new RecoveryResolveTaskIntent(
            recoveryCase.Id,
            RecoveryVerdict.ConfirmedHeldByRobot.ToString(),
            "Retry replanning");

        var command = ProductionCommand.Create(
            Guid.NewGuid(),
            CommandTypes.RecoveryResolveTask,
            JsonSerializer.Serialize(intent, JsonOptions),
            "hash",
            "operator",
            "corr-1",
            null,
            null,
            Now);

        var result = await executor.ExecuteAsync(command, CancellationToken.None);

        // 由于工位配方与箱体配方不匹配，ReplanPlaceTaskAsync 跳过 A101；因无可用放料目标，Fail-closed 拒绝且案例保持 Open
        Assert.Equal(ProductionCommandStatus.Failed, result.FinalState);
        Assert.Equal("PlaceTargetUnavailable", result.FailureCode);
        Assert.Null(result.SideEffectPlan);
        Assert.Empty(inspectionRepo.PlaceTasks);
        Assert.Equal(RecoveryCaseStatus.Open, recoveryCase.Status);
    }

    [Fact]
    public async Task ReplanPlaceTask_WhenMismatchedStationSkipped_SelectsMatchingStation()
    {
        var recoveryRepo = new M3MemoryRecoveryRepository();
        var inspectionRepo = new M3MemoryInspectionRepository();
        var productionRepo = new M3MemoryProductionRepository();

        var recipeA = CreatePublishedRecipe("RCP-A");
        var recipeB = CreatePublishedRecipe("RCP-B");
        var snapshotA = RecipeProductionSnapshot.Capture(recipeA);
        var snapshotB = RecipeProductionSnapshot.Capture(recipeB);

        // 工位 B101 Active，但执行的是 Recipe A（不匹配）
        var station1 = PalletStation.Create("B101", TestStationConfig("B101"), Now);
        station1.SetPalletPresence(true, Now, station1.StateVersion);
        station1.StartCycle(Guid.NewGuid(), RecipeProductionSnapshot.Capture(recipeA), new PalletCycleMaterial(recipeA.Definition.FinishedMaterialId, recipeA.Publication!.Dependencies.FinishedMaterial.Code, recipeA.Publication!.Dependencies.FinishedMaterial.Name), "tester", Now, station1.StateVersion);
        productionRepo.Stations[station1.Id] = station1;

        // 工位 B102 Active，执行的是 Recipe B（匹配，有 Layer 1 可用空位）
        var station2 = PalletStation.Create("B102", TestStationConfig("B102"), Now);
        station2.SetPalletPresence(true, Now, station2.StateVersion);
        station2.StartCycle(Guid.NewGuid(), RecipeProductionSnapshot.Capture(recipeB), new PalletCycleMaterial(recipeB.Definition.FinishedMaterialId, recipeB.Publication!.Dependencies.FinishedMaterial.Code, recipeB.Publication!.Dependencies.FinishedMaterial.Name), "tester", Now, station2.StateVersion);
        productionRepo.Stations[station2.Id] = station2;

        // 箱体持有的配方是 Recipe B，位于 Lower 路线（Layer 1）
        var flow = BarcodeLabel.CreateFromScan("BOX-RECOVER-02", snapshotB, Now);
        flow.BeginWeighing(Now);
        flow.ApplyWeightResult(
            new WeightJudgmentOutcome.Judged(WeightVerdict.Continue, 0, 0, "OK"),
            10m, "kg", DeviceQuality.Good, DeviceFreshness.Fresh, true, Now, "P1", Now);
        flow.CompleteFromEvidence(WeightVerdict.Continue, 502, Now);
        flow.BeginRouting(Now);
        flow.ApplyRouteDecision(PalletRoute.Lower, "Policy", Now);
        flow.CompleteRouting(PalletRoute.Lower, 502, Now);
        flow.BeginPicking(Now);
        flow.MarkHeldByRobot(Now); // 进入 HeldByRobot
        inspectionRepo.Flows[flow.Id] = flow;
        // 恢复放料必须能关联已完成的取料任务与抓取位到位周期。
        SeedProvenDonePick(inspectionRepo, flow.Id, PalletRoute.Lower, "B102");

        var recoveryCase = RecoveryCase.Open(
            Guid.NewGuid(),
            RecoveryTargetKind.BarcodeLabel,
            flow.Id,
            flow.Id,
            RecoveryReason.HeldByRobotStalled,
            "stalled",
            Now);
        recoveryRepo.CreatedCases.Add(recoveryCase);

        var executor = new RecoveryResolveTaskCommandExecutor(
            recoveryRepo,
            inspectionRepo,
            productionRepo,
            new M3TestVersionClock(),
            TimeProvider.System,
            calibrations: CalibrationsFor("B101", "B102"), runtimeOptions: PalletizerWorkAreaFixture.OptionsForBothAreas());

        var intent = new RecoveryResolveTaskIntent(
            recoveryCase.Id,
            RecoveryVerdict.ConfirmedHeldByRobot.ToString(),
            "Retry replanning");

        var command = ProductionCommand.Create(
            Guid.NewGuid(),
            CommandTypes.RecoveryResolveTask,
            JsonSerializer.Serialize(intent, JsonOptions),
            "hash",
            "operator",
            "corr-2",
            null,
            null,
            Now);

        var result = await executor.ExecuteAsync(command, CancellationToken.None);

        // 实证：B101 配方不匹配被跳过，成功选定配方匹配的 B102 并生成 PlaceTask；
        // 放料必须先经抓取位通道准入（与正常路径共用握手规则），命令进入 Executing 且案例结案。
        Assert.Equal(ProductionCommandStatus.Executing, result.FinalState);
        Assert.NotNull(result.SideEffectPlan);
        Assert.Equal("Conveyor.V1:Operation.PickChannelAdmission", result.SideEffectPlan.SideEffect.OperationKey);
        Assert.Single(inspectionRepo.PlaceTasks);
        var createdTask = inspectionRepo.PlaceTasks.Values.First();
        Assert.Equal(flow.Id, createdTask.Barcode);
        Assert.Equal("B102", createdTask.PalletStationId);
        Assert.Equal(PalletRoute.Lower, createdTask.Area);
        using (var admission = JsonDocument.Parse(result.SideEffectPlan.SideEffect.PayloadJson))
        {
            var root = admission.RootElement;
            Assert.Equal(flow.Id, root.GetProperty("barcode").GetString());
            Assert.Equal("Lower", root.GetProperty("area").GetString());
            Assert.True(root.GetProperty("writebackPending").GetBoolean());
        }
        Assert.Equal(RecoveryCaseStatus.Resolved, recoveryCase.Status);
    }

    /// <summary>
    /// F01：取料任务 Done 到放料任务提交之间的持箱窗口必须计入机械手占用。
    /// 本区仍由机械手持有纸箱时，同区第二箱不得获得第二条命令 5；占用必须能从持久化事实恢复。
    /// </summary>
    [Fact]
    public async Task PickRequest_WhileRobotHoldsBox_BlocksSecondPickAndSurvivesRestart()
    {
        var inspection = new M3MemoryInspectionRepository();
        var production = new M3MemoryProductionRepository();
        var recipe = CreatePublishedRecipe("RCP-HELD-MUTEX");
        var held = SeedRoutedUpperFlow(inspection, "BOX-HELD-A", recipe);
        production.SeedActiveUpperStation(held);
        _ = SeedProvenDonePick(inspection, held.Id);
        held.BeginPicking(Now);
        held.MarkHeldByRobot(Now);

        var next = SeedRoutedUpperFlow(inspection, "BOX-NEXT-B", recipe);
        var cycleId = Guid.NewGuid();
        await SeedArrivalAsync(inspection, next.Id, cycleId);
        var request = new InspectionSignalIntent(
            InspectionSignalKinds.PickRequest,
            Barcode: next.Id,
            Area: "Upper",
            ConveyorPoint: "Station3028.PickRequest",
            CycleId: cycleId,
            RetryAttempt: 1);

        var executor = CreateSignalExecutor(inspection, production, calibrationRepository: LocatingFrameCalibrations());
        var first = await executor.ExecuteAsync(CreateCommand(request), CancellationToken.None);

        Assert.Null(first.SideEffectPlan);
        Assert.Single(inspection.PickTasks);
        Assert.DoesNotContain(inspection.PickTasks.Values, task => task.Barcode == next.Id);
        Assert.Equal(LinePassStage.Routed, next.LineStage);

        // 进程重启后占用必须从持久化事实恢复，不得因内存状态丢失而重复派发命令 5。
        var restarted = CreateSignalExecutor(inspection, production, calibrationRepository: LocatingFrameCalibrations());
        var second = await restarted.ExecuteAsync(
            CreateCommand(request with { RetryAttempt = 2 }), CancellationToken.None);
        Assert.Null(second.SideEffectPlan);
        Assert.Single(inspection.PickTasks);
    }

    /// <summary>F01：持箱任务确认放下后，下一箱只获准一次取料；同轮重复高电平不得重复建单。</summary>
    [Fact]
    public async Task PickRequest_AfterHeldBoxPlaced_AllowsNextPickExactlyOnce()
    {
        var inspection = new M3MemoryInspectionRepository();
        var production = new M3MemoryProductionRepository();
        var recipe = CreatePublishedRecipe("RCP-HELD-RELEASE");
        var held = SeedRoutedUpperFlow(inspection, "BOX-COMPLETE-A", recipe);
        var station = production.SeedActiveUpperStation(held);
        _ = SeedProvenDonePick(inspection, held.Id);
        var cycle = station.CurrentCycle!;
        var place = PlaceTask.Create(
            Guid.NewGuid(), held.Id, PalletRoute.Upper, "Robot1", station.Id, PalletRouteDomain.Upper,
            cycle.Recipe.Positions[0], SpatialPoint4D.Zero, SpatialPoint4D.Zero, 2, Now, station.Id,
            cycle.Recipe.LayerCount, cycle.Recipe.TotalBoxes, cycle.Id);
        place.MarkSubmitted(2, Now);
        place.MarkExecuting(Now);
        place.MarkDone(Now);
        inspection.PlaceTasks[place.Id] = place;
        held.BeginPicking(Now);
        held.MarkHeldByRobot(Now);
        held.BeginPlacing(Now, station.Id, cycle.Id);
        held.MarkPlaced(Now);

        var next = SeedRoutedUpperFlow(inspection, "BOX-COMPLETE-B", recipe);
        var cycleId = Guid.NewGuid();
        await SeedArrivalAsync(inspection, next.Id, cycleId);
        var executor = CreateSignalExecutor(inspection, production, calibrationRepository: LocatingFrameCalibrations());
        var request = new InspectionSignalIntent(
            InspectionSignalKinds.PickRequest,
            Barcode: next.Id,
            Area: "Upper",
            ConveyorPoint: "Station3028.PickRequest",
            CycleId: cycleId,
            RetryAttempt: 1);

        var first = await executor.ExecuteAsync(CreateCommand(request), CancellationToken.None);
        Assert.NotNull(first.SideEffectPlan);
        Assert.Equal("PalletizerRobot.V1:Operation.WritePickTask", first.SideEffectPlan!.SideEffect.OperationKey);
        Assert.Single(inspection.PickTasks, task => task.Value.Barcode == next.Id);

        // 同轮重复高电平 / 重订阅：只允许一条取料任务。
        await executor.ExecuteAsync(CreateCommand(request with { RetryAttempt = 2 }), CancellationToken.None);
        Assert.Single(inspection.PickTasks, task => task.Value.Barcode == next.Id);
    }

    /// <summary>
    /// F03：取料完成提交后进程退出，重启再次收到机械手状态 10 必须幂等。
    /// 不得重复提交持箱事实、重复回写输送线或凭空创建放料任务。
    /// </summary>
    [Fact]
    public async Task PickDone_DuplicateStatus10_AfterRestartIsIdempotent()
    {
        var inspection = new M3MemoryInspectionRepository();
        var production = new M3MemoryProductionRepository();
        var flow = SeedRoutedUpperFlow(inspection, "BOX-PICK-DONE-RESTART");
        production.SeedActiveUpperStation(flow);
        var cycleId = Guid.NewGuid();
        await SeedArrivalAsync(inspection, flow.Id, cycleId);
        var executor = CreateSignalExecutor(inspection, production, calibrationRepository: LocatingFrameCalibrations());
        await executor.ExecuteAsync(CreateCommand(new InspectionSignalIntent(
            InspectionSignalKinds.PickRequest,
            Barcode: flow.Id,
            Area: "Upper",
            ConveyorPoint: "Station3028.PickRequest",
            CycleId: cycleId)), CancellationToken.None);
        var pick = Assert.Single(inspection.PickTasks.Values);
        pick.MarkSubmitted(1, Now);
        pick.MarkExecuting(Now);

        var done = new InspectionSignalIntent(
            InspectionSignalKinds.PickDone,
            Barcode: flow.Id,
            Decision: "Ok",
            Area: "Upper",
            RobotTaskId: pick.Id,
            CycleId: cycleId);
        var first = await executor.ExecuteAsync(CreateCommand(done), CancellationToken.None);
        Assert.Equal("Conveyor.V1:Operation.StationPickDoneWriteback", first.SideEffectPlan!.SideEffect.OperationKey);
        Assert.Equal(RobotTaskStatus.Done, pick.Status);
        Assert.Equal(LinePassStage.HeldByRobot, flow.LineStage);
        Assert.Equal(ArrivalCycleStatus.PickDone, inspection.ArrivalCycles[("Station3028.Arrival", cycleId)].Status);
        var heldVersion = flow.Version;

        // 模拟「提交后、回写前退出」：新执行器实例面对同一持久化事实，重复状态 10 必须幂等。
        var restarted = CreateSignalExecutor(inspection, production, calibrationRepository: LocatingFrameCalibrations());
        var second = await restarted.ExecuteAsync(CreateCommand(done), CancellationToken.None);
        Assert.Null(second.SideEffectPlan);
        Assert.Equal(RobotTaskStatus.Done, pick.Status);
        Assert.Equal(heldVersion, flow.Version);
        Assert.Empty(inspection.PlaceTasks);
    }

    /// <summary>F02：恢复放料缺少取料任务与抓取位到位周期关联时必须阻断，绝不下发命令 15。</summary>
    [Fact]
    public async Task RecoveryConfirmedHeld_WithoutArrivalCycle_BlocksBeforePlaceDispatch()
    {
        var recoveryRepo = new M3MemoryRecoveryRepository();
        var inspection = new M3MemoryInspectionRepository();
        var production = new M3MemoryProductionRepository();
        var recipe = CreatePublishedRecipe("RCP-RECOVERY-NO-CYCLE");
        var flow = SeedRoutedUpperFlow(inspection, "BOX-RECOVERY-NO-CYCLE", recipe);
        flow.BeginPicking(Now);
        flow.MarkHeldByRobot(Now);
        production.SeedActiveUpperStation(flow);
        var donePick = PickTask.Create(
            Guid.NewGuid(), flow.Id, PalletRoute.Upper, "Robot1", 1,
            new SpatialPoint4D(1000m, 2000m, 850m, 0m), 2, Now,
            new BoxDimensions(400m, 300m, 250m), "A101");
        donePick.MarkSubmitted(1, Now);
        donePick.MarkExecuting(Now);
        donePick.MarkUnknown("power loss", Now);
        donePick.MarkDone(Now);
        inspection.PickTasks[donePick.Id] = donePick;
        var recoveryCase = OpenRecoveryCase(recoveryRepo, flow.Id);
        var executor = CreateRecoveryExecutor(recoveryRepo, inspection, production);

        var result = await executor.ExecuteAsync(
            CreateRecoveryCommand(recoveryCase, RecoveryVerdict.ConfirmedHeldByRobot), CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Failed, result.FinalState);
        Assert.Equal("PickArrivalCycleMissing", result.FailureCode);
        Assert.Null(result.SideEffectPlan);
        Assert.Empty(inspection.PlaceTasks);
        Assert.Equal(RecoveryCaseStatus.Open, recoveryCase.Status);
    }

    /// <summary>F02：原放料任务已派发但结果未知时必须先对账，禁止直接重发命令 15 或新建第二条放料任务。</summary>
    [Fact]
    public async Task RecoveryConfirmedHeld_WhenPlaceAlreadyDispatchedUnknown_RequiresReconciliation()
    {
        var recoveryRepo = new M3MemoryRecoveryRepository();
        var inspection = new M3MemoryInspectionRepository();
        var production = new M3MemoryProductionRepository();
        var recipe = CreatePublishedRecipe("RCP-RECOVERY-UNKNOWN");
        var flow = SeedRoutedUpperFlow(inspection, "BOX-RECOVERY-UNKNOWN", recipe);
        flow.BeginPicking(Now);
        flow.MarkHeldByRobot(Now);
        var station = production.SeedActiveUpperStation(flow);
        _ = SeedProvenDonePick(inspection, flow.Id);
        var cycle = station.CurrentCycle!;
        var unprovenPlace = PlaceTask.Create(
            Guid.NewGuid(), flow.Id, PalletRoute.Upper, "Robot1", station.Id, PalletRouteDomain.Upper,
            cycle.Recipe.Positions[0], SpatialPoint4D.Zero, SpatialPoint4D.Zero, 2, Now, station.Id,
            cycle.Recipe.LayerCount, cycle.Recipe.TotalBoxes, cycle.Id);
        unprovenPlace.MarkSubmitted(2, Now);
        unprovenPlace.MarkExecuting(Now);
        unprovenPlace.MarkUnknown("dispatch result unknown", Now);
        inspection.PlaceTasks[unprovenPlace.Id] = unprovenPlace;
        var recoveryCase = OpenRecoveryCase(recoveryRepo, flow.Id);
        var executor = CreateRecoveryExecutor(recoveryRepo, inspection, production);

        var result = await executor.ExecuteAsync(
            CreateRecoveryCommand(recoveryCase, RecoveryVerdict.ConfirmedHeldByRobot), CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Failed, result.FinalState);
        Assert.Equal("PlaceTaskNeedsReconciliation", result.FailureCode);
        Assert.Null(result.SideEffectPlan);
        Assert.Single(inspection.PlaceTasks);
        Assert.Equal(RecoveryCaseStatus.Open, recoveryCase.Status);
    }

    /// <summary>F02：恢复放料先经抓取位通道准入，与正常路径共用握手规则，成功后由标准续派下发命令 15。</summary>
    [Fact]
    public async Task RecoveryConfirmedHeld_DispatchesChannelAdmissionInsteadOfCommand15()
    {
        var recoveryRepo = new M3MemoryRecoveryRepository();
        var inspection = new M3MemoryInspectionRepository();
        var production = new M3MemoryProductionRepository();
        var recipe = CreatePublishedRecipe("RCP-RECOVERY-ADMISSION");
        var flow = SeedRoutedUpperFlow(inspection, "BOX-RECOVERY-ADMISSION", recipe);
        flow.BeginPicking(Now);
        flow.MarkHeldByRobot(Now);
        production.SeedActiveUpperStation(flow);
        var provenPick = SeedProvenDonePick(inspection, flow.Id);
        var recoveryCase = OpenRecoveryCase(recoveryRepo, flow.Id);
        var executor = CreateRecoveryExecutor(recoveryRepo, inspection, production);

        var result = await executor.ExecuteAsync(
            CreateRecoveryCommand(recoveryCase, RecoveryVerdict.ConfirmedHeldByRobot), CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Executing, result.FinalState);
        Assert.NotNull(result.SideEffectPlan);
        Assert.Equal("Conveyor.V1:Operation.PickChannelAdmission", result.SideEffectPlan!.SideEffect.OperationKey);
        Assert.Equal("CONVEYOR-01", result.SideEffectPlan.SideEffect.DeviceId);
        Assert.Equal(LinePassStage.Placing, flow.LineStage);
        Assert.Single(inspection.PlaceTasks);
        using (var admission = JsonDocument.Parse(result.SideEffectPlan.SideEffect.PayloadJson))
        {
            var root = admission.RootElement;
            Assert.Equal(flow.Id, root.GetProperty("barcode").GetString());
            Assert.Equal("Upper", root.GetProperty("area").GetString());
            Assert.Equal(provenPick.Id, root.GetProperty("pickTaskId").GetGuid());
            Assert.Equal(provenPick.ArrivalCycleId, root.GetProperty("cycleId").GetGuid());
            Assert.True(root.GetProperty("writebackPending").GetBoolean());
        }
        Assert.Equal(RecoveryCaseStatus.Resolved, recoveryCase.Status);
    }

    /// <summary>F02：已提交但未证明下发的放料任务只补做通道准入，不得新建第二条放料任务。</summary>
    [Fact]
    public async Task RecoveryConfirmedHeld_ResumesSubmittedPlaceTaskWithoutCreatingSecond()
    {
        var recoveryRepo = new M3MemoryRecoveryRepository();
        var inspection = new M3MemoryInspectionRepository();
        var production = new M3MemoryProductionRepository();
        var recipe = CreatePublishedRecipe("RCP-RECOVERY-RESUME");
        var flow = SeedRoutedUpperFlow(inspection, "BOX-RECOVERY-RESUME", recipe);
        flow.BeginPicking(Now);
        flow.MarkHeldByRobot(Now);
        var station = production.SeedActiveUpperStation(flow);
        _ = SeedProvenDonePick(inspection, flow.Id);
        var cycle = station.CurrentCycle!;
        var submitted = PlaceTask.Create(
            Guid.NewGuid(), flow.Id, PalletRoute.Upper, "Robot1", station.Id, PalletRouteDomain.Upper,
            cycle.Recipe.Positions[0], SpatialPoint4D.Zero, SpatialPoint4D.Zero, 2, Now, station.Id,
            cycle.Recipe.LayerCount, cycle.Recipe.TotalBoxes, cycle.Id);
        submitted.MarkSubmitted(2, Now);
        inspection.PlaceTasks[submitted.Id] = submitted;
        flow.BeginPlacing(Now, station.Id, cycle.Id);
        var recoveryCase = OpenRecoveryCase(recoveryRepo, flow.Id);
        var executor = CreateRecoveryExecutor(recoveryRepo, inspection, production);

        var result = await executor.ExecuteAsync(
            CreateRecoveryCommand(recoveryCase, RecoveryVerdict.ConfirmedHeldByRobot), CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Executing, result.FinalState);
        Assert.Equal("Conveyor.V1:Operation.PickChannelAdmission", result.SideEffectPlan!.SideEffect.OperationKey);
        Assert.Single(inspection.PlaceTasks);
        Assert.Equal(submitted.Id, inspection.PlaceTasks.Keys.Single());
    }

    /// <summary>
    /// P0-02：恢复续派信号必须绑定具体放料任务；通道准入确认后把到位周期推进到「通道已释放」，
    /// 供重启后区分持箱已提交、回写已确认与放料已续派三个阶段。
    /// </summary>
    [Fact]
    public async Task PickWritebackCompleted_RecoveryContinuation_BindsPlaceTaskAndMarksChannelReleased()
    {
        var inspection = new M3MemoryInspectionRepository();
        var production = new M3MemoryProductionRepository();
        var recipe = CreatePublishedRecipe("RCP-RECOVERY-CONTINUATION");
        var flow = SeedRoutedUpperFlow(inspection, "BOX-RECOVERY-CONTINUATION", recipe);
        flow.BeginPicking(Now);
        flow.MarkHeldByRobot(Now);
        var station = production.SeedActiveUpperStation(flow);
        var pick = SeedProvenDonePick(inspection, flow.Id);
        var arrival = inspection.ArrivalCycles[(pick.ArrivalStationPoint!, pick.ArrivalCycleId!.Value)];
        arrival.MarkPickCompleted(Now);
        var place = SeedSubmittedPlaceTask(inspection, flow, station, pick);
        flow.BeginPlacing(Now, station.Id, station.CurrentCycle!.Id);
        var executor = CreateSignalExecutor(inspection, production, calibrationRepository: LocatingFrameCalibrations());

        var result = await executor.ExecuteAsync(CreateCommand(new InspectionSignalIntent(
            InspectionSignalKinds.PickWritebackCompleted,
            Barcode: flow.Id,
            Area: "Upper",
            RobotTaskId: pick.Id,
            CycleId: pick.ArrivalCycleId,
            RecoveryCommandId: Guid.NewGuid(),
            PlaceTaskId: place.Id)), CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Executing, result.FinalState);
        Assert.Equal("PalletizerRobot.V1:Operation.WritePlaceTask", result.SideEffectPlan!.SideEffect.OperationKey);
        Assert.Equal(ArrivalCycleStatus.PickChannelReleased, arrival.Status);
    }

    /// <summary>P0-02：旧回调携带的放料任务 ID 与当前任务不一致时不得续派命令 15。</summary>
    [Fact]
    public async Task PickWritebackCompleted_StalePlaceTaskId_DoesNotDispatch()
    {
        var inspection = new M3MemoryInspectionRepository();
        var production = new M3MemoryProductionRepository();
        var recipe = CreatePublishedRecipe("RCP-STALE-CALLBACK");
        var flow = SeedRoutedUpperFlow(inspection, "BOX-STALE-CALLBACK", recipe);
        flow.BeginPicking(Now);
        flow.MarkHeldByRobot(Now);
        var station = production.SeedActiveUpperStation(flow);
        var pick = SeedProvenDonePick(inspection, flow.Id);
        var arrival = inspection.ArrivalCycles[(pick.ArrivalStationPoint!, pick.ArrivalCycleId!.Value)];
        arrival.MarkPickCompleted(Now);
        _ = SeedSubmittedPlaceTask(inspection, flow, station, pick);
        flow.BeginPlacing(Now, station.Id, station.CurrentCycle!.Id);
        var executor = CreateSignalExecutor(inspection, production, calibrationRepository: LocatingFrameCalibrations());

        var result = await executor.ExecuteAsync(CreateCommand(new InspectionSignalIntent(
            InspectionSignalKinds.PickWritebackCompleted,
            Barcode: flow.Id,
            Area: "Upper",
            RobotTaskId: pick.Id,
            CycleId: pick.ArrivalCycleId,
            RecoveryCommandId: Guid.NewGuid(),
            PlaceTaskId: Guid.NewGuid())), CancellationToken.None);

        Assert.Null(result.SideEffectPlan);
        Assert.Equal(ArrivalCycleStatus.PickDone, arrival.Status);
    }

    /// <summary>P0-02：通道已释放且放料任务已派发后，重复恢复必须阻断，禁止重复放料。</summary>
    [Fact]
    public async Task UnknownPlaceConfirmedHeld_ReconcilesOriginalAndRequiresAdmission()
    {
        var recovery = new M3MemoryRecoveryRepository();
        var inspection = new M3MemoryInspectionRepository();
        var production = new M3MemoryProductionRepository();
        var flow = SeedRoutedUpperFlow(inspection, "BOX-STILL-HELD", CreatePublishedRecipe("RCP-STILL-HELD"));
        flow.BeginPicking(Now);
        flow.MarkHeldByRobot(Now);
        var station = production.SeedActiveUpperStation(flow);
        var pick = SeedProvenDonePick(inspection, flow.Id);
        var original = SeedSubmittedPlaceTask(inspection, flow, station, pick);
        flow.BeginPlacing(Now, station.Id, station.CurrentCycle!.Id);
        original.MarkUnknown("中断", Now);
        var recoveryCase = RecoveryCase.Open(Guid.NewGuid(), RecoveryTargetKind.PlaceTask, original.Id.ToString("D"),
            flow.Id, RecoveryReason.RobotTaskUnknown, "中断", Now);
        recovery.CreatedCases.Add(recoveryCase);
        var legacyDuplicate = OpenRecoveryCase(recovery, flow.Id);
        var executor = CreateRecoveryExecutor(recovery, inspection, production, calibrations: LocatingFrameCalibrations());
        production.Stations.Clear();
        var blocked = await executor.ExecuteAsync(
            CreateRecoveryCommand(recoveryCase, RecoveryVerdict.ConfirmedHeldByRobot), CancellationToken.None);
        Assert.Equal(ProductionCommandStatus.Failed, blocked.FinalState);
        Assert.Equal(RecoveryCaseStatus.Open, recoveryCase.Status);
        Assert.Equal(LinePassStage.HeldByRobot, flow.LineStage);
        Assert.Single(inspection.PlaceTasks);
        production.Stations[station.Id] = station;
        var result = await executor.ExecuteAsync(
            CreateRecoveryCommand(recoveryCase, RecoveryVerdict.ConfirmedHeldByRobot), CancellationToken.None);
        Assert.Equal(RobotTaskStatus.Failed, original.Status);
        Assert.Equal(0, station.CurrentCycle.TotalPlacedCount);
        Assert.Equal("Conveyor.V1:Operation.PickChannelAdmission", result.SideEffectPlan!.SideEffect.OperationKey);
        Assert.Equal(2, inspection.PlaceTasks.Count);
        Assert.Equal(RecoveryCaseStatus.Cancelled, legacyDuplicate.Status);

        var signals = CreateSignalExecutor(inspection, production, recovery: recovery);
        var newTask = Assert.Single(inspection.PlaceTasks.Values, task => task.Id != original.Id);
        var failure = new InspectionSignalIntent(InspectionSignalKinds.PickHandshakeFailed,
            Barcode: flow.Id, Area: "Upper", RobotTaskId: pick.Id, PlaceTaskId: newTask.Id);
        await signals.ExecuteAsync(CreateCommand(failure), CancellationToken.None);
        await signals.ExecuteAsync(CreateCommand(failure), CancellationToken.None);
        var followUp = Assert.Single(await recovery.ReadOpenCasesAsync(CancellationToken.None));
        Assert.Equal(flow.Id, followUp.TargetId);
        Assert.Equal(RecoveryTargetKind.BarcodeLabel, followUp.TargetKind);
        var retry = await executor.ExecuteAsync(CreateRecoveryCommand(followUp, RecoveryVerdict.ConfirmedHeldByRobot),
            CancellationToken.None);
        Assert.Equal("Conveyor.V1:Operation.PickChannelAdmission", retry.SideEffectPlan!.SideEffect.OperationKey);
        Assert.Equal(2, inspection.PlaceTasks.Count);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public async Task RecoveryConfirmedHeld_AfterChannelReleased_BlocksDuplicateDispatch(bool recorded, bool closed)
    {
        var recoveryRepo = new M3MemoryRecoveryRepository();
        var inspection = new M3MemoryInspectionRepository();
        var production = new M3MemoryProductionRepository();
        inspection.PlaceDispatchRecorded = recorded;
        var recipe = CreatePublishedRecipe("RCP-RELEASED-GUARD");
        var flow = SeedRoutedUpperFlow(inspection, "BOX-RELEASED-GUARD", recipe);
        flow.BeginPicking(Now);
        flow.MarkHeldByRobot(Now);
        var station = production.SeedActiveUpperStation(flow);
        var pick = SeedProvenDonePick(inspection, flow.Id);
        var arrival = inspection.ArrivalCycles[(pick.ArrivalStationPoint!, pick.ArrivalCycleId!.Value)];
        arrival.MarkPickCompleted(Now);
        arrival.MarkPickChannelReleased(Now);
        if (closed)
        {
            arrival.Close(Now);
        }
        _ = SeedSubmittedPlaceTask(inspection, flow, station, pick);
        flow.BeginPlacing(Now, station.Id, station.CurrentCycle!.Id);
        var recoveryCase = OpenRecoveryCase(recoveryRepo, flow.Id);
        var executor = CreateRecoveryExecutor(recoveryRepo, inspection, production);

        var result = await executor.ExecuteAsync(
            CreateRecoveryCommand(recoveryCase, RecoveryVerdict.ConfirmedHeldByRobot), CancellationToken.None);

        if (!recorded)
        {
            Assert.Equal("Conveyor.V1:Operation.PickChannelAdmission", result.SideEffectPlan!.SideEffect.OperationKey);
            return;
        }
        Assert.Equal(ProductionCommandStatus.Failed, result.FinalState);
        Assert.Equal("PlaceTaskAlreadyDispatched", result.FailureCode);
        Assert.Null(result.SideEffectPlan);
    }

    /// <summary>
    /// P1-01：持箱事务提交后、回写计划持久化前退出。重启后人工恢复应基于 PickDone 阶段
    /// 与当前活动周期归属核对生成通道准入，再按标准续派下发命令 15 并标记通道已释放。
    /// </summary>
    [Fact]
    public async Task PickDone_AfterCommitBeforeWriteback_RecoversThroughAdmissionAndDispatchesOnce()
    {
        var inspection = new M3MemoryInspectionRepository();
        var production = new M3MemoryProductionRepository();
        var recipe = CreatePublishedRecipe("RCP-BREAKPOINT");
        var flow = SeedRoutedUpperFlow(inspection, "BOX-BREAKPOINT", recipe);
        production.SeedActiveUpperStation(flow);
        var cycleId = Guid.NewGuid();
        await SeedArrivalAsync(inspection, flow.Id, cycleId);
        var executor = CreateSignalExecutor(inspection, production, calibrationRepository: LocatingFrameCalibrations());
        await executor.ExecuteAsync(CreateCommand(new InspectionSignalIntent(
            InspectionSignalKinds.PickRequest,
            Barcode: flow.Id,
            Area: "Upper",
            ConveyorPoint: "Station3028.PickRequest",
            CycleId: cycleId)), CancellationToken.None);
        var pick = Assert.Single(inspection.PickTasks.Values);
        pick.MarkSubmitted(1, Now);
        pick.MarkExecuting(Now);
        var done = new InspectionSignalIntent(
            InspectionSignalKinds.PickDone,
            Barcode: flow.Id,
            Decision: "Ok",
            Area: "Upper",
            RobotTaskId: pick.Id,
            CycleId: cycleId);
        var committed = await executor.ExecuteAsync(CreateCommand(done), CancellationToken.None);
        // 回写计划已生成但假设进程在持久化/派发前退出。
        Assert.NotNull(committed.SideEffectPlan);
        var arrival = inspection.ArrivalCycles[("Station3028.Arrival", cycleId)];
        Assert.Equal(ArrivalCycleStatus.PickDone, arrival.Status);

        // 重启后人工恢复：准入阶段必须是 PickDone，且当前活动周期归属原纸箱。
        var recoveryRepo = new M3MemoryRecoveryRepository();
        var recoveryCase = OpenRecoveryCase(recoveryRepo, flow.Id);
        var recoveryExecutor = CreateRecoveryExecutor(
            recoveryRepo, inspection, production, calibrations: LocatingFrameCalibrations());
        var recoveryCommand = CreateRecoveryCommand(recoveryCase, RecoveryVerdict.ConfirmedHeldByRobot);
        var admissionResult = await recoveryExecutor.ExecuteAsync(recoveryCommand, CancellationToken.None);
        Assert.Equal("Conveyor.V1:Operation.PickChannelAdmission", admissionResult.SideEffectPlan!.SideEffect.OperationKey);
        using (var admission = JsonDocument.Parse(admissionResult.SideEffectPlan.SideEffect.PayloadJson))
        {
            var root = admission.RootElement;
            Assert.Equal("PickDone", root.GetProperty("cycleStatus").GetString());
            Assert.False(root.GetProperty("writebackPending").GetBoolean());
            Assert.Equal(cycleId, root.GetProperty("currentOpenCycleId").GetGuid());
            Assert.Equal(recoveryCommand.Id, root.GetProperty("recoveryCommandId").GetGuid());
        }

        // 通道准入成功（设备侧测试覆盖）→ 标准续派：命令 15 一次，周期推进到通道已释放。
        var placeTaskId = inspection.PlaceTasks.Keys.Single();
        var restarted = CreateSignalExecutor(inspection, production, calibrationRepository: LocatingFrameCalibrations());
        var continuation = await restarted.ExecuteAsync(CreateCommand(new InspectionSignalIntent(
            InspectionSignalKinds.PickWritebackCompleted,
            Barcode: flow.Id,
            Area: "Upper",
            RobotTaskId: pick.Id,
            CycleId: cycleId,
            RecoveryCommandId: recoveryCommand.Id,
            PlaceTaskId: placeTaskId)), CancellationToken.None);
        Assert.Equal("PalletizerRobot.V1:Operation.WritePlaceTask", continuation.SideEffectPlan!.SideEffect.OperationKey);
        Assert.Equal(ArrivalCycleStatus.PickChannelReleased, arrival.Status);
    }

    /// <summary>
    /// P1-03：S2 工位版本持续冲突时必须有界退出；耗尽后按人工旁路放行并保留阻断依据。
    /// </summary>
    [Fact]
    public async Task RoutingDecision_PersistentStationConflict_StopsAfterBoundedRetriesAndRoutesManual()
    {
        var inspection = new M3MemoryInspectionRepository();
        var production = new M3MemoryProductionRepository();
        production.SeedEmptyUpperStation("A101");
        var flow = SeedRoutingFlow(inspection, "BOX-CONFLICT-EXHAUST");
        var executor = CreateSignalExecutor(inspection, production);
        inspection.RouteDecisionConflictsRemaining = 5;
        inspection.RebuildRoutingFlow = barcode => SeedRoutingFlow(inspection, barcode);

        var result = await executor.ExecuteAsync(CreateCommand(new InspectionSignalIntent(
            InspectionSignalKinds.RoutingResult,
            Barcode: flow.Id,
            Code: flow.Id,
            Quality: DeviceQuality.Good.ToString(),
            Freshness: DeviceFreshness.Fresh.ToString())), CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Executing, result.FinalState);
        Assert.Equal("PlcHandshake.V1:Operation.WriteRoutingResult", result.SideEffectPlan!.SideEffect.OperationKey);
        using (var payload = JsonDocument.Parse(result.SideEffectPlan.SideEffect.PayloadJson))
        {
            Assert.Equal(PalletRoute.Manual.ToString(), payload.RootElement.GetProperty("route").GetString());
        }
        Assert.Equal(LabelBlockReason.RouteReselectionExhausted, inspection.Flows[flow.Id].BlockedReason);
        Assert.Equal(6, inspection.RouteDecisionAttempts);

        // 后续命令仍可执行：冲突消失后新的分流决策正常提交。
        var next = SeedRoutingFlow(inspection, "BOX-CONFLICT-RECOVERED");
        var recovered = await executor.ExecuteAsync(CreateCommand(new InspectionSignalIntent(
            InspectionSignalKinds.RoutingResult,
            Barcode: next.Id,
            Code: next.Id,
            Quality: DeviceQuality.Good.ToString(),
            Freshness: DeviceFreshness.Fresh.ToString())), CancellationToken.None);
        Assert.Equal(ProductionCommandStatus.Executing, recovered.FinalState);
        Assert.NotEqual(LabelBlockReason.RouteReselectionExhausted, next.BlockedReason);
    }

    /// <summary>
    /// P0-02 端到端：经过真实 ProductionCoordinator 与命令日志验证——
    /// 首次续派目标不可用 → 人工恢复 → 通道准入成功 → 命令 15 恰好派发一次；
    /// 同一次恢复的重复通知被命令日志幂等去重，不会重复放料。
    /// </summary>
    [Fact]
    public async Task RecoveryContinuation_ThroughRealCoordinator_DispatchesCommand15ExactlyOnce()
    {
        var inspection = new M3MemoryInspectionRepository();
        var production = new M3MemoryProductionRepository();
        var recovery = new M3MemoryRecoveryRepository();
        var recipe = CreatePublishedRecipe("RCP-COORDINATOR-E2E");
        var flow = SeedRoutedUpperFlow(inspection, "BOX-COORDINATOR-E2E", recipe);
        flow.BeginPicking(Now);
        flow.MarkHeldByRobot(Now);
        _ = production.SeedActiveUpperStation(flow);
        var pick = SeedProvenDonePick(inspection, flow.Id);
        var arrival = inspection.ArrivalCycles[(pick.ArrivalStationPoint!, pick.ArrivalCycleId!.Value)];
        arrival.MarkPickCompleted(Now);
        var recoveryCase = OpenRecoveryCase(recovery, flow.Id);

        // 首次续派目标不可用：清空工位后正常续派只记录阻断并完成。
        production.Stations.Clear();
        await using var harness = await CoordinatorHarness.CreateAsync(
            inspection, production, recovery, LocatingFrameCalibrations());
        var coordinator = harness.Coordinator;

        var normalSignal = new InspectionSignalIntent(
            InspectionSignalKinds.PickWritebackCompleted,
            Barcode: flow.Id,
            Area: "Upper",
            RobotTaskId: pick.Id,
            CycleId: pick.ArrivalCycleId);
        var normalCommandId = await SubmitSignalAsync(coordinator, normalSignal);
        var normalCommand = await WaitForCommandAsync(
            coordinator, normalCommandId,
            command => command.Status is ProductionCommandStatus.Completed or ProductionCommandStatus.Failed);
        Assert.Equal(ProductionCommandStatus.Completed, normalCommand.Status);
        Assert.DoesNotContain(
            harness.SideEffects.Staged,
            plan => plan.SideEffect.OperationKey == "PalletizerRobot.V1:Operation.WritePlaceTask");

        // 现场恢复目标条件后人工恢复：生成抓取位通道准入计划。
        _ = production.SeedActiveUpperStation(flow);
        var recoveryCommandId = Guid.NewGuid();
        var recoveryReceipt = await coordinator.SubmitAsync(
            CreateRecoverySubmission(recoveryCommandId, recoveryCase), CancellationToken.None);
        Assert.False(recoveryReceipt.Duplicate);
        await WaitForStagedAsync(
            harness.SideEffects,
            plan => plan.SideEffect.OperationKey == "Conveyor.V1:Operation.PickChannelAdmission");
        var recoveryCommand = await WaitForCommandAsync(
            coordinator, recoveryCommandId,
            command => command.Status is ProductionCommandStatus.Executing
                or ProductionCommandStatus.Completed or ProductionCommandStatus.Failed);
        Assert.Equal(ProductionCommandStatus.Executing, recoveryCommand.Status);
        var admission = Assert.Single(harness.SideEffects.Staged);
        Assert.Equal("Conveyor.V1:Operation.PickChannelAdmission", admission.SideEffect.OperationKey);
        using var admissionPayload = JsonDocument.Parse(admission.SideEffect.PayloadJson);
        var placeTaskId = admissionPayload.RootElement.GetProperty("placeTaskId").GetGuid();

        // 通道准入成功（设备侧测试覆盖）：以恢复命令身份续派，命令 15 恰好一次。
        var recoverySignal = normalSignal with
        {
            RecoveryCommandId = recoveryCommandId,
            PlaceTaskId = placeTaskId,
        };
        var continuationCommandId = await SubmitSignalAsync(coordinator, recoverySignal);
        await WaitForStagedAsync(
            harness.SideEffects,
            plan => plan.SideEffect.OperationKey == "PalletizerRobot.V1:Operation.WritePlaceTask");
        var continuation = await WaitForCommandAsync(
            coordinator, continuationCommandId,
            command => command.Status is ProductionCommandStatus.Executing
                or ProductionCommandStatus.Completed or ProductionCommandStatus.Failed);
        Assert.Equal(ProductionCommandStatus.Executing, continuation.Status);
        Assert.Single(
            harness.SideEffects.Staged,
            plan => plan.SideEffect.OperationKey == "PalletizerRobot.V1:Operation.WritePlaceTask");

        // 同一次恢复重复通知：命中命令日志幂等，不再产生第二条命令 15。
        var replay = await coordinator.SubmitAsync(
            CreateSignalSubmission(recoverySignal), CancellationToken.None);
        Assert.True(replay.Duplicate);
        Assert.Single(
            harness.SideEffects.Staged,
            plan => plan.SideEffect.OperationKey == "PalletizerRobot.V1:Operation.WritePlaceTask");
    }

    /// <summary>
    /// P1：数据事实已保存但 DataAck 未落设备时，补写信号只重新生成确认写入，不重新提交数据；
    /// 周期已关闭/阻断时不得补写。
    /// </summary>
    [Fact]
    public async Task PickArrivalAck_PlansDataAckWriteWithoutResubmittingArrivalData()
    {
        var inspection = new M3MemoryInspectionRepository();
        var production = new M3MemoryProductionRepository();
        var flow = SeedRoutedUpperFlow(inspection, "BOX-ARRIVAL-ACK");
        var cycleId = Guid.NewGuid();
        await SeedArrivalAsync(inspection, flow.Id, cycleId);
        var executor = CreateSignalExecutor(inspection, production);

        var result = await executor.ExecuteAsync(CreateCommand(new InspectionSignalIntent(
            InspectionSignalKinds.PickArrivalAck,
            Area: "Upper",
            ConveyorPoint: "Station3028.DataReady",
            CycleId: cycleId,
            ObservedAt: Now,
            RetryAttempt: 1)), CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Executing, result.FinalState);
        Assert.Equal("Conveyor.V1:Operation.StationArrivalDataAck", result.SideEffectPlan!.SideEffect.OperationKey);
        using var payload = JsonDocument.Parse(result.SideEffectPlan.SideEffect.PayloadJson);
        Assert.Equal(flow.Id, payload.RootElement.GetProperty("barcode").GetString());
        Assert.Equal("Upper", payload.RootElement.GetProperty("area").GetString());

        // 周期关闭后不得补写确认：必须由下一箱自己的 DataReady 重新建立事实。
        var cycle = inspection.ArrivalCycles[("Station3028.Arrival", cycleId)];
        cycle.Close(Now);
        var closed = await executor.ExecuteAsync(CreateCommand(new InspectionSignalIntent(
            InspectionSignalKinds.PickArrivalAck,
            Area: "Upper",
            ConveyorPoint: "Station3028.DataReady",
            CycleId: cycleId,
            ObservedAt: Now.AddSeconds(1),
            RetryAttempt: 2)), CancellationToken.None);
        Assert.Null(closed.SideEffectPlan);
        Assert.Equal(ProductionCommandStatus.Completed, closed.FinalState);
    }

    /// <summary>
    /// P1：人工确认纸箱仍在抓取位后，取料任务失败、标签回到 Routed 且到位周期回到等待取料，
    /// PLC 持续高电平的取料请求可重新规划；旧任务迟到的完成回执不得影响新任务。
    /// </summary>
    [Fact]
    public async Task RecoveryConfirmedStillAtPickStation_ReopensCycleAndAllowsSameBoxRepick()
    {
        var recoveryRepo = new M3MemoryRecoveryRepository();
        var inspection = new M3MemoryInspectionRepository();
        var production = new M3MemoryProductionRepository();
        var recipe = CreatePublishedRecipe("RCP-STILL-AT-PICK");
        var flow = SeedRoutedUpperFlow(inspection, "BOX-STILL-AT-PICK", recipe);
        production.SeedActiveUpperStation(flow);
        var cycleId = Guid.NewGuid();
        await SeedArrivalAsync(inspection, flow.Id, cycleId);
        var executor = CreateSignalExecutor(inspection, production, calibrationRepository: LocatingFrameCalibrations());
        await executor.ExecuteAsync(CreateCommand(new InspectionSignalIntent(
            InspectionSignalKinds.PickRequest,
            Barcode: flow.Id,
            Area: "Upper",
            ConveyorPoint: "Station3028.PickRequest",
            CycleId: cycleId)), CancellationToken.None);
        var originalTask = Assert.Single(inspection.PickTasks.Values);
        // 受理回执缺失（仍为 Submitted）也必须能按「仍在抓取位」重新取料。
        originalTask.MarkSubmitted(1, Now);
        var arrival = inspection.ArrivalCycles[("Station3028.Arrival", cycleId)];
        Assert.Equal(ArrivalCycleStatus.PickDispatched, arrival.Status);
        var recoveryCase = RecoveryCase.Open(
            Guid.NewGuid(), RecoveryTargetKind.PickTask, originalTask.Id.ToString("D"),
            flow.Id, RecoveryReason.RobotTaskUnknown, "取料结果未知，人工确认仍在抓取位。", Now);
        recoveryRepo.CreatedCases.Add(recoveryCase);
        var recoveryExecutor = CreateRecoveryExecutor(recoveryRepo, inspection, production);

        var resolved = await recoveryExecutor.ExecuteAsync(
            CreateRecoveryCommand(recoveryCase, RecoveryVerdict.ConfirmedStillAtPickStation), CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Completed, resolved.FinalState);
        Assert.Equal(RobotTaskStatus.Failed, originalTask.Status);
        Assert.Equal(LinePassStage.Routed, flow.LineStage);
        Assert.Equal(ArrivalCycleStatus.AwaitingPick, arrival.Status);

        // 同一到位周期重新取料：PLC 持续高电平重试信号必须能建立新取料任务。
        var repick = await executor.ExecuteAsync(CreateCommand(new InspectionSignalIntent(
            InspectionSignalKinds.PickRequest,
            Barcode: flow.Id,
            Area: "Upper",
            ConveyorPoint: "Station3028.PickRequest",
            CycleId: cycleId,
            ObservedAt: Now.AddSeconds(1),
            RetryAttempt: 1)), CancellationToken.None);
        Assert.Equal(ProductionCommandStatus.Executing, repick.FinalState);
        Assert.Equal("PalletizerRobot.V1:Operation.WritePickTask", repick.SideEffectPlan!.SideEffect.OperationKey);
        var newTask = Assert.Single(
            inspection.PickTasks.Values, task => task.Id != originalTask.Id);
        Assert.NotEqual(originalTask.Id, newTask.Id);
        var newTaskStatus = newTask.Status;

        // 旧任务迟到的完成回执不得污染新任务。
        var late = await executor.ExecuteAsync(CreateCommand(new InspectionSignalIntent(
            InspectionSignalKinds.PickDone,
            Barcode: flow.Id,
            Decision: "Ok",
            Area: "Upper",
            RobotTaskId: originalTask.Id,
            CycleId: cycleId)), CancellationToken.None);
        Assert.Equal(ProductionCommandStatus.Completed, late.FinalState);
        Assert.Null(late.SideEffectPlan);
        Assert.Equal(newTaskStatus, newTask.Status);
        Assert.Equal(LinePassStage.Picking, flow.LineStage);
    }

    /// <summary>
    /// P1：原放料目标失效且旧任务可证明未下发时，必须终止旧任务并同区重新规划到其他可用工位，
    /// 不得反复复用失效任务形成恢复死循环。
    /// </summary>
    [Fact]
    public async Task PickWritebackCompleted_InvalidOriginalTarget_TerminatesOldTaskAndReplansOtherStation()
    {
        var inspection = new M3MemoryInspectionRepository();
        var production = new M3MemoryProductionRepository();
        var recipe = CreatePublishedRecipe("RCP-INVALID-PLACE-TARGET");
        var flow = SeedRoutedUpperFlow(inspection, "BOX-INVALID-PLACE-TARGET", recipe);
        flow.BeginPicking(Now);
        flow.MarkHeldByRobot(Now);
        var station = production.SeedActiveUpperStation(flow);
        var pick = SeedProvenDonePick(inspection, flow.Id);
        var arrival = inspection.ArrivalCycles[(pick.ArrivalStationPoint!, pick.ArrivalCycleId!.Value)];
        arrival.MarkPickCompleted(Now);
        var oldPlace = SeedSubmittedPlaceTask(inspection, flow, station, pick);
        flow.BeginPlacing(Now, station.Id, station.CurrentCycle!.Id);
        // 原工位换托：旧工位被移除，同区另有可用工位。
        production.Stations.TryRemove(station.Id, out _);
        _ = production.SeedActiveUpperStation(flow, "A102");
        var executor = CreateSignalExecutor(inspection, production, calibrationRepository: LocatingFrameCalibrations());

        var result = await executor.ExecuteAsync(CreateCommand(new InspectionSignalIntent(
            InspectionSignalKinds.PickWritebackCompleted,
            Barcode: flow.Id,
            Area: "Upper",
            RobotTaskId: pick.Id,
            CycleId: pick.ArrivalCycleId,
            RecoveryCommandId: Guid.NewGuid(),
            PlaceTaskId: oldPlace.Id)), CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Executing, result.FinalState);
        Assert.Equal("PalletizerRobot.V1:Operation.WritePlaceTask", result.SideEffectPlan!.SideEffect.OperationKey);
        Assert.Equal(RobotTaskStatus.Failed, inspection.PlaceTasks[oldPlace.Id].Status);
        var replanned = Assert.Single(
            inspection.PlaceTasks.Values, task => task.Status == RobotTaskStatus.Submitted);
        Assert.NotEqual(oldPlace.Id, replanned.Id);
        Assert.Equal("A102", replanned.PalletStationId);
    }

    /// <summary>
    /// P1：原放料目标失效且同区无可用工位时，终止旧任务并建立恢复工单；
    /// 旧任务退出后恢复流程不会再次复用失效目标。
    /// </summary>
    [Fact]
    public async Task PickWritebackCompleted_NoValidTarget_TerminatesOldTaskAndCreatesRecoveryCase()
    {
        var recoveryRepo = new M3MemoryRecoveryRepository();
        var inspection = new M3MemoryInspectionRepository();
        var production = new M3MemoryProductionRepository();
        var recipe = CreatePublishedRecipe("RCP-NO-VALID-TARGET");
        var flow = SeedRoutedUpperFlow(inspection, "BOX-NO-VALID-TARGET", recipe);
        flow.BeginPicking(Now);
        flow.MarkHeldByRobot(Now);
        var station = production.SeedActiveUpperStation(flow);
        var pick = SeedProvenDonePick(inspection, flow.Id);
        var arrival = inspection.ArrivalCycles[(pick.ArrivalStationPoint!, pick.ArrivalCycleId!.Value)];
        arrival.MarkPickCompleted(Now);
        var oldPlace = SeedSubmittedPlaceTask(inspection, flow, station, pick);
        flow.BeginPlacing(Now, station.Id, station.CurrentCycle!.Id);
        production.Stations.Clear();
        var executor = CreateSignalExecutor(
            inspection, production, calibrationRepository: LocatingFrameCalibrations(), recovery: recoveryRepo);

        var result = await executor.ExecuteAsync(CreateCommand(new InspectionSignalIntent(
            InspectionSignalKinds.PickWritebackCompleted,
            Barcode: flow.Id,
            Area: "Upper",
            RobotTaskId: pick.Id,
            CycleId: pick.ArrivalCycleId,
            RecoveryCommandId: Guid.NewGuid(),
            PlaceTaskId: oldPlace.Id)), CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Completed, result.FinalState);
        Assert.Null(result.SideEffectPlan);
        Assert.Equal(RobotTaskStatus.Failed, inspection.PlaceTasks[oldPlace.Id].Status);
        Assert.DoesNotContain(
            inspection.PlaceTasks.Values,
            task => task.Id == oldPlace.Id && task.Status == RobotTaskStatus.Submitted);
        var followUp = Assert.Single(recoveryRepo.CreatedCases);
        Assert.Equal(RecoveryTargetKind.BarcodeLabel, followUp.TargetKind);
        Assert.Equal(flow.Id, followUp.TargetId);
        Assert.Equal(RecoveryReason.HeldByRobotStalled, followUp.Reason);
    }

    /// <summary>
    /// P1：人工恢复路径复用已提交放料任务前，必须先复核原托盘周期与箱位；
    /// 原目标已失效时必须终止旧任务并同区重新规划，不能把纸箱按旧坐标发出去。
    /// </summary>
    [Fact]
    public async Task RecoveryConfirmedHeldByRobot_InvalidOriginalTarget_AbandonsTaskAndReplans()
    {
        var recoveryRepo = new M3MemoryRecoveryRepository();
        var inspection = new M3MemoryInspectionRepository();
        var production = new M3MemoryProductionRepository();
        var recipe = CreatePublishedRecipe("RCP-RECOVERY-INVALID-TARGET");
        var flow = SeedRoutedUpperFlow(inspection, "BOX-RECOVERY-INVALID-TARGET", recipe);
        flow.BeginPicking(Now);
        flow.MarkHeldByRobot(Now);
        var station = production.SeedActiveUpperStation(flow);
        var pick = SeedProvenDonePick(inspection, flow.Id);
        var oldPlace = SeedSubmittedPlaceTask(inspection, flow, station, pick);
        flow.BeginPlacing(Now, station.Id, station.CurrentCycle!.Id);
        // 原工位换托：旧工位消失，同区另有可用工位。
        production.Stations.TryRemove(station.Id, out _);
        _ = production.SeedActiveUpperStation(flow, "A102");
        var recoveryCase = RecoveryCase.Open(
            Guid.NewGuid(), RecoveryTargetKind.PlaceTask, oldPlace.Id.ToString("D"),
            flow.Id, RecoveryReason.RobotTaskUnknown, "放料结果未知，人工确认仍持箱。", Now);
        recoveryRepo.CreatedCases.Add(recoveryCase);
        var executor = CreateRecoveryExecutor(
            recoveryRepo, inspection, production, calibrations: LocatingFrameCalibrations());

        var result = await executor.ExecuteAsync(
            CreateRecoveryCommand(recoveryCase, RecoveryVerdict.ConfirmedHeldByRobot), CancellationToken.None);

        // 旧任务被终止，新任务落在同区仍可用的 A102，绝不按已失效的原坐标派发。
        Assert.Equal(RobotTaskStatus.Failed, inspection.PlaceTasks[oldPlace.Id].Status);
        var replanned = Assert.Single(
            inspection.PlaceTasks.Values, task => task.Status == RobotTaskStatus.Submitted);
        Assert.NotEqual(oldPlace.Id, replanned.Id);
        Assert.Equal("A102", replanned.PalletStationId);
        Assert.Equal("Conveyor.V1:Operation.PickChannelAdmission", result.SideEffectPlan!.SideEffect.OperationKey);
    }

    /// <summary>
    /// P1：放料任务已有派发记录时，即使人工确认仍持箱，也不得新建第二条放料任务；
    /// 必须由通道准入按派发记录阻断，并保留原任务供人工对账。
    /// </summary>
    [Fact]
    public async Task RecoveryConfirmedHeldByRobot_DispatchedButConfirmedHeld_BlocksSecondPlaceTask()
    {
        var recoveryRepo = new M3MemoryRecoveryRepository();
        var inspection = new M3MemoryInspectionRepository { PlaceDispatchRecorded = true };
        var production = new M3MemoryProductionRepository();
        var recipe = CreatePublishedRecipe("RCP-RECOVERY-DISPATCHED-TARGET");
        var flow = SeedRoutedUpperFlow(inspection, "BOX-RECOVERY-DISPATCHED-TARGET", recipe);
        flow.BeginPicking(Now);
        flow.MarkHeldByRobot(Now);
        var station = production.SeedActiveUpperStation(flow);
        var pick = SeedProvenDonePick(inspection, flow.Id);
        var oldPlace = SeedSubmittedPlaceTask(inspection, flow, station, pick);
        flow.BeginPlacing(Now, station.Id, station.CurrentCycle!.Id);
        var recoveryCase = RecoveryCase.Open(
            Guid.NewGuid(), RecoveryTargetKind.PlaceTask, oldPlace.Id.ToString("D"),
            flow.Id, RecoveryReason.RobotTaskUnknown, "放料结果未知，人工确认仍持箱。", Now);
        recoveryRepo.CreatedCases.Add(recoveryCase);
        var executor = CreateRecoveryExecutor(
            recoveryRepo, inspection, production, calibrations: LocatingFrameCalibrations());

        var result = await executor.ExecuteAsync(
            CreateRecoveryCommand(recoveryCase, RecoveryVerdict.ConfirmedHeldByRobot), CancellationToken.None);

        // 恰好一条放料任务：复用原任务被派发记录阻断，绝不累积第二条放料指令。
        Assert.Equal(ProductionCommandStatus.Failed, result.FinalState);
        Assert.Equal("PlaceTaskAlreadyDispatched", result.FailureCode);
        Assert.Null(result.SideEffectPlan);
        Assert.Single(inspection.PlaceTasks);
        Assert.Equal(oldPlace.Id, inspection.PlaceTasks.Keys.Single());
    }

    /// <summary>
    /// P1：放料任务受理回执缺失（仍为 Submitted）时，人工确认仍持箱必须能继续推进：
    /// 复用原任务补做通道准入，不得要求操作员重启服务，也不得重复建第二张放料单。
    /// </summary>
    [Fact]
    public async Task RecoveryConfirmedHeldByRobot_AcceptsSubmittedPlaceTaskWithoutRestart()
    {
        var recoveryRepo = new M3MemoryRecoveryRepository();
        var inspection = new M3MemoryInspectionRepository();
        var production = new M3MemoryProductionRepository();
        var recipe = CreatePublishedRecipe("RCP-RECOVERY-SUBMITTED-PLACE");
        var flow = SeedRoutedUpperFlow(inspection, "BOX-RECOVERY-SUBMITTED-PLACE", recipe);
        flow.BeginPicking(Now);
        flow.MarkHeldByRobot(Now);
        var station = production.SeedActiveUpperStation(flow);
        var pick = SeedProvenDonePick(inspection, flow.Id);
        var place = SeedSubmittedPlaceTask(inspection, flow, station, pick);
        flow.BeginPlacing(Now, station.Id, station.CurrentCycle!.Id);
        var recoveryCase = RecoveryCase.Open(
            Guid.NewGuid(), RecoveryTargetKind.PlaceTask, place.Id.ToString("D"),
            flow.Id, RecoveryReason.RobotTaskUnknown, "放料受理回执缺失。", Now);
        recoveryRepo.CreatedCases.Add(recoveryCase);
        var executor = CreateRecoveryExecutor(
            recoveryRepo, inspection, production, calibrations: LocatingFrameCalibrations());

        var result = await executor.ExecuteAsync(
            CreateRecoveryCommand(recoveryCase, RecoveryVerdict.ConfirmedHeldByRobot), CancellationToken.None);

        // 原任务仍为 Submitted 并被复用：只补做通道准入，不新建第二条放料任务。
        Assert.Equal(ProductionCommandStatus.Executing, result.FinalState);
        Assert.Equal("Conveyor.V1:Operation.PickChannelAdmission", result.SideEffectPlan!.SideEffect.OperationKey);
        Assert.Single(inspection.PlaceTasks);
        Assert.Equal(place.Id, inspection.PlaceTasks.Keys.Single());
        Assert.Equal(RobotTaskStatus.Submitted, inspection.PlaceTasks[place.Id].Status);
    }

    /// <summary>驱动一张标签到 S2 复扫结果处理所需的 Routing 阶段。</summary>
    private static BarcodeLabel SeedRoutingFlow(M3MemoryInspectionRepository repo, string barcode)
    {
        var recipe = CreatePublishedRecipe("RCP-ROUTING-" + barcode);
        var flow = BarcodeLabel.CreateFromScan(barcode, RecipeProductionSnapshot.Capture(recipe), Now);
        flow.BeginWeighing(Now);
        flow.ApplyWeightResult(
            new WeightJudgmentOutcome.Judged(WeightVerdict.Continue, 0, 0, "OK"),
            10m, "kg", DeviceQuality.Good, DeviceFreshness.Fresh, true, Now, "P1", Now);
        flow.CompleteFromEvidence(WeightVerdict.Continue, 1, Now);
        flow.BeginRouting(Now);
        repo.Flows[barcode] = flow;
        return flow;
    }

    #endregion

    #region 抓取位到位周期汇合

    /// <summary>
    /// 取料请求必须与本轮 DataReady 按同工位、同周期汇合。
    /// 数据未就绪、周期不符或箱号不一致时，停在派发前，绝不用上一轮残留数据建单。
    /// </summary>
    [Fact]
    public async Task PickRequest_WithoutMatchingArrivalCycle_IsRejectedBeforeDispatch()
    {
        var inspectionRepo = new M3MemoryInspectionRepository();
        var flow = SeedRoutedUpperFlow(inspectionRepo, "BOX-NO-ARRIVAL");
        var executor = CreateSignalExecutor(inspectionRepo, calibrationRepository: LocatingFrameCalibrations());
        var cycleId = Guid.NewGuid();

        var result = await executor.ExecuteAsync(
            CreateCommand(new InspectionSignalIntent(
                InspectionSignalKinds.PickRequest,
                Barcode: flow.Id,
                Area: "Upper",
                ConveyorPoint: "Station3028.PickRequest",
                CycleId: cycleId)),
            CancellationToken.None);

        // 取料请求先于数据到达：不建立取料任务，保留本轮请求等待数据补齐。
        Assert.Null(result.SideEffectPlan);
        Assert.Empty(inspectionRepo.PickTasks);
        var pending = inspectionRepo.ArrivalCycles[("Station3028.Arrival", cycleId)];
        Assert.Equal(ArrivalCycleStatus.AwaitingData, pending.Status);
        Assert.True(pending.HasPendingPickRequest);
    }

    [Fact]
    public async Task PickRequest_ForAnotherCycle_DoesNotReusePreviousArrivalData()
    {
        var inspectionRepo = new M3MemoryInspectionRepository();
        var flow = SeedRoutedUpperFlow(inspectionRepo, "BOX-STALE-CYCLE");
        var executor = CreateSignalExecutor(inspectionRepo, calibrationRepository: LocatingFrameCalibrations());

        // 上一轮残留数据（不同周期）不得被新一轮复用。
        await SeedArrivalAsync(inspectionRepo, "BOX-STALE-CYCLE", Guid.NewGuid());
        var freshCycle = Guid.NewGuid();

        var result = await executor.ExecuteAsync(
            CreateCommand(new InspectionSignalIntent(
                InspectionSignalKinds.PickRequest,
                Barcode: flow.Id,
                Area: "Upper",
                ConveyorPoint: "Station3028.PickRequest",
                CycleId: freshCycle)),
            CancellationToken.None);

        // 新周期没有数据：等待而不是复用旧数据建单。
        Assert.Null(result.SideEffectPlan);
        Assert.Empty(inspectionRepo.PickTasks);
        Assert.True(inspectionRepo.ArrivalCycles[("Station3028.Arrival", freshCycle)].HasPendingPickRequest);
    }

    [Fact]
    public async Task PickRequest_AfterRobotBusy_RetryWithSameCycleDispatchesInsteadOfStayingStuck()
    {
        var inspectionRepo = new M3MemoryInspectionRepository { RobotBusy = true };
        var flow = SeedRoutedUpperFlow(inspectionRepo, "BOX-RETRY");
        var cycleId = Guid.NewGuid();
        await SeedArrivalAsync(inspectionRepo, "BOX-RETRY", cycleId);
        var productionRepo = new M3MemoryProductionRepository();
        productionRepo.SeedActiveUpperStation(flow);
        var executor = CreateSignalExecutor(
            inspectionRepo, productionRepo, calibrationRepository: LocatingFrameCalibrations());

        var first = await executor.ExecuteAsync(
            CreateCommand(new InspectionSignalIntent(
                InspectionSignalKinds.PickRequest,
                Barcode: flow.Id,
                Area: "Upper",
                ConveyorPoint: "Station3028.PickRequest",
                CycleId: cycleId)),
            CancellationToken.None);

        // 机械手忙碌：不建单，也不得消费本轮请求。
        Assert.Null(first.SideEffectPlan);
        Assert.Empty(inspectionRepo.PickTasks);
        Assert.Equal(
            ArrivalCycleStatus.AwaitingPick,
            inspectionRepo.ArrivalCycles[("Station3028.Arrival", cycleId)].Status);

        // 机械手空闲后，同一周期的重试信号必须能建单。
        inspectionRepo.RobotBusy = false;
        var retry = await executor.ExecuteAsync(
            CreateCommand(new InspectionSignalIntent(
                InspectionSignalKinds.PickRequest,
                Barcode: flow.Id,
                Area: "Upper",
                ConveyorPoint: "Station3028.PickRequest",
                CycleId: cycleId,
                RetryAttempt: 1)),
            CancellationToken.None);

        Assert.NotNull(retry.SideEffectPlan);
        Assert.Equal("PalletizerRobot.V1:Operation.WritePickTask", retry.SideEffectPlan.SideEffect.OperationKey);
        Assert.Single(inspectionRepo.PickTasks);
    }

    [Fact]
    public async Task PickRequest_ForMatchingCycle_DispatchesExactlyOnePickTask()
    {
        var inspectionRepo = new M3MemoryInspectionRepository();
        var flow = SeedRoutedUpperFlow(inspectionRepo, "BOX-JOIN-OK");
        var cycleId = Guid.NewGuid();
        await SeedArrivalAsync(inspectionRepo, "BOX-JOIN-OK", cycleId);
        // 命令 5 派发前必须能算目标箱位，因此需要可接箱的目标工位。
        var productionRepo = new M3MemoryProductionRepository();
        productionRepo.SeedActiveUpperStation(flow);
        var executor = CreateSignalExecutor(
            inspectionRepo, productionRepo, calibrationRepository: LocatingFrameCalibrations());

        var request = CreateCommand(new InspectionSignalIntent(
            InspectionSignalKinds.PickRequest,
            Barcode: flow.Id,
            Area: "Upper",
            ConveyorPoint: "Station3028.PickRequest",
            CycleId: cycleId));
        var first = await executor.ExecuteAsync(request, CancellationToken.None);
        Assert.NotNull(first.SideEffectPlan);
        Assert.Equal("PalletizerRobot.V1:Operation.WritePickTask", first.SideEffectPlan.SideEffect.OperationKey);
        var plan = Assert.IsType<PlacePlan>(Assert.Single(inspectionRepo.PickTasks.Values).PlacePlan);
        Assert.Equal(productionRepo.Stations["A101"].CurrentCycle!.Id, plan.PalletCycleId);
        Assert.Equal(250m, plan.PrePlaceCoord.Z - plan.TargetCoord.Z);

        // 同轮重复高电平 / 重订阅：不得再建第二个取料任务。
        await executor.ExecuteAsync(request, CancellationToken.None);
        Assert.Single(inspectionRepo.PickTasks);
    }

    [Theory]
    [InlineData(false, "安全抬升量")]
    [InlineData(true, "超出本区作业范围")]
    public async Task PickRequest_WithoutUsableWorkArea_StopsBeforeAnyPickTask(bool configured, string expectedDetail)
    {
        var inspection = new M3MemoryInspectionRepository();
        var production = new M3MemoryProductionRepository();
        var flow = SeedRoutedUpperFlow(inspection, "BOX-WORK-AREA");
        production.SeedActiveUpperStation(flow);
        var cycleId = Guid.NewGuid();
        await SeedArrivalAsync(inspection, flow.Id, cycleId);
        var executor = CreateSignalExecutor(inspection, production, calibrationRepository: LocatingFrameCalibrations(),
            upperWorkArea: PalletizerWorkAreaFixture.Area(maxZ: 400m), workAreaConfigured: configured);

        await executor.ExecuteAsync(CreateCommand(new InspectionSignalIntent(
            InspectionSignalKinds.PickRequest, Barcode: flow.Id, Area: "Upper",
            ConveyorPoint: "Station3028.PickRequest", CycleId: cycleId)), CancellationToken.None);

        Assert.Empty(inspection.PickTasks);
        Assert.Equal(LinePassStage.Routed, flow.LineStage);
        Assert.Contains(expectedDetail, inspection.ArrivalCycles[("Station3028.Arrival", cycleId)].BlockDetail);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PickWritebackCompleted_RevalidatesLockedStationBeforeDispatch(bool clearing)
    {
        var inspection = new M3MemoryInspectionRepository();
        var production = new M3MemoryProductionRepository();
        var flow = SeedRoutedUpperFlow(inspection, "BOX-PLACE-CONTINUATION");
        var station = production.SeedActiveUpperStation(flow);
        var cycleId = Guid.NewGuid();
        await SeedArrivalAsync(inspection, flow.Id, cycleId);
        var executor = CreateSignalExecutor(inspection, production, calibrationRepository: LocatingFrameCalibrations());
        await executor.ExecuteAsync(CreateCommand(new InspectionSignalIntent(
            InspectionSignalKinds.PickRequest, Barcode: flow.Id, Area: "Upper",
            ConveyorPoint: "Station3028.PickRequest", CycleId: cycleId)), CancellationToken.None);
        var pick = Assert.Single(inspection.PickTasks.Values);
        pick.MarkSubmitted(1, Now);
        pick.MarkExecuting(Now);
        pick.MarkDone(Now);
        flow.MarkHeldByRobot(Now);
        if (clearing)
        {
            station.RequestClear("测试申请出垛", "tester", Now, station.StateVersion);
        }

        var result = await executor.ExecuteAsync(CreateCommand(new InspectionSignalIntent(
            InspectionSignalKinds.PickWritebackCompleted, Barcode: flow.Id, Area: "Upper",
            RobotTaskId: pick.Id, CycleId: cycleId)), CancellationToken.None);

        if (clearing)
        {
            Assert.Empty(inspection.PlaceTasks);
            Assert.Null(result.SideEffectPlan);
            Assert.Equal(LinePassStage.HeldByRobot, flow.LineStage);
        }
        else
        {
            var placement = Assert.Single(inspection.PlaceTasks.Values);
            Assert.Equal(pick.PlacePlan!.Position.GlobalSequence, placement.GlobalSequence);
            Assert.Equal(pick.PlacePlan.TargetCoord, placement.TargetCoord);
            Assert.Equal("PalletizerRobot.V1:Operation.WritePlaceTask", result.SideEffectPlan!.SideEffect.OperationKey);
        }
    }

    [Fact]
    public async Task PickRequest_WithMismatchedArrivalBarcode_BlocksInsteadOfGuessing()
    {
        var inspectionRepo = new M3MemoryInspectionRepository();
        var flow = SeedRoutedUpperFlow(inspectionRepo, "BOX-REAL");
        var cycleId = Guid.NewGuid();
        await SeedArrivalAsync(inspectionRepo, "BOX-OTHER", cycleId);
        var executor = CreateSignalExecutor(inspectionRepo, calibrationRepository: LocatingFrameCalibrations());

        var result = await executor.ExecuteAsync(
            CreateCommand(new InspectionSignalIntent(
                InspectionSignalKinds.PickRequest,
                Barcode: flow.Id,
                Area: "Upper",
                ConveyorPoint: "Station3028.PickRequest",
                CycleId: cycleId)),
            CancellationToken.None);

        Assert.NotNull(result.SideEffectPlan);
        Assert.Empty(inspectionRepo.PickTasks);
        Assert.Equal(
            ArrivalCycleStatus.Blocked,
            inspectionRepo.ArrivalCycles[("Station3028.Arrival", cycleId)].Status);
    }

    [Fact]
    public async Task PickRequest_MissingLocatingFrameCalibration_BlocksBeforeDispatch()
    {
        var inspectionRepo = new M3MemoryInspectionRepository();
        var flow = SeedRoutedUpperFlow(inspectionRepo, "BOX-LEGACY");
        var cycleId = Guid.NewGuid();
        await SeedArrivalAsync(inspectionRepo, "BOX-LEGACY", cycleId);
        // 缺抓取位标定：按设计停在派发前，并阻断本轮到位周期。
        var executor = CreateSignalExecutor(inspectionRepo, calibrationRepository: null);

        var result = await executor.ExecuteAsync(
            CreateCommand(new InspectionSignalIntent(
                InspectionSignalKinds.PickRequest,
                Barcode: flow.Id,
                Area: "Upper",
                ConveyorPoint: "Station3028.PickRequest",
                CycleId: cycleId)),
            CancellationToken.None);

        Assert.NotNull(result.SideEffectPlan);
        Assert.Empty(inspectionRepo.PickTasks);
        Assert.Equal(
            ArrivalCycleStatus.Blocked,
            inspectionRepo.ArrivalCycles[("Station3028.Arrival", cycleId)].Status);
    }

    /// <summary>驱动一张已分流到 Upper 的标签，达到可申请取料的 Routed 阶段。</summary>
    private static BarcodeLabel SeedRoutedUpperFlow(
        M3MemoryInspectionRepository repo,
        string barcode,
        RecipeVersion? recipe = null)
    {
        recipe ??= CreatePublishedRecipe("RCP-PICK-" + barcode);
        var flow = BarcodeLabel.CreateFromScan(barcode, RecipeProductionSnapshot.Capture(recipe), Now);
        flow.BeginWeighing(Now);
        flow.ApplyWeightResult(
            new WeightJudgmentOutcome.Judged(WeightVerdict.Continue, 0, 0, "OK"),
            10m, "kg", DeviceQuality.Good, DeviceFreshness.Fresh, true, Now, "P1", Now);
        flow.CompleteFromEvidence(WeightVerdict.Continue, 1, Now);
        flow.BeginRouting(Now);
        flow.ApplyRouteDecision(PalletRoute.Upper, "V1", Now, "A101");
        flow.CompleteRouting(PalletRoute.Upper, 2, Now);
        repo.Flows[barcode] = flow;
        return flow;
    }

    /// <summary>
    /// 预置一张已完成取料、仍由机械手持箱且关联了抓取位到位周期的取料任务。
    /// 恢复放料必须能关联这条事实，才能核对输送线回写与通道复位。
    /// </summary>
    private static PickTask SeedProvenDonePick(
        M3MemoryInspectionRepository repo,
        string barcode,
        PalletRoute area = PalletRoute.Upper,
        string stationId = "A101")
    {
        var stationKey = area == PalletRoute.Upper ? "3028" : "3032";
        var point = $"Station{stationKey}.PickRequest";
        var box = repo.Flows.TryGetValue(barcode, out var seeded) && seeded.BoxDimensions is { } dims
            ? dims
            : BoxDimensions.TryCreate(400m, 300m, 250m)!;
        var cycle = ConveyorArrivalCycle.RecordDataReady(
            Guid.NewGuid(), "PLC-01", point, stationKey, area, Guid.NewGuid(),
            barcode, 12m, 11m, box.LengthMm, box.WidthMm, box.HeightMm,
            area == PalletRoute.Lower ? (short)1 : null, Now);
        cycle.MarkPickRequestConsumed(Now);
        repo.ArrivalCycles[(cycle.StationPoint, cycle.CycleId)] = cycle;
        var task = PickTask.Create(
            Guid.NewGuid(), barcode, area, area == PalletRoute.Upper ? "Robot1" : "Robot2", 1,
            new SpatialPoint4D(1000m, 2000m, 850m, 0m), 2, Now, box, stationId,
            cycle.StationPoint, cycle.CycleId);
        task.MarkSubmitted(1, Now);
        task.MarkExecuting(Now);
        task.MarkUnknown("power loss", Now);
        task.MarkDone(Now);
        repo.PickTasks[task.Id] = task;
        return task;
    }

    /// <summary>
    /// 预置一条已提交、等待通道准入后续派的放料任务，坐标按 A 区定位面标定与作业范围计算。
    /// </summary>
    private static PlaceTask SeedSubmittedPlaceTask(
        M3MemoryInspectionRepository inspection,
        BarcodeLabel flow,
        PalletStation station,
        PickTask pickTask)
    {
        var cycle = station.CurrentCycle!;
        var position = cycle.Recipe.Positions.OrderBy(item => item.GlobalSequence).First();
        var box = BoxDimensions.TryCreate(pickTask.BoxLengthMm, pickTask.BoxWidthMm, pickTask.BoxHeightMm)
            ?? flow.BoxDimensions!;
        var coordinates = PalletizerWorkAreaFixture.Area().CalculatePlacement(
            PalletRoute.Upper,
            new StationOrigin(0m, 0m, 300m, 0m),
            position,
            box.HeightMm,
            flow.Id,
            station.Id);
        var task = PlaceTask.Create(
            Guid.NewGuid(), flow.Id, PalletRoute.Upper, "Robot1", station.Id, PalletRouteDomain.Upper,
            position, coordinates.PrePlaceCoord, coordinates.TargetCoord, pickTask.SuctionCups, Now,
            station.Id, cycle.Recipe.LayerCount, cycle.Recipe.TotalBoxes, cycle.Id);
        task.MarkSubmitted(1, Now);
        inspection.PlaceTasks[task.Id] = task;
        return task;
    }

    private static async Task SeedArrivalAsync(M3MemoryInspectionRepository repo, string barcode, Guid cycleId)
    {
        // 本轮实测尺寸必须与本箱已绑定包装规格一致，否则按设计停在派发前。
        var box = repo.Flows.TryGetValue(barcode, out var seeded) && seeded.BoxDimensions is { } dims
            ? dims
            : BoxDimensions.TryCreate(600m, 400m, 300m)!;
        var cycle = ConveyorArrivalCycle.RecordDataReady(
            Guid.NewGuid(), "PLC-01", "Station3028.PickRequest", "3028", PalletRoute.Upper, cycleId,
            barcode, 12m, 11m, box.LengthMm, box.WidthMm, box.HeightMm, null, Now);
        await repo.UpsertArrivalDataAsync(cycle, CancellationToken.None);
    }

    /// <summary>已按定位面确认的 A 区抓取位标定。</summary>
    private static M3PickCalibrationRepository LocatingFrameCalibrations() => new();

    private sealed class M3PickCalibrationRepository : IPalletStationCalibrationRepository
    {
        private readonly PalletStationCalibration _upper = PalletStationCalibration.CreatePickBaseline(
            PalletRoute.Upper,
            new PickBaseline(1000m, 2000m, 850m, 0m, PickFrameKind.LocatingFaces, 0m, 90m, 0m),
            "engineer",
            Now);

        public ValueTask<PalletStationCalibration?> FindByIdAsync(Guid id, CancellationToken cancellationToken) =>
            ValueTask.FromResult<PalletStationCalibration?>(null);

        public ValueTask<PalletStationCalibration?> GetByStationAsync(string stationId, CancellationToken cancellationToken) =>
            // 命令 5 派发前必须能算出目标箱位与目标坐标，因此目标工位需要有效的托盘原点标定。
            ValueTask.FromResult<PalletStationCalibration?>(
                stationId.StartsWith("A", StringComparison.OrdinalIgnoreCase)
                    ? PalletStationCalibration.CreateStation(
                        stationId, new StationOrigin(0m, 0m, 300m, 0m), "engineer", Now)
                    : null);

        public ValueTask<PalletStationCalibration?> GetPickBaselineAsync(PalletRoute area, CancellationToken cancellationToken) =>
            ValueTask.FromResult(area == PalletRoute.Upper ? _upper : null);

        public ValueTask<PalletStationCalibration?> GetPickBaselineAsync(string area, CancellationToken cancellationToken) =>
            ValueTask.FromResult<PalletStationCalibration?>(null);

        public ValueTask<IReadOnlyList<PalletStationCalibration>> ReadAllAsync(CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlyList<PalletStationCalibration>>([_upper]);

        public ValueTask<IReadOnlyList<PalletStationCalibration>> ReadByAreaAsync(PalletRoute area, CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlyList<PalletStationCalibration>>(area == PalletRoute.Upper ? [_upper] : []);

        public ValueTask<IReadOnlyList<PalletStationCalibration>> ReadByAreaAsync(string area, CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlyList<PalletStationCalibration>>([]);

        public ValueTask SaveAsync(PalletStationCalibration calibration, long? expectedVersion, CancellationToken cancellationToken) =>
            ValueTask.CompletedTask;
    }

    #endregion

    #region Test Fixture Helpers

    private static InspectionProcessSignalCommandExecutor CreateSignalExecutor(
        IInspectionRepository inspectionRepo,
        IProductionRepository? productionRepo = null,
        ForkliftOfflineSafetyService? forkliftService = null,
        IPalletStationCalibrationRepository? calibrationRepository = null,
        PalletizerWorkAreaOptions? upperWorkArea = null,
        bool workAreaConfigured = true,
        IRecoveryRepository? recovery = null)
    {
        var runtimeOptions = Options.Create(new InspectionRuntimeOptions
        {
            PlcDeviceId = "PLC-01",
            ScaleDeviceId = "SCALE-01",
            CameraDeviceId = "CAM-01",
            UpperPalletizerWorkArea = workAreaConfigured ? upperWorkArea ?? PalletizerWorkAreaFixture.Area() : null,
        });
        var weightPolicyOptions = Options.Create(new InspectionWeightPolicyOptions
        {
            PolicyVersion = "V1",
            TolerancePercent = 5.0m
        });
        var routingPolicyOptions = Options.Create(new InspectionRoutingPolicyOptions
        {
            PolicyVersion = "V1",
            Priority = "Upper"
        });

        return new InspectionProcessSignalCommandExecutor(
            inspectionRepo,
            productionRepo ?? new M3MemoryProductionRepository(),
            new ConfiguredWeightJudgmentPolicyProvider(weightPolicyOptions),
            new ConfiguredRoutingPolicyProvider(routingPolicyOptions),
            runtimeOptions,
            new M3TestVersionClock(),
            TimeProvider.System,
            calibrationRepository,
            forkliftSafetyService: forkliftService,
            recoveryRepository: recovery);
    }

    private static ProductionCommand CreateCommand(InspectionSignalIntent intent) =>
        ProductionCommand.Create(
            Guid.NewGuid(),
            CommandTypes.InspectionProcessSignal,
            JsonSerializer.Serialize(intent, JsonOptions),
            "hash",
            "operator",
            "corr-1",
            null,
            null,
            Now);

    private static RecoveryCase OpenRecoveryCase(M3MemoryRecoveryRepository repo, string barcode)
    {
        var recoveryCase = RecoveryCase.Open(
            Guid.NewGuid(),
            RecoveryTargetKind.BarcodeLabel,
            barcode,
            barcode,
            RecoveryReason.HeldByRobotStalled,
            "恢复放行验证",
            Now);
        repo.CreatedCases.Add(recoveryCase);
        return recoveryCase;
    }

    private static ProductionCommand CreateRecoveryCommand(RecoveryCase recoveryCase, RecoveryVerdict verdict) =>
        ProductionCommand.Create(
            Guid.NewGuid(),
            CommandTypes.RecoveryResolveTask,
            JsonSerializer.Serialize(
                new RecoveryResolveTaskIntent(recoveryCase.Id, verdict.ToString()), JsonOptions),
            "hash",
            "operator",
            "corr-recovery",
            null,
            null,
            Now);

    private static RecoveryResolveTaskCommandExecutor CreateRecoveryExecutor(
        M3MemoryRecoveryRepository recoveryRepo,
        M3MemoryInspectionRepository inspectionRepo,
        M3MemoryProductionRepository productionRepo,
        IPalletStationCalibrationRepository? calibrations = null) =>
        new(recoveryRepo,
            inspectionRepo,
            productionRepo,
            new M3TestVersionClock(),
            TimeProvider.System,
            calibrations: calibrations ?? CalibrationsFor("A101", "A102", "B101", "B102"),
            runtimeOptions: PalletizerWorkAreaFixture.OptionsForBothAreas());

    private static RecipeVersion CreatePublishedRecipe(string code = "RCP-PUB-01")
    {
        var finishedId = Guid.NewGuid();
        var packagingId = Guid.NewGuid();
        var definition = new RecipeDefinition(
            code, "Published Recipe", finishedId, packagingId, 10m,
            [new LayerPattern("A", [
                new BoxPlacement(Guid.NewGuid(), 1, 475, 600, BoxRotation.Deg0, "Front"),
                new BoxPlacement(Guid.NewGuid(), 2, 925, 600, BoxRotation.Deg0, "Front")])],
            new LayerRule(LayerRuleKind.SinglePatternRepeat, "A", null, 1));
        var dependencies = new RecipeDependencySnapshot(
            new MaterialRevisionSnapshot(finishedId, 1, "FG-01", "Finished", "FinishedGoods", "Active"),
            new PackagingMaterialRevisionSnapshot(packagingId, 1, "PKG-01", "Carton", "Packaging", "Active", 400, 300, 250, true),
            new CapabilityRevisionSnapshot(Guid.NewGuid(), 1, 1, "AxisLocked", 1, 1000, 1, 1000, 1, 1000));
        var constraints = new RecipeSiteConstraints(
            "gripper-rules/1", ["Front"], 0.5m, 500m,
            new PalletSpecificationSnapshot("pallet/1", 1400, 1200, 3000, 2000), 0m);
        var compilation = RecipeCompiler.Compile(definition, dependencies, constraints, RecipeGeometry.RuleSetVersion);
        var recipe = RecipeVersion.CreateDraft(Guid.NewGuid(), Guid.NewGuid(), 1, definition, "engineer", Now);
        recipe.SaveDraft(definition, RecipeLifecycle.ReviewReady, Now);
        recipe.SaveDraft(definition, RecipeLifecycle.Approved, Now);
        recipe.Publish(compilation, "publisher", "verified", Now);
        return recipe;
    }

    private sealed class M3TestVersionClock : IRuntimeVersionClock
    {
        public string ServerEpoch => "epoch-m3";
        public long SnapshotVersion => 1;
        public long LastStreamSequence => 1;
        public (long SnapshotVersion, long StreamSequence) Advance() => (2, 2);
    }

    private class M3MemoryInspectionRepository : IInspectionRepository
    {
        public bool PlaceDispatchRecorded { get; set; }

        public ValueTask<bool> HasPlaceDispatchAsync(Guid taskId, CancellationToken cancellationToken) =>
            ValueTask.FromResult(PlaceDispatchRecorded);
        public ConcurrentDictionary<string, BarcodeLabel> Flows { get; } = new(StringComparer.OrdinalIgnoreCase);
        public ConcurrentDictionary<Guid, PickTask> PickTasks { get; } = new();
        public ConcurrentDictionary<Guid, PlaceTask> PlaceTasks { get; } = new();

        public virtual ValueTask<BarcodeLabel?> FindBarcodeLabelAsync(string barcode, CancellationToken cancellationToken) =>
            ValueTask.FromResult(Flows.TryGetValue(barcode, out var f) ? f : null);

        public ValueTask<long> CommitBarcodeLabelIdentityAsync(BarcodeLabel flow, long? expectedExistingVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken)
        {
            Flows[flow.Id] = flow;
            return ValueTask.FromResult(1L);
        }

        public ValueTask<InspectionRejectionCommit> TryCommitQrRejectionAsync(InspectionEvent inspectionEvent, RuntimeEventCursor cursor, CancellationToken cancellationToken) =>
            ValueTask.FromResult(new InspectionRejectionCommit(true, 1L));

        public ValueTask<InspectionRejectionCommit> TryCommitRoutingRejectionAsync(InspectionEvent inspectionEvent, RuntimeEventCursor cursor, CancellationToken cancellationToken) =>
            ValueTask.FromResult(new InspectionRejectionCommit(true, 1L));

        public ValueTask<IReadOnlyList<BarcodeLabel>> ReadInFlightBarcodeLabelsAsync(CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlyList<BarcodeLabel>>(Flows.Values.Where(f => f.IsUnfinished).ToArray());

        public PalletCycleStart? RouteCycleStart { get; private set; }

        public Action<PalletCycleStart?>? BeforeCommitRouteDecision { get; set; }

        /// <summary>模拟 S2 工位版本冲突次数：每次提交路由决策消耗一次，用于验证有界重选。</summary>
        public int RouteDecisionConflictsRemaining { get; set; }

        public int RouteDecisionAttempts { get; private set; }

        /// <summary>
        /// 版本冲突时模拟真实事务回滚：用重建的标签替换内存对象，避免执行器直接修改的对象泄漏回滚前状态。
        /// </summary>
        public Func<string, BarcodeLabel>? RebuildRoutingFlow { get; set; }

        public ValueTask<long> CommitRouteDecisionAsync(BarcodeLabel flow, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken, PalletCycleStart? cycleStart = null)
        {
            RouteDecisionAttempts++;
            BeforeCommitRouteDecision?.Invoke(cycleStart);
            if (RouteDecisionConflictsRemaining > 0)
            {
                RouteDecisionConflictsRemaining--;
                if (RebuildRoutingFlow is not null)
                {
                    Flows[flow.Id] = RebuildRoutingFlow(flow.Id);
                }
                throw new DomainRuleException("PalletStationVersionConflict", "工位已更新，请重新筛选可用托盘。");
            }
            RouteCycleStart = cycleStart;
            Flows[flow.Id] = flow;
            return ValueTask.FromResult(1L);
        }

        public ValueTask<long> TryCommitPlaceTaskAsync(PlaceTask task, BarcodeLabel flow, long expectedFlowVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken, PalletCycleStart? cycleStart = null)
        {
            // 与真实仓储一致：提交成功后放料任务进入 Submitted，等待通道准入确认后续派。
            task.MarkSubmitted(1, Now);
            PlaceTasks[task.Id] = task;
            Flows[flow.Id] = flow;
            return ValueTask.FromResult(1L);
        }

        public ValueTask<bool> TryCommitScaleRequestAsync(BarcodeLabel flow, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken) => ValueTask.FromResult(true);
        public ValueTask<long> CommitWeightResultAsync(BarcodeLabel flow, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken) => ValueTask.FromResult(1L);
        public ValueTask<InspectionRejectionCommit> TryCommitScaleRejectionAsync(InspectionEvent inspectionEvent, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<BarcodeLabel?> FindFirstBarcodeLabelInStageAsync(LinePassStage stage, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<BarcodeLabel?> FindMatchingBarcodeLabelForCompletionAsync(string? barcode, WeightVerdict? physicalVerdict, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<bool> TryCommitRoutingRequestAsync(BarcodeLabel flow, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken) => ValueTask.FromResult(true);
        public ValueTask<BarcodeLabel?> FindMatchingBarcodeLabelForRoutingCompletionAsync(string? barcode, PalletRoute? physicalRoute, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<bool> TryCommitCompletionEvidenceAsync(BarcodeLabel? flow, long? expectedVersion, InspectionEvent? inspectionEvent, RuntimeEventCursor cursor, CancellationToken cancellationToken) => ValueTask.FromResult(true);
        public ValueTask<bool> TryCommitRoutingCompletionAsync(BarcodeLabel? flow, long? expectedVersion, InspectionEvent? inspectionEvent, RuntimeEventCursor cursor, CancellationToken cancellationToken) => ValueTask.FromResult(true);
        public ValueTask<BarcodeLabelPage> ReadBarcodeLabelsAsync(BarcodeLabelQuery query, CancellationToken cancellationToken) => throw new NotImplementedException();
        /// <summary>测试可置为 true 模拟机械手仍有未完成任务。</summary>
        public bool RobotBusy { get; set; }

        public ValueTask<bool> HasUnfinishedTaskForRobotAsync(string robotId, CancellationToken cancellationToken) =>
            ValueTask.FromResult(RobotBusy);
        public ValueTask<long> TryCommitPickRequestAsync(PickTask task, BarcodeLabel flow, long expectedFlowVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken)
        {
            PickTasks[task.Id] = task;
            Flows[flow.Id] = flow;
            return ValueTask.FromResult(1L);
        }
        public ValueTask<PickTask?> FindPickTaskAsync(Guid taskId, CancellationToken cancellationToken) => ValueTask.FromResult(PickTasks.TryGetValue(taskId, out var p) ? p : null);
        public ValueTask<IReadOnlyList<PickTask>> ReadPickTasksByBarcodeAsync(string barcode, CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlyList<PickTask>>(PickTasks.Values.Where(task => task.Barcode == barcode).ToArray());
        public ValueTask<IReadOnlyList<PlaceTask>> ReadPlaceTasksByBarcodeAsync(string barcode, CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlyList<PlaceTask>>(PlaceTasks.Values.Where(task => task.Barcode == barcode).ToArray());
        public ValueTask UpdatePickTaskAsync(PickTask task, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken)
        {
            PickTasks[task.Id] = task;
            return ValueTask.CompletedTask;
        }

        /// <summary>按持箱阶段占用判断：取料任务 Done 后到放料任务提交前，纸箱仍在机械手上。</summary>
        public ValueTask<bool> HasHeldBoxForAreaAsync(PalletRoute area, CancellationToken cancellationToken) =>
            ValueTask.FromResult(Flows.Values.Any(flow => flow.Route == area &&
                flow.LineStage is LinePassStage.HeldByRobot or LinePassStage.Placing));
        public ValueTask<PlaceTask?> FindPlaceTaskAsync(Guid taskId, CancellationToken cancellationToken) => ValueTask.FromResult(PlaceTasks.TryGetValue(taskId, out var p) ? p : null);
        public ValueTask<PickTask?> FindActivePickTaskForRobotAsync(string robotId, CancellationToken cancellationToken) =>
            ValueTask.FromResult(PickTasks.Values.FirstOrDefault(task =>
                task.RobotId == robotId && task.Status is RobotTaskStatus.Submitted or RobotTaskStatus.Executing));
        public ValueTask<PlaceTask?> FindActivePlaceTaskForRobotAsync(string robotId, CancellationToken cancellationToken) =>
            ValueTask.FromResult(PlaceTasks.Values.FirstOrDefault(task => task.RobotId == robotId &&
                task.Status is RobotTaskStatus.Submitted or RobotTaskStatus.Executing or RobotTaskStatus.Unknown));
        public ValueTask UpdatePlaceTaskAsync(PlaceTask task, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<bool> TryCommitPlaceDoneAsync(PlaceTask task, long expectedTaskVersion, PalletStation station, long expectedStationVersion, BarcodeLabel flow, long expectedFlowVersion, RuntimeEventCursor cursor, RuntimeEventCursor stationCursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<bool> TryCommitPickFailureAsync(PickTask task, long expectedTaskVersion, BarcodeLabel flow, long expectedFlowVersion, string failureReason, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();

        /// <summary>确认仍在抓取位：任务终态、标签回退与到位周期重新等待取料同事务提交（内存替身等价写入）。</summary>
        public ValueTask<bool> TryCommitPickFailureAsync(
            PickTask task,
            long expectedTaskVersion,
            BarcodeLabel flow,
            long expectedFlowVersion,
            string failureReason,
            RuntimeEventCursor cursor,
            ConveyorArrivalCycle? arrival,
            long? expectedArrivalVersion,
            CancellationToken cancellationToken)
        {
            PickTasks[task.Id] = task;
            Flows[flow.Id] = flow;
            if (arrival is not null)
            {
                ArrivalCycles[(arrival.StationPoint, arrival.CycleId)] = arrival;
            }
            return ValueTask.FromResult(true);
        }
        public ValueTask<bool> TryCommitPlaceFailureAsync(PlaceTask task, long expectedTaskVersion, BarcodeLabel flow, long expectedFlowVersion, string failureReason, RuntimeEventCursor cursor, CancellationToken cancellationToken) =>
            ValueTask.FromResult(PlaceTasks.ContainsKey(task.Id));
        public ValueTask<bool> TryCommitPlaceTaskAbandonmentAsync(
            PlaceTask task,
            long expectedTaskVersion,
            BarcodeLabel flow,
            long expectedFlowVersion,
            RuntimeEventCursor cursor,
            CancellationToken cancellationToken)
        {
            PlaceTasks[task.Id] = task;
            Flows[flow.Id] = flow;
            return ValueTask.FromResult(true);
        }
        public ValueTask<bool> MarkRobotTaskUnknownAsync(Guid taskId, bool isPickTask, string reason, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<BarcodeLabel> UpdateBarcodeLabelSimpleAsync(BarcodeLabel flow, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken) => ValueTask.FromResult(flow);

        // 抓取位到位周期：DataReady 与 PickRequest 按同工位、同周期汇合。
        public ConcurrentDictionary<(string Point, Guid CycleId), ConveyorArrivalCycle> ArrivalCycles { get; } = [];

        public ValueTask<ConveyorArrivalCycle?> FindArrivalCycleAsync(string stationPoint, Guid cycleId, CancellationToken cancellationToken) =>
            ValueTask.FromResult(ArrivalCycles.TryGetValue((stationPoint, cycleId), out var cycle) ? cycle : null);

        public ValueTask<ConveyorArrivalCycle> UpsertArrivalDataAsync(ConveyorArrivalCycle cycle, CancellationToken cancellationToken)
        {
            var key = (cycle.StationPoint, cycle.CycleId);
            if (ArrivalCycles.TryGetValue(key, out var existing))
            {
                return ValueTask.FromResult(existing);
            }
            ArrivalCycles[key] = cycle;
            return ValueTask.FromResult(cycle);
        }

        public ValueTask UpdateArrivalCycleAsync(ConveyorArrivalCycle cycle, long expectedVersion, CancellationToken cancellationToken)
        {
            ArrivalCycles[(cycle.StationPoint, cycle.CycleId)] = cycle;
            return ValueTask.CompletedTask;
        }

        public ValueTask<ConveyorArrivalCycle?> FindOpenArrivalCycleAsync(string stationPoint, CancellationToken cancellationToken)
        {
            var key = ArrivalPointKeys.For(stationPoint);
            return ValueTask.FromResult(ArrivalCycles.Values
                .Where(cycle => cycle.StationPoint == key &&
                    cycle.Status is not (ArrivalCycleStatus.Closed or ArrivalCycleStatus.Blocked))
                .OrderByDescending(cycle => cycle.UpdatedAt)
                .FirstOrDefault());
        }

        public ValueTask<bool> TryMarkPickChannelReleasedAsync(
            ConveyorArrivalCycle cycle, long expectedVersion, CancellationToken cancellationToken)
        {
            ArrivalCycles[(cycle.StationPoint, cycle.CycleId)] = cycle;
            return ValueTask.FromResult(true);
        }
    }

    private sealed class FaultyInspectionRepository : M3MemoryInspectionRepository
    {
        public override ValueTask<BarcodeLabel?> FindBarcodeLabelAsync(string barcode, CancellationToken cancellationToken)
        {
            throw new InvalidOperationException("Simulated SQLite database connection drop");
        }
    }

    private sealed class M3MemoryProductionRepository : IProductionRepository
    {
        public ValueTask<PalletCyclePage> ReadCompletedPalletCyclesAsync(int page, int pageSize, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask RegisterPalletStationAsync(PalletStation station, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ConcurrentDictionary<string, PalletStation> Stations { get; } = new(StringComparer.OrdinalIgnoreCase);

        public PalletStation SeedActiveUpperStation(BarcodeLabel flow, string stationId = "A101")
        {
            var station = PalletStation.Create(stationId, UpperStationConfig(stationId), Now);
            station.SetPalletPresence(true, Now, station.StateVersion);
            station.StartCycle(Guid.NewGuid(), flow.Recipe!,
                new PalletCycleMaterial(null, flow.FinishedMaterialCode!, flow.FinishedMaterialName), "tester", Now, station.StateVersion);
            Stations[station.Id] = station;
            return station;
        }

        /// <summary>预置一个空托盘在位、可被 S2 自动调度选中并当场开单的空工位。</summary>
        public PalletStation SeedEmptyUpperStation(string stationId = "A101")
        {
            var station = PalletStation.Create(stationId, UpperStationConfig(stationId), Now);
            station.SetPalletPresence(true, Now, station.StateVersion);
            Stations[station.Id] = station;
            return station;
        }

        private static PalletStationConfiguration UpperStationConfig(string id)
        {
            var index = Domec.DPS.Runtime.Devices.PalletStationIndexMap.GetIndex(id);
            return new(PalletRouteDomain.Upper, "A", index, index, true, PalletDispatchMode.Auto, null, Guid.NewGuid());
        }

        public ValueTask<PalletStation?> FindPalletStationAsync(string palletStationId, CancellationToken cancellationToken) =>
            ValueTask.FromResult(Stations.TryGetValue(palletStationId, out var s) ? s : null);
        public ValueTask<IReadOnlyList<PalletStation>> ReadPalletStationsAsync(CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlyList<PalletStation>>(Stations.Values.ToArray());
        public ValueTask<PalletCycle?> FindPalletCycleAsync(Guid palletCycleId, CancellationToken cancellationToken) => ValueTask.FromResult<PalletCycle?>(null);
        public ValueTask StartPalletCycleAsync(PalletStation station, long expectedStateVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken)
        {
            // 空工位开单后必须能在仓储中读回，供取料前规划与持箱校验使用。
            Stations[station.Id] = station;
            return ValueTask.CompletedTask;
        }
        public ValueTask UpdatePalletStationAsync(PalletStation station, long expectedStateVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
    }

    private sealed class M3MemoryRecoveryRepository : IRecoveryRepository
    {
        public List<RecoveryCase> CreatedCases { get; } = [];

        public ValueTask<IReadOnlyList<PickTask>> ReadActivePickTasksAsync(CancellationToken cancellationToken) => ValueTask.FromResult<IReadOnlyList<PickTask>>([]);
        public ValueTask<IReadOnlyList<PlaceTask>> ReadActivePlaceTasksAsync(CancellationToken cancellationToken) => ValueTask.FromResult<IReadOnlyList<PlaceTask>>([]);
        public ValueTask<IReadOnlyList<PickTask>> ReadUnknownPickTasksAsync(CancellationToken cancellationToken) => ValueTask.FromResult<IReadOnlyList<PickTask>>([]);
        public ValueTask<IReadOnlyList<PlaceTask>> ReadUnknownPlaceTasksAsync(CancellationToken cancellationToken) => ValueTask.FromResult<IReadOnlyList<PlaceTask>>([]);
        public ValueTask<IReadOnlyList<BarcodeLabel>> ReadStalledBarcodeLabelsAsync(CancellationToken cancellationToken) => ValueTask.FromResult<IReadOnlyList<BarcodeLabel>>([]);
        public ValueTask<RecoveryCase?> FindCaseAsync(Guid caseId, CancellationToken cancellationToken) =>
            ValueTask.FromResult(CreatedCases.FirstOrDefault(c => c.Id == caseId));
        public ValueTask<RecoveryCase?> FindOpenCaseForTargetAsync(RecoveryTargetKind targetKind, string targetId, RecoveryReason reason, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<RecoveryCase?> FindOpenCaseForTargetAsync(RecoveryTargetKind targetKind, string targetId, CancellationToken cancellationToken) =>
            ValueTask.FromResult(CreatedCases.FirstOrDefault(item => item.TargetKind == targetKind &&
                item.TargetId == targetId && item.Status == RecoveryCaseStatus.Open));
        public ValueTask<IReadOnlyList<RecoveryCase>> ReadOpenCasesAsync(CancellationToken cancellationToken) => ValueTask.FromResult<IReadOnlyList<RecoveryCase>>(CreatedCases.Where(c => c.Status == RecoveryCaseStatus.Open).ToArray());
        public ValueTask<RecoveryCasePage> ReadCasesAsync(RecoveryCaseQuery query, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask CreateCaseAsync(RecoveryCase recoveryCase, RuntimeEventCursor cursor, CancellationToken cancellationToken)
        {
            CreatedCases.Add(recoveryCase);
            return ValueTask.CompletedTask;
        }
        public ValueTask UpdateCaseAsync(RecoveryCase recoveryCase, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken)
        {
            var idx = CreatedCases.FindIndex(c => c.Id == recoveryCase.Id);
            if (idx >= 0) CreatedCases[idx] = recoveryCase;
            return ValueTask.CompletedTask;
        }
    }

    #endregion

    /// <summary>
    /// 手工装配的真实命令链路：ProductionCoordinator + CommandExecutionWorker + 命令日志 + 副作用暂存。
    /// 用于端到端验证恢复续派命令身份不会被历史命令幂等去重。
    /// </summary>
    private sealed class CoordinatorHarness : IAsyncDisposable
    {
        private readonly ProductionCoordinator _coordinator;
        private readonly CommandExecutionWorker _worker;

        private CoordinatorHarness(
            ProductionCoordinator coordinator,
            CommandExecutionWorker worker,
            RecordingSideEffectStore sideEffects)
        {
            _coordinator = coordinator;
            _worker = worker;
            SideEffects = sideEffects;
        }

        public IProductionCoordinator Coordinator => _coordinator;

        public RecordingSideEffectStore SideEffects { get; }

        public static async Task<CoordinatorHarness> CreateAsync(
            IInspectionRepository inspection,
            IProductionRepository production,
            IRecoveryRepository recovery,
            IPalletStationCalibrationRepository calibrations)
        {
            var options = Options.Create(new RuntimeOptions
            {
                ProductionQueueCapacity = 32,
                ExecutionQueueCapacity = 8,
                OutboxBatchSize = 64,
                OutboxPollIntervalMilliseconds = 10,
                OutboxHealthStaleAfterMilliseconds = 1000,
            });
            var store = new TestCommandStore();
            var sideEffects = new RecordingSideEffectStore();
            var queue = new CommandExecutionQueue(options);
            var signalExecutor = CreateSignalExecutor(
                inspection, production, calibrationRepository: calibrations);
            var recoveryExecutor = new RecoveryResolveTaskCommandExecutor(
                recovery,
                inspection,
                production,
                new M3TestVersionClock(),
                TimeProvider.System,
                calibrations: calibrations,
                runtimeOptions: PalletizerWorkAreaFixture.OptionsForBothAreas());
            var catalog = new CommandExecutorCatalog(new ICommandExecutor[] { signalExecutor, recoveryExecutor });
            var gate = new RuntimeConsistencyGate();
            var coordinator = new ProductionCoordinator(
                options,
                queue,
                catalog,
                store,
                sideEffects,
                gate,
                new M3TestVersionClock(),
                TimeProvider.System,
                NullLogger<ProductionCoordinator>.Instance);
            var worker = new CommandExecutionWorker(
                queue, store, catalog, coordinator, NullLogger<CommandExecutionWorker>.Instance);
            await coordinator.StartAsync(CancellationToken.None);
            await worker.StartAsync(CancellationToken.None);
            return new CoordinatorHarness(coordinator, worker, sideEffects);
        }

        public async ValueTask DisposeAsync()
        {
            await _worker.StopAsync(CancellationToken.None);
            await _coordinator.StopAsync(CancellationToken.None);
            _worker.Dispose();
            _coordinator.Dispose();
        }
    }

    private sealed class RecordingSideEffectStore : IProductionSideEffectStore
    {
        public ConcurrentQueue<ProductionSideEffectPlan> Staged { get; } = new();

        public ValueTask<SideEffectStageResult> StageAsync(
            ProductionCommand command,
            ProductionSideEffectPlan plan,
            RuntimeEventCursor cursor,
            CancellationToken cancellationToken)
        {
            Staged.Enqueue(plan);
            return ValueTask.FromResult(new SideEffectStageResult(SideEffectStageKind.Created, plan.SideEffect.EffectId));
        }

        public ValueTask<DeviceSideEffectDispatch?> TryClaimPendingAsync(
            string serverEpoch, DateTimeOffset now, CancellationToken cancellationToken) =>
            ValueTask.FromResult<DeviceSideEffectDispatch?>(null);

        public ValueTask<SideEffectCompletion> CompleteAsync(
            ProductionCommand command,
            SideEffectDispatchResult result,
            RuntimeEventCursor cursor,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public ValueTask<IReadOnlyList<DeviceSideEffectDispatch>> GetIncompleteDispatchesAsync(
            int batchSize, CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlyList<DeviceSideEffectDispatch>>([]);
    }

    private sealed class TestCommandStore : ICommandStore
    {
        private readonly ConcurrentDictionary<Guid, ProductionCommand> _commands = new();

        public ValueTask<CommandAcceptance> AcceptAsync(
            ProductionCommand command, RuntimeEventCursor cursor, CancellationToken cancellationToken)
        {
            if (_commands.TryGetValue(command.Id, out var existing))
            {
                var kind = existing.MatchesRequest(
                    command.CommandType,
                    command.PayloadHash,
                    command.ActorUserId,
                    command.ExpectedVersion,
                    command.Reason)
                    ? CommandAcceptanceKind.Duplicate
                    : CommandAcceptanceKind.Conflict;
                return ValueTask.FromResult(new CommandAcceptance(kind, existing));
            }
            _commands[command.Id] = command;
            return ValueTask.FromResult(new CommandAcceptance(CommandAcceptanceKind.Created, command));
        }

        public ValueTask UpdateAsync(
            ProductionCommand command, string eventType, RuntimeEventCursor cursor, CancellationToken cancellationToken)
        {
            _commands[command.Id] = command;
            return ValueTask.CompletedTask;
        }

        public ValueTask<ProductionCommand?> FindAsync(Guid commandId, CancellationToken cancellationToken)
        {
            _commands.TryGetValue(commandId, out var command);
            return ValueTask.FromResult(command);
        }

        public ValueTask<ActiveCommandPage> GetActiveAsync(int limit, CancellationToken cancellationToken)
        {
            var all = _commands.Values.ToArray();
            return ValueTask.FromResult(new ActiveCommandPage(all.Take(limit).ToArray(), all.Length));
        }

        public ValueTask<IReadOnlyList<ProductionCommand>> GetRecoveryCandidatesAsync(
            int batchSize, CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlyList<ProductionCommand>>([]);
    }

    private static CommandSubmission CreateSignalSubmission(InspectionSignalIntent intent) =>
        new(InspectionSignalIdentity.CommandId("system:inspection", intent),
            CommandTypes.InspectionProcessSignal,
            null,
            null,
            DateTimeOffset.UtcNow,
            JsonSerializer.Serialize(intent, JsonOptions),
            "system:inspection",
            Guid.NewGuid().ToString("N"));

    private static CommandSubmission CreateRecoverySubmission(Guid commandId, RecoveryCase recoveryCase) =>
        new(commandId,
            CommandTypes.RecoveryResolveTask,
            null,
            null,
            DateTimeOffset.UtcNow,
            JsonSerializer.Serialize(
                new RecoveryResolveTaskIntent(
                    recoveryCase.Id, RecoveryVerdict.ConfirmedHeldByRobot.ToString()), JsonOptions),
            "operator",
            Guid.NewGuid().ToString("N"));

    private static async Task<Guid> SubmitSignalAsync(
        IProductionCoordinator coordinator, InspectionSignalIntent intent)
    {
        var receipt = await coordinator
            .SubmitAsync(CreateSignalSubmission(intent), CancellationToken.None)
            .ConfigureAwait(false);
        return receipt.CommandId;
    }

    private static async Task<ProductionCommand> WaitForCommandAsync(
        IProductionCoordinator coordinator, Guid commandId, Func<ProductionCommand, bool> predicate)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        while (true)
        {
            var command = await coordinator.FindAsync(commandId, CancellationToken.None).ConfigureAwait(false);
            if (command is not null && predicate(command))
            {
                return command;
            }
            await Task.Delay(10, timeout.Token).ConfigureAwait(false);
        }
    }

    private static async Task WaitForStagedAsync(
        RecordingSideEffectStore store, Func<ProductionSideEffectPlan, bool> predicate)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        while (true)
        {
            if (store.Staged.Any(predicate))
            {
                return;
            }
            await Task.Delay(10, timeout.Token).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// 恢复放料派发要求目标工位已有托盘原点标定，否则按设计 fail-closed。
    /// 该替身为参与重规划决策的工位提供有效标定。
    /// </summary>
    private static M3CalibrationRepository CalibrationsFor(params string[] stationIds)
    {
        var repository = new M3CalibrationRepository();
        foreach (var stationId in stationIds)
        {
            repository.Stations[stationId] = PalletStationCalibration.CreateStation(
                stationId, new StationOrigin(1000m, 2000m, 300m, 0m), "tester", Now);
        }
        return repository;
    }

    private sealed class M3CalibrationRepository : IPalletStationCalibrationRepository
    {
        public Dictionary<string, PalletStationCalibration> Stations { get; } = new(StringComparer.OrdinalIgnoreCase);

        public ValueTask<PalletStationCalibration?> FindByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(Stations.Values.FirstOrDefault(s => s.Id == id));

        public ValueTask<PalletStationCalibration?> GetByStationAsync(string stationId, CancellationToken cancellationToken = default)
        {
            Stations.TryGetValue(stationId, out var calibration);
            return ValueTask.FromResult(calibration);
        }

        public ValueTask<PalletStationCalibration?> GetPickBaselineAsync(PalletRoute area, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<PalletStationCalibration?>(null);

        public ValueTask<PalletStationCalibration?> GetPickBaselineAsync(string area, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<PalletStationCalibration?>(null);

        public ValueTask<IReadOnlyList<PalletStationCalibration>> ReadAllAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<PalletStationCalibration>>(Stations.Values.ToList());

        public ValueTask<IReadOnlyList<PalletStationCalibration>> ReadByAreaAsync(PalletRoute area, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<PalletStationCalibration>>(
                Stations.Values.Where(s => s.Area == area).ToList());

        public ValueTask<IReadOnlyList<PalletStationCalibration>> ReadByAreaAsync(string area, CancellationToken cancellationToken = default) =>
            ReadByAreaAsync(area.Equals("A", StringComparison.OrdinalIgnoreCase) ? PalletRoute.Upper : PalletRoute.Lower, cancellationToken);

        public ValueTask SaveAsync(PalletStationCalibration calibration, long? expectedVersion, CancellationToken cancellationToken = default)
        {
            Stations[calibration.TargetId] = calibration;
            return ValueTask.CompletedTask;
        }
    }

    private static PalletStationConfiguration TestStationConfig(string id)
    {
        var index = Domec.DPS.Runtime.Devices.PalletStationIndexMap.GetIndex(id);
        return new(index <= 10 ? PalletRouteDomain.Upper : PalletRouteDomain.Lower, id[..1], index, index,
            true, PalletDispatchMode.Auto, null);
    }
}
