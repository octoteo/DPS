using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Net;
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
using Domec.DPS.Runtime.Mes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace Domec.DPS.Runtime.Tests;

/// <summary>
/// Milestone M1 核心加固特性单元测试套件：
/// 覆盖 Feature 1 ~ Feature 6 的端到端与关键领域行为：
/// - Feature 1: Single Writer 异步化解耦（S1 纯内存解析入库与放行，后台 MesEnrichmentWorker 异步调用并提交 MesEnriched 内部命令）；
/// - Feature 2: Pending 物料称重放行与回写保底（HandleScaleResultAsync 中对 Pending 物料下发 WriteWeightResultPlan 消除输送线停机死锁）；
/// - Feature 3: 称重与分流证据条码精确核对（三级漏斗匹配模型替换盲目 FIFO）；
/// - Feature 4: 断电重启活动任务自愈对账（StartupReconcileWorker 扫描重置残留任务为 Unknown 并建案恢复）；
/// - Feature 5: MES 客户端三态断路器（Circuit Breaker）与指数退避；
/// - Feature 6: MES 离线降级本地 Warning 告警（MES-COMM-DEGRADED）注入与恢复自动复位。
/// </summary>
public sealed class MilestoneM1RobustnessTests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 26, 8, 0, 0, TimeSpan.Zero);
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    #region Feature 5 & Feature 6: MES 客户端三态断路器与告警联动

    [Fact]
    public async Task MesClient_CircuitBreaker_TripsToOpenAfter3ConsecutiveFailures_AndRaisesDegradedAlarm()
    {
        // 准备：配置模拟 500 报错的 HTTP 处理器
        var handler = new MockHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError));
        var httpClient = new HttpClient(handler) { BaseAddress = new Uri("http://mes.factory.local") };
        var alarmStore = new InMemoryAlarmStore();
        var configReader = new TestSystemConfigReader();
        configReader.Set("Mes.Integration.Enabled", "true");
        configReader.Set("Mes.Integration.BaseUrl", "http://mes.factory.local");
        var timeProvider = new MutableTimeProvider(Now);

        var client = new MesIntegrationClient(
            configReader,
            NullLogger<MesIntegrationClient>.Instance,
            httpClient,
            alarmStore,
            new TestVersionClock(),
            timeProvider);

        Assert.Equal(CircuitBreakerState.Closed, client.State);
        Assert.Equal(0, client.ConsecutiveFailures);

        // 第 1 次失败
        var r1 = await client.ResolveBarcodeAsync("BOX-001");
        Assert.Null(r1);
        Assert.Equal(CircuitBreakerState.Closed, client.State);
        Assert.Equal(1, client.ConsecutiveFailures);

        // 第 2 次失败
        var r2 = await client.ResolveBarcodeAsync("BOX-002");
        Assert.Null(r2);
        Assert.Equal(CircuitBreakerState.Closed, client.State);
        Assert.Equal(2, client.ConsecutiveFailures);

        // 第 3 次失败：触发断路器熔断进入 Open 态
        var r3 = await client.ResolveBarcodeAsync("BOX-003");
        Assert.Null(r3);
        Assert.Equal(CircuitBreakerState.Open, client.State);
        Assert.Equal(3, client.ConsecutiveFailures);
        Assert.True(client.CircuitOpenUntil > timeProvider.GetUtcNow());

        // 验证 Feature 6：自动注入 Warning 级 MES-COMM-DEGRADED 本地告警
        var alarm = await alarmStore.FindAsync(MesIntegrationClient.MesDegradedAlarmId, CancellationToken.None);
        Assert.NotNull(alarm);
        Assert.Equal(MesIntegrationClient.MesDegradedAlarmCode, alarm.Code);
        Assert.Equal("Warning", alarm.Severity);
        Assert.Equal(AlarmStates.Active, alarm.State);
    }

    [Fact]
    public async Task MesClient_CircuitBreaker_WhenOpen_FailsFastWithoutNetworkCalls()
    {
        int networkCallCount = 0;
        var handler = new MockHttpMessageHandler(_ =>
        {
            Interlocked.Increment(ref networkCallCount);
            return new HttpResponseMessage(HttpStatusCode.InternalServerError);
        });
        var httpClient = new HttpClient(handler) { BaseAddress = new Uri("http://mes.factory.local") };
        var alarmStore = new InMemoryAlarmStore();
        var configReader = new TestSystemConfigReader();
        configReader.Set("Mes.Integration.Enabled", "true");
        configReader.Set("Mes.Integration.BaseUrl", "http://mes.factory.local");
        var timeProvider = new MutableTimeProvider(Now);

        var client = new MesIntegrationClient(
            configReader,
            NullLogger<MesIntegrationClient>.Instance,
            httpClient,
            alarmStore,
            new TestVersionClock(),
            timeProvider);

        // 连续 3 次失败触发熔断
        for (int i = 0; i < 3; i++)
        {
            await client.ResolveBarcodeAsync($"BOX-{i}");
        }
        Assert.Equal(3, networkCallCount);
        Assert.Equal(CircuitBreakerState.Open, client.State);

        // 在熔断保护期内再次调用：必须 0ms 快速失败，不发起网络请求
        var result = await client.ResolveBarcodeAsync("BOX-FAST-FAIL");
        Assert.Null(result);
        Assert.Equal(3, networkCallCount); // 网络调用计数未增加
    }

    [Fact]
    public async Task MesClient_CircuitBreaker_HalfOpen_RecoversToClosedOnSuccess_AndResetsAlarm()
    {
        bool serverHealthy = false;
        var handler = new MockHttpMessageHandler(_ =>
        {
            if (!serverHealthy)
            {
                return new HttpResponseMessage(HttpStatusCode.InternalServerError);
            }
            var json = JsonSerializer.Serialize(new
            {
                materialCode = "MAT-999",
                grossWeightKg = 15.0m,
                netWeightKg = 12.0m,
                lengthMm = 300,
                widthMm = 200,
                heightMm = 150
            });
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json")
            };
        });
        var httpClient = new HttpClient(handler) { BaseAddress = new Uri("http://mes.factory.local") };
        var alarmStore = new InMemoryAlarmStore();
        var configReader = new TestSystemConfigReader();
        configReader.Set("Mes.Integration.Enabled", "true");
        configReader.Set("Mes.Integration.BaseUrl", "http://mes.factory.local");
        var timeProvider = new MutableTimeProvider(Now);

        var client = new MesIntegrationClient(
            configReader,
            NullLogger<MesIntegrationClient>.Instance,
            httpClient,
            alarmStore,
            new TestVersionClock(),
            timeProvider);

        // 1. 触发 3 次失败进入熔断
        for (int i = 0; i < 3; i++)
        {
            await client.ResolveBarcodeAsync($"BOX-{i}");
        }
        Assert.Equal(CircuitBreakerState.Open, client.State);

        // 2. 模拟经过 35 秒，超过冷却窗口（30 秒）
        timeProvider.Advance(TimeSpan.FromSeconds(35));

        // 3. 远端服务恢复健康，允许单飞试探
        serverHealthy = true;
        var probeResult = await client.ResolveBarcodeAsync("BOX-PROBE");

        // 4. 实证：调用成功，断路器自动闭合，失败计数重置
        Assert.NotNull(probeResult);
        Assert.Equal("MAT-999", probeResult.MaterialCode);
        Assert.Equal(CircuitBreakerState.Closed, client.State);
        Assert.Equal(0, client.ConsecutiveFailures);

        // 5. 实证：告警被自动复位（Reset 状态）
        var alarm = await alarmStore.FindAsync(MesIntegrationClient.MesDegradedAlarmId, CancellationToken.None);
        Assert.NotNull(alarm);
        Assert.Equal(AlarmStates.Reset, alarm.State);
    }

    [Fact]
    public async Task MesClient_PingAsync_WhenOfflineOrOnline_UpdatesCircuitBreakerState()
    {
        bool isOnline = false;
        var handler = new MockHttpMessageHandler(_ =>
            isOnline ? new HttpResponseMessage(HttpStatusCode.OK) : new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        var httpClient = new HttpClient(handler) { BaseAddress = new Uri("http://mes.factory.local") };
        var alarmStore = new InMemoryAlarmStore();
        var configReader = new TestSystemConfigReader();
        configReader.Set("Mes.Integration.Enabled", "true");
        configReader.Set("Mes.Integration.BaseUrl", "http://mes.factory.local");
        var timeProvider = new MutableTimeProvider(Now);

        var client = new MesIntegrationClient(
            configReader,
            NullLogger<MesIntegrationClient>.Instance,
            httpClient,
            alarmStore,
            new TestVersionClock(),
            timeProvider);

        // 初始离线 Ping
        var ok1 = await client.PingAsync();
        Assert.False(ok1);

        // 触发熔断
        for (int i = 0; i < 3; i++)
        {
            await client.ResolveBarcodeAsync($"BOX-{i}");
        }
        Assert.Equal(CircuitBreakerState.Open, client.State);

        // 模拟时间流逝跨过冷却窗口，服务上线后通过 Ping 探测自动恢复
        timeProvider.Advance(TimeSpan.FromSeconds(35));
        isOnline = true;
        var ok2 = await client.PingAsync();
        Assert.True(ok2);
        Assert.Equal(CircuitBreakerState.Closed, client.State);
        Assert.Equal(0, client.ConsecutiveFailures);
    }

    #endregion

    #region Feature 1: Single Writer 异步化解耦与后台富化

    [Fact]
    public async Task SingleWriter_HandleQrResult_AsynchronouslyEnqueuesMesItem_WithoutBlockingSingleWriter()
    {
        var inspectionRepo = new MemoryInspectionRepository();
        var enrichmentQueue = new MesEnrichmentQueue();
        var mockMesClient = new MockMesIntegrationClient();
        var executor = CreateSignalExecutor(inspectionRepo, enrichmentQueue: enrichmentQueue, mesClient: mockMesClient);

        // 模拟 CAM-01 扫码信号
        var intent = new InspectionSignalIntent(
            Kind: InspectionSignalKinds.QrResult,
            Seq: 101,
            Barcode: "BOX-TEST-001",
            Code: "BOX-TEST-001",
            Quality: "Good",
            Freshness: "Fresh",
            GrossWeightKg: 10.5m,
            NetWeightKg: 8.0m);

        var command = CreateCommand(intent);
        var result = await executor.ExecuteAsync(command, CancellationToken.None);

        // 实证：Single Writer 立即完成入库并分发写 PLC 结果计划，零 HTTP 阻塞
        Assert.Equal(ProductionCommandStatus.Executing, result.FinalState);
        Assert.NotNull(result.SideEffectPlan);

        // 实证：BarcodeLabel 已存入且处于 Identified 阶段
        var flow = await inspectionRepo.FindBarcodeLabelAsync("BOX-TEST-001", CancellationToken.None);
        Assert.NotNull(flow);
        Assert.Equal(LinePassStage.Identified, flow.LineStage);
        Assert.Equal("Pending", flow.MaterialBindingStatus);
        Assert.Equal(10.5m, flow.GrossWeightKg);
        Assert.Equal(8.0m, flow.NetWeightKg);

        // 实证：富化任务已成功入队
        var queuedItem = await enrichmentQueue.DequeueAsync(CancellationToken.None);
        Assert.Equal("BOX-TEST-001", queuedItem.Barcode);
        Assert.Equal(10.5m, queuedItem.GrossWeightKg);
        Assert.Equal(8.0m, queuedItem.NetWeightKg);
        Assert.Equal(101, queuedItem.QrReqSeq);
    }

    [Fact]
    public async Task MesEnrichmentWorker_ConsumesQueueItem_AndSubmitsMesEnrichedCommand()
    {
        var enrichmentQueue = new MesEnrichmentQueue();
        var mockMesClient = new MockMesIntegrationClient
        {
            ResolutionToReturn = new MesBarcodeResolution("BOX-ASYNC-01", "MAT-ABC", "测试物料", 250, 150, 100, 12.0m, 10.0m)
        };
        var materialRepo = new MemoryMaterialRepository();
        var recipeRepo = new MemoryRecipeRepository();
        var coordinator = new CapturingProductionCoordinator();

        // 注册已知外箱物料与发布配方
        var materialId = Guid.NewGuid();
        var material = Material.Create(
            materialId,
            "MAT-ABC",
            "测试物料",
            MaterialKind.Packaging,
            MaterialStatus.Active,
            250, 150, 100,
            "EA",
            "BOX-ASYNC-01",
            null,
            1.0m,
            enabledForPalletizing: true,
            null,
            Now,
            capabilityValidated: true);
        materialRepo.Materials[material.Code] = material;

        var recipe = CreatePublishedRecipeForMaterial(materialId);
        recipeRepo.Recipes[recipe.Id] = recipe;

        var worker = new MesEnrichmentWorker(
            enrichmentQueue,
            mockMesClient,
            materialRepo,
            recipeRepo,
            coordinator,
            NullLogger<MesEnrichmentWorker>.Instance);

        // 入队一项富化任务
        enrichmentQueue.TryEnqueue(new MesEnrichmentItem("BOX-ASYNC-01", 12.0m, 10.0m, 102));

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        _ = worker.StartAsync(cts.Token);

        // 等待 coordinator 捕获到内部命令提交
        CommandSubmission? submitted = null;
        for (int i = 0; i < 20; i++)
        {
            if (coordinator.SubmittedCommands.Count > 0)
            {
                submitted = coordinator.SubmittedCommands[0];
                break;
            }
            await Task.Delay(50);
        }

        await worker.StopAsync(CancellationToken.None);

        // 实证：后台 Worker 成功调用并提交 MesEnriched 信号
        Assert.NotNull(submitted);
        Assert.Equal(CommandTypes.InspectionProcessSignal, submitted.CommandType);
        var signalIntent = JsonSerializer.Deserialize<InspectionSignalIntent>(submitted.PayloadJson, JsonOptions);
        Assert.NotNull(signalIntent);
        Assert.Equal(InspectionSignalKinds.MesEnriched, signalIntent.Kind);
        Assert.Equal("BOX-ASYNC-01", signalIntent.Barcode);
        Assert.Equal("MAT-ABC", signalIntent.MaterialCode);
        Assert.Equal(recipe.Id, signalIntent.RecipeVersionId);
    }

    [Fact]
    public async Task SingleWriter_HandleMesEnriched_TransitionsBoxFlowToBound()
    {
        var inspectionRepo = new MemoryInspectionRepository();
        var recipeRepo = new MemoryRecipeRepository();
        var executor = CreateSignalExecutor(inspectionRepo, recipeRepo: recipeRepo);

        // 初始已扫码但处于 Identified 阶段且未绑定配方的 Flow
        var flow = BarcodeLabel.CreateFromScan("BOX-TO-ENRICH", null, null, Now, grossWeightKg: 10.0m, netWeightKg: 8.0m);
        inspectionRepo.Flows[flow.Id] = flow;

        // 准备待绑定的配方
        var recipe = CreatePublishedRecipeForMaterial(Guid.NewGuid());
        recipeRepo.Recipes[recipe.Id] = recipe;

        // 提交 MesEnriched 内部命令
        var intent = new InspectionSignalIntent(
            Kind: InspectionSignalKinds.MesEnriched,
            Seq: 103,
            Barcode: "BOX-TO-ENRICH",
            RecipeVersionId: recipe.Id,
            GrossWeightKg: 10.0m,
            NetWeightKg: 8.0m,
            MaterialCode: "MAT-A");

        var command = CreateCommand(intent);
        var result = await executor.ExecuteAsync(command, CancellationToken.None);

        // 实证：命令完成，BarcodeLabel 绑定状态推进为 Bound
        Assert.Equal(ProductionCommandStatus.Completed, result.FinalState);
        var updated = await inspectionRepo.FindBarcodeLabelAsync("BOX-TO-ENRICH", CancellationToken.None);
        Assert.NotNull(updated);
        Assert.Equal("Bound", updated.MaterialBindingStatus);
        Assert.NotNull(updated.Recipe);
        Assert.Equal(recipe.Id, updated.Recipe.RecipeVersionId);
    }

    #endregion

    #region Feature 2: Pending 物料称重放行与回写保底

    [Fact]
    public async Task SingleWriter_HandleScaleResult_WhenMaterialIsPending_EmitsWriteWeightPlanAndBypasses()
    {
        var inspectionRepo = new MemoryInspectionRepository();
        var executor = CreateSignalExecutor(inspectionRepo);

        // 模拟未完成配方绑定的 Pending 物料（处于 Weighing 阶段）
        var flow = BarcodeLabel.CreateFromScan("BOX-PENDING-01", null, null, Now);
        flow.BeginWeighing(Now);
        Assert.Equal(LinePassStage.Weighing, flow.LineStage);
        Assert.Equal("Pending", flow.MaterialBindingStatus);
        inspectionRepo.Flows[flow.Id] = flow;

        // 模拟称重仪反馈数据（无标称重量基准）
        var intent = new InspectionSignalIntent(
            Kind: InspectionSignalKinds.ScaleResult,
            Seq: 201,
            Barcode: "BOX-PENDING-01",
            WeightKg: 15.2m,
            WeightUnit: "kg",
            Quality: "Good",
            Freshness: "Fresh",
            Stable: true);

        var command = CreateCommand(intent);
        var result = await executor.ExecuteAsync(command, CancellationToken.None);

        // 实证：命令需要分发副作用（RequiresDispatch 映射为 Executing 且附带 SideEffectPlan）以消除输送线死锁
        Assert.Equal(ProductionCommandStatus.Executing, result.FinalState);
        Assert.NotNull(result.SideEffectPlan);
        Assert.Equal("PlcHandshake.V1:Operation.WriteWeightResult", result.SideEffectPlan.SideEffect.OperationKey);

        // 实证：判定结论为 Continue（受控放行至人工旁路），绝不导致停机死锁
        var updated = await inspectionRepo.FindBarcodeLabelAsync("BOX-PENDING-01", CancellationToken.None);
        Assert.NotNull(updated);
        Assert.Equal(LinePassStage.Judged, updated.LineStage);
        Assert.Equal(WeightVerdict.Continue, updated.Verdict);
    }

    [Fact]
    public async Task SingleWriter_HandleScaleResult_WhenMaterialHasNominalWeight_EvaluatesStrictTolerance()
    {
        var inspectionRepo = new MemoryInspectionRepository();
        var executor = CreateSignalExecutor(inspectionRepo);

        // 带有标称重量 10.0kg 的 Bound 物料（容差 5%，即 9.5kg ~ 10.5kg）
        var flow = BarcodeLabel.CreateFromScan("BOX-BOUND-01", null, null, Now, grossWeightKg: 10.0m);
        flow.BeginWeighing(Now);
        inspectionRepo.Flows[flow.Id] = flow;

        // 超重检验（12.0kg > 10.5kg）：判定为 Ng
        var intent = new InspectionSignalIntent(
            Kind: InspectionSignalKinds.ScaleResult,
            Seq: 202,
            Barcode: "BOX-BOUND-01",
            WeightKg: 12.0m,
            WeightUnit: "kg",
            Quality: "Good",
            Freshness: "Fresh",
            Stable: true);

        var command = CreateCommand(intent);
        var result = await executor.ExecuteAsync(command, CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Executing, result.FinalState);
        Assert.NotNull(result.SideEffectPlan);
        var updated = await inspectionRepo.FindBarcodeLabelAsync("BOX-BOUND-01", CancellationToken.None);
        Assert.NotNull(updated);
        Assert.Equal(LinePassStage.Judged, updated.LineStage);
        Assert.Equal(WeightVerdict.Ng, updated.Verdict);
    }

    #endregion

    #region Feature 3: 称重与分流证据条码精确核对

    [Fact]
    public async Task FindMatchingBoxFlowForCompletion_WithBarcodeEvidence_MatchesExactFlowOverFifo()
    {
        var repo = new MemoryInspectionRepository();

        // 存入两个 Judged 阶段的 BarcodeLabel：BOX-EARLY 比 BOX-TARGET 更早更新/入库
        var flowEarly = BarcodeLabel.CreateFromScan("BOX-EARLY", null, null, Now);
        flowEarly.BeginWeighing(Now);
        flowEarly.ApplyWeightResult(
            new WeightJudgmentOutcome.Judged(WeightVerdict.Continue, 0, 0, "OK"),
            10.0m, "kg", DeviceQuality.Good, DeviceFreshness.Fresh, true, Now, "P1", Now);
        repo.Flows[flowEarly.Id] = flowEarly;

        var flowTarget = BarcodeLabel.CreateFromScan("BOX-TARGET", null, null, Now.AddSeconds(5));
        flowTarget.BeginWeighing(Now.AddSeconds(5));
        flowTarget.ApplyWeightResult(
            new WeightJudgmentOutcome.Judged(WeightVerdict.Continue, 0, 0, "OK"),
            10.0m, "kg", DeviceQuality.Good, DeviceFreshness.Fresh, true, Now.AddSeconds(5), "P1", Now.AddSeconds(5));
        repo.Flows[flowTarget.Id] = flowTarget;

        // 1. 实证：指定 evidenceBarcode 时，精确命中 target，杜绝按 FIFO 误配到 early
        var matchedExact = await repo.FindMatchingBarcodeLabelForCompletionAsync("BOX-TARGET", WeightVerdict.Continue, CancellationToken.None);
        Assert.NotNull(matchedExact);
        Assert.Equal("BOX-TARGET", matchedExact.Id);

        // 2. 实证：无条码证据（老设备/条码缺失）时，安全降级至 FIFO 首项
        var matchedFifo = await repo.FindMatchingBarcodeLabelForCompletionAsync(null, WeightVerdict.Continue, CancellationToken.None);
        Assert.NotNull(matchedFifo);
        Assert.Equal("BOX-EARLY", matchedFifo.Id);

        // 3. 实证：携带未在活动池中的未知条码时，返回 null 防止跨箱错配
        var matchedUnknown = await repo.FindMatchingBarcodeLabelForCompletionAsync("BOX-NOT-EXIST", WeightVerdict.Continue, CancellationToken.None);
        Assert.Null(matchedUnknown);
    }

    [Fact]
    public async Task FindMatchingBoxFlowForRoutingCompletion_WithBarcodeEvidence_MatchesExactFlow()
    {
        var repo = new MemoryInspectionRepository();

        var flow1 = BarcodeLabel.CreateFromScan("BOX-ROUTE-1", null, null, Now);
        flow1.BeginWeighing(Now);
        flow1.ApplyWeightResult(
            new WeightJudgmentOutcome.Judged(WeightVerdict.Continue, 0, 0, "OK"),
            10.0m, "kg", DeviceQuality.Good, DeviceFreshness.Fresh, true, Now, "P1", Now);
        flow1.CompleteFromEvidence(WeightVerdict.Continue, 401, Now);
        flow1.BeginRouting(Now);
        flow1.ApplyRouteDecision(PalletRoute.Upper, "Policy", Now);
        repo.Flows[flow1.Id] = flow1;

        var flow2 = BarcodeLabel.CreateFromScan("BOX-ROUTE-2", null, null, Now.AddSeconds(1));
        flow2.BeginWeighing(Now.AddSeconds(1));
        flow2.ApplyWeightResult(
            new WeightJudgmentOutcome.Judged(WeightVerdict.Continue, 0, 0, "OK"),
            10.0m, "kg", DeviceQuality.Good, DeviceFreshness.Fresh, true, Now.AddSeconds(1), "P1", Now.AddSeconds(1));
        flow2.CompleteFromEvidence(WeightVerdict.Continue, 402, Now.AddSeconds(1));
        flow2.BeginRouting(Now.AddSeconds(1));
        flow2.ApplyRouteDecision(PalletRoute.Lower, "Policy", Now.AddSeconds(1));
        repo.Flows[flow2.Id] = flow2;

        // 实证：精确匹配指定分流完成的条码
        var matched = await repo.FindMatchingBarcodeLabelForRoutingCompletionAsync("BOX-ROUTE-2", PalletRoute.Lower, CancellationToken.None);
        Assert.NotNull(matched);
        Assert.Equal("BOX-ROUTE-2", matched.Id);
    }

    #endregion

    #region Feature 4: 断电重启活动任务自愈对账

    [Fact]
    public async Task StartupReconcileWorker_SweepsSubmittedAndExecutingTasks_MarksUnknownAndCreatesRecoveryCases()
    {
        var recoveryRepo = new MemoryRecoveryRepository();
        var inspectionRepo = new MemoryInspectionRepository();

        // 模拟断电重启残留的活动任务：1 个 Executing PickTask，1 个 Submitted PlaceTask
        var pickTaskId = Guid.NewGuid();
        var pickTask = PickTask.Create(pickTaskId, "BOX-ORPHAN-01", PalletRoute.Upper, "ROBOT-1", 501, Now);
        pickTask.MarkSubmitted(501, Now);
        pickTask.MarkExecuting(Now);
        recoveryRepo.ActivePickTasks.Add(pickTask);
        inspectionRepo.PickTasks[pickTask.Id] = pickTask;

        var placeTaskId = Guid.NewGuid();
        var position = new PalletPositionSnapshot(1, 2, Guid.NewGuid(), 1, 100m, 200m, 50m, BoxRotation.Deg0, "Front");
        var placeTask = PlaceTask.Create(placeTaskId, "BOX-ORPHAN-02", PalletRoute.Upper, "ROBOT-1", "STATION-1", position, Now);
        placeTask.MarkSubmitted(502, Now);
        recoveryRepo.ActivePlaceTasks.Add(placeTask);
        inspectionRepo.PlaceTasks[placeTask.Id] = placeTask;

        var services = new ServiceCollection();
        services.AddSingleton<IRecoveryRepository>(recoveryRepo);
        services.AddSingleton<IInspectionRepository>(inspectionRepo);
        var provider = services.BuildServiceProvider();

        var worker = new StartupReconcileWorker(provider, NullLogger<StartupReconcileWorker>.Instance);

        // 执行开机对账扫描
        await worker.RunSweepAsync(CancellationToken.None);

        // 1. 实证：断电残留任务被原子重置为 Unknown 状态
        Assert.Equal(RobotTaskStatus.Unknown, pickTask.Status);
        Assert.Equal(RobotTaskStatus.Unknown, placeTask.Status);

        // 2. 实证：自动为这两个 Unknown 任务建案（RecoveryCase）
        var cases = recoveryRepo.CreatedCases;
        Assert.Contains(cases, c => c.TargetKind == RecoveryTargetKind.PickTask && c.TargetId == pickTask.Id.ToString("D"));
        Assert.Contains(cases, c => c.TargetKind == RecoveryTargetKind.PlaceTask && c.TargetId == placeTask.Id.ToString("D"));
    }

    [Fact]
    public async Task StartupReconcileWorker_IsIdempotent_DoesNotDuplicateRecoveryCases()
    {
        var recoveryRepo = new MemoryRecoveryRepository();
        var inspectionRepo = new MemoryInspectionRepository();

        var pickTaskId = Guid.NewGuid();
        var pickTask = PickTask.Create(pickTaskId, "BOX-ORPHAN-01", PalletRoute.Upper, "ROBOT-1", 503, Now);
        pickTask.MarkSubmitted(503, Now);
        pickTask.MarkUnknown("Simulated power loss", Now);
        recoveryRepo.UnknownPickTasks.Add(pickTask);

        var services = new ServiceCollection();
        services.AddSingleton<IRecoveryRepository>(recoveryRepo);
        services.AddSingleton<IInspectionRepository>(inspectionRepo);
        var provider = services.BuildServiceProvider();

        var worker = new StartupReconcileWorker(provider, NullLogger<StartupReconcileWorker>.Instance);

        // 第一次扫描建案
        await worker.RunSweepAsync(CancellationToken.None);
        Assert.Single(recoveryRepo.CreatedCases);

        // 第二次扫描（幂等验证）
        await worker.RunSweepAsync(CancellationToken.None);
        Assert.Single(recoveryRepo.CreatedCases); // 未重复建案
    }

    #endregion

    #region Helpers & Test Fakes

    private static RecipeVersion CreatePublishedRecipeForMaterial(Guid materialId)
    {
        var packagingId = Guid.NewGuid();
        var definition = new RecipeDefinition(
            "RCP-PUB", "Published Recipe", materialId, packagingId, 10m,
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

    private static ProductionCommand CreateCommand(InspectionSignalIntent intent)
    {
        return ProductionCommand.Create(
            Guid.NewGuid(),
            CommandTypes.InspectionProcessSignal,
            JsonSerializer.Serialize(intent, JsonOptions),
            "hash",
            "test-user",
            Guid.NewGuid().ToString("N"),
            "Test signal",
            null,
            Now);
    }

    private static InspectionProcessSignalCommandExecutor CreateSignalExecutor(
        MemoryInspectionRepository inspectionRepo,
        IMesEnrichmentQueue? enrichmentQueue = null,
        IRecipeRepository? recipeRepo = null,
        IMesIntegrationClient? mesClient = null)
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
            new MemoryProductionRepository(),
            new ConfiguredWeightJudgmentPolicyProvider(weightPolicyOptions),
            new ConfiguredRoutingPolicyProvider(routingPolicyOptions),
            runtimeOptions,
            new TestVersionClock(),
            TimeProvider.System,
            recipeRepository: recipeRepo,
            mesIntegrationClient: mesClient,
            mesEnrichmentQueue: enrichmentQueue);
    }

    private sealed class MockHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> handlerFunc) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            return Task.FromResult(handlerFunc(request));
        }
    }

    private sealed class TestSystemConfigReader : ISystemConfigReader
    {
        private readonly Dictionary<string, string> configs = new(StringComparer.OrdinalIgnoreCase);

        public void Set(string code, string value) => configs[code] = value;

        public ValueTask<string?> GetValueAsync(string code, CancellationToken cancellationToken) =>
            ValueTask.FromResult(configs.TryGetValue(code, out var v) ? v : null);

        public ValueTask<T?> GetValueAsync<T>(string code, CancellationToken cancellationToken) where T : struct
        {
            if (configs.TryGetValue(code, out var str) && str is not null)
            {
                if (typeof(T) == typeof(int) && int.TryParse(str, out var i)) return ValueTask.FromResult<T?>((T)(object)i);
                if (typeof(T) == typeof(bool) && bool.TryParse(str, out var b)) return ValueTask.FromResult<T?>((T)(object)b);
            }
            return ValueTask.FromResult<T?>(null);
        }
    }

    private sealed class MutableTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        private DateTimeOffset current = utcNow;
        public override DateTimeOffset GetUtcNow() => current;
        public void Advance(TimeSpan duration) => current = current.Add(duration);
    }

    private sealed class TestVersionClock : IRuntimeVersionClock
    {
        public string ServerEpoch => "epoch-1";
        public long SnapshotVersion => 1;
        public long LastStreamSequence => 1;
        public (long SnapshotVersion, long StreamSequence) Advance() => (2, 2);
    }

    private sealed class MockMesIntegrationClient : IMesIntegrationClient
    {
        public CircuitBreakerState State { get; set; } = CircuitBreakerState.Closed;
        public int ConsecutiveFailures { get; set; }
        public DateTimeOffset CircuitOpenUntil { get; set; } = DateTimeOffset.MinValue;
        public MesBarcodeResolution? ResolutionToReturn { get; set; }

        public ValueTask<MesBarcodeResolution?> ResolveBarcodeAsync(
            string barcode,
            decimal? grossWeightKg = null,
            decimal? netWeightKg = null,
            CancellationToken cancellationToken = default)
        {
            return ValueTask.FromResult(ResolutionToReturn);
        }

        public ValueTask<bool> PingAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult(true);
    }

    private sealed class CapturingProductionCoordinator : IProductionCoordinator
    {
        public List<CommandSubmission> SubmittedCommands { get; } = [];

        public ValueTask<CommandReceipt> SubmitAsync(CommandSubmission submission, CancellationToken cancellationToken)
        {
            SubmittedCommands.Add(submission);
            return ValueTask.FromResult(new CommandReceipt(submission.CommandId, submission.CorrelationId, ProductionCommandStatus.Completed, DateTimeOffset.UtcNow, 1, false));
        }

        public ValueTask<ProductionCommand?> FindAsync(Guid commandId, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<CommandExecutionResult> ExecuteCommandAsync(Guid commandId, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask RecordOutcomeAsync(Guid commandId, CommandExecutionResult result, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask RecordSideEffectResultAsync(SideEffectDispatchResult result, CancellationToken cancellationToken) => throw new NotImplementedException();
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

    private sealed class MemoryProductionRepository : IProductionRepository
    {
        public ValueTask<Batch?> FindBatchAsync(Guid batchId, CancellationToken cancellationToken) => ValueTask.FromResult<Batch?>(null);
        public ValueTask<Batch?> FindActiveBatchAsync(CancellationToken cancellationToken) => ValueTask.FromResult<Batch?>(null);
        public ValueTask<BatchPage> ReadBatchesAsync(BatchQuery query, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask CreateBatchAsync(Batch batch, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask UpdateBatchAsync(Batch batch, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<PalletStation?> FindPalletStationAsync(string palletStationId, CancellationToken cancellationToken) => ValueTask.FromResult<PalletStation?>(null);
        public ValueTask<IReadOnlyList<PalletStation>> ReadPalletStationsAsync(CancellationToken cancellationToken) => ValueTask.FromResult<IReadOnlyList<PalletStation>>([]);
        public ValueTask<PalletCycle?> FindPalletCycleAsync(Guid palletCycleId, CancellationToken cancellationToken) => ValueTask.FromResult<PalletCycle?>(null);
        public ValueTask StartPalletCycleAsync(PalletStation station, long expectedStateVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask UpdatePalletStationAsync(PalletStation station, long expectedStateVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
    }

    private sealed class MemoryRecoveryRepository : IRecoveryRepository
    {
        public List<PickTask> ActivePickTasks { get; } = [];
        public List<PlaceTask> ActivePlaceTasks { get; } = [];
        public List<PickTask> UnknownPickTasks { get; } = [];
        public List<PlaceTask> UnknownPlaceTasks { get; } = [];
        public List<RecoveryCase> CreatedCases { get; } = [];

        public ValueTask<IReadOnlyList<PickTask>> ReadActivePickTasksAsync(CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlyList<PickTask>>(ActivePickTasks.ToArray());

        public ValueTask<IReadOnlyList<PlaceTask>> ReadActivePlaceTasksAsync(CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlyList<PlaceTask>>(ActivePlaceTasks.ToArray());

        public ValueTask<IReadOnlyList<PickTask>> ReadUnknownPickTasksAsync(CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlyList<PickTask>>(ActivePickTasks.Concat(UnknownPickTasks).Where(t => t.Status == RobotTaskStatus.Unknown).ToArray());

        public ValueTask<IReadOnlyList<PlaceTask>> ReadUnknownPlaceTasksAsync(CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlyList<PlaceTask>>(ActivePlaceTasks.Concat(UnknownPlaceTasks).Where(t => t.Status == RobotTaskStatus.Unknown).ToArray());

        public ValueTask<IReadOnlyList<BarcodeLabel>> ReadStalledBarcodeLabelsAsync(CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlyList<BarcodeLabel>>([]);

        public ValueTask<RecoveryCase?> FindCaseAsync(Guid caseId, CancellationToken cancellationToken) =>
            ValueTask.FromResult(CreatedCases.FirstOrDefault(c => c.Id == caseId));

        public ValueTask<RecoveryCase?> FindOpenCaseForTargetAsync(RecoveryTargetKind targetKind, string targetId, RecoveryReason reason, CancellationToken cancellationToken)
        {
            var existing = CreatedCases.FirstOrDefault(c =>
                c.TargetKind == targetKind &&
                c.TargetId == targetId &&
                c.Reason == reason &&
                c.Status == RecoveryCaseStatus.Open);
            return ValueTask.FromResult(existing);
        }

        public ValueTask<RecoveryCase?> FindOpenCaseForTargetAsync(RecoveryTargetKind targetKind, string targetId, CancellationToken cancellationToken)
        {
            var existing = CreatedCases.FirstOrDefault(c =>
                c.TargetKind == targetKind &&
                c.TargetId == targetId &&
                c.Status == RecoveryCaseStatus.Open);
            return ValueTask.FromResult(existing);
        }

        public ValueTask<IReadOnlyList<RecoveryCase>> ReadOpenCasesAsync(CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlyList<RecoveryCase>>(CreatedCases.Where(c => c.Status == RecoveryCaseStatus.Open).ToArray());

        public ValueTask<RecoveryCasePage> ReadCasesAsync(RecoveryCaseQuery query, CancellationToken cancellationToken) =>
            throw new NotImplementedException();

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

    [SuppressMessage("Performance", "CA1822:MarkMembersAsStatic", Justification = "Implements IInspectionRepository")]
    private sealed class MemoryInspectionRepository : IInspectionRepository
    {
        public ConcurrentDictionary<string, BarcodeLabel> Flows { get; } = new(StringComparer.OrdinalIgnoreCase);
        public ConcurrentDictionary<Guid, PickTask> PickTasks { get; } = new();
        public ConcurrentDictionary<Guid, PlaceTask> PlaceTasks { get; } = new();

        public ValueTask<BarcodeLabel?> FindBarcodeLabelAsync(string barcode, CancellationToken cancellationToken) =>
            ValueTask.FromResult(Flows.TryGetValue(barcode, out var f) ? f : null);

        public ValueTask<long> CommitBarcodeLabelIdentityAsync(BarcodeLabel flow, long? expectedExistingVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken)
        {
            Flows[flow.Id] = flow;
            return ValueTask.FromResult(1L);
        }

        public ValueTask<bool> TryCommitScaleTriggerAsync(long scaleReqSeq, RuntimeEventCursor cursor, CancellationToken cancellationToken)
        {
            _ = Flows.Count;
            return ValueTask.FromResult(true);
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
            if (physicalVerdict is not null)
            {
                var matched = Flows.Values.Where(f => f.LineStage == LinePassStage.Judged && f.Verdict == physicalVerdict.Value).OrderBy(f => f.UpdatedAt).FirstOrDefault();
                if (matched is not null) return ValueTask.FromResult<BarcodeLabel?>(matched);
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

        public ValueTask<bool> MarkRobotTaskUnknownAsync(Guid taskId, bool isPickTask, string reason, RuntimeEventCursor cursor, CancellationToken cancellationToken)
        {
            if (isPickTask && PickTasks.TryGetValue(taskId, out var pick))
            {
                pick.MarkUnknown(reason, DateTimeOffset.UtcNow);
                return ValueTask.FromResult(true);
            }
            if (!isPickTask && PlaceTasks.TryGetValue(taskId, out var place))
            {
                place.MarkUnknown(reason, DateTimeOffset.UtcNow);
                return ValueTask.FromResult(true);
            }
            return ValueTask.FromResult(false);
        }

        public ValueTask<BarcodeLabel> UpdateBarcodeLabelSimpleAsync(BarcodeLabel flow, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken)
        {
            Flows[flow.Id] = flow;
            return ValueTask.FromResult(flow);
        }

        public ValueTask<bool> IsSeqProcessedAsync(string cursorKey, long seq, CancellationToken cancellationToken) => ValueTask.FromResult(false);
        public ValueTask<bool> TryCommitQrTriggerAsync(long qrReqSeq, RuntimeEventCursor cursor, CancellationToken cancellationToken) => ValueTask.FromResult(true);
        public ValueTask<InspectionRejectionCommit> TryCommitQrRejectionAsync(InspectionEvent inspectionEvent, RuntimeEventCursor cursor, CancellationToken cancellationToken) =>
            ValueTask.FromResult(new InspectionRejectionCommit(true, 1L));
        public ValueTask<InspectionRejectionCommit> TryCommitScaleRejectionAsync(InspectionEvent inspectionEvent, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<InspectionRejectionCommit> TryCommitRoutingRejectionAsync(InspectionEvent inspectionEvent, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<BarcodeLabel?> FindFirstBarcodeLabelInStageAsync(LinePassStage stage, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<BarcodeLabelPage> ReadBarcodeLabelsAsync(BarcodeLabelQuery query, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<IReadOnlyList<BarcodeLabel>> ReadInFlightBarcodeLabelsAsync(CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<bool> HasUnfinishedTaskForRobotAsync(string robotId, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<long> TryCommitPickRequestAsync(PickTask task, BarcodeLabel flow, long expectedFlowVersion, long pickReqSeq, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<PickTask?> FindPickTaskAsync(Guid taskId, CancellationToken cancellationToken) => ValueTask.FromResult(PickTasks.TryGetValue(taskId, out var p) ? p : null);
        public ValueTask<IReadOnlyList<PickTask>> ReadPickTasksByBarcodeAsync(string barcode, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<IReadOnlyList<PlaceTask>> ReadPlaceTasksByBarcodeAsync(string barcode, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask UpdatePickTaskAsync(PickTask task, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<long> TryCommitPlaceTaskAsync(PlaceTask task, BarcodeLabel flow, long expectedFlowVersion, long placeReqSeq, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<PlaceTask?> FindPlaceTaskAsync(Guid taskId, CancellationToken cancellationToken) => ValueTask.FromResult(PlaceTasks.TryGetValue(taskId, out var p) ? p : null);
        public ValueTask<PickTask?> FindActivePickTaskForRobotAsync(string robotId, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<PlaceTask?> FindActivePlaceTaskForRobotAsync(string robotId, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask UpdatePlaceTaskAsync(PlaceTask task, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<bool> TryCommitPlaceDoneAsync(PlaceTask task, long expectedTaskVersion, PalletStation station, long expectedStationVersion, BarcodeLabel flow, long expectedFlowVersion, long seq, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<bool> TryCommitPickFailureAsync(PickTask task, long expectedTaskVersion, BarcodeLabel flow, long expectedFlowVersion, string failureReason, long pickDoneSeq, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<bool> TryCommitPlaceFailureAsync(PlaceTask task, long expectedTaskVersion, BarcodeLabel flow, long expectedFlowVersion, string failureReason, long placeDoneSeq, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<long> ReadMaxSeqAsync(string cursorKey, CancellationToken cancellationToken)
        {
            _ = Flows.Count;
            return ValueTask.FromResult(0L);
        }
    }

    #endregion
}
