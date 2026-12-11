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

    [Fact]
    public async Task RoutingDecision_OnEmptyStation_OpensPalletCycleAtS2()
    {
        // S2 定托：选中空工位时必须当场开单，使工位号与托盘周期在分流时即成对存在；
        // 否则换托发生在取料前无法被识别，容量预占也无处挂靠。
        var inspectionRepo = new M3MemoryInspectionRepository();
        var productionRepo = new M3MemoryProductionRepository();
        // 空工位须绑定托盘才能被自动调度选中（与现场台账一致）。
        var empty = PalletStation.Create(
            "A101",
            new PalletStationConfiguration(PalletRouteDomain.Upper, "A", 1, 1, true, PalletDispatchMode.Auto, null, Guid.NewGuid()),
            Now);
        empty.SetPalletPresence(true, Now, empty.StateVersion);
        productionRepo.Stations[empty.Id] = empty;

        var recipe = CreatePublishedRecipe();
        var snapshot = RecipeProductionSnapshot.Capture(recipe);
        var flow = BarcodeLabel.CreateFromScan("BOX-S2-OPEN", snapshot, Now);
        flow.BeginWeighing(Now);
        flow.ApplyWeightResult(
            new WeightJudgmentOutcome.Judged(WeightVerdict.Continue, 0, 0, "OK"),
            10m, "kg", DeviceQuality.Good, DeviceFreshness.Fresh, true, Now, "P1", Now);
        flow.CompleteFromEvidence(WeightVerdict.Continue, 301, Now);
        flow.BeginRouting(Now);
        inspectionRepo.Flows[flow.Id] = flow;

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
        Assert.Equal("A101", routed.ReservedPalletStationId);
        Assert.NotNull(routed.ReservedPalletCycleId);
        Assert.NotNull(empty.CurrentCycle);
        Assert.Equal(empty.CurrentCycle!.Id, routed.ReservedPalletCycleId);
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
            calibrations: CalibrationsFor("B101", "B102"));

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

        // 实证：B101 配方不匹配被跳过，成功选定配方匹配的 B102 并生成 PlaceTask，命令进入 Executing 且案例结案
        Assert.Equal(ProductionCommandStatus.Executing, result.FinalState);
        Assert.NotNull(result.SideEffectPlan);
        Assert.Equal("PalletizerRobot.V1:Operation.WritePlaceTask", result.SideEffectPlan.SideEffect.OperationKey);
        Assert.Single(inspectionRepo.PlaceTasks);
        var createdTask = inspectionRepo.PlaceTasks.Values.First();
        Assert.Equal(flow.Id, createdTask.Barcode);
        Assert.Equal("B102", createdTask.PalletStationId);
        Assert.Equal(PalletRoute.Lower, createdTask.Area);
        Assert.Equal(RecoveryCaseStatus.Resolved, recoveryCase.Status);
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
        productionRepo.SeedEmptyUpperStation();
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
        productionRepo.SeedEmptyUpperStation();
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
        Assert.Single(inspectionRepo.PickTasks);

        // 同轮重复高电平 / 重订阅：不得再建第二个取料任务。
        await executor.ExecuteAsync(request, CancellationToken.None);
        Assert.Single(inspectionRepo.PickTasks);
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
    private static BarcodeLabel SeedRoutedUpperFlow(M3MemoryInspectionRepository repo, string barcode)
    {
        var recipe = CreatePublishedRecipe("RCP-PICK-" + barcode);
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
        IPalletStationCalibrationRepository? calibrationRepository = null)
    {
        var runtimeOptions = Options.Create(new InspectionRuntimeOptions
        {
            PlcDeviceId = "PLC-01",
            ScaleDeviceId = "SCALE-01",
            CameraDeviceId = "CAM-01"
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
            forkliftSafetyService: forkliftService);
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

        public ValueTask<long> CommitRouteDecisionAsync(BarcodeLabel flow, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken)
        {
            Flows[flow.Id] = flow;
            return ValueTask.FromResult(1L);
        }

        public ValueTask<long> TryCommitPlaceTaskAsync(PlaceTask task, BarcodeLabel flow, long expectedFlowVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken, PlaceTaskCycleStart? cycleStart = null)
        {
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
        public ValueTask<IReadOnlyList<PickTask>> ReadPickTasksByBarcodeAsync(string barcode, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<IReadOnlyList<PlaceTask>> ReadPlaceTasksByBarcodeAsync(string barcode, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask UpdatePickTaskAsync(PickTask task, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<PlaceTask?> FindPlaceTaskAsync(Guid taskId, CancellationToken cancellationToken) => ValueTask.FromResult(PlaceTasks.TryGetValue(taskId, out var p) ? p : null);
        public ValueTask<PickTask?> FindActivePickTaskForRobotAsync(string robotId, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<PlaceTask?> FindActivePlaceTaskForRobotAsync(string robotId, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask UpdatePlaceTaskAsync(PlaceTask task, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<bool> TryCommitPlaceDoneAsync(PlaceTask task, long expectedTaskVersion, PalletStation station, long expectedStationVersion, BarcodeLabel flow, long expectedFlowVersion, RuntimeEventCursor cursor, RuntimeEventCursor stationCursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<bool> TryCommitPickFailureAsync(PickTask task, long expectedTaskVersion, BarcodeLabel flow, long expectedFlowVersion, string failureReason, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<bool> TryCommitPlaceFailureAsync(PlaceTask task, long expectedTaskVersion, BarcodeLabel flow, long expectedFlowVersion, string failureReason, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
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

        /// <summary>预置一个可接箱的空托盘工位，供「取料派发前必须能算出目标箱位」的用例使用。</summary>
        public void SeedEmptyUpperStation(string stationId = "A101")
        {
            var station = PalletStation.Create(stationId, UpperStationConfig(stationId), Now);
            station.SetPalletPresence(true, Now, station.StateVersion);
            Stations[station.Id] = station;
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
        public ValueTask<RecoveryCase?> FindOpenCaseForTargetAsync(RecoveryTargetKind targetKind, string targetId, CancellationToken cancellationToken) => throw new NotImplementedException();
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
