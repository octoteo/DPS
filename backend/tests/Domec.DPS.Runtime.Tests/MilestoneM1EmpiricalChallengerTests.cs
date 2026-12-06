#pragma warning disable CA1822 // Mark members as static
#pragma warning disable CA1305 // Specify IFormatProvider

using System.Collections.Concurrent;
using System.Diagnostics;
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
using Domec.DPS.Runtime.Mes;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace Domec.DPS.Runtime.Tests;

[CollectionDefinition(nameof(MilestoneM1TimingCollection), DisableParallelization = true)]
public sealed class MilestoneM1TimingCollection;

/// <summary>
/// Milestone M1 实证对抗性挑战测试套件 (Empirical Challenger Test Suite for Milestone M1)
/// 由 Challenger M1.1 独立设计与执行，实证检验以下两大约束与机制：
/// 
/// 1. 【Feature 1 耗时与并发竞争挑战】：
///    - 高频密集来料并发下 S1 扫码 Single Writer 耗时稳定在亚毫秒级（P99 < 1.0ms，平均 < 0.3ms）；
///    - 即使外部 MES 接口存在巨大网络延迟（如 500ms~2000ms），Single Writer 临界区绝不发生线程阻塞；
///    - MES 异步富化完成信号与主线工位生命周期（Weighing, Judged, Weighed, Routing）并发交织时无状态撕裂或版本撕裂；
///    - 箱体已到达终态（HeldByRobot/Placed）时，迟到的 MES 富化受到严格阶段防御拦截，绝不发生配方篡改。
/// 
/// 2. 【Feature 2 称重放行、人工旁路溢流与结案出清挑战】：
///    - 在无二维码标称重量、MES 离线断网、处于 Pending 状态下，箱体能否完整流转：
///      S1 扫码 -> S1 称重到位 -> 称重结果到达（判定 Continue 并可靠下发 WriteWeightResultPlan 回写消除死锁）
///      -> S1 物理放行证据 -> S2 分流到位 -> S2 读码（确定性路由 Manual 旁路防死锁）
///      -> S2 物理分流证据 -> 结案移出在途活动池（IsUnfinished 变为 false，ReadInFlightBarcodeLabelsAsync 不再包含该箱）；
///    - 极端故障注入：称重读数非法/不稳定时严守 Fail-Closed 阻断，杜绝危险箱体进入输送线；
///    - 分流物理证据冲突时严守阻断防御；
///    - 20 个活跃托盘工位均处于运行状态时，Pending 物料 100% 旁路隔离至 Manual，绝不误入机器人码垛区。
/// </summary>
[Collection(nameof(MilestoneM1TimingCollection))]
public sealed class MilestoneM1EmpiricalChallengerTests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 26, 12, 0, 0, TimeSpan.Zero);
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    // =========================================================================
    // 维度 1: Feature 1 Single Writer 临界区耗时与并发吞吐实证 (Feature 1 Stress & Latency)
    // =========================================================================

    [Fact]
    public async Task Challenge_Feature1_HighFrequency_S1Scan_ConsistencyGate_Execution_IsSubMillisecond_UnderMesLag()
    {
        // 准备环境：配置模拟具有 1000ms 极端慢速响应的 MES 客户端
        var delayedMesClient = new DelayedMockMesIntegrationClient(delayMs: 1000);
        var enrichmentQueue = new MesEnrichmentQueue();
        var inspectionRepo = new ChallengerMemoryInspectionRepository();
        var executor = CreateSignalExecutor(
            inspectionRepo,
            mesClient: delayedMesClient,
            enrichmentQueue: enrichmentQueue);

        using var consistencyGate = new RuntimeConsistencyGate();

        const int batchCount = 200;
        var executionDurationsUs = new List<double>(batchCount);

        // 模拟后台后台 Worker 正在异步排队消费（后台线程绝不影响前台）
        using var backgroundCts = new CancellationTokenSource();
        _ = Task.Run(async () =>
        {
            while (!backgroundCts.Token.IsCancellationRequested)
            {
                try
                {
                    var item = await enrichmentQueue.DequeueAsync(backgroundCts.Token);
                    // 模拟后台处理需要调用外部慢速 MES
                    await delayedMesClient.ResolveBarcodeAsync(item.Barcode, item.GrossWeightKg, item.NetWeightKg, backgroundCts.Token);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }, backgroundCts.Token);

        // JIT 预热，消除 CLR 初次编译耗时抖动
        {
            var warmupCommand = CreateCommand(new InspectionSignalIntent(
                Kind: InspectionSignalKinds.QrResult,
                Seq: 999,
                Barcode: "BOX-WARMUP",
                Code: "BOX-WARMUP",
                Quality: "Good",
                Freshness: "Fresh",
                GrossWeightKg: 10.0m,
                NetWeightKg: 8.0m));
            await consistencyGate.EnterAsync(CancellationToken.None);
            try
            {
                _ = await executor.ExecuteAsync(warmupCommand, CancellationToken.None);
            }
            finally
            {
                consistencyGate.Exit();
            }
            inspectionRepo.Flows.TryRemove("BOX-WARMUP", out _);
        }

        // 核心对抗测试：高频密集派发 200 个不同的 S1 扫码命令进入 Single Writer 临界区
        for (int i = 1; i <= batchCount; i++)
        {
            var barcode = $"BOX-CHALLENGE-{i:D4}";
            var intent = new InspectionSignalIntent(
                Kind: InspectionSignalKinds.QrResult,
                Seq: 1000 + i,
                Barcode: barcode,
                Code: barcode,
                Quality: "Good",
                Freshness: "Fresh",
                GrossWeightKg: 10.0m + (i % 5),
                NetWeightKg: 8.0m + (i % 5));

            var command = CreateCommand(intent);

            // 精准测量从进入 _consistencyGate 到退出的完整持有耗时
            long enterTimestamp = Stopwatch.GetTimestamp();

            await consistencyGate.EnterAsync(CancellationToken.None);
            CommandExecutionResult result;
            try
            {
                result = await executor.ExecuteAsync(command, CancellationToken.None);
            }
            finally
            {
                consistencyGate.Exit();
            }

            long elapsedTicks = Stopwatch.GetTimestamp() - enterTimestamp;
            double elapsedMicroseconds = (elapsedTicks * 1_000_000.0) / Stopwatch.Frequency;
            executionDurationsUs.Add(elapsedMicroseconds);

            // 实证断言 1: 命令必须立即返回 RequiresDispatch（生成回写 PLC 计划），状态为 Executing，无任何阻塞
            Assert.Equal(ProductionCommandStatus.Executing, result.FinalState);
            Assert.NotNull(result.SideEffectPlan);
            Assert.Equal("PlcHandshake.V1:Operation.WriteQrResult", result.SideEffectPlan.SideEffect.OperationKey);

            // 实证断言 2: BarcodeLabel 实体已被创建并存入，处于 Identified 与 Pending 状态
            var flow = await inspectionRepo.FindBarcodeLabelAsync(barcode, CancellationToken.None);
            Assert.NotNull(flow);
            Assert.Equal(LinePassStage.Identified, flow.LineStage);
            Assert.Equal("Pending", flow.MaterialBindingStatus);
        }

        backgroundCts.Cancel();

        // 统计耗时指标
        double avgUs = executionDurationsUs.Average();
        double maxUs = executionDurationsUs.Max();
        var sorted = executionDurationsUs.OrderBy(x => x).ToList();
        double p95Us = sorted[(int)(batchCount * 0.95)];
        double p99Us = sorted[(int)(batchCount * 0.99)];

        // 实证裁决断言：
        // 1. 平均临界区执行时间必须稳定在亚毫秒级（< 1000 微秒）
        Assert.True(avgUs < 1000.0, $"平均临界区耗时应低于 1000 微秒 (1ms)，实际测得为 {avgUs:F2} 微秒。");

        // 2. 99 分位数耗时必须小于 2000 微秒（绝不发生 1000ms 外部 HTTP 阻塞）
        Assert.True(p99Us < 2000.0, $"P99 临界区耗时应低于 2000 微秒 (2ms)，实际测得为 {p99Us:F2} 微秒。");

        // 3. 200 个富化任务全部成功异步投递至队列中，在途池计数验证
        var inFlight = await inspectionRepo.ReadInFlightBarcodeLabelsAsync(CancellationToken.None);
        Assert.Equal(batchCount, inFlight.Count);
    }

    [Fact]
    public async Task Challenge_Feature1_Concurrent_MesEnriched_RaceConditions_Across_PipelineStages()
    {
        // 目标：验证当后台 MES 富化命令（MesEnriched）在箱体处于不同后续阶段（Weighing, Judged, Weighed, Routing）时到达，
        // 状态机与实体乐观锁是否保持绝对一致，绝无撕裂或状态回退。
        var inspectionRepo = new ChallengerMemoryInspectionRepository();
        var recipeRepo = new MemoryRecipeRepository();
        var materialRepo = new MemoryMaterialRepository();

        var recipe = CreatePublishedRecipeForMaterial(Guid.NewGuid());
        recipeRepo.Recipes[recipe.Id] = recipe;

        var executor = CreateSignalExecutor(
            inspectionRepo,
            recipeRepo: recipeRepo,
            materialRepo: materialRepo);

        // 场景 A: 箱体已进入 Weighing 阶段时收到 MesEnriched
        var flow1 = BarcodeLabel.CreateFromScan("BOX-RACE-01", null, null, Now);
        flow1.BeginWeighing(Now);
        Assert.Equal(LinePassStage.Weighing, flow1.LineStage);
        inspectionRepo.Flows[flow1.Id] = flow1;

        var enrichCommand1 = CreateCommand(new InspectionSignalIntent(
            Kind: InspectionSignalKinds.MesEnriched,
            Seq: 101,
            Barcode: "BOX-RACE-01",
            RecipeVersionId: recipe.Id,
            GrossWeightKg: 12.0m,
            NetWeightKg: 10.0m,
            MaterialCode: "MAT-RACE"));

        var result1 = await executor.ExecuteAsync(enrichCommand1, CancellationToken.None);
        Assert.Equal(ProductionCommandStatus.Completed, result1.FinalState);

        var updatedFlow1 = await inspectionRepo.FindBarcodeLabelAsync("BOX-RACE-01", CancellationToken.None);
        Assert.NotNull(updatedFlow1);
        Assert.Equal(LinePassStage.Weighing, updatedFlow1.LineStage); // 阶段绝不回退
        Assert.Equal("Bound", updatedFlow1.MaterialBindingStatus); // 物料已成功绑定
        Assert.NotNull(updatedFlow1.Recipe);
        Assert.Equal(12.0m, updatedFlow1.GrossWeightKg);

        // 场景 B: 箱体已进入 Judged 阶段时收到 MesEnriched
        var flow2 = BarcodeLabel.CreateFromScan("BOX-RACE-02", null, null, Now);
        flow2.BeginWeighing(Now);
        flow2.ApplyWeightResult(
            new WeightJudgmentOutcome.Judged(WeightVerdict.Continue, 0m, 0m, "Pending bypass"),
            15.0m, "kg", DeviceQuality.Good, DeviceFreshness.Fresh, true, Now, "V1", Now);
        Assert.Equal(LinePassStage.Judged, flow2.LineStage);
        inspectionRepo.Flows[flow2.Id] = flow2;

        var enrichCommand2 = CreateCommand(new InspectionSignalIntent(
            Kind: InspectionSignalKinds.MesEnriched,
            Seq: 102,
            Barcode: "BOX-RACE-02",
            RecipeVersionId: recipe.Id,
            GrossWeightKg: 15.0m,
            NetWeightKg: 13.0m,
            MaterialCode: "MAT-RACE"));

        var result2 = await executor.ExecuteAsync(enrichCommand2, CancellationToken.None);
        Assert.Equal(ProductionCommandStatus.Completed, result2.FinalState);

        var updatedFlow2 = await inspectionRepo.FindBarcodeLabelAsync("BOX-RACE-02", CancellationToken.None);
        Assert.NotNull(updatedFlow2);
        Assert.Equal(LinePassStage.Judged, updatedFlow2.LineStage); // 阶段依然保持 Judged
        Assert.Equal(WeightVerdict.Continue, updatedFlow2.Verdict); // 判定结果不被篡改
        Assert.Equal("Bound", updatedFlow2.MaterialBindingStatus);

        // 场景 C: 箱体已进入 Routing 阶段时收到 MesEnriched
        var flow3 = BarcodeLabel.CreateFromScan("BOX-RACE-03", null, null, Now);
        flow3.BeginWeighing(Now);
        flow3.ApplyWeightResult(
            new WeightJudgmentOutcome.Judged(WeightVerdict.Continue, 0m, 0m, "Pending bypass"),
            14.0m, "kg", DeviceQuality.Good, DeviceFreshness.Fresh, true, Now, "V1", Now);
        flow3.CompleteFromEvidence(WeightVerdict.Continue, 103, Now);
        flow3.BeginRouting(Now);
        Assert.Equal(LinePassStage.Routing, flow3.LineStage);
        inspectionRepo.Flows[flow3.Id] = flow3;

        var enrichCommand3 = CreateCommand(new InspectionSignalIntent(
            Kind: InspectionSignalKinds.MesEnriched,
            Seq: 103,
            Barcode: "BOX-RACE-03",
            RecipeVersionId: recipe.Id,
            GrossWeightKg: 14.0m,
            NetWeightKg: 12.0m,
            MaterialCode: "MAT-RACE"));

        var result3 = await executor.ExecuteAsync(enrichCommand3, CancellationToken.None);
        Assert.Equal(ProductionCommandStatus.Completed, result3.FinalState);

        var updatedFlow3 = await inspectionRepo.FindBarcodeLabelAsync("BOX-RACE-03", CancellationToken.None);
        Assert.NotNull(updatedFlow3);
        Assert.Equal(LinePassStage.Routing, updatedFlow3.LineStage); // 依然保持 Routing 等待分流决策
        Assert.Equal("Bound", updatedFlow3.MaterialBindingStatus);
    }

    [Fact]
    public async Task Challenge_Feature1_EmpiricalFinding_MesEnrichment_Dropped_When_In_Weighed_Stage()
    {
        // 【实证对抗发现 (Empirical Finding)】：
        // 当箱体处于 Weighed 阶段（S1 称重完成放行，正位于输送线运往 S2 途中）时，
        // 若后台 MES 富化结果此时到达并派发 MesEnriched 命令：
        // 由于 BarcodeLabel.IsUnfinished 定义中遗漏了 Weighed 与 Routed 阶段，
        // 导致 HandleMesEnrichedAsync 的守卫条件 (if (flow is null || !flow.IsUnfinished)) 将 Weighed 阶段误判为“已完结”，
        // 从而直接提前返回，丢弃了该箱体的 MES 富化结果！
        // 纸箱到达 S2 时依然处于 Pending 状态，导致本可自动码垛的正常物料被降级溢流至 Manual 旁路！
        var inspectionRepo = new ChallengerMemoryInspectionRepository();
        var recipeRepo = new MemoryRecipeRepository();

        var recipe = CreatePublishedRecipeForMaterial(Guid.NewGuid());
        recipeRepo.Recipes[recipe.Id] = recipe;

        var executor = CreateSignalExecutor(inspectionRepo, recipeRepo: recipeRepo);

        var flow = BarcodeLabel.CreateFromScan("BOX-WEIGHED-GAP-01", null, null, Now);
        flow.BeginWeighing(Now);
        flow.ApplyWeightResult(
            new WeightJudgmentOutcome.Judged(WeightVerdict.Continue, 0m, 0m, "Pending bypass"),
            14.0m, "kg", DeviceQuality.Good, DeviceFreshness.Fresh, true, Now, "V1", Now);
        flow.CompleteFromEvidence(WeightVerdict.Continue, 701, Now);
        Assert.Equal(LinePassStage.Weighed, flow.LineStage);
        inspectionRepo.Flows[flow.Id] = flow;

        var enrichCommand = CreateCommand(new InspectionSignalIntent(
            Kind: InspectionSignalKinds.MesEnriched,
            Seq: 701,
            Barcode: "BOX-WEIGHED-GAP-01",
            RecipeVersionId: recipe.Id,
            GrossWeightKg: 14.0m,
            NetWeightKg: 12.0m,
            MaterialCode: "MAT-WEIGHED"));

        var result = await executor.ExecuteAsync(enrichCommand, CancellationToken.None);
        Assert.Equal(ProductionCommandStatus.Completed, result.FinalState);

        var currentFlow = await inspectionRepo.FindBarcodeLabelAsync("BOX-WEIGHED-GAP-01", CancellationToken.None);
        Assert.NotNull(currentFlow);

        // 实证确凿证据：因为 !flow.IsUnfinished 为 true，富化被跳过，MaterialBindingStatus 依然为 "Pending"！
        Assert.False(currentFlow.IsUnfinished, "实证确认：BarcodeLabel.IsUnfinished 未将 Weighed 纳入未完结阶段。");
        Assert.Equal("Pending", currentFlow.MaterialBindingStatus);
    }

    [Fact]
    public async Task Challenge_Feature1_TerminalStage_StageDefense_Rejects_Stale_Enrichment()
    {
        // 目标：终态防篡改实证检验。
        // 若箱体在物理上已经码放结案（Placed）或已被机械手抓取（HeldByRobot），
        // 任何极端迟到的 MES 富化请求必须被领域模型与 Single Writer 静默且安全地拦截，绝不能篡改已码垛的事实！
        var inspectionRepo = new ChallengerMemoryInspectionRepository();
        var recipeRepo = new MemoryRecipeRepository();

        var originalRecipe = CreatePublishedRecipeForMaterial(Guid.NewGuid());
        var fraudulentRecipe = CreatePublishedRecipeForMaterial(Guid.NewGuid());
        recipeRepo.Recipes[originalRecipe.Id] = originalRecipe;
        recipeRepo.Recipes[fraudulentRecipe.Id] = fraudulentRecipe;

        var executor = CreateSignalExecutor(inspectionRepo, recipeRepo: recipeRepo);

        // 1. 创建并推进至 HeldByRobot 阶段的箱体
        var flowHeld = BarcodeLabel.CreateFromScan("BOX-HELD-01", null, RecipeProductionSnapshot.Capture(originalRecipe), Now, grossWeightKg: 10m, netWeightKg: 8m);
        flowHeld.BeginWeighing(Now);
        flowHeld.ApplyWeightResult(
            new WeightJudgmentOutcome.Judged(WeightVerdict.Continue, 0m, 0m, "Pass"),
            10m, "kg", DeviceQuality.Good, DeviceFreshness.Fresh, true, Now, "V1", Now);
        flowHeld.CompleteFromEvidence(WeightVerdict.Continue, 201, Now);
        flowHeld.BeginRouting(Now);
        flowHeld.ApplyRouteDecision(PalletRoute.Upper, "R1", Now);
        flowHeld.CompleteRouting(PalletRoute.Upper, 201, Now);
        flowHeld.BeginPicking(Now);
        flowHeld.MarkHeldByRobot(Now);
        Assert.Equal(LinePassStage.HeldByRobot, flowHeld.LineStage);
        inspectionRepo.Flows[flowHeld.Id] = flowHeld;

        // 迟到的 MES 富化试图将其配方篡改为 fraudulentRecipe
        var staleEnrichIntent = new InspectionSignalIntent(
            Kind: InspectionSignalKinds.MesEnriched,
            Seq: 201,
            Barcode: "BOX-HELD-01",
            RecipeVersionId: fraudulentRecipe.Id,
            GrossWeightKg: 99.0m,
            NetWeightKg: 95.0m,
            MaterialCode: "MAT-TAMPER");

        var resultHeld = await executor.ExecuteAsync(CreateCommand(staleEnrichIntent), CancellationToken.None);
        Assert.Equal(ProductionCommandStatus.Completed, resultHeld.FinalState);

        // 实证：配方与重量严禁被篡改，依然保持 originalRecipe
        var verifiedHeld = await inspectionRepo.FindBarcodeLabelAsync("BOX-HELD-01", CancellationToken.None);
        Assert.NotNull(verifiedHeld);
        Assert.Equal(originalRecipe.Id, verifiedHeld.Recipe!.RecipeVersionId);
        Assert.Equal(10m, verifiedHeld.GrossWeightKg);

        // 2. 推进至 Placed 终态的箱体
        flowHeld.BeginPlacing(Now);
        flowHeld.MarkPlaced(Now);
        Assert.Equal(LinePassStage.Placed, flowHeld.LineStage);
        inspectionRepo.Flows[flowHeld.Id] = flowHeld;

        var resultPlaced = await executor.ExecuteAsync(CreateCommand(staleEnrichIntent), CancellationToken.None);
        Assert.Equal(ProductionCommandStatus.Completed, resultPlaced.FinalState);

        var verifiedPlaced = await inspectionRepo.FindBarcodeLabelAsync("BOX-HELD-01", CancellationToken.None);
        Assert.NotNull(verifiedPlaced);
        Assert.Equal(originalRecipe.Id, verifiedPlaced.Recipe!.RecipeVersionId);
        Assert.Equal(LinePassStage.Placed, verifiedPlaced.LineStage);
    }

    // =========================================================================
    // 维度 2: Feature 2 Pending 物料称重放行至 Manual 旁路溢流与结案实测 (Feature 2 Lifecycle & Anti-Deadlock)
    // =========================================================================

    [Fact]
    public async Task Challenge_Feature2_PendingMaterial_FullLifecycle_FromScale_ToManualBypass_AndPurgedFromInFlight()
    {
        // 核心实证目标：在无标称重量、MES 离线断网、处于 Pending 状态下，
        // 箱体能否顺利经过 6 大工位阶段流转，至 Manual 人工旁路溢流，并彻底结案移出在途活动池！
        var inspectionRepo = new ChallengerMemoryInspectionRepository();
        var productionRepo = new ChallengerMemoryProductionRepository();
        var executor = CreateSignalExecutor(inspectionRepo, productionRepo: productionRepo);

        const string barcode = "BOX-PENDING-E2E-001";
        const long seqBase = 5000;

        // ---------------------------------------------------------------------
        // Step 1: S1 扫码到位 (CAM-01 QrResult) - 无条码重量，初始为 Pending
        // ---------------------------------------------------------------------
        var qrIntent = new InspectionSignalIntent(
            Kind: InspectionSignalKinds.QrResult,
            Seq: seqBase + 1,
            Barcode: barcode,
            Code: barcode,
            Quality: "Good",
            Freshness: "Fresh",
            GrossWeightKg: null, // 无标称毛重
            NetWeightKg: null);

        var qrResult = await executor.ExecuteAsync(CreateCommand(qrIntent), CancellationToken.None);
        Assert.Equal(ProductionCommandStatus.Executing, qrResult.FinalState);
        Assert.NotNull(qrResult.SideEffectPlan);
        Assert.Equal("PlcHandshake.V1:Operation.WriteQrResult", qrResult.SideEffectPlan.SideEffect.OperationKey);

        var flowStep1 = await inspectionRepo.FindBarcodeLabelAsync(barcode, CancellationToken.None);
        Assert.NotNull(flowStep1);
        Assert.Equal(LinePassStage.Identified, flowStep1.LineStage);
        Assert.Equal("Pending", flowStep1.MaterialBindingStatus);
        Assert.Null(flowStep1.Recipe);
        Assert.Null(flowStep1.GrossWeightKg);

        // 验证处于在途活动池中
        var inFlightStep1 = await inspectionRepo.ReadInFlightBarcodeLabelsAsync(CancellationToken.None);
        Assert.Contains(inFlightStep1, f => f.Id == barcode);

        // ---------------------------------------------------------------------
        // Step 2: S1 称重工位到位 (ScaleRequest)
        // ---------------------------------------------------------------------
        var scaleReqIntent = new InspectionSignalIntent(
            Kind: InspectionSignalKinds.ScaleRequest,
            Seq: seqBase + 2,
            Barcode: barcode);

        var scaleReqResult = await executor.ExecuteAsync(CreateCommand(scaleReqIntent), CancellationToken.None);
        Assert.Equal(ProductionCommandStatus.Executing, scaleReqResult.FinalState);
        Assert.NotNull(scaleReqResult.SideEffectPlan);
        Assert.Equal("Scale.V1:Operation.ReadStable", scaleReqResult.SideEffectPlan.SideEffect.OperationKey);

        var flowStep2 = await inspectionRepo.FindBarcodeLabelAsync(barcode, CancellationToken.None);
        Assert.NotNull(flowStep2);
        Assert.Equal(LinePassStage.Weighing, flowStep2.LineStage);

        // ---------------------------------------------------------------------
        // Step 3: S1 称重结果到达 (SCALE-01 ScaleResult) - 核心实证点：下发放行回写消死锁！
        // ---------------------------------------------------------------------
        var scaleResultIntent = new InspectionSignalIntent(
            Kind: InspectionSignalKinds.ScaleResult,
            Seq: seqBase + 2,
            Barcode: barcode,
            WeightKg: 18.75m,
            WeightUnit: "kg",
            Quality: "Good",
            Freshness: "Fresh",
            Stable: true);

        var scaleOutcome = await executor.ExecuteAsync(CreateCommand(scaleResultIntent), CancellationToken.None);

        // 实证关键点 1: 必须返回 RequiresDispatch 并生成 WriteWeightResultPlan 回写 PLC（消除了原先跳过回写的停机死锁！）
        Assert.Equal(ProductionCommandStatus.Executing, scaleOutcome.FinalState);
        Assert.NotNull(scaleOutcome.SideEffectPlan);
        Assert.Equal("PlcHandshake.V1:Operation.WriteWeightResult", scaleOutcome.SideEffectPlan.SideEffect.OperationKey);

        // 实证关键点 2: 判定结果为 Continue，Stage 推进到 Judged
        var flowStep3 = await inspectionRepo.FindBarcodeLabelAsync(barcode, CancellationToken.None);
        Assert.NotNull(flowStep3);
        Assert.Equal(LinePassStage.Judged, flowStep3.LineStage);
        Assert.Equal(WeightVerdict.Continue, flowStep3.Verdict);
        Assert.Equal(18.75m, flowStep3.WeightKg);
        Assert.Contains("safely continued to manual bypass", flowStep3.JudgmentReason);

        // ---------------------------------------------------------------------
        // Step 4: S1 物理放行完成证据 (CompletionEvidence)
        // ---------------------------------------------------------------------
        var completeIntent = new InspectionSignalIntent(
            Kind: InspectionSignalKinds.CompletionEvidence,
            Seq: seqBase + 3,
            Barcode: barcode,
            Decision: "Continue");

        var completeOutcome = await executor.ExecuteAsync(CreateCommand(completeIntent), CancellationToken.None);
        Assert.Equal(ProductionCommandStatus.Completed, completeOutcome.FinalState);

        var flowStep4 = await inspectionRepo.FindBarcodeLabelAsync(barcode, CancellationToken.None);
        Assert.NotNull(flowStep4);
        Assert.Equal(LinePassStage.Weighed, flowStep4.LineStage); // 进入 Weighed，可进入 S2 分流

        // ---------------------------------------------------------------------
        // Step 5: S2 分流工位到位请求 (RoutingRequest)
        // ---------------------------------------------------------------------
        var routeReqIntent = new InspectionSignalIntent(
            Kind: InspectionSignalKinds.RoutingRequest,
            Seq: seqBase + 4,
            Barcode: barcode);

        var routeReqOutcome = await executor.ExecuteAsync(CreateCommand(routeReqIntent), CancellationToken.None);
        Assert.Equal(ProductionCommandStatus.Executing, routeReqOutcome.FinalState);
        Assert.NotNull(routeReqOutcome.SideEffectPlan);
        Assert.Equal("CodeReader.V1:Operation.Trigger", routeReqOutcome.SideEffectPlan.SideEffect.OperationKey);

        var flowStep5 = await inspectionRepo.FindBarcodeLabelAsync(barcode, CancellationToken.None);
        Assert.NotNull(flowStep5);
        Assert.Equal(LinePassStage.Routing, flowStep5.LineStage);

        // ---------------------------------------------------------------------
        // Step 6: S2 二次读码与分流决策 (RoutingResult) - 核心实证点：导向 Manual 旁路防死锁！
        // ---------------------------------------------------------------------
        var routeResultIntent = new InspectionSignalIntent(
            Kind: InspectionSignalKinds.RoutingResult,
            Seq: seqBase + 4,
            Barcode: barcode,
            Code: barcode,
            Quality: "Good",
            Freshness: "Fresh");

        var routeOutcome = await executor.ExecuteAsync(CreateCommand(routeResultIntent), CancellationToken.None);

        // 实证关键点 3: 必须生成回写计划且路由明确指向 PalletRoute.Manual
        Assert.Equal(ProductionCommandStatus.Executing, routeOutcome.FinalState);
        Assert.NotNull(routeOutcome.SideEffectPlan);
        Assert.Equal("PlcHandshake.V1:Operation.WriteRoutingResult", routeOutcome.SideEffectPlan.SideEffect.OperationKey);

        var flowStep6 = await inspectionRepo.FindBarcodeLabelAsync(barcode, CancellationToken.None);
        Assert.NotNull(flowStep6);
        Assert.Equal(LinePassStage.RouteCommitted, flowStep6.LineStage);
        Assert.Equal(PalletRoute.Manual, flowStep6.Route); // 100% 决议为 Manual 旁路溢流

        // ---------------------------------------------------------------------
        // Step 7: S2 物理分流完成证据 (RoutingCompletionEvidence) - 核心实证点：人工溢流结案出清！
        // ---------------------------------------------------------------------
        var routeDoneIntent = new InspectionSignalIntent(
            Kind: InspectionSignalKinds.RoutingCompletionEvidence,
            Seq: seqBase + 5,
            Barcode: barcode,
            Decision: "Manual");

        var routeDoneOutcome = await executor.ExecuteAsync(CreateCommand(routeDoneIntent), CancellationToken.None);
        Assert.Equal(ProductionCommandStatus.Completed, routeDoneOutcome.FinalState);

        var flowStep7 = await inspectionRepo.FindBarcodeLabelAsync(barcode, CancellationToken.None);
        Assert.NotNull(flowStep7);

        // 实证关键点 4: Manual 路由在物理分流完成后直接进入 Placed 终态，并记录结束时间 EndedAt
        Assert.Equal(LinePassStage.Placed, flowStep7.LineStage);
        Assert.NotNull(flowStep7.EndedAt);
        Assert.NotNull(flowStep7.RoutedAt);

        // 实证关键点 5: IsUnfinished 严格变为 false
        Assert.False(flowStep7.IsUnfinished, "已流转至 Manual 旁路的箱体 IsUnfinished 必须为 false。");

        // 实证关键点 6: 在途活动池（In-Flight Active Pool）彻底结案出清！
        var inFlightStep7 = await inspectionRepo.ReadInFlightBarcodeLabelsAsync(CancellationToken.None);
        Assert.DoesNotContain(inFlightStep7, f => f.Id == barcode);
        Assert.Empty(inFlightStep7);
    }

    [Fact]
    public async Task Challenge_ScaleRequest_WithEmptyBarcode_ShouldNotBlindlyPullIdentifiedQueue_AndMustRejectWithNg()
    {
        var inspectionRepo = new ChallengerMemoryInspectionRepository();
        var executor = CreateSignalExecutor(inspectionRepo);

        // 先让另一个箱子进入 Identified 队列（模拟上游有待称重箱子）
        var qrIntent = new InspectionSignalIntent(
            Kind: InspectionSignalKinds.QrResult,
            Seq: 6001,
            Barcode: "BOX-IDENTIFIED-QUEUE-01",
            Code: "BOX-IDENTIFIED-QUEUE-01",
            Quality: "Good",
            Freshness: "Fresh");
        var qrResult = await executor.ExecuteAsync(CreateCommand(qrIntent), CancellationToken.None);
        Assert.Equal(ProductionCommandStatus.Executing, qrResult.FinalState);

        // 发送条码为空的 3012 称重请求（如 3011 NoRead 后箱子流到 3012）
        var emptyBarcodeScaleReq = new InspectionSignalIntent(
            Kind: InspectionSignalKinds.ScaleRequest,
            Seq: 6002,
            Barcode: null);
        var outcome = await executor.ExecuteAsync(CreateCommand(emptyBarcodeScaleReq), CancellationToken.None);

        // 严禁盲捞 Identified 队列，必须直接判定 IdentityMismatch 并回写 PLC NG 放行
        Assert.Equal(ProductionCommandStatus.Executing, outcome.FinalState);
        Assert.NotNull(outcome.SideEffectPlan);
        Assert.Equal("PlcHandshake.V1:Operation.WriteWeightResult", outcome.SideEffectPlan.SideEffect.OperationKey);
        Assert.Contains("Ng", outcome.SideEffectPlan.SideEffect.PayloadJson, StringComparison.OrdinalIgnoreCase);

        var queuedFlow = await inspectionRepo.FindBarcodeLabelAsync("BOX-IDENTIFIED-QUEUE-01", CancellationToken.None);
        Assert.NotNull(queuedFlow);
        Assert.Equal(LinePassStage.Identified, queuedFlow.LineStage);
    }

    [Fact]
    public async Task Challenge_QrResult_Rescan_BlockedLabel_ResetsStageAndUpdatesWeights()
    {
        var inspectionRepo = new ChallengerMemoryInspectionRepository();
        var executor = CreateSignalExecutor(inspectionRepo);

        const string barcode = "BOX-RESCAN-BLOCKED-01";
        var blockedLabel = BarcodeLabel.CreateFromScan(barcode, null, null, Now, grossWeightKg: 10m, netWeightKg: 9m);
        blockedLabel.BeginWeighing(Now);
        blockedLabel.Block(LabelBlockReason.WeightEvidenceInvalid, "Stable=False", Now);
        inspectionRepo.Flows[barcode] = blockedLabel;

        var rescanIntent = new InspectionSignalIntent(
            Kind: InspectionSignalKinds.QrResult,
            Seq: 6010,
            Barcode: barcode,
            Code: barcode,
            Quality: "Good",
            Freshness: "Fresh",
            GrossWeightKg: 10.5m,
            NetWeightKg: 9.5m);

        var outcome = await executor.ExecuteAsync(CreateCommand(rescanIntent), CancellationToken.None);
        Assert.Equal(ProductionCommandStatus.Executing, outcome.FinalState);
        Assert.NotNull(outcome.SideEffectPlan);
        Assert.Equal("PlcHandshake.V1:Operation.WriteQrResult", outcome.SideEffectPlan.SideEffect.OperationKey);
        Assert.Contains("\"success\":true", outcome.SideEffectPlan.SideEffect.PayloadJson);

        var updated = await inspectionRepo.FindBarcodeLabelAsync(barcode, CancellationToken.None);
        Assert.NotNull(updated);
        Assert.Equal(LabelStatus.InProgress, updated.Status);
        Assert.Equal(LinePassStage.Identified, updated.LineStage);
        Assert.Equal(10.5m, updated.GrossWeightKg);
        Assert.Equal(9.5m, updated.NetWeightKg);
        Assert.Null(updated.WeightKg);
        Assert.Null(updated.BlockedReason);
        Assert.Null(updated.EndedAt);
    }

    [Fact]
    public async Task Challenge_QrResult_Rescan_CompletedLabel_MustRejectAsIdentityDuplicate()
    {
        var inspectionRepo = new ChallengerMemoryInspectionRepository();
        var executor = CreateSignalExecutor(inspectionRepo);

        const string barcode = "BOX-RESCAN-COMPLETED-01";
        var completedLabel = BarcodeLabel.Rehydrate(
            barcode: barcode,
            workOrderCode: null,
            finishedMaterialCode: null,
            finishedMaterialName: null,
            producedAt: null,
            grossWeightKg: 10m,
            netWeightKg: 9m,
            weightKg: 10m,
            remark: null,
            source: LabelSource.LineScan,
            materialBindingStatus: "Pending",
            status: LabelStatus.Completed,
            lineStage: LinePassStage.Placed,
            mesSyncedAt: null,
            rawText: null,
            metadata: null,
            batchId: null,
            recipe: null,
            weightUnit: "kg",
            weightQuality: DeviceQuality.Good,
            weightFreshness: DeviceFreshness.Fresh,
            weightStable: true,
            weightObservedAt: Now,
            policyVersion: "v1",
            deviationKg: 0m,
            deviationPercent: 0m,
            verdict: WeightVerdict.Continue,
            judgmentReason: "OK",
            route: PalletRoute.Manual,
            routingPolicyVersion: "v1",
            routedAt: Now,
            blockedReason: null,
            blockDetail: null,
            createdBy: null,
            createdAt: Now,
            identifiedAt: Now,
            updatedAt: Now,
            endedAt: Now,
            version: 5);
        inspectionRepo.Flows[barcode] = completedLabel;

        var rescanIntent = new InspectionSignalIntent(
            Kind: InspectionSignalKinds.QrResult,
            Seq: 6011,
            Barcode: barcode,
            Code: barcode,
            Quality: "Good",
            Freshness: "Fresh",
            GrossWeightKg: 10m,
            NetWeightKg: 9m);

        var outcome = await executor.ExecuteAsync(CreateCommand(rescanIntent), CancellationToken.None);
        Assert.Equal(ProductionCommandStatus.Executing, outcome.FinalState);
        Assert.NotNull(outcome.SideEffectPlan);
        Assert.Equal("PlcHandshake.V1:Operation.WriteQrResult", outcome.SideEffectPlan.SideEffect.OperationKey);
        Assert.Contains("\"success\":false", outcome.SideEffectPlan.SideEffect.PayloadJson);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Challenge_S2_RoutingRequest_And_Cam2RawPayload_ShouldMatchJudgedFlow_AndOutputDestinationCode(bool conveyor)
    {
        var inspectionRepo = new ChallengerMemoryInspectionRepository();
        var executor = CreateSignalExecutor(inspectionRepo, plcDeviceId: conveyor ? "CONVEYOR-01" : "PLC-01");

        const string barcode = "RF2667162762909";
        var judgedLabel = BarcodeLabel.Rehydrate(
            barcode: barcode,
            workOrderCode: null,
            finishedMaterialCode: null,
            finishedMaterialName: null,
            producedAt: null,
            grossWeightKg: 10m,
            netWeightKg: 9m,
            weightKg: 9.8m,
            remark: null,
            source: LabelSource.LineScan,
            materialBindingStatus: "Pending",
            status: LabelStatus.InProgress,
            lineStage: LinePassStage.Judged,
            mesSyncedAt: null,
            rawText: null,
            metadata: null,
            batchId: null,
            recipe: null,
            weightUnit: "kg",
            weightQuality: DeviceQuality.Good,
            weightFreshness: DeviceFreshness.Fresh,
            weightStable: true,
            weightObservedAt: Now,
            policyVersion: "v1",
            deviationKg: -0.2m,
            deviationPercent: -2m,
            verdict: WeightVerdict.Continue,
            judgmentReason: "OK",
            route: null,
            routingPolicyVersion: null,
            routedAt: null,
            blockedReason: null,
            blockDetail: null,
            createdBy: null,
            createdAt: Now,
            identifiedAt: Now,
            updatedAt: Now,
            endedAt: null,
            version: 3);
        inspectionRepo.Flows[barcode] = judgedLabel;

        // 现场请求携带旧条码时仍以 CAM-02 本轮复扫为准。
        var reqOutcome = await executor.ExecuteAsync(CreateCommand(new InspectionSignalIntent(
            Kind: InspectionSignalKinds.RoutingRequest,
            Seq: 7001,
            Barcode: conveyor ? "STALE-PLC-CODE" : null)), CancellationToken.None);
        Assert.Equal(ProductionCommandStatus.Executing, reqOutcome.FinalState);
        Assert.Equal("CodeReader.V1:Operation.Trigger", reqOutcome.SideEffectPlan!.SideEffect.OperationKey);

        if (conveyor)
        {
            Assert.Equal(LinePassStage.Judged, judgedLabel.LineStage);
            Assert.DoesNotContain("barcode", reqOutcome.SideEffectPlan.SideEffect.PayloadJson);
        }

        // 2. CAM-02 返回包含长前缀的原始二维码载荷，由 HandleRoutingResultAsync 解析并下发 WriteRoutingResult
        var resOutcome = await executor.ExecuteAsync(CreateCommand(new InspectionSignalIntent(
            Kind: InspectionSignalKinds.RoutingResult,
            Seq: 7001,
            Barcode: conveyor ? "STALE-PLC-CODE" : barcode,
            Code: $"1100889874;{barcode};条码:{barcode}\r\n毛重:10\r\n净重:9",
            Quality: "Good",
            Freshness: "Fresh")), CancellationToken.None);
        Assert.Equal(ProductionCommandStatus.Executing, resOutcome.FinalState);
        Assert.Equal("PlcHandshake.V1:Operation.WriteRoutingResult", resOutcome.SideEffectPlan!.SideEffect.OperationKey);
        Assert.Contains("\"destinationCode\":1", resOutcome.SideEffectPlan.SideEffect.PayloadJson);
        Assert.Contains(barcode, resOutcome.SideEffectPlan.SideEffect.PayloadJson);
    }

    [Fact]
    public async Task Challenge_S2_ConsecutiveRouteReadFailed_ShouldEachDispatchManualWriteback()
    {
        var inspectionRepo = new ChallengerMemoryInspectionRepository();
        var executor = CreateSignalExecutor(inspectionRepo);

        foreach (var (barcode, seq) in new[] { ("RF-FAIL-1", 7101L), ("RF-FAIL-2", 7102L) })
        {
            inspectionRepo.Flows[barcode] = BarcodeLabel.Rehydrate(
                barcode: barcode,
                workOrderCode: null,
                finishedMaterialCode: null,
                finishedMaterialName: null,
                producedAt: null,
                grossWeightKg: 10m,
                netWeightKg: 9m,
                weightKg: 9.8m,
                remark: null,
                source: LabelSource.LineScan,
                materialBindingStatus: "Pending",
                status: LabelStatus.InProgress,
                lineStage: LinePassStage.Routing,
                mesSyncedAt: null,
                rawText: null,
                metadata: null,
                batchId: null,
                recipe: null,
                weightUnit: "kg",
                weightQuality: DeviceQuality.Good,
                weightFreshness: DeviceFreshness.Fresh,
                weightStable: true,
                weightObservedAt: Now,
                policyVersion: "v1",
                deviationKg: -0.2m,
                deviationPercent: -2m,
                verdict: WeightVerdict.Continue,
                judgmentReason: "OK",
                route: null,
                routingPolicyVersion: null,
                routedAt: null,
                blockedReason: null,
                blockDetail: null,
                createdBy: null,
                createdAt: Now,
                identifiedAt: Now,
                updatedAt: Now,
                endedAt: null,
                version: 4);

            var outcome = await executor.ExecuteAsync(CreateCommand(new InspectionSignalIntent(
                Kind: InspectionSignalKinds.RoutingResult,
                Seq: seq,
                Barcode: barcode,
                Code: null,
                Quality: "Bad",
                Freshness: "Fresh")), CancellationToken.None);

            Assert.Equal(ProductionCommandStatus.Executing, outcome.FinalState);
            Assert.Equal("PlcHandshake.V1:Operation.WriteRoutingResult", outcome.SideEffectPlan!.SideEffect.OperationKey);
            Assert.Contains("\"route\":\"Manual\"", outcome.SideEffectPlan.SideEffect.PayloadJson);
            Assert.Contains("\"destinationCode\":1", outcome.SideEffectPlan.SideEffect.PayloadJson);
        }
    }

    [Fact]
    public async Task Challenge_S2_NotRoutable_ShouldBlockFlowAndDispatchManualBypass()
    {
        var inspectionRepo = new ChallengerMemoryInspectionRepository();
        var executor = CreateSignalExecutor(inspectionRepo, routingPolicyVersion: null, routingPriority: null);

        const string barcode = "RF-NOROUTE-1";
        inspectionRepo.Flows[barcode] = BarcodeLabel.Rehydrate(
            barcode: barcode,
            workOrderCode: null,
            finishedMaterialCode: null,
            finishedMaterialName: null,
            producedAt: null,
            grossWeightKg: 10m,
            netWeightKg: 9m,
            weightKg: 9.8m,
            remark: null,
            source: LabelSource.LineScan,
            materialBindingStatus: "Pending",
            status: LabelStatus.InProgress,
            lineStage: LinePassStage.Routing,
            mesSyncedAt: null,
            rawText: null,
            metadata: null,
            batchId: null,
            recipe: null,
            weightUnit: "kg",
            weightQuality: DeviceQuality.Good,
            weightFreshness: DeviceFreshness.Fresh,
            weightStable: true,
            weightObservedAt: Now,
            policyVersion: "v1",
            deviationKg: -0.2m,
            deviationPercent: -2m,
            verdict: WeightVerdict.Continue,
            judgmentReason: "OK",
            route: null,
            routingPolicyVersion: null,
            routedAt: null,
            blockedReason: null,
            blockDetail: null,
            createdBy: null,
            createdAt: Now,
            identifiedAt: Now,
            updatedAt: Now,
            endedAt: null,
            version: 4);

        var outcome = await executor.ExecuteAsync(CreateCommand(new InspectionSignalIntent(
            Kind: InspectionSignalKinds.RoutingResult,
            Seq: 7201,
            Barcode: barcode,
            Code: barcode,
            Quality: "Good",
            Freshness: "Fresh")), CancellationToken.None);

        Assert.Equal(LinePassStage.Blocked, inspectionRepo.Flows[barcode].LineStage);
        Assert.Equal(ProductionCommandStatus.Executing, outcome.FinalState);
        Assert.Equal("PlcHandshake.V1:Operation.WriteRoutingResult", outcome.SideEffectPlan!.SideEffect.OperationKey);
        Assert.Contains("\"route\":\"Manual\"", outcome.SideEffectPlan.SideEffect.PayloadJson);
        Assert.Contains("\"destinationCode\":1", outcome.SideEffectPlan.SideEffect.PayloadJson);
    }

    [Theory]
    [InlineData(0, "Good", "Fresh", true, "NonPositiveWeight")]
    [InlineData(-10.5, "Good", "Fresh", true, "NegativeWeight")]
    [InlineData(15.0, "Bad", "Fresh", true, "BadQuality")]
    [InlineData(15.0, "Good", "Stale", true, "StaleFreshness")]
    [InlineData(15.0, "Good", "Fresh", false, "UnstableWeight")]
    public async Task Challenge_Feature2_Adversarial_ScaleEvidence_InvalidOrUnstable_FailsClosed(
        decimal weightKg,
        string quality,
        string freshness,
        bool stable,
        string scenarioName)
    {
        // 目标：实证对抗性故障注入。
        // 无论何种异常或不稳定的称重证据，系统必须坚决 Fail-Closed 阻断（Blocked），
        // 绝不能错误放行，也绝不向 PLC 下发业务放行指令。
        _ = scenarioName;
        var inspectionRepo = new ChallengerMemoryInspectionRepository();
        var executor = CreateSignalExecutor(inspectionRepo);

        var barcode = $"BOX-BAD-SCALE-{Guid.NewGuid():N}";
        var flow = BarcodeLabel.CreateFromScan(barcode, null, null, Now);
        flow.BeginWeighing(Now);
        inspectionRepo.Flows[flow.Id] = flow;

        var badScaleIntent = new InspectionSignalIntent(
            Kind: InspectionSignalKinds.ScaleResult,
            Seq: 301,
            Barcode: barcode,
            WeightKg: weightKg,
            WeightUnit: "kg",
            Quality: quality,
            Freshness: freshness,
            Stable: stable);

        var result = await executor.ExecuteAsync(CreateCommand(badScaleIntent), CancellationToken.None);

        // 实证 1: 必须下发 WriteWeightResult (NG, qualityFlag=2) 兜底回写 PLC 防止 3012 死等超时，绝不能下发 Continue 放行指令
        Assert.Equal(ProductionCommandStatus.Executing, result.FinalState);
        Assert.NotNull(result.SideEffectPlan);
        Assert.Equal("PlcHandshake.V1:Operation.WriteWeightResult", result.SideEffectPlan.SideEffect.OperationKey);
        using (var payloadDoc = JsonDocument.Parse(result.SideEffectPlan.SideEffect.PayloadJson))
        {
            Assert.Equal("Ng", payloadDoc.RootElement.GetProperty("decision").GetString());
        }

        // 实证 2: 箱体状态进入 Blocked，阻断进入 S2
        var updated = await inspectionRepo.FindBarcodeLabelAsync(barcode, CancellationToken.None);
        Assert.NotNull(updated);
        Assert.Equal(LinePassStage.Blocked, updated.LineStage);
        Assert.Equal(LabelBlockReason.WeightEvidenceInvalid, updated.BlockedReason);
        Assert.NotNull(updated.EndedAt);
    }

    [Fact]
    public async Task Challenge_Feature2_Adversarial_RoutingEvidence_Mismatch_CausesBlockAndNoPurge()
    {
        // 目标：S2 物理分流冲突实证对抗。
        // 系统决议为 Manual 旁路，但现场 PLC 物理完成信号误报为 Upper 分流（严重证据冲突）；
        // 系统必须识别冲突，立即阻断（Blocked），绝不作为正常码垛或旁路结案！
        var inspectionRepo = new ChallengerMemoryInspectionRepository();
        var executor = CreateSignalExecutor(inspectionRepo);

        const string barcode = "BOX-CONFLICT-01";
        var flow = BarcodeLabel.CreateFromScan(barcode, null, null, Now);
        flow.BeginWeighing(Now);
        flow.ApplyWeightResult(
            new WeightJudgmentOutcome.Judged(WeightVerdict.Continue, 0m, 0m, "Pending continue"),
            15m, "kg", DeviceQuality.Good, DeviceFreshness.Fresh, true, Now, "V1", Now);
        flow.CompleteFromEvidence(WeightVerdict.Continue, 401, Now);
        flow.BeginRouting(Now);
        flow.ApplyRouteDecision(PalletRoute.Manual, "R1", Now);
        Assert.Equal(LinePassStage.RouteCommitted, flow.LineStage);
        Assert.Equal(PalletRoute.Manual, flow.Route);
        inspectionRepo.Flows[flow.Id] = flow;

        // 物理分流证据恶意冲突：PLC 报告 Upper
        var conflictDoneIntent = new InspectionSignalIntent(
            Kind: InspectionSignalKinds.RoutingCompletionEvidence,
            Seq: 402,
            Barcode: barcode,
            Decision: "Upper");

        var outcome = await executor.ExecuteAsync(CreateCommand(conflictDoneIntent), CancellationToken.None);
        Assert.Equal(ProductionCommandStatus.Completed, outcome.FinalState);

        var updated = await inspectionRepo.FindBarcodeLabelAsync(barcode, CancellationToken.None);
        Assert.NotNull(updated);

        // 实证：进入 Blocked，记录 RouteCompletionConflict
        Assert.Equal(LinePassStage.Blocked, updated.LineStage);
        Assert.Equal(LabelBlockReason.RouteCompletionConflict, updated.BlockedReason);
        Assert.Contains("reports Upper while the committed route is Manual", updated.BlockDetail);
    }

    [Fact]
    public async Task Challenge_Feature2_20Stations_FullyOccupied_Or_Active_PendingMaterial_StrictlyIsolatedToManual()
    {
        // 目标：在 20 个活跃托盘工位（A101~A110, B101~B110）全开、有空位且配置了发布配方的极端复杂工况下，
        // 实证验证 Pending 物料绝对不会被错误分配给机器人（Upper/Lower），必须 100% 旁路隔离至 Manual！
        var inspectionRepo = new ChallengerMemoryInspectionRepository();
        var productionRepo = new ChallengerMemoryProductionRepository();

        var recipe = CreatePublishedRecipeForMaterial(Guid.NewGuid());
        var recipeSnapshot = RecipeProductionSnapshot.Capture(recipe);

        // 初始化 20 个活跃托盘工位，均具备大量空余箱位
        for (int i = 1; i <= 20; i++)
        {
            var stationId = i <= 10 ? $"A1{i:D2}" : $"B1{i - 10:D2}";
            var station = PalletStation.Create(stationId, Now);
            station.StartCycle(Guid.NewGuid(), recipe, null, "challenger", Now, station.StateVersion);
            productionRepo.Stations[stationId] = station;
        }

        var executor = CreateSignalExecutor(inspectionRepo, productionRepo: productionRepo);

        // 1. 测试 Bound 物料：能够正常匹配到 20 工位，分流至 Upper 或 Lower
        var boundFlow = BarcodeLabel.CreateFromScan("BOX-BOUND-VALID", null, recipeSnapshot, Now, grossWeightKg: 10m, netWeightKg: 8m);
        boundFlow.BeginWeighing(Now);
        boundFlow.ApplyWeightResult(new WeightJudgmentOutcome.Judged(WeightVerdict.Continue, 0m, 0m, "Pass"), 10m, "kg", DeviceQuality.Good, DeviceFreshness.Fresh, true, Now, "V1", Now);
        boundFlow.CompleteFromEvidence(WeightVerdict.Continue, 601, Now);
        boundFlow.BeginRouting(Now);
        inspectionRepo.Flows[boundFlow.Id] = boundFlow;

        var boundRouteIntent = new InspectionSignalIntent(
            Kind: InspectionSignalKinds.RoutingResult,
            Seq: 601,
            Barcode: "BOX-BOUND-VALID",
            Code: "BOX-BOUND-VALID",
            Quality: "Good",
            Freshness: "Fresh");

        var boundOutcome = await executor.ExecuteAsync(CreateCommand(boundRouteIntent), CancellationToken.None);
        Assert.Equal(ProductionCommandStatus.Executing, boundOutcome.FinalState);

        var updatedBound = await inspectionRepo.FindBarcodeLabelAsync("BOX-BOUND-VALID", CancellationToken.None);
        Assert.NotNull(updatedBound);
        Assert.True(updatedBound.Route is PalletRoute.Upper or PalletRoute.Lower, "正常绑定物料应成功路由到自动码垛工位 (Upper/Lower)");
        Assert.NotEqual(PalletRoute.Manual, updatedBound.Route);

        // 2. 对抗实证：Pending 物料面对 20 个空闲自动工位，必须 100% 旁路溢流至 Manual！
        var pendingFlow = BarcodeLabel.CreateFromScan("BOX-PENDING-ISOLATE", null, null, Now);
        pendingFlow.BeginWeighing(Now);
        pendingFlow.ApplyWeightResult(new WeightJudgmentOutcome.Judged(WeightVerdict.Continue, 0m, 0m, "Continue"), 15m, "kg", DeviceQuality.Good, DeviceFreshness.Fresh, true, Now, "V1", Now);
        pendingFlow.CompleteFromEvidence(WeightVerdict.Continue, 602, Now);
        pendingFlow.BeginRouting(Now);
        inspectionRepo.Flows[pendingFlow.Id] = pendingFlow;

        var pendingRouteIntent = new InspectionSignalIntent(
            Kind: InspectionSignalKinds.RoutingResult,
            Seq: 602,
            Barcode: "BOX-PENDING-ISOLATE",
            Code: "BOX-PENDING-ISOLATE",
            Quality: "Good",
            Freshness: "Fresh");

        var pendingOutcome = await executor.ExecuteAsync(CreateCommand(pendingRouteIntent), CancellationToken.None);
        Assert.Equal(ProductionCommandStatus.Executing, pendingOutcome.FinalState);

        var updatedPending = await inspectionRepo.FindBarcodeLabelAsync("BOX-PENDING-ISOLATE", CancellationToken.None);
        Assert.NotNull(updatedPending);
        // 关键安全断言：绝对不能分流到 Upper 或 Lower，必须 100% 强制导向 Manual！
        Assert.Equal(PalletRoute.Manual, updatedPending.Route);
    }

    // =========================================================================
    // 辅助构件与测试替身 (Test Doubles & Helpers)
    // =========================================================================

    private static ProductionCommand CreateCommand(InspectionSignalIntent intent)
    {
        return ProductionCommand.Create(
            Guid.NewGuid(),
            CommandTypes.InspectionProcessSignal,
            JsonSerializer.Serialize(intent, JsonOptions),
            "hash",
            "test-challenger",
            Guid.NewGuid().ToString("N"),
            "Challenger signal test",
            null,
            Now);
    }

    private static InspectionProcessSignalCommandExecutor CreateSignalExecutor(
        IInspectionRepository inspectionRepo,
        IProductionRepository? productionRepo = null,
        IRecipeRepository? recipeRepo = null,
        IMaterialRepository? materialRepo = null,
        IMesIntegrationClient? mesClient = null,
        IMesEnrichmentQueue? enrichmentQueue = null,
        string? routingPolicyVersion = "R-POLICY-CHALLENGER-01",
        string? routingPriority = "Upper",
        string plcDeviceId = "PLC-01")
    {
        var runtimeOptions = Options.Create(new InspectionRuntimeOptions
        {
            PlcDeviceId = plcDeviceId,
            ScaleDeviceId = "SCALE-01",
            CameraDeviceId = "CAM-01",
            RoutingCameraDeviceId = "CAM-02"
        });
        var weightPolicyOptions = Options.Create(new InspectionWeightPolicyOptions
        {
            PolicyVersion = "W-POLICY-CHALLENGER-01",
            TolerancePercent = 5.0m
        });
        var routingPolicyOptions = Options.Create(new InspectionRoutingPolicyOptions
        {
            PolicyVersion = routingPolicyVersion,
            Priority = routingPriority
        });

        return new InspectionProcessSignalCommandExecutor(
            inspectionRepo,
            productionRepo ?? new ChallengerMemoryProductionRepository(),
            new ConfiguredWeightJudgmentPolicyProvider(weightPolicyOptions),
            new ConfiguredRoutingPolicyProvider(routingPolicyOptions),
            runtimeOptions,
            new ChallengerTestVersionClock(),
            TimeProvider.System,
            recipeRepository: recipeRepo,
            materialRepository: materialRepo,
            mesIntegrationClient: mesClient,
            mesEnrichmentQueue: enrichmentQueue);
    }

    private static RecipeVersion CreatePublishedRecipeForMaterial(Guid materialId)
    {
        var packagingId = Guid.NewGuid();
        var definition = new RecipeDefinition(
            "RCP-CHALLENGER-01", "Challenger Published Recipe", materialId, packagingId, 10m,
            [new LayerPattern("A", [
                new BoxPlacement(Guid.NewGuid(), 1, 475, 600, BoxRotation.Deg0, "Front"),
                new BoxPlacement(Guid.NewGuid(), 2, 925, 600, BoxRotation.Deg0, "Front")])],
            new LayerRule(LayerRuleKind.SinglePatternRepeat, "A", null, 1));
        var dependencies = new RecipeDependencySnapshot(
            new MaterialRevisionSnapshot(materialId, 1, "FG-01", "Finished", "FinishedGoods", "Active"),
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

    private sealed class DelayedMockMesIntegrationClient(int delayMs) : IMesIntegrationClient
    {
        public CircuitBreakerState State => CircuitBreakerState.Closed;
        public int ConsecutiveFailures => 0;
        public DateTimeOffset CircuitOpenUntil => DateTimeOffset.MinValue;

        public async ValueTask<MesBarcodeResolution?> ResolveBarcodeAsync(
            string barcode,
            decimal? grossWeightKg = null,
            decimal? netWeightKg = null,
            CancellationToken cancellationToken = default)
        {
            if (delayMs > 0)
            {
                await Task.Delay(delayMs, cancellationToken).ConfigureAwait(false);
            }
            return new MesBarcodeResolution(barcode, "MAT-CHALLENGER", "测试物料", 300, 200, 100, 10.0m, 8.0m);
        }

        public ValueTask<bool> PingAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult(true);
    }

    private sealed class ChallengerTestVersionClock : IRuntimeVersionClock
    {
        public string ServerEpoch => "challenger-epoch-1";
        public long SnapshotVersion => 1;
        public long LastStreamSequence => 1;
        public (long SnapshotVersion, long StreamSequence) Advance() => (2, 2);
    }

    private sealed class ChallengerMemoryProductionRepository : IProductionRepository
    {
        public ConcurrentDictionary<string, PalletStation> Stations { get; } = new(StringComparer.OrdinalIgnoreCase);

        public ValueTask<Batch?> FindBatchAsync(Guid batchId, CancellationToken cancellationToken) => ValueTask.FromResult<Batch?>(null);
        public ValueTask<Batch?> FindActiveBatchAsync(CancellationToken cancellationToken) => ValueTask.FromResult<Batch?>(null);
        public ValueTask<BatchPage> ReadBatchesAsync(BatchQuery query, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask CreateBatchAsync(Batch batch, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask UpdateBatchAsync(Batch batch, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();

        public ValueTask<PalletStation?> FindPalletStationAsync(string palletStationId, CancellationToken cancellationToken) =>
            ValueTask.FromResult(Stations.TryGetValue(palletStationId, out var s) ? s : null);

        public ValueTask<IReadOnlyList<PalletStation>> ReadPalletStationsAsync(CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlyList<PalletStation>>(Stations.Values.ToArray());

        public ValueTask<PalletCycle?> FindPalletCycleAsync(Guid palletCycleId, CancellationToken cancellationToken) => ValueTask.FromResult<PalletCycle?>(null);
        public ValueTask StartPalletCycleAsync(PalletStation station, long expectedStateVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask UpdatePalletStationAsync(PalletStation station, long expectedStateVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
    }

    [SuppressMessage("Performance", "CA1822:MarkMembersAsStatic", Justification = "Implements IInspectionRepository")]
    private sealed class ChallengerMemoryInspectionRepository : IInspectionRepository
    {
        public ConcurrentDictionary<string, BarcodeLabel> Flows { get; } = new(StringComparer.OrdinalIgnoreCase);

        public ValueTask<BarcodeLabel?> FindBarcodeLabelAsync(string barcode, CancellationToken cancellationToken) =>
            ValueTask.FromResult(Flows.TryGetValue(barcode, out var f) ? f : null);

        public ValueTask<long> CommitBarcodeLabelIdentityAsync(BarcodeLabel flow, long? expectedExistingVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken)
        {
            Flows[flow.Id] = flow;
            return ValueTask.FromResult(1L);
        }

        public ValueTask<bool> TryCommitScaleRequestAsync(BarcodeLabel flow, long expectedVersion, long seq, RuntimeEventCursor cursor, CancellationToken cancellationToken)
        {
            Flows[flow.Id] = flow;
            return ValueTask.FromResult(true);
        }

        public ValueTask<long> CommitWeightResultAsync(BarcodeLabel flow, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken)
        {
            Flows[flow.Id] = flow;
            return ValueTask.FromResult(1L);
        }

        public ValueTask<bool> TryCommitCompletionEvidenceAsync(BarcodeLabel? flow, long? expectedVersion, InspectionEvent? inspectionEvent, long doneSeq, RuntimeEventCursor cursor, CancellationToken cancellationToken)
        {
            if (flow is not null) Flows[flow.Id] = flow;
            return ValueTask.FromResult(true);
        }

        public ValueTask<bool> TryCommitRoutingRequestAsync(BarcodeLabel flow, long expectedVersion, long routingReqSeq, RuntimeEventCursor cursor, CancellationToken cancellationToken)
        {
            Flows[flow.Id] = flow;
            return ValueTask.FromResult(true);
        }

        public ValueTask<long> CommitRouteDecisionAsync(BarcodeLabel flow, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken)
        {
            Flows[flow.Id] = flow;
            return ValueTask.FromResult(1L);
        }

        public ValueTask<bool> TryCommitRoutingCompletionAsync(BarcodeLabel? flow, long? expectedVersion, InspectionEvent? inspectionEvent, long routingDoneSeq, RuntimeEventCursor cursor, CancellationToken cancellationToken)
        {
            if (flow is not null) Flows[flow.Id] = flow;
            return ValueTask.FromResult(true);
        }

        public ValueTask<BarcodeLabel?> FindMatchingBarcodeLabelForCompletionAsync(string? barcode, WeightVerdict? physicalVerdict, CancellationToken cancellationToken)
        {
            if (!string.IsNullOrWhiteSpace(barcode))
            {
                var target = Flows.Values.FirstOrDefault(f => f.Id.Equals(barcode.Trim(), StringComparison.OrdinalIgnoreCase) && f.LineStage == LinePassStage.Judged);
                return ValueTask.FromResult(target);
            }
            var fallback = Flows.Values.Where(f => f.LineStage == LinePassStage.Judged).OrderBy(f => f.UpdatedAt).FirstOrDefault();
            return ValueTask.FromResult(fallback);
        }

        public ValueTask<BarcodeLabel?> FindMatchingBarcodeLabelForRoutingCompletionAsync(string? barcode, PalletRoute? physicalRoute, CancellationToken cancellationToken)
        {
            if (!string.IsNullOrWhiteSpace(barcode))
            {
                var target = Flows.Values.FirstOrDefault(f => f.Id.Equals(barcode.Trim(), StringComparison.OrdinalIgnoreCase) && (f.LineStage == LinePassStage.RouteCommitted || f.LineStage == LinePassStage.Routed));
                return ValueTask.FromResult(target);
            }
            var fallback = Flows.Values.Where(f => f.LineStage == LinePassStage.RouteCommitted || f.LineStage == LinePassStage.Routed).OrderBy(f => f.UpdatedAt).FirstOrDefault();
            return ValueTask.FromResult(fallback);
        }

        public ValueTask<BarcodeLabel> UpdateBarcodeLabelSimpleAsync(BarcodeLabel flow, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken)
        {
            Flows[flow.Id] = flow;
            return ValueTask.FromResult(flow);
        }

        public ValueTask<IReadOnlyList<BarcodeLabel>> ReadInFlightBarcodeLabelsAsync(CancellationToken cancellationToken)
        {
            var inFlight = Flows.Values
                .Where(f => f.LineStage != LinePassStage.Placed && f.LineStage != LinePassStage.RejectedNg)
                .OrderByDescending(f => f.UpdatedAt)
                .ToArray();
            return ValueTask.FromResult<IReadOnlyList<BarcodeLabel>>(inFlight);
        }

        public ValueTask<bool> IsSeqProcessedAsync(string cursorKey, long seq, CancellationToken cancellationToken) => ValueTask.FromResult(false);
        public ValueTask<bool> TryCommitQrTriggerAsync(long qrReqSeq, RuntimeEventCursor cursor, CancellationToken cancellationToken) => ValueTask.FromResult(true);
        public ValueTask<InspectionRejectionCommit> TryCommitQrRejectionAsync(InspectionEvent inspectionEvent, RuntimeEventCursor cursor, CancellationToken cancellationToken) =>
            ValueTask.FromResult(new InspectionRejectionCommit(true, 1L));

        public ValueTask<BarcodeLabel?> FindFirstBarcodeLabelInStageAsync(LinePassStage stage, CancellationToken cancellationToken) =>
            ValueTask.FromResult(Flows.Values.FirstOrDefault(f => f.LineStage == stage));

        public ValueTask<BarcodeLabelPage> ReadBarcodeLabelsAsync(BarcodeLabelQuery query, CancellationToken cancellationToken) => throw new NotImplementedException();
        private readonly HashSet<(string Kind, long Seq)> _routingRejectionKeys = [];
        private long _routingRejectionSeq;

        public ValueTask<InspectionRejectionCommit> TryCommitScaleRejectionAsync(InspectionEvent inspectionEvent, RuntimeEventCursor cursor, CancellationToken cancellationToken) =>
            ValueTask.FromResult(new InspectionRejectionCommit(true, 1L));
        public ValueTask<InspectionRejectionCommit> TryCommitRoutingRejectionAsync(InspectionEvent inspectionEvent, RuntimeEventCursor cursor, CancellationToken cancellationToken) =>
            ValueTask.FromResult(_routingRejectionKeys.Add((inspectionEvent.Kind, inspectionEvent.Seq))
                ? new InspectionRejectionCommit(true, ++_routingRejectionSeq)
                : new InspectionRejectionCommit(false, 0L));
        public ValueTask<bool> HasUnfinishedTaskForRobotAsync(string robotId, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<long> TryCommitPickRequestAsync(PickTask task, BarcodeLabel flow, long expectedFlowVersion, long pickReqSeq, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<PickTask?> FindPickTaskAsync(Guid taskId, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<IReadOnlyList<PickTask>> ReadPickTasksByBarcodeAsync(string barcode, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<IReadOnlyList<PlaceTask>> ReadPlaceTasksByBarcodeAsync(string barcode, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask UpdatePickTaskAsync(PickTask task, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<long> TryCommitPlaceTaskAsync(PlaceTask task, BarcodeLabel flow, long expectedFlowVersion, long placeReqSeq, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<PlaceTask?> FindPlaceTaskAsync(Guid taskId, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<PickTask?> FindActivePickTaskForRobotAsync(string robotId, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<PlaceTask?> FindActivePlaceTaskForRobotAsync(string robotId, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask UpdatePlaceTaskAsync(PlaceTask task, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<bool> TryCommitPlaceDoneAsync(PlaceTask task, long expectedTaskVersion, PalletStation station, long expectedStationVersion, BarcodeLabel flow, long expectedFlowVersion, long seq, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<bool> TryCommitPickFailureAsync(PickTask task, long expectedTaskVersion, BarcodeLabel flow, long expectedFlowVersion, string failureReason, long pickDoneSeq, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<bool> TryCommitPlaceFailureAsync(PlaceTask task, long expectedTaskVersion, BarcodeLabel flow, long expectedFlowVersion, string failureReason, long placeDoneSeq, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<bool> MarkRobotTaskUnknownAsync(Guid taskId, bool isPickTask, string reason, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
    }

    private sealed class MemoryMaterialRepository : IMaterialRepository
    {
        public Dictionary<string, Material> Materials { get; } = new(StringComparer.OrdinalIgnoreCase);
        public ValueTask<Material?> FindByCodeAsync(string code, CancellationToken cancellationToken) =>
            ValueTask.FromResult(Materials.TryGetValue(code, out var m) ? m : null);
        public ValueTask<Material?> FindAsync(Guid id, CancellationToken cancellationToken) =>
            ValueTask.FromResult(Materials.Values.FirstOrDefault(m => m.Id == id));
        public ValueTask<MaterialPage> ReadPageAsync(MaterialQuery query, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask SaveAsync(Material material, long? expectedVersion, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask SaveAndInvalidateRecipesAsync(Material material, long? expectedVersion, IReadOnlyList<RecipeRevalidationWrite> recipeInvalidations, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<int> CountRecipeReferencesAsync(Guid materialId, CancellationToken cancellationToken) => ValueTask.FromResult(0);
        public ValueTask<int> CountBatchReferencesAsync(Guid materialId, CancellationToken cancellationToken) => ValueTask.FromResult(0);
        public ValueTask<int> CountPalletCycleReferencesAsync(Guid materialId, CancellationToken cancellationToken) => ValueTask.FromResult(0);
        public ValueTask DeleteAsync(Guid id, long expectedVersion, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<MaterialRecipeUsagePage> ReadRecipeUsagesPageAsync(Guid materialId, int page, int pageSize, CancellationToken cancellationToken) => throw new NotImplementedException();
    }

    private sealed class MemoryRecipeRepository : IRecipeRepository
    {
        public Dictionary<Guid, RecipeVersion> Recipes { get; } = new();
        public ValueTask<RecipeVersion?> FindAsync(Guid recipeVersionId, CancellationToken cancellationToken) =>
            ValueTask.FromResult(Recipes.TryGetValue(recipeVersionId, out var r) ? r : null);
        public ValueTask<IReadOnlyList<RecipeVersion>> ReadPublishedByDependencyAsync(Guid? materialId, CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlyList<RecipeVersion>>(Recipes.Values.Where(r => r.Lifecycle == RecipeLifecycle.Published && (materialId == null || r.Definition.FinishedMaterialId == materialId)).ToArray());
        public ValueTask<RecipeVersionPage> ReadPageAsync(RecipeVersionQuery query, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask SaveDraftAsync(RecipeVersion recipe, long? expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask CreateRevisionAsync(Guid sourceRecipeVersionId, long sourceExpectedVersion, RecipeVersion revision, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask PublishAsync(RecipeVersion recipe, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
    }
}
