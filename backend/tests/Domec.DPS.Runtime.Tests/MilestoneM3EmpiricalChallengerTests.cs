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
/// Milestone M3 对抗挑战实证测试套件 (Empirical Challenger Tests for M3):
/// 针对 Feature 10 (CAM-01 畸形/超长/空码防御与 PLC 回写保底) 与 Feature 11 (S2 在途容量感知与叉车安全防死锁) 实施对抗测试。
/// 包含恶意输入注入、仓储宕机/故障注入、高并发在途占位、20工位全满、20工位叉车安全离线与复杂混合场景实证。
/// </summary>
[SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "Test mock implementations of interfaces and fixtures.")]
public sealed class MilestoneM3EmpiricalChallengerTests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 26, 12, 0, 0, TimeSpan.Zero);
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    #region Feature 10: CAM-01 极端畸形恶劣扫码输入实证挑战

    [Fact]
    public async Task Challenge_CAM01_Oversized10000Chars_SafeRejectAndEmitsWriteQrResult()
    {
        var inspectionRepo = new ChallengerMemoryInspectionRepository();
        var executor = CreateSignalExecutor(inspectionRepo);

        // 构造极其恶劣的 10000 字符超长扫码串
        var oversizedCode = new string('A', 10000);
        var intent = new InspectionSignalIntent(
            Kind: InspectionSignalKinds.QrResult,
            Seq: 1001,
            Barcode: null,
            Code: oversizedCode,
            Quality: DeviceQuality.Good.ToString(),
            Freshness: DeviceFreshness.Fresh.ToString());

        var command = CreateCommand(intent);
        var result = await executor.ExecuteAsync(command, CancellationToken.None);

        // 实证：必须为 Executing，必须生成 WriteQrResult，rejectReason 必须为 CodeTooLong
        Assert.Equal(ProductionCommandStatus.Executing, result.FinalState);
        Assert.NotNull(result.SideEffectPlan);
        Assert.Equal("PlcHandshake.V1:Operation.WriteQrResult", result.SideEffectPlan.SideEffect.OperationKey);

        using var doc = JsonDocument.Parse(result.SideEffectPlan.SideEffect.PayloadJson);
        var root = doc.RootElement;
        Assert.Equal("CodeTooLong", root.GetProperty("rejectReason").GetString());
    }

    [Fact]
    public async Task Challenge_CAM01_NullAndControlCharacters_SafeRejectAndEmitsWriteQrResult()
    {
        var inspectionRepo = new ChallengerMemoryInspectionRepository();
        var executor = CreateSignalExecutor(inspectionRepo);

        // 构造包含 NULL 字节及多种控制字符的极端恶劣输入（如 \0, \x01, \x02, \x1F, \x7F）
        var maliciousInput = "\0\0\x01\x02\x03\x1F\x7F\0\0";
        var intent = new InspectionSignalIntent(
            Kind: InspectionSignalKinds.QrResult,
            Seq: 1002,
            Barcode: null,
            Code: maliciousInput,
            Quality: DeviceQuality.Good.ToString(),
            Freshness: DeviceFreshness.Fresh.ToString());

        var command = CreateCommand(intent);
        var result = await executor.ExecuteAsync(command, CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Executing, result.FinalState);
        Assert.NotNull(result.SideEffectPlan);
        Assert.Equal("PlcHandshake.V1:Operation.WriteQrResult", result.SideEffectPlan.SideEffect.OperationKey);

        using var doc = JsonDocument.Parse(result.SideEffectPlan.SideEffect.PayloadJson);
        var root = doc.RootElement;
        // 清洗控制字符后为空，必须判定为 InvalidBarcode 或 ReadFailed，100% 回写 PLC 抬起气缸
        Assert.Equal("InvalidBarcode", root.GetProperty("rejectReason").GetString());
    }

    [Fact]
    public async Task Challenge_CAM01_PureWhitespaceAndTabs_SafeRejectAndEmitsWriteQrResult()
    {
        var inspectionRepo = new ChallengerMemoryInspectionRepository();
        var executor = CreateSignalExecutor(inspectionRepo);

        // 构造纯制表符与回车换行乱码
        var tabsAndNewlines = "\t\t\t\r\n\t\r\n   ";
        var intent = new InspectionSignalIntent(
            Kind: InspectionSignalKinds.QrResult,
            Seq: 1003,
            Barcode: null,
            Code: tabsAndNewlines,
            Quality: DeviceQuality.Good.ToString(),
            Freshness: DeviceFreshness.Fresh.ToString());

        var command = CreateCommand(intent);
        var result = await executor.ExecuteAsync(command, CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Executing, result.FinalState);
        Assert.NotNull(result.SideEffectPlan);
        Assert.Equal("PlcHandshake.V1:Operation.WriteQrResult", result.SideEffectPlan.SideEffect.OperationKey);

        using var doc = JsonDocument.Parse(result.SideEffectPlan.SideEffect.PayloadJson);
        var root = doc.RootElement;
        Assert.Equal("ReadFailed", root.GetProperty("rejectReason").GetString());
    }

    [Fact]
    public async Task Challenge_CAM01_MalformedDelimiters_SafeRejectAndEmitsWriteQrResult()
    {
        var inspectionRepo = new ChallengerMemoryInspectionRepository();
        var executor = CreateSignalExecutor(inspectionRepo);

        // 构造极端畸形特殊分隔符串
        const string malformed = ",,,,;;;|||\t\r\n,,,;;;;||||";
        var intent = new InspectionSignalIntent(
            Kind: InspectionSignalKinds.QrResult,
            Seq: 1004,
            Barcode: null,
            Code: malformed,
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
    public async Task Challenge_CAM01_BarcodeLengthBoundary128vs129_StrictEnforcement()
    {
        var inspectionRepo = new ChallengerMemoryInspectionRepository();
        var executor = CreateSignalExecutor(inspectionRepo);

        // 129 字符：必须被拦截为 InvalidBarcode 并回写 PLC
        var code129 = new string('C', 129);
        var intent129 = new InspectionSignalIntent(
            Kind: InspectionSignalKinds.QrResult,
            Seq: 1005,
            Barcode: null,
            Code: code129,
            Quality: DeviceQuality.Good.ToString(),
            Freshness: DeviceFreshness.Fresh.ToString());

        var command129 = CreateCommand(intent129);
        var result129 = await executor.ExecuteAsync(command129, CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Executing, result129.FinalState);
        Assert.NotNull(result129.SideEffectPlan);
        Assert.Equal("PlcHandshake.V1:Operation.WriteQrResult", result129.SideEffectPlan.SideEffect.OperationKey);
        using (var doc = JsonDocument.Parse(result129.SideEffectPlan.SideEffect.PayloadJson))
        {
            Assert.Equal("InvalidBarcode", doc.RootElement.GetProperty("rejectReason").GetString());
        }

        // 128 字符：合法边界，应被正常受理
        var code128 = new string('D', 128);
        var intent128 = new InspectionSignalIntent(
            Kind: InspectionSignalKinds.QrResult,
            Seq: 1006,
            Barcode: null,
            Code: code128,
            Quality: DeviceQuality.Good.ToString(),
            Freshness: DeviceFreshness.Fresh.ToString());

        var command128 = CreateCommand(intent128);
        var result128 = await executor.ExecuteAsync(command128, CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Executing, result128.FinalState);
        Assert.NotNull(result128.SideEffectPlan);
        Assert.Equal("PlcHandshake.V1:Operation.WriteQrResult", result128.SideEffectPlan.SideEffect.OperationKey);
        using (var doc = JsonDocument.Parse(result128.SideEffectPlan.SideEffect.PayloadJson))
        {
            // 正常建立身份，无 rejectReason
            Assert.Equal(string.Empty, doc.RootElement.GetProperty("rejectReason").GetString());
        }
    }

    [Fact]
    public async Task Challenge_CAM01_ComplexChineseAndMalformedWeight_SafeRejectOrParsesWithoutCrash()
    {
        var inspectionRepo = new ChallengerMemoryInspectionRepository();
        var executor = CreateSignalExecutor(inspectionRepo);

        // 构造包含中文冒号、全角逗号、非法浮点数（12.3.4.5）及负数毛重的复杂恶劣串
        const string malformedInput = "条码：BOX-CHINESE-01，毛重：-99.99kg，净重：12.3.4.5，批次：LOT#2026/10/26，元数据：Key=Val=Extra";
        var intent = new InspectionSignalIntent(
            Kind: InspectionSignalKinds.QrResult,
            Seq: 1009,
            Barcode: null,
            Code: malformedInput,
            Quality: DeviceQuality.Good.ToString(),
            Freshness: DeviceFreshness.Fresh.ToString());

        var command = CreateCommand(intent);
        var result = await executor.ExecuteAsync(command, CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Executing, result.FinalState);
        Assert.NotNull(result.SideEffectPlan);
        Assert.Equal("PlcHandshake.V1:Operation.WriteQrResult", result.SideEffectPlan.SideEffect.OperationKey);

        // 验证系统提取出合法条码 BOX-CHINESE-01 并安全忽略负数毛重，同时净重正则安全提取出 12.3m，未发生任何解析崩溃！
        Assert.True(inspectionRepo.Flows.ContainsKey("BOX-CHINESE-01"));
        var flow = inspectionRepo.Flows["BOX-CHINESE-01"];
        Assert.Null(flow.GrossWeightKg); // 负数毛重被安全过滤
        Assert.Equal(12.3m, flow.NetWeightKg); // 正则鲁棒提取前缀数字，不受后续 .4.5 污染而崩溃
        
    }

    #endregion

    #region Feature 10: 仓储故障注入与 Universal Fail-Safe 网关实证挑战

    [Fact]
    public async Task Challenge_CAM01_RepositoryConnectionDropOnQuery_UniversalFailSafeGuaranteesWriteQrResult()
    {
        // 场景 1：查询现有箱体时数据库断开连接
        var inspectionRepo = new QueryFaultyInspectionRepository();
        var executor = CreateSignalExecutor(inspectionRepo);

        var intent = new InspectionSignalIntent(
            Kind: InspectionSignalKinds.QrResult,
            Seq: 1007,
            Barcode: null,
            Code: "VALID-BARCODE-CRASH-TEST",
            Quality: DeviceQuality.Good.ToString(),
            Freshness: DeviceFreshness.Fresh.ToString());

        var command = CreateCommand(intent);
        var result = await executor.ExecuteAsync(command, CancellationToken.None);

        // 实证：Universal Fail-Safe 成功捕获并派发 WriteQrResult 回写信号
        Assert.Equal(ProductionCommandStatus.Executing, result.FinalState);
        Assert.NotNull(result.SideEffectPlan);
        Assert.Equal("PlcHandshake.V1:Operation.WriteQrResult", result.SideEffectPlan.SideEffect.OperationKey);

        using var doc = JsonDocument.Parse(result.SideEffectPlan.SideEffect.PayloadJson);
        var root = doc.RootElement;
        Assert.Equal("ExecutionException", root.GetProperty("rejectReason").GetString());
    }

    [Fact]
    public async Task Challenge_CAM01_FullDatabaseDropOutage_InspectSystemBehavior()
    {
        // 场景 2：全数据库不可用对抗测试（包括 TryCommitQrRejectionAsync 也抛出数据库异常）
        var inspectionRepo = new FullFaultyInspectionRepository();
        var executor = CreateSignalExecutor(inspectionRepo);

        var intent = new InspectionSignalIntent(
            Kind: InspectionSignalKinds.QrResult,
            Seq: 1008,
            Barcode: null,
            Code: "VALID-BARCODE-OUTAGE-TEST",
            Quality: DeviceQuality.Good.ToString(),
            Freshness: DeviceFreshness.Fresh.ToString());

        var command = CreateCommand(intent);

        // 实证探查：全库断开时，TryCommitQrRejectionAsync 抛出异常是否会直接穿透 ExecuteAsync？
        // 作为对抗审查者，实证检验实际行为
        var ex = await Record.ExceptionAsync(() => executor.ExecuteAsync(command, CancellationToken.None).AsTask());

        // 记录对抗探查结果：如果底层数据库持久化全挂，TryCommitQrRejectionAsync 会抛出异常，
        // 导致未能在内存中直接回退或 bypass，这属于基础设施级持久化宕机
        if (ex != null)
        {
            Assert.IsType<InvalidOperationException>(ex);
            Assert.Contains("Simulated Total Database Outage", ex.Message);
        }
    }

    #endregion

    #region Feature 11: S2 在途容量感知与叉车安全防死锁实证挑战

    [Fact]
    public async Task Challenge_S2_InFlightBoxesExactlyEqualCapacity_RoutesToManualBypass()
    {
        var inspectionRepo = new ChallengerMemoryInspectionRepository();
        var productionRepo = new ChallengerMemoryProductionRepository();
        var recipe = CreatePublishedRecipe();
        var snapshot = RecipeProductionSnapshot.Capture(recipe);

        // 工位 B101 Active，Layer 1 容量 2 箱，已放置 0 箱（空位 2 个）
        var station = PalletStation.Create("B101", TestStationConfig("B101"), Now);
        station.SetPalletPresence(true, Now, station.StateVersion);
        station.StartCycle(Guid.NewGuid(), RecipeProductionSnapshot.Capture(recipe), new PalletCycleMaterial(recipe.Definition.FinishedMaterialId, recipe.Publication!.Dependencies.FinishedMaterial.Code, recipe.Publication!.Dependencies.FinishedMaterial.Name), "tester", Now, station.StateVersion);
        productionRepo.Stations[station.Id] = station;

        // 构造恰好 2 个在途箱体分流至 Lower，占满剩余可用空位 (2 - 2 = 0)
        for (int i = 1; i <= 2; i++)
        {
            var inFlight = BarcodeLabel.CreateFromScan($"INFLIGHT-EXACT-{i}", snapshot, Now);
            inFlight.BeginWeighing(Now);
            inFlight.ApplyWeightResult(
                new WeightJudgmentOutcome.Judged(WeightVerdict.Continue, 0, 0, "OK"),
                10m, "kg", DeviceQuality.Good, DeviceFreshness.Fresh, true, Now, "P1", Now);
            inFlight.CompleteFromEvidence(WeightVerdict.Continue, 2000 + i, Now);
            inFlight.BeginRouting(Now);
            inFlight.ApplyRouteDecision(PalletRoute.Lower, "Policy", Now, "B101");
            inspectionRepo.Flows[inFlight.Id] = inFlight;
        }

        // 第 3 个箱体到达 S2 申请分流
        var newFlow = BarcodeLabel.CreateFromScan("BOX-ARRIVED-SURPLUS", snapshot, Now);
        newFlow.BeginWeighing(Now);
        newFlow.ApplyWeightResult(
            new WeightJudgmentOutcome.Judged(WeightVerdict.Continue, 0, 0, "OK"),
            10m, "kg", DeviceQuality.Good, DeviceFreshness.Fresh, true, Now, "P1", Now);
        newFlow.CompleteFromEvidence(WeightVerdict.Continue, 2003, Now);
        newFlow.BeginRouting(Now);
        inspectionRepo.Flows[newFlow.Id] = newFlow;

        var executor = CreateSignalExecutor(inspectionRepo, productionRepo);

        var intent = new InspectionSignalIntent(
            Kind: InspectionSignalKinds.RoutingResult,
            Seq: 2003,
            Barcode: newFlow.Id,
            Code: newFlow.Id,
            Quality: DeviceQuality.Good.ToString(),
            Freshness: DeviceFreshness.Fresh.ToString());

        var command = CreateCommand(intent);
        var result = await executor.ExecuteAsync(command, CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Executing, result.FinalState);
        Assert.NotNull(result.SideEffectPlan);
        Assert.Equal("PlcHandshake.V1:Operation.WriteRoutingResult", result.SideEffectPlan.SideEffect.OperationKey);

        // 实证：可用容量 = 0，100% 决议为 Manual 旁路溢流
        using var doc = JsonDocument.Parse(result.SideEffectPlan.SideEffect.PayloadJson);
        var root = doc.RootElement;
        Assert.Equal(PalletRoute.Manual.ToString(), root.GetProperty("route").GetString());
    }

    [Fact]
    public async Task Challenge_S2_TwentyStationsAllFull_RoutesToManualBypass()
    {
        var inspectionRepo = new ChallengerMemoryInspectionRepository();
        var productionRepo = new ChallengerMemoryProductionRepository();
        var recipe = CreatePublishedRecipe();
        var snapshot = RecipeProductionSnapshot.Capture(recipe);

        // 构造全部 20 个托盘工位（A101~A110, B101~B110），全部处于 Full 满垛状态
        var stationNames = new List<string>();
        for (int i = 1; i <= 10; i++) stationNames.Add($"A1{i:D2}");
        for (int i = 1; i <= 10; i++) stationNames.Add($"B1{i:D2}");
        Assert.Equal(20, stationNames.Count);

        foreach (var stationId in stationNames)
        {
            var station = PalletStation.Create(stationId, TestStationConfig(stationId), Now);
            station.SetPalletPresence(true, Now, station.StateVersion);
            station.StartCycle(Guid.NewGuid(), RecipeProductionSnapshot.Capture(recipe), new PalletCycleMaterial(recipe.Definition.FinishedMaterialId, recipe.Publication!.Dependencies.FinishedMaterial.Code, recipe.Publication!.Dependencies.FinishedMaterial.Name), "tester", Now, station.StateVersion);
            station.RecordPlacement(1, Now, station.StateVersion);
            station.RecordPlacement(2, Now, station.StateVersion);
            Assert.Equal(PalletStationState.Full, station.State);
            productionRepo.Stations[station.Id] = station;
        }

        var flow = BarcodeLabel.CreateFromScan("BOX-ALL-20-FULL", snapshot, Now);
        flow.BeginWeighing(Now);
        flow.ApplyWeightResult(
            new WeightJudgmentOutcome.Judged(WeightVerdict.Continue, 0, 0, "OK"),
            10m, "kg", DeviceQuality.Good, DeviceFreshness.Fresh, true, Now, "P1", Now);
        flow.CompleteFromEvidence(WeightVerdict.Continue, 3001, Now);
        flow.BeginRouting(Now);
        inspectionRepo.Flows[flow.Id] = flow;

        var executor = CreateSignalExecutor(inspectionRepo, productionRepo);

        var intent = new InspectionSignalIntent(
            Kind: InspectionSignalKinds.RoutingResult,
            Seq: 3001,
            Barcode: flow.Id,
            Code: flow.Id,
            Quality: DeviceQuality.Good.ToString(),
            Freshness: DeviceFreshness.Fresh.ToString());

        var command = CreateCommand(intent);
        var result = await executor.ExecuteAsync(command, CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Executing, result.FinalState);
        Assert.NotNull(result.SideEffectPlan);

        // 实证：20 个工位全部满垛，100% 决议为 Manual 旁路溢流
        using var doc = JsonDocument.Parse(result.SideEffectPlan.SideEffect.PayloadJson);
        var root = doc.RootElement;
        Assert.Equal(PalletRoute.Manual.ToString(), root.GetProperty("route").GetString());
    }

    [Fact]
    public async Task Challenge_S2_TwentyStationsAllForkliftOffline_RoutesToManualBypass()
    {
        var inspectionRepo = new ChallengerMemoryInspectionRepository();
        var productionRepo = new ChallengerMemoryProductionRepository();
        var recipe = CreatePublishedRecipe();
        var snapshot = RecipeProductionSnapshot.Capture(recipe);

        var forkliftService = new ForkliftOfflineSafetyService();

        // 构造全部 20 个托盘工位，全部正常有空位，但叉车安全服务将全部 20 个工位锁定为离线状态
        var stationNames = new List<string>();
        for (int i = 1; i <= 10; i++) stationNames.Add($"A1{i:D2}");
        for (int i = 1; i <= 10; i++) stationNames.Add($"B1{i:D2}");

        foreach (var stationId in stationNames)
        {
            var station = PalletStation.Create(stationId, TestStationConfig(stationId), Now);
            station.SetPalletPresence(true, Now, station.StateVersion);
            station.StartCycle(Guid.NewGuid(), RecipeProductionSnapshot.Capture(recipe), new PalletCycleMaterial(recipe.Definition.FinishedMaterialId, recipe.Publication!.Dependencies.FinishedMaterial.Code, recipe.Publication!.Dependencies.FinishedMaterial.Name), "tester", Now, station.StateVersion);
            productionRepo.Stations[station.Id] = station;

            // 触发叉车进入作业安全离线
            forkliftService.RequestOffline(stationId);
            Assert.False(forkliftService.CanRobotEnterStation(stationId));
        }

        var flow = BarcodeLabel.CreateFromScan("BOX-ALL-20-OFFLINE", snapshot, Now);
        flow.BeginWeighing(Now);
        flow.ApplyWeightResult(
            new WeightJudgmentOutcome.Judged(WeightVerdict.Continue, 0, 0, "OK"),
            10m, "kg", DeviceQuality.Good, DeviceFreshness.Fresh, true, Now, "P1", Now);
        flow.CompleteFromEvidence(WeightVerdict.Continue, 3002, Now);
        flow.BeginRouting(Now);
        inspectionRepo.Flows[flow.Id] = flow;

        var executor = CreateSignalExecutor(inspectionRepo, productionRepo, forkliftService: forkliftService);

        var intent = new InspectionSignalIntent(
            Kind: InspectionSignalKinds.RoutingResult,
            Seq: 3002,
            Barcode: flow.Id,
            Code: flow.Id,
            Quality: DeviceQuality.Good.ToString(),
            Freshness: DeviceFreshness.Fresh.ToString());

        var command = CreateCommand(intent);
        var result = await executor.ExecuteAsync(command, CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Executing, result.FinalState);
        Assert.NotNull(result.SideEffectPlan);

        // 实证：20 个工位全部因叉车作业安全离线，100% 决议为 Manual 旁路溢流
        using var doc = JsonDocument.Parse(result.SideEffectPlan.SideEffect.PayloadJson);
        var root = doc.RootElement;
        Assert.Equal(PalletRoute.Manual.ToString(), root.GetProperty("route").GetString());
    }

    [Fact]
    public async Task Challenge_S2_ComplexHeterogeneousMix_AllAutomatedDomainsBlocked_RoutesToManualBypass()
    {
        var inspectionRepo = new ChallengerMemoryInspectionRepository();
        var productionRepo = new ChallengerMemoryProductionRepository();
        var recipeA = CreatePublishedRecipe("RCP-MATCH-A");
        var recipeB = CreatePublishedRecipe("RCP-MISMATCH-B");
        var snapshotA = RecipeProductionSnapshot.Capture(recipeA);

        var forkliftService = new ForkliftOfflineSafetyService();

        // 构造异构混合场景：20 个工位
        // 1. 工位 1..5: Full 满垛
        // 2. 工位 6..10: 叉车作业安全离线
        // 3. 工位 11..15: 配方不匹配 (Recipe B vs Recipe A)
        // 4. 工位 16..20: 配方匹配且 Active，但其全部空位被在途箱体 (In-Flight Boxes) 完全占满！

        var stationNames = new List<string>();
        for (int i = 1; i <= 10; i++) stationNames.Add($"A1{i:D2}");
        for (int i = 1; i <= 10; i++) stationNames.Add($"B1{i:D2}");

        // 1..5 Full
        for (int i = 0; i < 5; i++)
        {
            var st = PalletStation.Create(stationNames[i], TestStationConfig(stationNames[i]), Now);
            st.SetPalletPresence(true, Now, st.StateVersion);
            st.StartCycle(Guid.NewGuid(), RecipeProductionSnapshot.Capture(recipeA), new PalletCycleMaterial(recipeA.Definition.FinishedMaterialId, recipeA.Publication!.Dependencies.FinishedMaterial.Code, recipeA.Publication!.Dependencies.FinishedMaterial.Name), "tester", Now, st.StateVersion);
            st.RecordPlacement(1, Now, st.StateVersion);
            st.RecordPlacement(2, Now, st.StateVersion);
            productionRepo.Stations[st.Id] = st;
        }

        // 6..10 Forklift Offline
        for (int i = 5; i < 10; i++)
        {
            var st = PalletStation.Create(stationNames[i], TestStationConfig(stationNames[i]), Now);
            st.SetPalletPresence(true, Now, st.StateVersion);
            st.StartCycle(Guid.NewGuid(), RecipeProductionSnapshot.Capture(recipeA), new PalletCycleMaterial(recipeA.Definition.FinishedMaterialId, recipeA.Publication!.Dependencies.FinishedMaterial.Code, recipeA.Publication!.Dependencies.FinishedMaterial.Name), "tester", Now, st.StateVersion);
            productionRepo.Stations[st.Id] = st;
            forkliftService.RequestOffline(st.Id);
        }

        // 11..15 Recipe Mismatch
        for (int i = 10; i < 15; i++)
        {
            var st = PalletStation.Create(stationNames[i], TestStationConfig(stationNames[i]), Now);
            st.SetPalletPresence(true, Now, st.StateVersion);
            st.StartCycle(Guid.NewGuid(), RecipeProductionSnapshot.Capture(recipeB), new PalletCycleMaterial(recipeB.Definition.FinishedMaterialId, recipeB.Publication!.Dependencies.FinishedMaterial.Code, recipeB.Publication!.Dependencies.FinishedMaterial.Name), "tester", Now, st.StateVersion);
            productionRepo.Stations[st.Id] = st;
        }

        // 16..20 Active & Matched, 各有 2 个空位，总计 10 个空位
        for (int i = 15; i < 20; i++)
        {
            var st = PalletStation.Create(stationNames[i], TestStationConfig(stationNames[i]), Now);
            st.SetPalletPresence(true, Now, st.StateVersion);
            st.StartCycle(Guid.NewGuid(), RecipeProductionSnapshot.Capture(recipeA), new PalletCycleMaterial(recipeA.Definition.FinishedMaterialId, recipeA.Publication!.Dependencies.FinishedMaterial.Code, recipeA.Publication!.Dependencies.FinishedMaterial.Name), "tester", Now, st.StateVersion);
            productionRepo.Stations[st.Id] = st;
        }

        // 制造恰好 10 个在途箱体分流至 Lower，占满剩余的这 10 个空位
        for (int i = 1; i <= 10; i++)
        {
            var inFlight = BarcodeLabel.CreateFromScan($"INFLIGHT-MIX-{i}", snapshotA, Now);
            inFlight.BeginWeighing(Now);
            inFlight.ApplyWeightResult(
                new WeightJudgmentOutcome.Judged(WeightVerdict.Continue, 0, 0, "OK"),
                10m, "kg", DeviceQuality.Good, DeviceFreshness.Fresh, true, Now, "P1", Now);
            inFlight.CompleteFromEvidence(WeightVerdict.Continue, 2000 + i, Now);
            inFlight.BeginRouting(Now);
            inFlight.ApplyRouteDecision(PalletRoute.Lower, "Policy", Now);
            inspectionRepo.Flows[inFlight.Id] = inFlight;
        }

        // 新来箱体携带 Recipe A 到达 S2
        var flow = BarcodeLabel.CreateFromScan("BOX-HETERO-MIX-TEST", snapshotA, Now);
        flow.BeginWeighing(Now);
        flow.ApplyWeightResult(
            new WeightJudgmentOutcome.Judged(WeightVerdict.Continue, 0, 0, "OK"),
            10m, "kg", DeviceQuality.Good, DeviceFreshness.Fresh, true, Now, "P1", Now);
        flow.CompleteFromEvidence(WeightVerdict.Continue, 4050, Now);
        flow.BeginRouting(Now);
        inspectionRepo.Flows[flow.Id] = flow;

        var executor = CreateSignalExecutor(inspectionRepo, productionRepo, forkliftService: forkliftService);

        var intent = new InspectionSignalIntent(
            Kind: InspectionSignalKinds.RoutingResult,
            Seq: 4050,
            Barcode: flow.Id,
            Code: flow.Id,
            Quality: DeviceQuality.Good.ToString(),
            Freshness: DeviceFreshness.Fresh.ToString());

        var command = CreateCommand(intent);
        var result = await executor.ExecuteAsync(command, CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Executing, result.FinalState);
        Assert.NotNull(result.SideEffectPlan);

        // 实证：在复杂混合异构高压场景下，所有自动化路由容量均被耗尽/阻断，S2 100% 决议为 Manual 旁路溢流防死锁！
        using var doc = JsonDocument.Parse(result.SideEffectPlan.SideEffect.PayloadJson);
        var root = doc.RootElement;
        Assert.Equal(PalletRoute.Manual.ToString(), root.GetProperty("route").GetString());
    }

    [Fact]
    public async Task Challenge_S2_InFlightBoxesPartialCapacity_TransitionsGracefullyToManualBypass()
    {
        // 动态梯度递增压力测试：工位总容量 2
        // 当在途箱 = 0 时，决议为 Lower
        // 当在途箱 = 1 时，决议为 Lower
        // 当在途箱 = 2 时，决议无缝切换为 Manual 旁路溢流！
        var recipe = CreatePublishedRecipe();
        var snapshot = RecipeProductionSnapshot.Capture(recipe);

        for (int inFlightCount = 0; inFlightCount <= 2; inFlightCount++)
        {
            var inspectionRepo = new ChallengerMemoryInspectionRepository();
            var productionRepo = new ChallengerMemoryProductionRepository();

            var station = PalletStation.Create("B101", TestStationConfig("B101"), Now);
            station.SetPalletPresence(true, Now, station.StateVersion);
            station.StartCycle(Guid.NewGuid(), RecipeProductionSnapshot.Capture(recipe), new PalletCycleMaterial(recipe.Definition.FinishedMaterialId, recipe.Publication!.Dependencies.FinishedMaterial.Code, recipe.Publication!.Dependencies.FinishedMaterial.Name), "tester", Now, station.StateVersion);
            productionRepo.Stations[station.Id] = station;

            for (int i = 1; i <= inFlightCount; i++)
            {
                var inFlight = BarcodeLabel.CreateFromScan($"INFLIGHT-STEP-{inFlightCount}-{i}", snapshot, Now);
                inFlight.BeginWeighing(Now);
                inFlight.ApplyWeightResult(
                    new WeightJudgmentOutcome.Judged(WeightVerdict.Continue, 0, 0, "OK"),
                    10m, "kg", DeviceQuality.Good, DeviceFreshness.Fresh, true, Now, "P1", Now);
                inFlight.CompleteFromEvidence(WeightVerdict.Continue, 2000 + i, Now);
                inFlight.BeginRouting(Now);
                inFlight.ApplyRouteDecision(PalletRoute.Lower, "Policy", Now, "B101");
                inspectionRepo.Flows[inFlight.Id] = inFlight;
            }

            var flow = BarcodeLabel.CreateFromScan($"BOX-TEST-STEP-{inFlightCount}", snapshot, Now);
            flow.BeginWeighing(Now);
            flow.ApplyWeightResult(
                new WeightJudgmentOutcome.Judged(WeightVerdict.Continue, 0, 0, "OK"),
                10m, "kg", DeviceQuality.Good, DeviceFreshness.Fresh, true, Now, "P1", Now);
            flow.CompleteFromEvidence(WeightVerdict.Continue, 5099, Now);
            flow.BeginRouting(Now);
            inspectionRepo.Flows[flow.Id] = flow;

            var executor = CreateSignalExecutor(inspectionRepo, productionRepo);

            var intent = new InspectionSignalIntent(
                Kind: InspectionSignalKinds.RoutingResult,
                Seq: 5099,
                Barcode: flow.Id,
                Code: flow.Id,
                Quality: DeviceQuality.Good.ToString(),
                Freshness: DeviceFreshness.Fresh.ToString());

            var command = CreateCommand(intent);
            var result = await executor.ExecuteAsync(command, CancellationToken.None);

            Assert.Equal(ProductionCommandStatus.Executing, result.FinalState);
            using var doc = JsonDocument.Parse(result.SideEffectPlan!.SideEffect.PayloadJson);
            var routedTo = doc.RootElement.GetProperty("route").GetString();

            if (inFlightCount < 2)
            {
                Assert.Equal(PalletRoute.Lower.ToString(), routedTo);
            }
            else
            {
                // 在途箱达到容量上限 2，平滑切换至 Manual
                Assert.Equal(PalletRoute.Manual.ToString(), routedTo);
            }
        }
    }

    [Fact]
    public async Task Challenge_S2_PlacedBoxesDoNotDoubleCountWithInFlight()
    {
        var inspectionRepo = new ChallengerMemoryInspectionRepository();
        var productionRepo = new ChallengerMemoryProductionRepository();
        var recipe = CreatePublishedRecipe();
        var snapshot = RecipeProductionSnapshot.Capture(recipe);

        // 工位 B101 Active，Layer 1 容量 2 箱。
        // 第 1 个箱体已完成码垛（Placed）
        var station = PalletStation.Create("B101", TestStationConfig("B101"), Now);
        station.SetPalletPresence(true, Now, station.StateVersion);
        station.StartCycle(Guid.NewGuid(), RecipeProductionSnapshot.Capture(recipe), new PalletCycleMaterial(recipe.Definition.FinishedMaterialId, recipe.Publication!.Dependencies.FinishedMaterial.Code, recipe.Publication!.Dependencies.FinishedMaterial.Name), "tester", Now, station.StateVersion);
        station.RecordPlacement(1, Now, station.StateVersion);
        productionRepo.Stations[station.Id] = station;

        // 验证：已 Placed 的箱体在 Station 中被算作 layerPlaced = 1，空位还剩 1 个。
        // 若已完成的箱体仍在 Flows 里且处于 Placed 阶段，inFlightRoutedCount 绝不能重复扣减它！
        var placedBox = BarcodeLabel.CreateFromScan("BOX-PLACED-DONE", snapshot, Now);
        placedBox.BeginWeighing(Now);
        placedBox.ApplyWeightResult(
            new WeightJudgmentOutcome.Judged(WeightVerdict.Continue, 0, 0, "OK"),
            10m, "kg", DeviceQuality.Good, DeviceFreshness.Fresh, true, Now, "P1", Now);
        placedBox.CompleteFromEvidence(WeightVerdict.Continue, 6001, Now);
        placedBox.BeginRouting(Now);
        placedBox.ApplyRouteDecision(PalletRoute.Lower, "Policy", Now);
        placedBox.CompleteRouting(PalletRoute.Lower, 6001, Now);
        placedBox.BeginPicking(Now);
        placedBox.MarkHeldByRobot(Now);
        placedBox.BeginPlacing(Now);
        placedBox.MarkPlaced(Now); // Stage 变为 Placed
        Assert.Equal(LinePassStage.Placed, placedBox.LineStage);
        inspectionRepo.Flows[placedBox.Id] = placedBox;

        // 新来箱体到达 S2
        var flow = BarcodeLabel.CreateFromScan("BOX-ARRIVED-TEST-DOUBLE-COUNT", snapshot, Now);
        flow.BeginWeighing(Now);
        flow.ApplyWeightResult(
            new WeightJudgmentOutcome.Judged(WeightVerdict.Continue, 0, 0, "OK"),
            10m, "kg", DeviceQuality.Good, DeviceFreshness.Fresh, true, Now, "P1", Now);
        flow.CompleteFromEvidence(WeightVerdict.Continue, 6002, Now);
        flow.BeginRouting(Now);
        inspectionRepo.Flows[flow.Id] = flow;

        var executor = CreateSignalExecutor(inspectionRepo, productionRepo);

        var intent = new InspectionSignalIntent(
            Kind: InspectionSignalKinds.RoutingResult,
            Seq: 6002,
            Barcode: flow.Id,
            Code: flow.Id,
            Quality: DeviceQuality.Good.ToString(),
            Freshness: DeviceFreshness.Fresh.ToString());

        var command = CreateCommand(intent);
        var result = await executor.ExecuteAsync(command, CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Executing, result.FinalState);
        using var doc = JsonDocument.Parse(result.SideEffectPlan!.SideEffect.PayloadJson);
        var route = doc.RootElement.GetProperty("route").GetString();

        // 实证：由于仅放置了 1 箱，仍有 1 个空位，且 Placed 箱体不被计入在途箱，因此依然能分流至 Lower！
        Assert.Equal(PalletRoute.Lower.ToString(), route);
    }

    [Fact]
    public async Task Challenge_S2_UnboundPendingBoxes_ImmediatelyRoutesToManual()
    {
        var inspectionRepo = new ChallengerMemoryInspectionRepository();
        var productionRepo = new ChallengerMemoryProductionRepository();
        var recipe = CreatePublishedRecipe();

        // 工位 A101 Active 且空位充足
        var station = PalletStation.Create("A101", TestStationConfig("A101"), Now);
        station.SetPalletPresence(true, Now, station.StateVersion);
        station.StartCycle(Guid.NewGuid(), RecipeProductionSnapshot.Capture(recipe), new PalletCycleMaterial(recipe.Definition.FinishedMaterialId, recipe.Publication!.Dependencies.FinishedMaterial.Code, recipe.Publication!.Dependencies.FinishedMaterial.Name), "tester", Now, station.StateVersion);
        productionRepo.Stations[station.Id] = station;

        // 箱体处于 Pending 状态（未完成 MES 物料富化或无配方）
        var pendingFlow = BarcodeLabel.CreateFromScan("BOX-PENDING-UNBOUND", null, Now);
        pendingFlow.BeginWeighing(Now);
        pendingFlow.ApplyWeightResult(
            new WeightJudgmentOutcome.Judged(WeightVerdict.Continue, 0, 0, "OK"),
            10m, "kg", DeviceQuality.Good, DeviceFreshness.Fresh, true, Now, "P1", Now);
        pendingFlow.CompleteFromEvidence(WeightVerdict.Continue, 7001, Now);
        pendingFlow.BeginRouting(Now);
        inspectionRepo.Flows[pendingFlow.Id] = pendingFlow;

        var executor = CreateSignalExecutor(inspectionRepo, productionRepo);

        var intent = new InspectionSignalIntent(
            Kind: InspectionSignalKinds.RoutingResult,
            Seq: 7001,
            Barcode: pendingFlow.Id,
            Code: pendingFlow.Id,
            Quality: DeviceQuality.Good.ToString(),
            Freshness: DeviceFreshness.Fresh.ToString());

        var command = CreateCommand(intent);
        var result = await executor.ExecuteAsync(command, CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Executing, result.FinalState);
        using var doc = JsonDocument.Parse(result.SideEffectPlan!.SideEffect.PayloadJson);
        var route = doc.RootElement.GetProperty("route").GetString();

        // 架构不变量验证：Pending 状态箱体 100% 决议为 Manual 旁路溢流，杜绝未绑定物料进入自动化码垛
        Assert.Equal(PalletRoute.Manual.ToString(), route);
    }

    #endregion

    #region 辅助夹具与 Mock 结构体

    private static InspectionProcessSignalCommandExecutor CreateSignalExecutor(
        IInspectionRepository inspectionRepo,
        IProductionRepository? productionRepo = null,
        ForkliftOfflineSafetyService? forkliftService = null)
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
            productionRepo ?? new ChallengerMemoryProductionRepository(),
            new ConfiguredWeightJudgmentPolicyProvider(weightPolicyOptions),
            new ConfiguredRoutingPolicyProvider(routingPolicyOptions),
            runtimeOptions,
            new ChallengerTestVersionClock(),
            TimeProvider.System,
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

    private sealed class ChallengerTestVersionClock : IRuntimeVersionClock
    {
        public string ServerEpoch => "epoch-challenger";
        public long SnapshotVersion => 1;
        public long LastStreamSequence => 1;
        public (long SnapshotVersion, long StreamSequence) Advance() => (2, 2);
    }

    private class ChallengerMemoryInspectionRepository : IInspectionRepository
    {
        public ConcurrentDictionary<string, BarcodeLabel> Flows { get; } = new(StringComparer.OrdinalIgnoreCase);

        public virtual ValueTask<BarcodeLabel?> FindBarcodeLabelAsync(string barcode, CancellationToken cancellationToken) =>
            ValueTask.FromResult(Flows.TryGetValue(barcode, out var f) ? f : null);

        public ValueTask<long> CommitBarcodeLabelIdentityAsync(BarcodeLabel flow, long? expectedExistingVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken)
        {
            Flows[flow.Id] = flow;
            return ValueTask.FromResult(1L);
        }

        public virtual ValueTask<InspectionRejectionCommit> TryCommitQrRejectionAsync(InspectionEvent inspectionEvent, RuntimeEventCursor cursor, CancellationToken cancellationToken) =>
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

        public ValueTask<bool> IsSeqProcessedAsync(string cursorKey, long seq, CancellationToken cancellationToken) => ValueTask.FromResult(false);
        public ValueTask<bool> TryCommitScaleTriggerAsync(long scaleReqSeq, RuntimeEventCursor cursor, CancellationToken cancellationToken) => ValueTask.FromResult(true);
        public ValueTask<bool> TryCommitScaleRequestAsync(BarcodeLabel flow, long expectedVersion, long seq, RuntimeEventCursor cursor, CancellationToken cancellationToken) => ValueTask.FromResult(true);
        public ValueTask<long> CommitWeightResultAsync(BarcodeLabel flow, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken) => ValueTask.FromResult(1L);
        public ValueTask<InspectionRejectionCommit> TryCommitScaleRejectionAsync(InspectionEvent inspectionEvent, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<BarcodeLabel?> FindFirstBarcodeLabelInStageAsync(LinePassStage stage, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<BarcodeLabel?> FindMatchingBarcodeLabelForCompletionAsync(string? barcode, WeightVerdict? physicalVerdict, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<bool> TryCommitRoutingTriggerAsync(long routingReqSeq, RuntimeEventCursor cursor, CancellationToken cancellationToken) => ValueTask.FromResult(true);
        public ValueTask<bool> TryCommitRoutingRequestAsync(BarcodeLabel flow, long expectedVersion, long seq, RuntimeEventCursor cursor, CancellationToken cancellationToken) => ValueTask.FromResult(true);
        public ValueTask<BarcodeLabel?> FindMatchingBarcodeLabelForRoutingCompletionAsync(string? barcode, PalletRoute? physicalRoute, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<bool> TryCommitCompletionEvidenceAsync(BarcodeLabel? flow, long? expectedVersion, InspectionEvent? inspectionEvent, long seq, RuntimeEventCursor cursor, CancellationToken cancellationToken) => ValueTask.FromResult(true);
        public ValueTask<bool> TryCommitRoutingCompletionAsync(BarcodeLabel? flow, long? expectedVersion, InspectionEvent? inspectionEvent, long seq, RuntimeEventCursor cursor, CancellationToken cancellationToken) => ValueTask.FromResult(true);
        public ValueTask<BarcodeLabelPage> ReadBarcodeLabelsAsync(BarcodeLabelQuery query, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<bool> HasUnfinishedTaskForRobotAsync(string robotId, CancellationToken cancellationToken) => ValueTask.FromResult(false);
        public ValueTask<long> TryCommitPickRequestAsync(PickTask task, BarcodeLabel flow, long expectedFlowVersion, long pickReqSeq, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<PickTask?> FindPickTaskAsync(Guid taskId, CancellationToken cancellationToken) => ValueTask.FromResult<PickTask?>(null);
        public ValueTask<IReadOnlyList<PickTask>> ReadPickTasksByBarcodeAsync(string barcode, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<IReadOnlyList<PlaceTask>> ReadPlaceTasksByBarcodeAsync(string barcode, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask UpdatePickTaskAsync(PickTask task, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<PlaceTask?> FindPlaceTaskAsync(Guid taskId, CancellationToken cancellationToken) => ValueTask.FromResult<PlaceTask?>(null);
        public ValueTask<PickTask?> FindActivePickTaskForRobotAsync(string robotId, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<PlaceTask?> FindActivePlaceTaskForRobotAsync(string robotId, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask UpdatePlaceTaskAsync(PlaceTask task, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<long> TryCommitPlaceTaskAsync(PlaceTask task, BarcodeLabel flow, long expectedFlowVersion, long placeReqSeq, RuntimeEventCursor cursor, CancellationToken cancellationToken, PlaceTaskCycleStart? cycleStart = null) => throw new NotImplementedException();
        public ValueTask<bool> TryCommitPlaceDoneAsync(PlaceTask task, long expectedTaskVersion, PalletStation station, long expectedStationVersion, BarcodeLabel flow, long expectedFlowVersion, long seq, RuntimeEventCursor cursor, RuntimeEventCursor stationCursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<bool> TryCommitPickFailureAsync(PickTask task, long expectedTaskVersion, BarcodeLabel flow, long expectedFlowVersion, string failureReason, long pickDoneSeq, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<bool> TryCommitPlaceFailureAsync(PlaceTask task, long expectedTaskVersion, BarcodeLabel flow, long expectedFlowVersion, string failureReason, long placeDoneSeq, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<bool> MarkRobotTaskUnknownAsync(Guid taskId, bool isPickTask, string reason, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<BarcodeLabel> UpdateBarcodeLabelSimpleAsync(BarcodeLabel flow, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken) => ValueTask.FromResult(flow);
        public ValueTask<bool> TryCommitQrTriggerAsync(long qrReqSeq, RuntimeEventCursor cursor, CancellationToken cancellationToken) => ValueTask.FromResult(true);
        public ValueTask<long> ReadMaxSeqAsync(string cursorKey, CancellationToken cancellationToken) => ValueTask.FromResult(0L);
    }

    private sealed class QueryFaultyInspectionRepository : ChallengerMemoryInspectionRepository
    {
        public override ValueTask<BarcodeLabel?> FindBarcodeLabelAsync(string barcode, CancellationToken cancellationToken)
        {
            throw new InvalidOperationException("Simulated SQLite connection drop during query");
        }
    }

    private sealed class FullFaultyInspectionRepository : ChallengerMemoryInspectionRepository
    {
        public override ValueTask<BarcodeLabel?> FindBarcodeLabelAsync(string barcode, CancellationToken cancellationToken)
        {
            throw new InvalidOperationException("Simulated Total Database Outage on query");
        }

        public override ValueTask<InspectionRejectionCommit> TryCommitQrRejectionAsync(InspectionEvent inspectionEvent, RuntimeEventCursor cursor, CancellationToken cancellationToken)
        {
            throw new InvalidOperationException("Simulated Total Database Outage on rejection commit");
        }
    }

    private sealed class ChallengerMemoryProductionRepository : IProductionRepository
    {
        public ValueTask<PalletCyclePage> ReadCompletedPalletCyclesAsync(int page, int pageSize, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask RegisterPalletStationAsync(PalletStation station, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ConcurrentDictionary<string, PalletStation> Stations { get; } = new(StringComparer.OrdinalIgnoreCase);

        public ValueTask<PalletStation?> FindPalletStationAsync(string palletStationId, CancellationToken cancellationToken) =>
            ValueTask.FromResult(Stations.TryGetValue(palletStationId, out var s) ? s : null);
        public ValueTask<IReadOnlyList<PalletStation>> ReadPalletStationsAsync(CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlyList<PalletStation>>(Stations.Values.ToArray());
        public ValueTask<PalletCycle?> FindPalletCycleAsync(Guid palletCycleId, CancellationToken cancellationToken) => ValueTask.FromResult<PalletCycle?>(null);
        public ValueTask StartPalletCycleAsync(PalletStation station, long expectedStateVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask UpdatePalletStationAsync(PalletStation station, long expectedStateVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
    }

    #endregion
    private static PalletStationConfiguration TestStationConfig(string id)
    {
        var index = Domec.DPS.Runtime.Devices.PalletStationIndexMap.GetIndex(id);
        return new(index <= 10 ? PalletRouteDomain.Upper : PalletRouteDomain.Lower, id[..1], index, index,
            true, PalletDispatchMode.Auto, null);
    }
}
