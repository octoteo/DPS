using System.Collections.Concurrent;
using System.Diagnostics;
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
using Domec.DPS.Domain.Common;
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
using Xunit;

namespace Domec.DPS.Runtime.Tests;

/// <summary>
/// 对抗式实证测试套件 (Empirical Challenge Test Suite):
/// 针对 Milestone M1 交付的高可用代码进行严苛的对抗式挑战：
/// 1. Feature 5 & Feature 6:
///    - 连续 3 次超时后断路器是否严格进入 0ms 快速失败（Sub-millisecond Fast Fail）并阻断任何网络 I/O；
///    - 半开（Half-Open）单飞探测在高并发竞争下是否严格仅允许 1 个请求穿透，其余全部降级拦截；
///    - 指数退避（Exponential Backoff）阶梯递增与 300s 封顶计算的严谨性；
///    - 告警生命周期闭环：跳闸激活 Warning、试探成功原子复位、再次失败能否重新激活（Active -> Reset -> Active）。
/// 2. Feature 4:
///    - 全状态空间断电注入测试：只有处于 Submitted/Executing 的残留任务才被转换为 Unknown，Planned/Done/Failed 严禁篡改；
///    - 停滞流程对账建案全覆盖，正常流转流程零误伤；
///    - 开机自愈对账（RunSweepAsync）高频调用的强幂等性；
///    - 操作员现场处置对账（ResolvePickTask / ResolvePlaceTask）驱动状态迁移与机器人就绪恢复；
///    - 恶意/非法处置裁决的 Fail-Closed 安全拦截与案例保护。
/// </summary>
public sealed class MilestoneM1EmpiricalChallengeTests
{
    private static readonly DateTimeOffset BaseNow = new(2026, 10, 26, 12, 0, 0, TimeSpan.Zero);
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    #region Part 1: Feature 5 & 6 (断路器状态机与告警实证对抗测试)

    /// <summary>
    /// 【实证挑战 1】连续 3 次网络超时后断路器跳闸进入 Open 态：
    /// 后续请求必须在 0ms 级快速失败（无网络 I/O，测定耗时 < 10ms），并点亮 Warning 告警。
    /// </summary>
    [Fact]
    public async Task Challenge_MesCircuitBreaker_Trips_FastFailsIn0ms_And_SuppressesNetworkIO()
    {
        var handler = new ChallengeMockHttpMessageHandler(req =>
        {
            // 模拟真实网络严重超时抛出 TaskCanceledException
            throw new TaskCanceledException("Simulated socket timeout");
        });

        var httpClient = new HttpClient(handler) { BaseAddress = new Uri("http://mes.factory.local") };
        var alarmStore = new InMemoryAlarmStore();
        var configReader = new ChallengeSystemConfigReader();
        configReader.Set("Mes.Integration.Enabled", "true");
        configReader.Set("Mes.Integration.BaseUrl", "http://mes.factory.local");
        configReader.Set("Mes.Integration.TimeoutMs", "100"); // 100ms 超时配置

        var timeProvider = new ChallengeMutableTimeProvider(BaseNow);
        var client = new MesIntegrationClient(
            configReader,
            NullLogger<MesIntegrationClient>.Instance,
            httpClient,
            alarmStore,
            new ChallengeVersionClock(),
            timeProvider);

        // 连续 3 次超时失败
        for (int i = 1; i <= 3; i++)
        {
            var res = await client.ResolveBarcodeAsync($"BOX-TIMEOUT-{i}");
            Assert.Null(res);
            Assert.Equal(i, client.ConsecutiveFailures);
        }

        // 实证：网络真实发生了 3 次调用，断路器进入 Open 状态
        Assert.Equal(3, handler.NetworkCallCount);
        Assert.Equal(CircuitBreakerState.Open, client.State);
        Assert.True(client.CircuitOpenUntil > timeProvider.GetUtcNow());

        // 实证：验证告警已注入且状态为 Active
        var alarm = await alarmStore.FindAsync(MesIntegrationClient.MesDegradedAlarmId, CancellationToken.None);
        Assert.NotNull(alarm);
        Assert.Equal(AlarmStates.Active, alarm.State);
        Assert.Equal("Warning", alarm.Severity);

        // 对抗实证验证：在熔断期内执行后续第 4 次调用，精确测定执行耗时与网络调用量
        var stopwatch = Stopwatch.StartNew();
        var fastFailResult = await client.ResolveBarcodeAsync("BOX-FAST-FAIL-CHALLENGE");
        stopwatch.Stop();

        Assert.Null(fastFailResult);
        // 验证 1: 底层网络调用次数严格保持为 3，未发生任何新网络 I/O！
        Assert.Equal(3, handler.NetworkCallCount);
        // 验证 2: 耗时必须在亚毫秒/极短时间内（< 15ms，名义 0ms 快速失败），远低于 100ms 网络超时
        Assert.True(stopwatch.ElapsedMilliseconds < 15, $"Expected fast fail < 15ms, actual took {stopwatch.ElapsedMilliseconds}ms");
    }

    /// <summary>
    /// 【实证挑战 2】半开（Half-Open）并发争抢对抗：
    /// 当冷却期到期后，模拟 20 个并发请求瞬时涌入，实证底层 HTTP 请求必须严格限制为单飞（仅 1 个穿透），其余 19 个全部降级拦截。
    /// </summary>
    [Fact]
    public async Task Challenge_MesCircuitBreaker_HalfOpen_HighConcurrency_EnforcesStrictlySingleFlight()
    {
        var tcsProbeEntered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var tcsBlockProbe = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        var handler = new ChallengeMockHttpMessageHandler(req =>
        {
            tcsProbeEntered.TrySetResult(true);
            // 让进入单飞试探的请求挂起等待，以便测试其它并发请求在此期间是否被彻底拦截
            tcsBlockProbe.Task.GetAwaiter().GetResult();
            var json = JsonSerializer.Serialize(new
            {
                materialCode = "MAT-PROBE-OK",
                grossWeightKg = 10.0m
            });
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json")
            };
        });

        var httpClient = new HttpClient(handler) { BaseAddress = new Uri("http://mes.factory.local") };
        var alarmStore = new InMemoryAlarmStore();
        var configReader = new ChallengeSystemConfigReader();
        configReader.Set("Mes.Integration.Enabled", "true");
        configReader.Set("Mes.Integration.BaseUrl", "http://mes.factory.local");
        configReader.Set("Mes.Integration.TimeoutMs", "2000");

        var timeProvider = new ChallengeMutableTimeProvider(BaseNow);
        var client = new MesIntegrationClient(
            configReader,
            NullLogger<MesIntegrationClient>.Instance,
            httpClient,
            alarmStore,
            new ChallengeVersionClock(),
            timeProvider);

        // 1. 触发连续 3 次失败使断路器熔断
        for (int i = 0; i < 3; i++)
        {
            // 通过抛异常模拟失败
            handler.SetDirectException(new HttpRequestException("Connection refused"));
            await client.ResolveBarcodeAsync($"BOX-{i}");
        }
        Assert.Equal(CircuitBreakerState.Open, client.State);
        Assert.Equal(3, handler.NetworkCallCount);

        // 2. 模拟时间流逝 35 秒，超过默认 30 秒冷却期
        timeProvider.Advance(TimeSpan.FromSeconds(35));
        handler.ClearDirectException();

        // 3. 并发压力测试：瞬时启动 20 个并发请求调用 ResolveBarcodeAsync
        const int concurrency = 20;
        var tasks = new Task<MesBarcodeResolution?>[concurrency];
        var barrier = new Barrier(concurrency);

        for (int i = 0; i < concurrency; i++)
        {
            int index = i;
            tasks[i] = Task.Run(async () =>
            {
                barrier.SignalAndWait(); // 确保所有任务同时并发冲刺
                return await client.ResolveBarcodeAsync($"BOX-CONCURRENT-{index}");
            });
        }

        // 确定性等待单飞请求进入 Handler 挂起
        await tcsProbeEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));

        // 给予其余并发任务充分的微秒级调度时间以完成准入判定被拦截
        await Task.Delay(100);

        // 实证：由于单飞（Single Flight）机制，底层发起的网络请求数严格等于 4（前 3 次失败 + 1 次单飞）
        Assert.Equal(4, handler.NetworkCallCount);

        // 放行单飞请求并等待全部完成
        tcsBlockProbe.SetResult(true);
        var results = await Task.WhenAll(tasks);

        // 实证：全部完成后网络请求数依然严格为 4（其余 19 个并发完全被拦截，绝无穿透）
        Assert.Equal(4, handler.NetworkCallCount);

        // 实证结果：
        // 20 个请求中，恰有 1 个请求作为单飞试探成功拿到物料信息，其余 19 个请求在并发争抢中被快速拦截返回 null
        int successCount = results.Count(r => r is not null && r.MaterialCode == "MAT-PROBE-OK");
        int nullCount = results.Count(r => r is null);

        Assert.Equal(1, successCount);
        Assert.Equal(19, nullCount);
        // 单飞试探成功后，断路器自动闭合（Closed）
        Assert.Equal(CircuitBreakerState.Closed, client.State);
    }

    /// <summary>
    /// 【实证挑战 3】半开试探失败的指数退避（Exponential Backoff）阶梯递增与 300s 封顶计算：
    /// 验证冷却时间按照 30s -> 60s -> 120s -> 240s -> 300s 递增且绝不超过上限。
    /// </summary>
    [Fact]
    public async Task Challenge_MesCircuitBreaker_ExponentialBackoff_LaddersAndCapsAtMaxLimit()
    {
        var handler = new ChallengeMockHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError));
        var httpClient = new HttpClient(handler) { BaseAddress = new Uri("http://mes.factory.local") };
        var alarmStore = new InMemoryAlarmStore();
        var configReader = new ChallengeSystemConfigReader();
        configReader.Set("Mes.Integration.Enabled", "true");
        configReader.Set("Mes.Integration.BaseUrl", "http://mes.factory.local");

        var timeProvider = new ChallengeMutableTimeProvider(BaseNow);
        var client = new MesIntegrationClient(
            configReader,
            NullLogger<MesIntegrationClient>.Instance,
            httpClient,
            alarmStore,
            new ChallengeVersionClock(),
            timeProvider);

        // 连续 3 次失败触发熔断：基础冷却时间 30s
        for (int i = 0; i < 3; i++) await client.ResolveBarcodeAsync($"BOX-{i}");
        Assert.Equal(CircuitBreakerState.Open, client.State);
        Assert.Equal(BaseNow.AddSeconds(30), client.CircuitOpenUntil);

        // 梯次 1: 30s 到期后半开试探失败 -> 退避至 60s
        timeProvider.Advance(TimeSpan.FromSeconds(31));
        await client.ResolveBarcodeAsync("PROBE-1");
        Assert.Equal(CircuitBreakerState.Open, client.State);
        var expectedCooldown1 = timeProvider.GetUtcNow().AddSeconds(60);
        Assert.Equal(expectedCooldown1, client.CircuitOpenUntil);

        // 梯次 2: 60s 到期后半开试探失败 -> 退避至 120s
        timeProvider.Advance(TimeSpan.FromSeconds(61));
        await client.ResolveBarcodeAsync("PROBE-2");
        Assert.Equal(CircuitBreakerState.Open, client.State);
        var expectedCooldown2 = timeProvider.GetUtcNow().AddSeconds(120);
        Assert.Equal(expectedCooldown2, client.CircuitOpenUntil);

        // 梯次 3: 120s 到期后半开试探失败 -> 退避至 240s
        timeProvider.Advance(TimeSpan.FromSeconds(121));
        await client.ResolveBarcodeAsync("PROBE-3");
        Assert.Equal(CircuitBreakerState.Open, client.State);
        var expectedCooldown3 = timeProvider.GetUtcNow().AddSeconds(240);
        Assert.Equal(expectedCooldown3, client.CircuitOpenUntil);

        // 梯次 4: 240s 到期后半开试探失败 -> 触发 300s 封顶（Math.Min(480, 300) = 300s）
        timeProvider.Advance(TimeSpan.FromSeconds(241));
        await client.ResolveBarcodeAsync("PROBE-4");
        Assert.Equal(CircuitBreakerState.Open, client.State);
        var expectedCooldown4 = timeProvider.GetUtcNow().AddSeconds(300);
        Assert.Equal(expectedCooldown4, client.CircuitOpenUntil);

        // 梯次 5: 300s 到期后再次失败 -> 保持 300s 封顶
        timeProvider.Advance(TimeSpan.FromSeconds(301));
        await client.ResolveBarcodeAsync("PROBE-5");
        Assert.Equal(CircuitBreakerState.Open, client.State);
        var expectedCooldown5 = timeProvider.GetUtcNow().AddSeconds(300);
        Assert.Equal(expectedCooldown5, client.CircuitOpenUntil);
    }

    /// <summary>
    /// 【实证挑战 4】告警全生命周期对抗：
    /// 初始跳闸激活 Warning -> 恢复成功自动复位 Reset -> 再次恶化必须成功重新激活为 Active（无死锁、无忽略）。
    /// </summary>
    [Fact]
    public async Task Challenge_MesAlarmLifecycle_TripsActive_AutoReset_And_Reactivates()
    {
        bool serverHealthy = false;
        var handler = new ChallengeMockHttpMessageHandler(_ =>
        {
            if (serverHealthy)
            {
                var json = JsonSerializer.Serialize(new { materialCode = "MAT-OK" });
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json") };
            }
            return new HttpResponseMessage(HttpStatusCode.InternalServerError);
        });

        var httpClient = new HttpClient(handler) { BaseAddress = new Uri("http://mes.factory.local") };
        var alarmStore = new InMemoryAlarmStore();
        var configReader = new ChallengeSystemConfigReader();
        configReader.Set("Mes.Integration.Enabled", "true");
        configReader.Set("Mes.Integration.BaseUrl", "http://mes.factory.local");

        var timeProvider = new ChallengeMutableTimeProvider(BaseNow);
        var client = new MesIntegrationClient(
            configReader,
            NullLogger<MesIntegrationClient>.Instance,
            httpClient,
            alarmStore,
            new ChallengeVersionClock(),
            timeProvider);

        // 1. 连续 3 次失败触发告警 Active
        for (int i = 0; i < 3; i++) await client.ResolveBarcodeAsync($"BOX-{i}");
        var alarmPhase1 = await alarmStore.FindAsync(MesIntegrationClient.MesDegradedAlarmId, CancellationToken.None);
        Assert.NotNull(alarmPhase1);
        Assert.Equal(AlarmStates.Active, alarmPhase1.State);
        Assert.Equal(1, alarmPhase1.Version);

        // 2. 远端服务恢复，冷却期后试探成功，告警变为 Reset
        timeProvider.Advance(TimeSpan.FromSeconds(35));
        serverHealthy = true;
        var probeResult = await client.ResolveBarcodeAsync("PROBE-RECOVER");
        Assert.NotNull(probeResult);

        var alarmPhase2 = await alarmStore.FindAsync(MesIntegrationClient.MesDegradedAlarmId, CancellationToken.None);
        Assert.NotNull(alarmPhase2);
        Assert.Equal(AlarmStates.Reset, alarmPhase2.State);
        Assert.Equal("SYSTEM-MES-RECOVERED", alarmPhase2.ResetBy);
        Assert.True(alarmPhase2.Version > alarmPhase1.Version);

        // 3. 再次发生网络中断恶化：连续 3 次失败
        serverHealthy = false;
        for (int i = 0; i < 3; i++) await client.ResolveBarcodeAsync($"BOX-AGAIN-{i}");

        // 实证：告警必须被再次成功点亮为 Active（InMemoryAlarmStore 正确处理了 Reset 后的二次激活）
        var alarmPhase3 = await alarmStore.FindAsync(MesIntegrationClient.MesDegradedAlarmId, CancellationToken.None);
        Assert.NotNull(alarmPhase3);
        Assert.Equal(AlarmStates.Active, alarmPhase3.State);
        Assert.Null(alarmPhase3.ResetAt);
    }

    #endregion

    #region Part 2: Feature 4 (断电崩溃注入与自愈对账实证对抗测试)

    /// <summary>
    /// 【实证挑战 5】全状态空间断电注入测试：
    /// 注入 Submitted/Executing/Planned/Done/Failed 等各类状态的任务与各阶段流程，
    /// 实证只有 Submitted 和 Executing 任务 100% 转换为 Unknown 并建案，其余结案与待办任务严禁被破坏。
    /// </summary>
    [Fact]
    public async Task StartupReconcile_EmpiricalChallenge_FullStateSpace_RecoversActiveOnly_PreservesFinishedAndPlanned()
    {
        var recoveryRepo = new ChallengeMemoryRecoveryRepository();
        var inspectionRepo = new ChallengeMemoryInspectionRepository();

        // 1. 准备 PickTask 各状态
        var pickPlanned = PickTask.Create(Guid.NewGuid(), "BOX-P-PLANNED", PalletRoute.Upper, "Robot1", 1, BaseNow);
        var pickSubmitted = PickTask.Create(Guid.NewGuid(), "BOX-P-SUBMITTED", PalletRoute.Upper, "Robot1", 2, BaseNow);
        pickSubmitted.MarkSubmitted(2, BaseNow);
        var pickExecuting = PickTask.Create(Guid.NewGuid(), "BOX-P-EXECUTING", PalletRoute.Upper, "Robot1", 3, BaseNow);
        pickExecuting.MarkSubmitted(3, BaseNow);
        pickExecuting.MarkExecuting(BaseNow);
        var pickDone = PickTask.Create(Guid.NewGuid(), "BOX-P-DONE", PalletRoute.Upper, "Robot1", 4, BaseNow);
        pickDone.MarkSubmitted(4, BaseNow);
        pickDone.MarkExecuting(BaseNow);
        pickDone.MarkDone(BaseNow);

        inspectionRepo.PickTasks[pickPlanned.Id] = pickPlanned;
        inspectionRepo.PickTasks[pickSubmitted.Id] = pickSubmitted;
        inspectionRepo.PickTasks[pickExecuting.Id] = pickExecuting;
        inspectionRepo.PickTasks[pickDone.Id] = pickDone;

        recoveryRepo.ActivePickTasks.Add(pickSubmitted);
        recoveryRepo.ActivePickTasks.Add(pickExecuting);

        // 2. 准备 PlaceTask 各状态
        var dummyPos = new PalletPositionSnapshot(1, 2, Guid.NewGuid(), 1, 100m, 200m, 50m, BoxRotation.Deg0, "Front");
        var placeSubmitted = PlaceTask.Create(Guid.NewGuid(), "BOX-PL-SUBMITTED", PalletRoute.Upper, "Robot1", "P01", PalletRouteDomain.Upper, dummyPos, BaseNow);
        placeSubmitted.MarkSubmitted(11, BaseNow);
        var placeExecuting = PlaceTask.Create(Guid.NewGuid(), "BOX-PL-EXECUTING", PalletRoute.Upper, "Robot1", "P01", PalletRouteDomain.Upper, dummyPos, BaseNow);
        placeExecuting.MarkSubmitted(12, BaseNow);
        placeExecuting.MarkExecuting(BaseNow);
        var placeFailed = PlaceTask.Create(Guid.NewGuid(), "BOX-PL-FAILED", PalletRoute.Upper, "Robot1", "P01", PalletRouteDomain.Upper, dummyPos, BaseNow);
        placeFailed.MarkSubmitted(13, BaseNow);
        placeFailed.MarkExecuting(BaseNow);
        placeFailed.MarkFailed("Old failure", BaseNow);

        inspectionRepo.PlaceTasks[placeSubmitted.Id] = placeSubmitted;
        inspectionRepo.PlaceTasks[placeExecuting.Id] = placeExecuting;
        inspectionRepo.PlaceTasks[placeFailed.Id] = placeFailed;

        recoveryRepo.ActivePlaceTasks.Add(placeSubmitted);
        recoveryRepo.ActivePlaceTasks.Add(placeExecuting);

        // 3. 准备 BarcodeLabel 各阶段：停滞流程与正常流转流程
        var flowPicking = CreateFlowAtStage("BOX-P-INDEPENDENT", LinePassStage.Picking, BaseNow);
        var flowHeld = CreateFlowAtStage("BOX-HELD", LinePassStage.HeldByRobot, BaseNow);
        var flowPlacing = CreateFlowAtStage("BOX-PL-EXECUTING", LinePassStage.Placing, BaseNow);
        var flowBlocked = BarcodeLabel.CreateFromScan("BOX-BLOCKED",null, BaseNow);
        flowBlocked.Block(LabelBlockReason.WeightEvidenceInvalid, "Defect", BaseNow);

        var flowIdentified = BarcodeLabel.CreateFromScan("BOX-NORMAL-1",null, BaseNow);
        var flowRouteCommitted = CreateFlowAtStage("BOX-NORMAL-2", LinePassStage.RouteCommitted, BaseNow);

        recoveryRepo.StalledBoxFlows.AddRange([flowPicking, flowHeld, flowPlacing, flowBlocked]);

        var services = new ServiceCollection();
        services.AddSingleton<IRecoveryRepository>(recoveryRepo);
        services.AddSingleton<IInspectionRepository>(inspectionRepo);
        var provider = services.BuildServiceProvider();

        var worker = new StartupReconcileWorker(provider, NullLogger<StartupReconcileWorker>.Instance);

        // 执行开机对账扫描
        await worker.RunSweepAsync(CancellationToken.None);

        // 【实证断言 1】Submitted 与 Executing 任务 100% 被原子重置为 Unknown 状态
        Assert.Equal(RobotTaskStatus.Unknown, pickSubmitted.Status);
        Assert.Equal(RobotTaskStatus.Unknown, pickExecuting.Status);
        Assert.Equal(RobotTaskStatus.Unknown, placeSubmitted.Status);
        Assert.Equal(RobotTaskStatus.Unknown, placeExecuting.Status);

        // 【实证断言 2】Planned、Done 与 Failed 任务完全保持不变，绝未被污染
        Assert.Equal(RobotTaskStatus.Planned, pickPlanned.Status);
        Assert.Equal(RobotTaskStatus.Done, pickDone.Status);
        Assert.Equal(RobotTaskStatus.Failed, placeFailed.Status);

        // 【实证断言 3】建案数量与目标核查：
        // 放料中标签由同箱未知放料任务统一处置，重复扫描也只有一个入口。
        await worker.RunSweepAsync(CancellationToken.None);
        Assert.Equal(7, recoveryRepo.CreatedCases.Count);

        // 验证每个 Unknown 任务均有对应的 RecoveryCase
        Assert.Contains(recoveryRepo.CreatedCases, c => c.TargetKind == RecoveryTargetKind.PickTask && c.TargetId == pickSubmitted.Id.ToString("D"));
        Assert.Contains(recoveryRepo.CreatedCases, c => c.TargetKind == RecoveryTargetKind.PickTask && c.TargetId == pickExecuting.Id.ToString("D"));
        Assert.Contains(recoveryRepo.CreatedCases, c => c.TargetKind == RecoveryTargetKind.PlaceTask && c.TargetId == placeSubmitted.Id.ToString("D"));
        Assert.Contains(recoveryRepo.CreatedCases, c => c.TargetKind == RecoveryTargetKind.PlaceTask && c.TargetId == placeExecuting.Id.ToString("D"));

        // 验证停滞 BarcodeLabel 均有建案
        Assert.Contains(recoveryRepo.CreatedCases, c => c.TargetKind == RecoveryTargetKind.BarcodeLabel && c.TargetId == flowPicking.Id);
        Assert.Contains(recoveryRepo.CreatedCases, c => c.TargetKind == RecoveryTargetKind.BarcodeLabel && c.TargetId == flowHeld.Id);
        Assert.DoesNotContain(recoveryRepo.CreatedCases, c => c.TargetKind == RecoveryTargetKind.BarcodeLabel && c.TargetId == flowPlacing.Id);
        Assert.Single(recoveryRepo.CreatedCases, c => c.Barcode == flowPlacing.Id);
        Assert.Contains(recoveryRepo.CreatedCases, c => c.TargetKind == RecoveryTargetKind.BarcodeLabel && c.TargetId == flowBlocked.Id);
    }

    /// <summary>
    /// 【实证挑战 6】开机自愈扫描高频并发/多次调用的强幂等性实证：
    /// 连续执行 5 次扫描，案例数量严格等于 1，绝不产生重复脏案例。
    /// </summary>
    [Fact]
    public async Task StartupReconcile_EmpiricalChallenge_ExtremeIdempotency_MultipleConsecutiveSweeps()
    {
        var recoveryRepo = new ChallengeMemoryRecoveryRepository();
        var inspectionRepo = new ChallengeMemoryInspectionRepository();

        var pickTask = PickTask.Create(Guid.NewGuid(), "BOX-IDEM-01", PalletRoute.Upper, "Robot1", 555, BaseNow);
        pickTask.MarkSubmitted(555, BaseNow);
        recoveryRepo.ActivePickTasks.Add(pickTask);
        inspectionRepo.PickTasks[pickTask.Id] = pickTask;

        var services = new ServiceCollection();
        services.AddSingleton<IRecoveryRepository>(recoveryRepo);
        services.AddSingleton<IInspectionRepository>(inspectionRepo);
        var provider = services.BuildServiceProvider();

        var worker = new StartupReconcileWorker(provider, NullLogger<StartupReconcileWorker>.Instance);

        // 连续运行 5 次开机对账
        for (int i = 0; i < 5; i++)
        {
            await worker.RunSweepAsync(CancellationToken.None);
        }

        // 实证：生成的 Case 数量严格为 1
        Assert.Single(recoveryRepo.CreatedCases);
        Assert.Equal(pickTask.Id.ToString("D"), recoveryRepo.CreatedCases[0].TargetId);
        Assert.Equal(RecoveryCaseStatus.Open, recoveryRepo.CreatedCases[0].Status);
    }

    /// <summary>
    /// 【实证挑战 7】操作员对账处置：PickTask 确认仍在抓取点（ConfirmedStillAtPickStation）
    /// 实证：PickTask 标记为 Failed、BarcodeLabel 从 Picking 安全回退为 Routed、RecoveryCase 结案、机器人解除占用。
    /// </summary>
    [Fact]
    public async Task RecoveryExecution_EmpiricalChallenge_PickTask_StillAtPickStation_RollsBackToRouted_AndFreesRobot()
    {
        var recoveryRepo = new ChallengeMemoryRecoveryRepository();
        var inspectionRepo = new ChallengeMemoryInspectionRepository();
        var productionRepo = new ChallengeMemoryProductionRepository();
        var timeProvider = new ChallengeMutableTimeProvider(BaseNow);
        var versionClock = new ChallengeVersionClock();

        var executor = new RecoveryResolveTaskCommandExecutor(
            recoveryRepo,
            inspectionRepo,
            productionRepo,
            versionClock,
            timeProvider);

        // 1. 模拟断电后已对账建案的 Unknown PickTask 与对应的 Picking BarcodeLabel
        var taskId = Guid.NewGuid();
        var barcode = "BOX-PICK-ROLLBACK";
        var pickTask = PickTask.Create(taskId, barcode, PalletRoute.Upper, "Robot1", 601, BaseNow);
        pickTask.MarkSubmitted(601, BaseNow);
        pickTask.MarkExecuting(BaseNow);
        pickTask.MarkUnknown("Power loss recovery", BaseNow);
        inspectionRepo.PickTasks[taskId] = pickTask;

        var barcodeLabel = CreateFlowAtStage(barcode, LinePassStage.Picking, BaseNow);
        inspectionRepo.Flows[barcode] = barcodeLabel;

        var recoveryCase = RecoveryCase.Open(
            Guid.NewGuid(), RecoveryTargetKind.PickTask, taskId.ToString("D"), barcode,
            RecoveryReason.RobotTaskUnknown, "Power cut", BaseNow);
        recoveryRepo.CreatedCases.Add(recoveryCase);

        // 2. 操作员现场处置：确认箱体仍停在抓取输送线上未被吸取
        var intent = new RecoveryResolveTaskIntent(recoveryCase.Id, nameof(RecoveryVerdict.ConfirmedStillAtPickStation));
        var command = ProductionCommand.Create(
            Guid.NewGuid(), CommandTypes.RecoveryResolveTask,
            JsonSerializer.Serialize(intent, JsonOptions),
            "hash", "operator", "corr-01", "operator resolution", null, BaseNow);

        var result = await executor.ExecuteAsync(command, CancellationToken.None);

        // 【实证断言】
        // 1. 执行成功
        Assert.Equal(ProductionCommandStatus.Completed, result.FinalState);

        // 2. PickTask 状态流转为 Failed（不重写历史，以失败出清）
        Assert.Equal(RobotTaskStatus.Failed, pickTask.Status);
        Assert.NotNull(pickTask.FinishedAt);

        // 3. BarcodeLabel 安全回滚到 Routed 阶段，允许后续再次重新调度抓取
        Assert.Equal(LinePassStage.Routed, barcodeLabel.LineStage);

        // 4. RecoveryCase 结案为 Resolved
        Assert.Equal(RecoveryCaseStatus.Resolved, recoveryCase.Status);
        Assert.Equal(RecoveryVerdict.ConfirmedStillAtPickStation, recoveryCase.Verdict);
        Assert.Equal("operator", recoveryCase.ResolvedBy);
    }

    /// <summary>
    /// 【实证挑战 8】操作员对账处置：PickTask 确认机械手已吸取持箱（ConfirmedHeldByRobot）
    /// 实证：PickTask 标记为 Done、BarcodeLabel 推进为 HeldByRobot 并自动触发放料重规划（生成新 PlaceTask 与 SideEffectPlan）。
    /// </summary>
    [Fact]
    public async Task RecoveryExecution_EmpiricalChallenge_PickTask_HeldByRobot_AdvancesToHeldAndReplansPlace()
    {
        var recoveryRepo = new ChallengeMemoryRecoveryRepository();
        var inspectionRepo = new ChallengeMemoryInspectionRepository();
        var productionRepo = new ChallengeMemoryProductionRepository();
        var timeProvider = new ChallengeMutableTimeProvider(BaseNow);
        var versionClock = new ChallengeVersionClock();

        // 准备一个处于 Active 且有可用箱位的托盘工位
        var recipe = CreateTestPublishedRecipe(Guid.NewGuid());
        var station = PalletStation.Create("A101", TestStationConfig("A101"), BaseNow);
        station.SetPalletPresence(true, BaseNow, station.StateVersion);
        station.StartCycle(Guid.NewGuid(), RecipeProductionSnapshot.Capture(recipe), new PalletCycleMaterial(recipe.Definition.FinishedMaterialId, recipe.Publication!.Dependencies.FinishedMaterial.Code, recipe.Publication!.Dependencies.FinishedMaterial.Name), "operator", BaseNow, station.StateVersion);
        productionRepo.Stations[station.Id] = station;

        var executor = new RecoveryResolveTaskCommandExecutor(
            recoveryRepo,
            inspectionRepo,
            productionRepo,
            versionClock,
            timeProvider,
            calibrations: CalibrationsFor(station.Id), runtimeOptions: PalletizerWorkAreaFixture.OptionsForBothAreas());

        var taskId = Guid.NewGuid();
        var barcode = "BOX-PICK-HELD";
        // 取料任务必须关联抓取位到位周期：恢复放料要据此核对输送线回写与通道复位。
        var cycle = ConveyorArrivalCycle.RecordDataReady(
            Guid.NewGuid(), "CONVEYOR-01", "Station3028.PickRequest", "3028", PalletRoute.Upper, Guid.NewGuid(),
            barcode, 12m, 11m, 400m, 300m, 250m, null, BaseNow);
        cycle.MarkPickRequestConsumed(BaseNow);
        inspectionRepo.ArrivalCycles[(cycle.StationPoint, cycle.CycleId)] = cycle;
        var pickTask = PickTask.Create(taskId, barcode, PalletRoute.Upper, "Robot1", 701,
            new SpatialPoint4D(1000m, 2000m, 850m, 0m), 2, BaseNow,
            new BoxDimensions(400m, 300m, 250m), "A101", cycle.StationPoint, cycle.CycleId);
        pickTask.MarkSubmitted(701, BaseNow);
        pickTask.MarkExecuting(BaseNow);
        pickTask.MarkUnknown("Power loss recovery", BaseNow);
        inspectionRepo.PickTasks[taskId] = pickTask;

        var barcodeLabel = CreateFlowAtStage(barcode, LinePassStage.Picking, BaseNow, station.CurrentCycle!.Recipe);
        inspectionRepo.Flows[barcode] = barcodeLabel;

        var recoveryCase = RecoveryCase.Open(
            Guid.NewGuid(), RecoveryTargetKind.PickTask, taskId.ToString("D"), barcode,
            RecoveryReason.RobotTaskUnknown, "Power cut", BaseNow);
        recoveryRepo.CreatedCases.Add(recoveryCase);

        // 操作员现场处置：确认机械手实际已成功抓取纸箱并悬停在空中
        var intent = new RecoveryResolveTaskIntent(recoveryCase.Id, nameof(RecoveryVerdict.ConfirmedHeldByRobot));
        var command = ProductionCommand.Create(
            Guid.NewGuid(), CommandTypes.RecoveryResolveTask,
            JsonSerializer.Serialize(intent, JsonOptions),
            "hash", "operator", "corr-02", "operator resolution", null, BaseNow);

        var result = await executor.ExecuteAsync(command, CancellationToken.None);

        // 【实证断言】
        // 1. 命令先分发抓取位通道准入，不得在恢复路径直接构造命令 15
        Assert.Equal(ProductionCommandStatus.Executing, result.FinalState);
        Assert.NotNull(result.SideEffectPlan);
        Assert.Equal("Conveyor.V1:Operation.PickChannelAdmission", result.SideEffectPlan.SideEffect.OperationKey);
        using (var admission = JsonDocument.Parse(result.SideEffectPlan.SideEffect.PayloadJson))
        {
            Assert.Equal(barcode, admission.RootElement.GetProperty("barcode").GetString());
            Assert.Equal(pickTask.Id, admission.RootElement.GetProperty("pickTaskId").GetGuid());
            Assert.Equal(cycle.CycleId, admission.RootElement.GetProperty("cycleId").GetGuid());
        }

        // 2. 原 PickTask 推进为 Done
        Assert.Equal(RobotTaskStatus.Done, pickTask.Status);

        // 3. BarcodeLabel 已进入 Placing 阶段
        Assert.Equal(LinePassStage.Placing, barcodeLabel.LineStage);

        // 4. 自动生成了新 PlaceTask 写入 inspectionRepo
        Assert.Single(inspectionRepo.PlaceTasks);
        var generatedPlaceTask = inspectionRepo.PlaceTasks.Values.First();
        Assert.Equal(barcode, generatedPlaceTask.Barcode);
        Assert.Equal(station.Id, generatedPlaceTask.PalletStationId);

        // 5. RecoveryCase 结案
        Assert.Equal(RecoveryCaseStatus.Resolved, recoveryCase.Status);
    }

    /// <summary>
    /// 【实证挑战 9】操作员对账处置：PlaceTask 确认放料已落垛到位（ConfirmedPlaced）
    /// 实证：PlaceTask 标记为 Done、PalletStation 记录码垛堆放、BarcodeLabel 结案为 Placed。
    /// </summary>
    [Fact]
    public async Task RecoveryExecution_EmpiricalChallenge_PlaceTask_ConfirmedPlaced_CommitsAndCompletes()
    {
        var recoveryRepo = new ChallengeMemoryRecoveryRepository();
        var inspectionRepo = new ChallengeMemoryInspectionRepository();
        var productionRepo = new ChallengeMemoryProductionRepository();
        var timeProvider = new ChallengeMutableTimeProvider(BaseNow);
        var versionClock = new ChallengeVersionClock();

        var recipe = CreateTestPublishedRecipe(Guid.NewGuid());
        var station = PalletStation.Create("A102", TestStationConfig("A102"), BaseNow);
        station.SetPalletPresence(true, BaseNow, station.StateVersion);
        station.StartCycle(Guid.NewGuid(), RecipeProductionSnapshot.Capture(recipe), new PalletCycleMaterial(recipe.Definition.FinishedMaterialId, recipe.Publication!.Dependencies.FinishedMaterial.Code, recipe.Publication!.Dependencies.FinishedMaterial.Name), "operator", BaseNow, station.StateVersion);
        productionRepo.Stations[station.Id] = station;

        var executor = new RecoveryResolveTaskCommandExecutor(
            recoveryRepo,
            inspectionRepo,
            productionRepo,
            versionClock,
            timeProvider);

        var placeTaskId = Guid.NewGuid();
        var barcode = "BOX-PLACE-DONE";
        // 寻找一个 Layer 2 的箱位（Robot 1 仅服务 Layer 2）
        var position = station.CurrentCycle!.Recipe.Positions.First(p => p.LayerNumber == 2);
        var placeTask = PlaceTask.Create(placeTaskId, barcode, PalletRoute.Upper, "Robot1", station.Id, PalletRouteDomain.Upper, position, BaseNow);
        placeTask.MarkSubmitted(801, BaseNow);
        placeTask.MarkExecuting(BaseNow);
        placeTask.MarkUnknown("Power loss while placing", BaseNow);
        inspectionRepo.PlaceTasks[placeTaskId] = placeTask;

        var barcodeLabel = CreateFlowAtStage(barcode, LinePassStage.Placing, BaseNow, station.CurrentCycle!.Recipe);
        inspectionRepo.Flows[barcode] = barcodeLabel;

        var recoveryCase = RecoveryCase.Open(
            Guid.NewGuid(), RecoveryTargetKind.PlaceTask, placeTaskId.ToString("D"), barcode,
            RecoveryReason.RobotTaskUnknown, "Power cut", BaseNow);
        recoveryRepo.CreatedCases.Add(recoveryCase);

        var duplicate = RecoveryCase.Open(Guid.NewGuid(), RecoveryTargetKind.BarcodeLabel, barcode, barcode,
            RecoveryReason.HeldByRobotStalled, "历史重复案例", BaseNow);
        recoveryRepo.CreatedCases.Add(duplicate);
        // 操作员现场处置：确认已平稳放置在托盘上
        var intent = new RecoveryResolveTaskIntent(
            recoveryCase.Id,
            nameof(RecoveryVerdict.ConfirmedPlaced),
            PalletStationId: station.Id,
            GlobalSequence: position.GlobalSequence);

        var command = ProductionCommand.Create(
            Guid.NewGuid(), CommandTypes.RecoveryResolveTask,
            JsonSerializer.Serialize(intent, JsonOptions),
            "hash", "operator", "corr-03", "operator resolution", null, BaseNow);

        var result = await executor.ExecuteAsync(command, CancellationToken.None);

        // 【实证断言】
        // 1. 命令完成
        Assert.Equal(ProductionCommandStatus.Completed, result.FinalState);

        // 2. PlaceTask 标记为 Done
        Assert.Equal(RobotTaskStatus.Done, placeTask.Status);

        // 3. 工位记录了堆码放置
        Assert.Single(station.CurrentCycle!.Placements);
        Assert.Equal(position.GlobalSequence, station.CurrentCycle.Placements[0].GlobalSequence);

        // 4. BarcodeLabel 结案为 Placed
        Assert.Equal(LinePassStage.Placed, barcodeLabel.LineStage);
        Assert.Equal(RecoveryCaseStatus.Cancelled, duplicate.Status);

        // 5. RecoveryCase 结案
        Assert.Equal(RecoveryCaseStatus.Resolved, recoveryCase.Status);
    }

    /// <summary>
    /// 人工确认已放料必须与正常完成使用同一周期校验：
    /// 同一工位换上同成品的新托盘后，补交旧任务不得把旧箱记到新周期上。
    /// </summary>
    [Fact]
    public async Task RecoveryExecution_PlaceTask_ConfirmedPlaced_RejectsPalletCycleChange()
    {
        var recoveryRepo = new ChallengeMemoryRecoveryRepository();
        var inspectionRepo = new ChallengeMemoryInspectionRepository();
        var productionRepo = new ChallengeMemoryProductionRepository();
        var timeProvider = new ChallengeMutableTimeProvider(BaseNow);
        var versionClock = new ChallengeVersionClock();

        var recipe = CreateTestPublishedRecipe(Guid.NewGuid());
        var station = PalletStation.Create("A102", TestStationConfig("A102"), BaseNow);
        station.SetPalletPresence(true, BaseNow, station.StateVersion);
        station.StartCycle(Guid.NewGuid(), RecipeProductionSnapshot.Capture(recipe), new PalletCycleMaterial(recipe.Definition.FinishedMaterialId, recipe.Publication!.Dependencies.FinishedMaterial.Code, recipe.Publication!.Dependencies.FinishedMaterial.Name), "operator", BaseNow, station.StateVersion);
        productionRepo.Stations[station.Id] = station;

        var executor = new RecoveryResolveTaskCommandExecutor(
            recoveryRepo, inspectionRepo, productionRepo, versionClock, timeProvider);

        var placeTaskId = Guid.NewGuid();
        var barcode = "BOX-PLACE-SWAPPED";
        var position = station.CurrentCycle!.Recipe.Positions.First(p => p.LayerNumber == 2);
        var boundCycleId = station.CurrentCycle.Id;
        var placeTask = PlaceTask.Create(
            placeTaskId, barcode, PalletRoute.Upper, "Robot1", station.Id, PalletRouteDomain.Upper,
            position, SpatialPoint4D.Zero, SpatialPoint4D.Zero, 1, BaseNow,
            palletCode: station.Id, totalLayers: 3, totalBoxes: 6, palletCycleId: boundCycleId);
        placeTask.MarkSubmitted(802, BaseNow);
        placeTask.MarkExecuting(BaseNow);
        placeTask.MarkUnknown("Power loss while placing", BaseNow);
        inspectionRepo.PlaceTasks[placeTaskId] = placeTask;

        var barcodeLabel = CreateFlowAtStage(barcode, LinePassStage.Placing, BaseNow, station.CurrentCycle!.Recipe);
        inspectionRepo.Flows[barcode] = barcodeLabel;

        // 现场已换托：同一工位换上同成品的新周期（按仓库重载后的新实例模拟）。
        var swapped = PalletStation.Create("A102", TestStationConfig("A102"), BaseNow);
        swapped.SetPalletPresence(true, BaseNow, swapped.StateVersion);
        swapped.StartCycle(Guid.NewGuid(), RecipeProductionSnapshot.Capture(recipe), new PalletCycleMaterial(recipe.Definition.FinishedMaterialId, recipe.Publication!.Dependencies.FinishedMaterial.Code, recipe.Publication!.Dependencies.FinishedMaterial.Name), "operator", BaseNow, swapped.StateVersion);
        productionRepo.Stations[station.Id] = swapped;

        var recoveryCase = RecoveryCase.Open(
            Guid.NewGuid(), RecoveryTargetKind.PlaceTask, placeTaskId.ToString("D"), barcode,
            RecoveryReason.RobotTaskUnknown, "Pallet swapped", BaseNow);
        recoveryRepo.CreatedCases.Add(recoveryCase);

        var intent = new RecoveryResolveTaskIntent(
            recoveryCase.Id,
            nameof(RecoveryVerdict.ConfirmedPlaced),
            PalletStationId: station.Id,
            GlobalSequence: position.GlobalSequence);
        var command = ProductionCommand.Create(
            Guid.NewGuid(), CommandTypes.RecoveryResolveTask,
            JsonSerializer.Serialize(intent, JsonOptions),
            "hash", "operator", "corr-swap", "operator resolution", null, BaseNow);

        var result = await executor.ExecuteAsync(command, CancellationToken.None);

        // 周期不符必须拒绝补交，且不改写工位箱位与流程状态。
        Assert.NotEqual(ProductionCommandStatus.Completed, result.FinalState);
        Assert.Equal("RecoveryPalletCycleMismatch", result.FailureCode);
        Assert.Empty(station.CurrentCycle!.Placements);
        Assert.Equal(LinePassStage.Placing, barcodeLabel.LineStage);
    }

    /// <summary>
    /// 【实证挑战 10】恶意/非法处置裁决的 Fail-Closed 安全拦截：
    /// 实证：若操作员对 PickTask 给出了 ConfirmedPlaced，或对 PlaceTask 给出了 ConfirmedStillAtPickStation，
    /// 执行器必须以 RecoveryVerdictMismatch 严厉拒绝，RecoveryCase 必须严格保持为 Open，禁止脏写！
    /// </summary>
    [Fact]
    public async Task RecoveryExecution_EmpiricalChallenge_IllegalVerdicts_FailClosed_PreservesOpenCaseAndEntities()
    {
        var recoveryRepo = new ChallengeMemoryRecoveryRepository();
        var inspectionRepo = new ChallengeMemoryInspectionRepository();
        var productionRepo = new ChallengeMemoryProductionRepository();
        var timeProvider = new ChallengeMutableTimeProvider(BaseNow);
        var versionClock = new ChallengeVersionClock();

        var executor = new RecoveryResolveTaskCommandExecutor(
            recoveryRepo,
            inspectionRepo,
            productionRepo,
            versionClock,
            timeProvider);

        // 准备一个 PickTask
        var pickId = Guid.NewGuid();
        var pickTask = PickTask.Create(pickId, "BOX-ILLEGAL-01", PalletRoute.Upper, "Robot1", 901, BaseNow);
        pickTask.MarkSubmitted(901, BaseNow);
        pickTask.MarkExecuting(BaseNow);
        pickTask.MarkUnknown("Power cut", BaseNow);
        inspectionRepo.PickTasks[pickId] = pickTask;

        var pickFlow = CreateFlowAtStage("BOX-ILLEGAL-01", LinePassStage.Picking, BaseNow);
        inspectionRepo.Flows["BOX-ILLEGAL-01"] = pickFlow;

        var pickCase = RecoveryCase.Open(
            Guid.NewGuid(), RecoveryTargetKind.PickTask, pickId.ToString("D"), "BOX-ILLEGAL-01",
            RecoveryReason.RobotTaskUnknown, "Power cut", BaseNow);
        recoveryRepo.CreatedCases.Add(pickCase);

        // 尝试对 PickTask 提交非法的 ConfirmedPlaced 裁决
        var illegalIntent = new RecoveryResolveTaskIntent(pickCase.Id, nameof(RecoveryVerdict.ConfirmedPlaced));
        var command = ProductionCommand.Create(
            Guid.NewGuid(), CommandTypes.RecoveryResolveTask,
            JsonSerializer.Serialize(illegalIntent, JsonOptions),
            "hash", "operator", "corr-err", "illegal resolution", null, BaseNow);

        var result = await executor.ExecuteAsync(command, CancellationToken.None);

        // 【实证断言】
        // 1. 执行器返回 Failed 且错误码为 RecoveryVerdictMismatch
        Assert.Equal(ProductionCommandStatus.Failed, result.FinalState);
        Assert.Equal("RecoveryVerdictMismatch", result.FailureCode);

        // 2. RecoveryCase 状态严格保持为 Open（绝不被非法关闭）
        Assert.Equal(RecoveryCaseStatus.Open, pickCase.Status);
        Assert.Null(pickCase.ResolvedAt);

        // 3. 实体状态未发生任何篡改
        Assert.Equal(RobotTaskStatus.Unknown, pickTask.Status);
        Assert.Equal(LinePassStage.Picking, pickFlow.LineStage);
    }

    #endregion

    #region Finding 1 Dedicated Tests: BarcodeLabel in Picking Stage Recovery & Anti-Deadlock

    /// <summary>
    /// 【Finding 1 专属测试 1】BarcodeLabel 独立建案处置：在 Picking 阶段确认仍在抓取点（ConfirmedStillAtPickStation）
    /// 验证目标：
    /// 1. ResolveBoxFlowAsync 允许对处于 Picking 阶段的 BarcodeLabel 进行处置，不再抛出 RecoveryVerdictMismatch 异常；
    /// 2. BarcodeLabel 安全回滚至 Routed 阶段（调用 ReturnToRouted），保持可重新被调度抓取；
    /// 3. RecoveryCase 成功流转为 Resolved 终态，记录操作员裁决与审计时间；
    /// 4. 命令执行返回 Completed 状态，消除案例死锁。
    /// </summary>
    [Fact]
    public async Task RecoveryExecution_BoxFlow_InPickingStage_ConfirmedStillAtPickStation_RollsBackToRouted_AndResolvesCase()
    {
        // Arrange: 准备测试基础设施
        var recoveryRepo = new ChallengeMemoryRecoveryRepository();
        var inspectionRepo = new ChallengeMemoryInspectionRepository();
        var productionRepo = new ChallengeMemoryProductionRepository();
        var timeProvider = new ChallengeMutableTimeProvider(BaseNow);
        var versionClock = new ChallengeVersionClock();

        var executor = new RecoveryResolveTaskCommandExecutor(
            recoveryRepo,
            inspectionRepo,
            productionRepo,
            versionClock,
            timeProvider);

        var barcode = "BOX-FLOW-PICKING-ROLLBACK";
        // 创建处于 Picking 阶段的 BarcodeLabel（断电残留场景）
        var barcodeLabel = CreateFlowAtStage(barcode, LinePassStage.Picking, BaseNow);
        inspectionRepo.Flows[barcode] = barcodeLabel;

        // 针对 BarcodeLabel 建立处于 Open 状态的 RecoveryCase
        var caseId = Guid.NewGuid();
        var recoveryCase = RecoveryCase.Open(
            caseId,
            RecoveryTargetKind.BarcodeLabel,
            barcode,
            barcode,
            RecoveryReason.HeldByRobotStalled,
            "BarcodeLabel is Picking without an active pick task outcome; operator reconciliation is required.",
            BaseNow);
        recoveryRepo.CreatedCases.Add(recoveryCase);

        // Act: 操作员现场核实箱体仍留在抓取位输送线上，在 HMI 提交 ConfirmedStillAtPickStation 裁决
        var intent = new RecoveryResolveTaskIntent(caseId, nameof(RecoveryVerdict.ConfirmedStillAtPickStation));
        var command = ProductionCommand.Create(
            Guid.NewGuid(),
            CommandTypes.RecoveryResolveTask,
            JsonSerializer.Serialize(intent, JsonOptions),
            "hash-boxflow-01",
            "operator-alice",
            "corr-boxflow-01",
            "operator confirmed still at pick station",
            null,
            BaseNow);

        var result = await executor.ExecuteAsync(command, CancellationToken.None);

        // Assert: 实证校验
        // 1. 命令执行成功，未发生任何未捕获异常或失败阻断
        Assert.Equal(ProductionCommandStatus.Completed, result.FinalState);

        // 2. BarcodeLabel 阶段由 Picking 成功回退至 Routed 阶段
        Assert.Equal(LinePassStage.Routed, barcodeLabel.LineStage);
        Assert.True(barcodeLabel.Version > 1, "BarcodeLabel 实体版本号必须递增");

        // 3. RecoveryCase 成功结案（Resolved），不残留死锁
        Assert.Equal(RecoveryCaseStatus.Resolved, recoveryCase.Status);
        Assert.Equal(RecoveryVerdict.ConfirmedStillAtPickStation, recoveryCase.Verdict);
        Assert.Equal("operator-alice", recoveryCase.ResolvedBy);
        Assert.NotNull(recoveryCase.ResolvedAt);
    }

    /// <summary>
    /// 【Finding 1 专属测试 2】BarcodeLabel 独立建案处置：在 Picking 阶段确认已被机械手持箱（ConfirmedHeldByRobot）
    /// 验证目标：
    /// 1. ResolveBoxFlowAsync 正确接纳处于 Picking 阶段的 BarcodeLabel；
    /// 2. BarcodeLabel 原子流转为 HeldByRobot 并进一步重规划流转为 Placing；
    /// 3. 系统自动计算托盘目标坐标并生成对应的 PlaceTask 与 WritePlaceTask 副作用指令；
    /// 4. RecoveryCase 成功结案，系统恢复就绪并向 PLC 派发放料任务。
    /// </summary>
    [Fact]
    public async Task RecoveryExecution_BoxFlow_InPickingStage_ConfirmedHeldByRobot_AdvancesToPlacing_ReplansPlaceTask_AndResolvesCase()
    {
        // Arrange: 准备包含活跃托盘工位与配方批次的环境
        var recoveryRepo = new ChallengeMemoryRecoveryRepository();
        var inspectionRepo = new ChallengeMemoryInspectionRepository();
        var productionRepo = new ChallengeMemoryProductionRepository();
        var timeProvider = new ChallengeMutableTimeProvider(BaseNow);
        var versionClock = new ChallengeVersionClock();

        var recipe = CreateTestPublishedRecipe(Guid.NewGuid());

        var station = PalletStation.Create("A101", TestStationConfig("A101"), BaseNow);
        station.SetPalletPresence(true, BaseNow, station.StateVersion);
        station.StartCycle(Guid.NewGuid(), RecipeProductionSnapshot.Capture(recipe), new PalletCycleMaterial(recipe.Definition.FinishedMaterialId, recipe.Publication!.Dependencies.FinishedMaterial.Code, recipe.Publication!.Dependencies.FinishedMaterial.Name), "operator-bob", BaseNow, station.StateVersion);
        productionRepo.Stations[station.Id] = station;

        var executor = new RecoveryResolveTaskCommandExecutor(
            recoveryRepo,
            inspectionRepo,
            productionRepo,
            versionClock,
            timeProvider,
            calibrations: CalibrationsFor(station.Id), runtimeOptions: PalletizerWorkAreaFixture.OptionsForBothAreas());

        var barcode = "BOX-FLOW-PICKING-HELD";
        // 创建处于 Picking 阶段且绑定了配方快照的 BarcodeLabel
        var recipeSnapshot = RecipeProductionSnapshot.Capture(recipe);
        var barcodeLabel = CreateFlowAtStage(barcode, LinePassStage.Picking, BaseNow, recipeSnapshot);
        inspectionRepo.Flows[barcode] = barcodeLabel;
        // 恢复放料必须能关联已完成的取料任务与抓取位到位周期。
        var arrivalCycle = ConveyorArrivalCycle.RecordDataReady(
            Guid.NewGuid(), "CONVEYOR-01", "Station3028.PickRequest", "3028", PalletRoute.Upper, Guid.NewGuid(),
            barcode, 12m, 11m, 400m, 300m, 250m, null, BaseNow);
        arrivalCycle.MarkPickRequestConsumed(BaseNow);
        inspectionRepo.ArrivalCycles[(arrivalCycle.StationPoint, arrivalCycle.CycleId)] = arrivalCycle;
        var provenPick = PickTask.Create(Guid.NewGuid(), barcode, PalletRoute.Upper, "Robot1", 1,
            new SpatialPoint4D(1000m, 2000m, 850m, 0m), 2, BaseNow,
            new BoxDimensions(400m, 300m, 250m), station.Id, arrivalCycle.StationPoint, arrivalCycle.CycleId);
        provenPick.MarkSubmitted(1, BaseNow);
        provenPick.MarkExecuting(BaseNow);
        provenPick.MarkUnknown("power loss", BaseNow);
        provenPick.MarkDone(BaseNow);
        inspectionRepo.PickTasks[provenPick.Id] = provenPick;

        var caseId = Guid.NewGuid();
        var recoveryCase = RecoveryCase.Open(
            caseId,
            RecoveryTargetKind.BarcodeLabel,
            barcode,
            barcode,
            RecoveryReason.HeldByRobotStalled,
            "BarcodeLabel is Picking during system restart; operator reconciliation is required.",
            BaseNow);
        recoveryRepo.CreatedCases.Add(recoveryCase);

        // Act: 操作员现场核实机械手吸盘已牢固吸住箱体，在 HMI 提交 ConfirmedHeldByRobot 裁决
        var intent = new RecoveryResolveTaskIntent(caseId, nameof(RecoveryVerdict.ConfirmedHeldByRobot));
        var command = ProductionCommand.Create(
            Guid.NewGuid(),
            CommandTypes.RecoveryResolveTask,
            JsonSerializer.Serialize(intent, JsonOptions),
            "hash-boxflow-02",
            "operator-bob",
            "corr-boxflow-02",
            "operator confirmed held by robot",
            null,
            BaseNow);

        var result = await executor.ExecuteAsync(command, CancellationToken.None);

        // Assert: 实证校验
        // 1. 命令先产出抓取位通道准入，命令 15 由准入成功后的标准续派路径下发
        Assert.Equal(ProductionCommandStatus.Executing, result.FinalState);
        Assert.NotNull(result.SideEffectPlan);
        Assert.Equal("Conveyor.V1:Operation.PickChannelAdmission", result.SideEffectPlan.SideEffect.OperationKey);
        using (var admission = JsonDocument.Parse(result.SideEffectPlan.SideEffect.PayloadJson))
        {
            Assert.Equal(barcode, admission.RootElement.GetProperty("barcode").GetString());
            Assert.Equal(provenPick.Id, admission.RootElement.GetProperty("pickTaskId").GetGuid());
        }

        // 2. BarcodeLabel 阶段成功从 Picking 跃迁为 Placing
        Assert.Equal(LinePassStage.Placing, barcodeLabel.LineStage);

        // 3. 仓储中成功创建了对应的新 PlaceTask
        Assert.Single(inspectionRepo.PlaceTasks);
        var placeTask = inspectionRepo.PlaceTasks.Values.First();
        Assert.Equal(barcode, placeTask.Barcode);
        Assert.Equal("A101", placeTask.PalletStationId);
        Assert.Equal(RobotTaskStatus.Planned, placeTask.Status);

        // 4. RecoveryCase 成功结案
        Assert.Equal(RecoveryCaseStatus.Resolved, recoveryCase.Status);
        Assert.Equal(RecoveryVerdict.ConfirmedHeldByRobot, recoveryCase.Verdict);
    }

    /// <summary>
    /// 【Finding 1 专属测试 3】开机自愈扫描：Picking 阶段 BarcodeLabel 与关联 PickTask 的防重复建案与协调对账
    /// 验证目标：
    /// 1. StartupReconcileWorker 扫描时，若断电前存在处于 Executing/Submitted 的 PickTask 及对应的 Picking BarcodeLabel；
    /// 2. 步骤 1 将 PickTask 重置为 Unknown，步骤 2 为 PickTask 建案；
    /// 3. 步骤 3 扫描停滞 BarcodeLabel 时，识别到其已有处于 Unknown 的 PickTask 正在建案，避免对 BarcodeLabel 产生重复建案；
    /// 4. 操作员处置 PickTask 案例后，PickTask 结案且 BarcodeLabel 自愈恢复，全局无孤儿残留案例。
    /// </summary>
    [Fact]
    public async Task StartupReconcile_PickingBoxFlow_WithActivePickTask_SuppressesDuplicateCase_AndResolvesViaPickTask()
    {
        // Arrange: 模拟开机断电现场：1 个 Executing PickTask 与对应的 Picking BarcodeLabel
        var recoveryRepo = new ChallengeMemoryRecoveryRepository();
        var inspectionRepo = new ChallengeMemoryInspectionRepository();
        var productionRepo = new ChallengeMemoryProductionRepository();
        var timeProvider = new ChallengeMutableTimeProvider(BaseNow);
        var versionClock = new ChallengeVersionClock();

        var taskId = Guid.NewGuid();
        var barcode = "BOX-PICK-CONCURRENT-01";
        var pickTask = PickTask.Create(taskId, barcode, PalletRoute.Upper, "ROBOT-1", 801, BaseNow);
        pickTask.MarkSubmitted(801, BaseNow);
        pickTask.MarkExecuting(BaseNow);
        recoveryRepo.ActivePickTasks.Add(pickTask);
        inspectionRepo.PickTasks[taskId] = pickTask;

        var barcodeLabel = CreateFlowAtStage(barcode, LinePassStage.Picking, BaseNow);
        inspectionRepo.Flows[barcode] = barcodeLabel;
        // 让 RecoveryRepo 的 ReadStalledBarcodeLabelsAsync 返回该流转箱流
        recoveryRepo.StalledBoxFlows.Add(barcodeLabel);

        var services = new ServiceCollection();
        services.AddSingleton<IRecoveryRepository>(recoveryRepo);
        services.AddSingleton<IInspectionRepository>(inspectionRepo);
        var provider = services.BuildServiceProvider();

        var worker = new StartupReconcileWorker(provider, NullLogger<StartupReconcileWorker>.Instance);

        // Act 1: 执行开机自愈扫描
        await worker.RunSweepAsync(CancellationToken.None);

        // Assert 1:
        // a. PickTask 状态转为 Unknown
        Assert.Equal(RobotTaskStatus.Unknown, pickTask.Status);

        // b. 验证防重复建案：系统仅针对 PickTask 建立了 1 个 Open 案例，未产生多余的 BarcodeLabel 案例
        var openCases = recoveryRepo.CreatedCases.Where(c => c.Status == RecoveryCaseStatus.Open).ToList();
        Assert.Single(openCases);
        Assert.Equal(RecoveryTargetKind.PickTask, openCases[0].TargetKind);
        Assert.Equal(taskId.ToString("D"), openCases[0].TargetId);

        // Act 2: 操作员处置该 PickTask 案例（确认仍在抓取点）
        var executor = new RecoveryResolveTaskCommandExecutor(
            recoveryRepo,
            inspectionRepo,
            productionRepo,
            versionClock,
            timeProvider);

        var intent = new RecoveryResolveTaskIntent(openCases[0].Id, nameof(RecoveryVerdict.ConfirmedStillAtPickStation));
        var command = ProductionCommand.Create(
            Guid.NewGuid(),
            CommandTypes.RecoveryResolveTask,
            JsonSerializer.Serialize(intent, JsonOptions),
            "hash-pick-coord",
            "operator-lead",
            "corr-pick-coord",
            "resolved coordinated pick task",
            null,
            BaseNow);

        var cmdResult = await executor.ExecuteAsync(command, CancellationToken.None);

        // Assert 2:
        // a. 命令执行成功
        Assert.Equal(ProductionCommandStatus.Completed, cmdResult.FinalState);
        // b. PickTask 结案为 Failed 出清
        Assert.Equal(RobotTaskStatus.Failed, pickTask.Status);
        // c. BarcodeLabel 自愈回滚至 Routed
        Assert.Equal(LinePassStage.Routed, barcodeLabel.LineStage);
        // d. 全局 Open 案例归零，无死锁孤儿案例残留
        Assert.DoesNotContain(recoveryRepo.CreatedCases, c => c.Status == RecoveryCaseStatus.Open);
    }

    /// <summary>
    /// 【Finding 1 专属测试 4】防御性边界防护：对 Picking 阶段的 BarcodeLabel 提交非法裁决（ConfirmedPlaced）被严格拦截
    /// 验证目标：
    /// 1. 处于 Picking 阶段的箱体物理上绝不可能已码放在托盘上；
    /// 2. 提交 ConfirmedPlaced 时，执行器必须 Fail-Closed 返回失败（RecoveryVerdictMismatch）；
    /// 3. RecoveryCase 必须严格保持 Open 状态，实体状态绝不受破坏。
    /// </summary>
    [Fact]
    public async Task RecoveryExecution_BoxFlow_IllegalVerdict_ConfirmedPlaced_FailsClosed_PreservesCaseOpen()
    {
        // Arrange:
        var recoveryRepo = new ChallengeMemoryRecoveryRepository();
        var inspectionRepo = new ChallengeMemoryInspectionRepository();
        var productionRepo = new ChallengeMemoryProductionRepository();
        var timeProvider = new ChallengeMutableTimeProvider(BaseNow);
        var versionClock = new ChallengeVersionClock();

        var executor = new RecoveryResolveTaskCommandExecutor(
            recoveryRepo,
            inspectionRepo,
            productionRepo,
            versionClock,
            timeProvider);

        var barcode = "BOX-FLOW-ILLEGAL-PLACED";
        var barcodeLabel = CreateFlowAtStage(barcode, LinePassStage.Picking, BaseNow);
        inspectionRepo.Flows[barcode] = barcodeLabel;

        var caseId = Guid.NewGuid();
        var recoveryCase = RecoveryCase.Open(
            caseId,
            RecoveryTargetKind.BarcodeLabel,
            barcode,
            barcode,
            RecoveryReason.HeldByRobotStalled,
            "BarcodeLabel Picking stalled",
            BaseNow);
        recoveryRepo.CreatedCases.Add(recoveryCase);

        // Act: 恶意或错误提交 ConfirmedPlaced
        var intent = new RecoveryResolveTaskIntent(caseId, nameof(RecoveryVerdict.ConfirmedPlaced));
        var command = ProductionCommand.Create(
            Guid.NewGuid(),
            CommandTypes.RecoveryResolveTask,
            JsonSerializer.Serialize(intent, JsonOptions),
            "hash-boxflow-illegal",
            "bad-actor",
            "corr-illegal",
            "illegal verdict",
            null,
            BaseNow);

        var result = await executor.ExecuteAsync(command, CancellationToken.None);

        // Assert: Fail-Closed 安全拦截
        Assert.Equal(ProductionCommandStatus.Failed, result.FinalState);
        Assert.Equal("RecoveryVerdictMismatch", result.FailureCode);

        // 案例必须保持 Open，绝不被误关
        Assert.Equal(RecoveryCaseStatus.Open, recoveryCase.Status);
        Assert.Null(recoveryCase.ResolvedAt);

        // BarcodeLabel 阶段未被篡改
        Assert.Equal(LinePassStage.Picking, barcodeLabel.LineStage);
    }

    #endregion

    #region Finding 2 & Finding 3 Dedicated Tests: PingAsync Probe Cooldown Advance & Fast-Fail

    /// <summary>
    /// 【Finding 2 专属核心测试 1】PingAsync 探测超时必须推进冷却时间，确保后续轮询在 0ms 快速失败（Sub-millisecond Fast Fail）
    /// 验证目标：
    /// 1. 连续失败进入 Open 态（初始冷却 30s）；
    /// 2. 时间推进 35s 超过冷却窗口后调用 PingAsync 试探，此时 MES 依然超时失败；
    /// 3. 实证检验：PingAsync 探测失败后必须将 circuitOpenUntil 推进到未来（应用指数退避或重置冷却）；
    /// 4. 时间仅推进 2s（模拟 HMI 下一轮健康轮询）：再次调用 PingAsync 必须命中快速失败，
    ///    网络调用次数严格保持不增，且实测耗时 < 15ms（名义 0ms），绝不承受 2000ms 网络硬超时！
    /// </summary>
    [Fact]
    public async Task Challenge_PingAsync_ProbeTimeout_AdvancesCooldown_SubsequentPingFailsFastIn0ms()
    {
        int networkCallCount = 0;
        var handler = new ChallengeMockHttpMessageHandler(req =>
        {
            Interlocked.Increment(ref networkCallCount);
            // 模拟远端网络无响应引发 TaskCanceledException 硬超时
            throw new TaskCanceledException("Simulated Ping socket timeout");
        });

        var httpClient = new HttpClient(handler) { BaseAddress = new Uri("http://mes.factory.local") };
        var alarmStore = new InMemoryAlarmStore();
        var configReader = new ChallengeSystemConfigReader();
        configReader.Set("Mes.Integration.Enabled", "true");
        configReader.Set("Mes.Integration.BaseUrl", "http://mes.factory.local");
        configReader.Set("Mes.Integration.TimeoutMs", "100");

        var timeProvider = new ChallengeMutableTimeProvider(BaseNow);
        var client = new MesIntegrationClient(
            configReader,
            NullLogger<MesIntegrationClient>.Instance,
            httpClient,
            alarmStore,
            new ChallengeVersionClock(),
            timeProvider);

        // 1. 连续 3 次业务请求失败，触发断路器进入 Open 态
        for (int i = 0; i < 3; i++)
        {
            await client.ResolveBarcodeAsync($"BOX-FAIL-{i}");
        }
        Assert.Equal(3, networkCallCount);
        Assert.Equal(CircuitBreakerState.Open, client.State);
        var initialOpenUntil = client.CircuitOpenUntil;
        Assert.True(initialOpenUntil > timeProvider.GetUtcNow());

        // 2. 模拟时间流逝 35s，跨过初始 30s 冷却窗口
        timeProvider.Advance(TimeSpan.FromSeconds(35));
        Assert.True(timeProvider.GetUtcNow() >= initialOpenUntil, "必须已跨过初始冷却时间");

        // 3. 执行健康探测 PingAsync（MES 依然宕机，抛出超时）
        var probeResult = await client.PingAsync();
        Assert.False(probeResult);
        Assert.Equal(4, networkCallCount); // 发生了第 4 次底层探测请求

        // 【核心断言 1】：实证冷却时间 circuitOpenUntil 必须被成功推进到未来！
        var advancedOpenUntil = client.CircuitOpenUntil;
        Assert.True(advancedOpenUntil > timeProvider.GetUtcNow(),
            $"Ping 探测失败后未推进冷却时间！当前时间: {timeProvider.GetUtcNow():O}, circuitOpenUntil: {advancedOpenUntil:O}");

        // 4. 模拟经过 2 秒（HMI 周期性 2s 轮询下一次触发）
        timeProvider.Advance(TimeSpan.FromSeconds(2));
        Assert.True(timeProvider.GetUtcNow() < advancedOpenUntil, "2秒后依然处于新的冷却退避窗口内");

        // 5. 对抗测定下一次 PingAsync：必须严格 0ms 快速失败
        var stopwatch = Stopwatch.StartNew();
        var subsequentPingResult = await client.PingAsync();
        stopwatch.Stop();

        // 【核心断言 2】：快速失败实证
        Assert.False(subsequentPingResult);
        // a. 底层网络调用次数严格保持为 4，未发生任何新网络 I/O！彻底杜绝了 2000ms 硬超时阻塞
        Assert.Equal(4, networkCallCount);
        // b. 耗时必须在亚毫秒/极短时间内（< 15ms，名义 0ms 快速失败）
        Assert.True(stopwatch.ElapsedMilliseconds < 15,
            $"预期 0ms 快速失败（< 15ms），实际耗时 {stopwatch.ElapsedMilliseconds}ms，网络保护击穿！");
    }

    /// <summary>
    /// 【Finding 2 专属测试 2】PingAsync 探测遇到 HTTP 503/500 服务端故障同样必须推进冷却退避
    /// 验证目标：
    /// 1. 探测未发生异常但返回 HTTP 503 Service Unavailable；
    /// 2. 系统识别探测失败，并将冷却时间按指数退避推进；
    /// 3. 随后的快速轮询被断路器快速拦截。
    /// </summary>
    [Fact]
    public async Task Challenge_PingAsync_ProbeReturnsHttp503_AdvancesCooldown_AndBacksOff()
    {
        int networkCallCount = 0;
        var handler = new ChallengeMockHttpMessageHandler(req =>
        {
            Interlocked.Increment(ref networkCallCount);
            return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
        });

        var httpClient = new HttpClient(handler) { BaseAddress = new Uri("http://mes.factory.local") };
        var alarmStore = new InMemoryAlarmStore();
        var configReader = new ChallengeSystemConfigReader();
        configReader.Set("Mes.Integration.Enabled", "true");
        configReader.Set("Mes.Integration.BaseUrl", "http://mes.factory.local");

        var timeProvider = new ChallengeMutableTimeProvider(BaseNow);
        var client = new MesIntegrationClient(
            configReader,
            NullLogger<MesIntegrationClient>.Instance,
            httpClient,
            alarmStore,
            new ChallengeVersionClock(),
            timeProvider);

        // 触发熔断
        for (int i = 0; i < 3; i++)
        {
            await client.ResolveBarcodeAsync($"BOX-503-{i}");
        }
        Assert.Equal(CircuitBreakerState.Open, client.State);

        // 冷却到期（35s）
        timeProvider.Advance(TimeSpan.FromSeconds(35));

        // 探测返回 503
        var ping1 = await client.PingAsync();
        Assert.False(ping1);
        Assert.Equal(4, networkCallCount);

        // 验证冷却时间已被推后
        var newOpenUntil = client.CircuitOpenUntil;
        Assert.True(newOpenUntil > timeProvider.GetUtcNow());

        // 推进 5s 后再 Ping：必须快速失败，不发起网络请求
        timeProvider.Advance(TimeSpan.FromSeconds(5));
        var ping2 = await client.PingAsync();
        Assert.False(ping2);
        Assert.Equal(4, networkCallCount); // 网络请求计数依然为 4
    }

    /// <summary>
    /// 【Finding 2 专属测试 3】经历多次退避推进后，远端 MES 恢复健康（200 OK），PingAsync 成功自愈闭合断路器并复位告警
    /// 验证目标：
    /// 1. 探测多次失败导致退避时长阶梯增长（30s -> 60s -> 120s）；
    /// 2. 最终在新的冷却到期时服务恢复健康；
    /// 3. PingAsync 返回 true 并将断路器自愈闭合为 Closed 态；
    /// 4. 本地 Warning 级 MES-COMM-DEGRADED 告警被自动复位为 Reset。
    /// </summary>
    [Fact]
    public async Task Challenge_PingAsync_SubsequentSuccessfulProbe_AfterMultipleCooldownAdvances_HealsCircuitToClosed()
    {
        bool mesRestored = false;
        var handler = new ChallengeMockHttpMessageHandler(req =>
        {
            if (!mesRestored)
            {
                return new HttpResponseMessage(HttpStatusCode.BadGateway);
            }
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"status\":\"UP\"}", System.Text.Encoding.UTF8, "application/json")
            };
        });

        var httpClient = new HttpClient(handler) { BaseAddress = new Uri("http://mes.factory.local") };
        var alarmStore = new InMemoryAlarmStore();
        var configReader = new ChallengeSystemConfigReader();
        configReader.Set("Mes.Integration.Enabled", "true");
        configReader.Set("Mes.Integration.BaseUrl", "http://mes.factory.local");

        var timeProvider = new ChallengeMutableTimeProvider(BaseNow);
        var client = new MesIntegrationClient(
            configReader,
            NullLogger<MesIntegrationClient>.Instance,
            httpClient,
            alarmStore,
            new ChallengeVersionClock(),
            timeProvider);

        // 触发熔断
        for (int i = 0; i < 3; i++)
        {
            await client.ResolveBarcodeAsync($"BOX-RECOVER-{i}");
        }
        Assert.Equal(CircuitBreakerState.Open, client.State);

        // 第 1 次冷却到期探测失败（35s） -> 推进退避至 60s
        timeProvider.Advance(TimeSpan.FromSeconds(35));
        var p1 = await client.PingAsync();
        Assert.False(p1);
        Assert.True(client.CircuitOpenUntil > timeProvider.GetUtcNow());

        // 模拟跨过更长的退避期（例如推进 70s），MES 服务已正式重启并上线
        timeProvider.Advance(TimeSpan.FromSeconds(70));
        mesRestored = true;

        // 第 2 次探测成功
        var p2 = await client.PingAsync();
        Assert.True(p2);

        // 实证：断路器完全闭合并清空失败计数
        Assert.Equal(CircuitBreakerState.Closed, client.State);
        Assert.Equal(0, client.ConsecutiveFailures);

        // 实证：本地降级 Warning 告警被自动复位
        var alarm = await alarmStore.FindAsync(MesIntegrationClient.MesDegradedAlarmId, CancellationToken.None);
        Assert.NotNull(alarm);
        Assert.Equal(AlarmStates.Reset, alarm.State);
    }

    /// <summary>
    /// 【Finding 3 专属测试】半开（HalfOpen）单飞试探在收到 HTTP 404/400 业务响应时正确收敛断路器闭合
    /// 验证目标：
    /// 1. 断路器处于 HalfOpen 时放行单飞试探；
    /// 2. MES 返回 HTTP 404（条码未登记）或 400（参数不合法），证明物理链路与服务器完全健康；
    /// 3. 系统调用 RecordSuccessAsync 将断路器恢复为 Closed 态，杜绝永久滞留在 HalfOpen 串行化状态。
    /// </summary>
    [Fact]
    public async Task Challenge_MesCircuitBreaker_HalfOpen_Http404BusinessResponse_RecoversToClosed()
    {
        bool isProbe = false;
        var handler = new ChallengeMockHttpMessageHandler(req =>
        {
            if (!isProbe)
            {
                // 模拟前置连续超时故障，触发熔断
                throw new TaskCanceledException("Simulated socket timeout");
            }
            // 模拟 MES 业务端在试探时返回 404 Not Found（条码未建档）
            return new HttpResponseMessage(HttpStatusCode.NotFound)
            {
                Content = new StringContent("{\"error\":\"BarcodeNotFound\"}", System.Text.Encoding.UTF8, "application/json")
            };
        });

        var httpClient = new HttpClient(handler) { BaseAddress = new Uri("http://mes.factory.local") };
        var alarmStore = new InMemoryAlarmStore();
        var configReader = new ChallengeSystemConfigReader();
        configReader.Set("Mes.Integration.Enabled", "true");
        configReader.Set("Mes.Integration.BaseUrl", "http://mes.factory.local");

        var timeProvider = new ChallengeMutableTimeProvider(BaseNow);
        var client = new MesIntegrationClient(
            configReader,
            NullLogger<MesIntegrationClient>.Instance,
            httpClient,
            alarmStore,
            new ChallengeVersionClock(),
            timeProvider);

        // 1. 触发连续 3 次超时使断路器熔断
        for (int i = 0; i < 3; i++)
        {
            await client.ResolveBarcodeAsync($"BOX-INIT-{i}");
        }
        Assert.Equal(CircuitBreakerState.Open, client.State);

        // 2. 推进时间 35s 进入冷却到期，准备半开试探
        timeProvider.Advance(TimeSpan.FromSeconds(35));
        isProbe = true;

        // 3. 发送单飞试探请求（收到 HTTP 404）
        var result = await client.ResolveBarcodeAsync("BOX-PROBE-404");
        Assert.Null(result); // 业务上条码不存在返回 null

        // 【实证断言】：断路器已成功收敛恢复为 Closed 态，未滞留在 HalfOpen！
        Assert.Equal(CircuitBreakerState.Closed, client.State);
        Assert.Equal(0, client.ConsecutiveFailures);

        // 告警亦被自动复位
        var alarm = await alarmStore.FindAsync(MesIntegrationClient.MesDegradedAlarmId, CancellationToken.None);
        Assert.NotNull(alarm);
        Assert.Equal(AlarmStates.Reset, alarm.State);
    }

    #endregion

    #region Helpers & Test Fakes

    private static BarcodeLabel CreateFlowAtStage(string barcode, LinePassStage stage, DateTimeOffset now, RecipeProductionSnapshot? recipe = null)
    {
        var flow = BarcodeLabel.CreateFromScan(barcode,recipe, now);
        if (stage == LinePassStage.Identified) return flow;
        flow.BeginWeighing(now);
        if (stage == LinePassStage.Weighing) return flow;
        flow.ApplyWeightResult(new WeightJudgmentOutcome.Judged(WeightVerdict.Continue, 0, 0, "OK"), 10m, "kg", DeviceQuality.Good, DeviceFreshness.Fresh, true, now, "P1", now);
        if (stage == LinePassStage.Judged) return flow;
        flow.CompleteFromEvidence(WeightVerdict.Continue, 1, now);
        flow.BeginRouting(now);
        flow.ApplyRouteDecision(PalletRoute.Upper, "Policy", now);
        flow.CompleteRouting(PalletRoute.Upper, 1, now);
        if (stage == LinePassStage.RouteCommitted || stage == LinePassStage.Routed) return flow;
        flow.BeginPicking(now);
        if (stage == LinePassStage.Picking) return flow;
        flow.MarkHeldByRobot(now);
        if (stage == LinePassStage.HeldByRobot) return flow;
        flow.BeginPlacing(now);
        if (stage == LinePassStage.Placing) return flow;
        flow.MarkPlaced(now);
        return flow;
    }

    private static RecipeVersion CreateTestPublishedRecipe(Guid materialId)
    {
        var packagingId = Guid.NewGuid();
        var definition = new RecipeDefinition(
            "RCP-CHALLENGE", "Challenge Recipe", materialId, packagingId, 10m,
            [new LayerPattern("A", [
                new BoxPlacement(Guid.NewGuid(), 1, 475, 600, BoxRotation.Deg0, "Front"),
                new BoxPlacement(Guid.NewGuid(), 2, 925, 600, BoxRotation.Deg0, "Front")])],
            new LayerRule(LayerRuleKind.SinglePatternRepeat, "A", null, 2));
        var dependencies = new RecipeDependencySnapshot(
            new MaterialRevisionSnapshot(materialId, 1, "FG-01", "Finished", "FinishedGoods", "Active"),
            new PackagingMaterialRevisionSnapshot(packagingId, 1, "PKG-01", "Carton", "Packaging", "Active", 400, 300, 250, true),
            new CapabilityRevisionSnapshot(Guid.NewGuid(), 1, 1, "AxisLocked", 1, 1000, 1, 1000, 1, 1000));
        var constraints = new RecipeSiteConstraints(
            "gripper-rules/1", ["Front"], 0.5m, 500m,
            new PalletSpecificationSnapshot("pallet/1", 1400, 1200, 3000, 2000), 0m);
        var compilation = RecipeCompiler.Compile(definition, dependencies, constraints, RecipeGeometry.RuleSetVersion);
        var recipe = RecipeVersion.CreateDraft(Guid.NewGuid(), Guid.NewGuid(), 1, definition, "engineer", BaseNow);
        recipe.SaveDraft(definition, RecipeLifecycle.ReviewReady, BaseNow);
        recipe.SaveDraft(definition, RecipeLifecycle.Approved, BaseNow);
        recipe.Publish(compilation, "publisher", "verified", BaseNow);
        return recipe;
    }

    /// <summary>
    /// 恢复放料派发要求目标工位已有托盘原点标定，否则按设计 fail-closed。
    /// 该替身提供一个有效标定，让恢复测试聚焦仍在其自身命题上。
    /// </summary>
    private static ChallengeCalibrationRepository CalibrationsFor(string stationId)
    {
        var repository = new ChallengeCalibrationRepository();
        repository.Stations[stationId] = PalletStationCalibration.CreateStation(
            stationId, new StationOrigin(1000m, 2000m, 300m, 0m), "engineer", BaseNow);
        return repository;
    }

    private sealed class ChallengeCalibrationRepository : IPalletStationCalibrationRepository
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

    private sealed class ChallengeMockHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> handlerFunc) : HttpMessageHandler
    {
        private int networkCalls;
        private Exception? directException;

        public int NetworkCallCount => networkCalls;

        public void SetDirectException(Exception ex) => directException = ex;
        public void ClearDirectException() => directException = null;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref networkCalls);
            if (directException is not null)
            {
                throw directException;
            }
            return Task.FromResult(handlerFunc(request));
        }
    }

    private sealed class ChallengeSystemConfigReader : ISystemConfigReader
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

    private sealed class ChallengeMutableTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        private DateTimeOffset current = utcNow;
        public override DateTimeOffset GetUtcNow() => current;
        public void Advance(TimeSpan duration) => current = current.Add(duration);
    }

    private sealed class ChallengeVersionClock : IRuntimeVersionClock
    {
        public string ServerEpoch => "epoch-challenge";
        public long SnapshotVersion => 10;
        public long LastStreamSequence => 10;
        public (long SnapshotVersion, long StreamSequence) Advance() => (11, 11);
    }

    private sealed class ChallengeMemoryRecoveryRepository : IRecoveryRepository
    {
        public List<PickTask> ActivePickTasks { get; } = [];
        public List<PlaceTask> ActivePlaceTasks { get; } = [];
        public List<BarcodeLabel> StalledBoxFlows { get; } = [];
        public List<RecoveryCase> CreatedCases { get; } = [];

        public ValueTask<IReadOnlyList<PickTask>> ReadActivePickTasksAsync(CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlyList<PickTask>>(ActivePickTasks.Where(t => t.Status is RobotTaskStatus.Submitted or RobotTaskStatus.Executing).ToArray());

        public ValueTask<IReadOnlyList<PlaceTask>> ReadActivePlaceTasksAsync(CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlyList<PlaceTask>>(ActivePlaceTasks.Where(t => t.Status is RobotTaskStatus.Submitted or RobotTaskStatus.Executing).ToArray());

        public ValueTask<IReadOnlyList<PickTask>> ReadUnknownPickTasksAsync(CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlyList<PickTask>>(ActivePickTasks.Where(t => t.Status == RobotTaskStatus.Unknown).ToArray());

        public ValueTask<IReadOnlyList<PlaceTask>> ReadUnknownPlaceTasksAsync(CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlyList<PlaceTask>>(ActivePlaceTasks.Where(t => t.Status == RobotTaskStatus.Unknown).ToArray());

        public ValueTask<IReadOnlyList<BarcodeLabel>> ReadStalledBarcodeLabelsAsync(CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlyList<BarcodeLabel>>(StalledBoxFlows.ToArray());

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

    [SuppressMessage("Performance", "CA1822:MarkMembersAsStatic")]
    private sealed class ChallengeMemoryInspectionRepository : IInspectionRepository
    {
        // 此执行器夹具只创建任务，未启动设备派发器。
        public ValueTask<bool> HasPlaceDispatchAsync(Guid taskId, CancellationToken cancellationToken) =>
            ValueTask.FromResult(false);
        public ConcurrentDictionary<string, BarcodeLabel> Flows { get; } = new(StringComparer.OrdinalIgnoreCase);
        public ConcurrentDictionary<Guid, PickTask> PickTasks { get; } = new();
        public ConcurrentDictionary<Guid, PlaceTask> PlaceTasks { get; } = new();
        public ConcurrentDictionary<(string Point, Guid CycleId), ConveyorArrivalCycle> ArrivalCycles { get; } = [];

        public ValueTask<BarcodeLabel?> FindBarcodeLabelAsync(string barcode, CancellationToken cancellationToken) =>
            ValueTask.FromResult(Flows.TryGetValue(barcode, out var f) ? f : null);

        public ValueTask<PickTask?> FindPickTaskAsync(Guid taskId, CancellationToken cancellationToken) =>
            ValueTask.FromResult(PickTasks.TryGetValue(taskId, out var p) ? p : null);

        public ValueTask<PlaceTask?> FindPlaceTaskAsync(Guid taskId, CancellationToken cancellationToken) =>
            ValueTask.FromResult(PlaceTasks.TryGetValue(taskId, out var p) ? p : null);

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

        public ValueTask<bool> TryCommitPickFailureAsync(PickTask task, long expectedTaskVersion, BarcodeLabel flow, long expectedFlowVersion, string failureReason, RuntimeEventCursor cursor, CancellationToken cancellationToken)
        {
            PickTasks[task.Id] = task;
            Flows[flow.Id] = flow;
            return ValueTask.FromResult(true);
        }

        public ValueTask<bool> TryCommitPlaceDoneAsync(PlaceTask task, long expectedTaskVersion, PalletStation station, long expectedStationVersion, BarcodeLabel flow, long expectedFlowVersion, RuntimeEventCursor cursor, RuntimeEventCursor stationCursor, CancellationToken cancellationToken)
        {
            PlaceTasks[task.Id] = task;
            Flows[flow.Id] = flow;
            return ValueTask.FromResult(true);
        }

        public ValueTask<long> TryCommitPlaceTaskAsync(PlaceTask task, BarcodeLabel flow, long expectedFlowVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken, PalletCycleStart? cycleStart = null)
        {
            PlaceTasks[task.Id] = task;
            Flows[flow.Id] = flow;
            return ValueTask.FromResult(1L);
        }

        public ValueTask<BarcodeLabel> UpdateBarcodeLabelSimpleAsync(BarcodeLabel flow, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken)
        {
            Flows[flow.Id] = flow;
            return ValueTask.FromResult(flow);
        }

        public ValueTask UpdatePickTaskAsync(PickTask task, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken)
        {
            PickTasks[task.Id] = task;
            return ValueTask.CompletedTask;
        }

        public ValueTask UpdatePlaceTaskAsync(PlaceTask task, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken)
        {
            PlaceTasks[task.Id] = task;
            return ValueTask.CompletedTask;
        }

        public ValueTask<long> CommitBarcodeLabelIdentityAsync(BarcodeLabel flow, long? expectedExistingVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<bool> TryCommitScaleRequestAsync(BarcodeLabel flow, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<long> CommitWeightResultAsync(BarcodeLabel flow, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<bool> TryCommitCompletionEvidenceAsync(BarcodeLabel? flow, long? expectedVersion, InspectionEvent? inspectionEvent, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<bool> TryCommitRoutingRequestAsync(BarcodeLabel flow, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<long> CommitRouteDecisionAsync(BarcodeLabel flow, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken, PalletCycleStart? cycleStart = null) => throw new NotImplementedException();
        public ValueTask<bool> TryCommitRoutingCompletionAsync(BarcodeLabel? flow, long? expectedVersion, InspectionEvent? inspectionEvent, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<BarcodeLabel?> FindMatchingBarcodeLabelForCompletionAsync(string? barcode, WeightVerdict? physicalVerdict, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<BarcodeLabel?> FindMatchingBarcodeLabelForRoutingCompletionAsync(string? barcode, PalletRoute? physicalRoute, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<InspectionRejectionCommit> TryCommitQrRejectionAsync(InspectionEvent inspectionEvent, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<InspectionRejectionCommit> TryCommitScaleRejectionAsync(InspectionEvent inspectionEvent, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<InspectionRejectionCommit> TryCommitRoutingRejectionAsync(InspectionEvent inspectionEvent, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<BarcodeLabel?> FindFirstBarcodeLabelInStageAsync(LinePassStage stage, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<BarcodeLabelPage> ReadBarcodeLabelsAsync(BarcodeLabelQuery query, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<IReadOnlyList<BarcodeLabel>> ReadInFlightBarcodeLabelsAsync(CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlyList<BarcodeLabel>>(Flows.Values.Where(flow => flow.IsUnfinished).ToArray());
        public ValueTask<bool> HasUnfinishedTaskForRobotAsync(string robotId, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<long> TryCommitPickRequestAsync(PickTask task, BarcodeLabel flow, long expectedFlowVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<IReadOnlyList<PickTask>> ReadPickTasksByBarcodeAsync(string barcode, CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlyList<PickTask>>(PickTasks.Values.Where(task => task.Barcode == barcode).ToArray());
        public ValueTask<IReadOnlyList<PlaceTask>> ReadPlaceTasksByBarcodeAsync(string barcode, CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlyList<PlaceTask>>(PlaceTasks.Values.Where(task => task.Barcode == barcode).ToArray());
        public ValueTask<ConveyorArrivalCycle?> FindArrivalCycleAsync(string stationPoint, Guid cycleId, CancellationToken cancellationToken) =>
            ValueTask.FromResult(ArrivalCycles.TryGetValue((stationPoint, cycleId), out var cycle) ? cycle : null);
        public ValueTask<PickTask?> FindActivePickTaskForRobotAsync(string robotId, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<PlaceTask?> FindActivePlaceTaskForRobotAsync(string robotId, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<bool> TryCommitPlaceFailureAsync(PlaceTask task, long expectedTaskVersion, BarcodeLabel flow, long expectedFlowVersion, string failureReason, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
    }

    private sealed class ChallengeMemoryProductionRepository : IProductionRepository
    {
        public ValueTask<PalletCyclePage> ReadCompletedPalletCyclesAsync(int page, int pageSize, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask RegisterPalletStationAsync(PalletStation station, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public Dictionary<string, PalletStation> Stations { get; } = new(StringComparer.OrdinalIgnoreCase);

        public ValueTask<PalletStation?> FindPalletStationAsync(string palletStationId, CancellationToken cancellationToken) =>
            ValueTask.FromResult(Stations.TryGetValue(palletStationId, out var s) ? s : null);

        public ValueTask<IReadOnlyList<PalletStation>> ReadPalletStationsAsync(CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlyList<PalletStation>>(Stations.Values.ToArray());

        public ValueTask<PalletCycle?> FindPalletCycleAsync(Guid palletCycleId, CancellationToken cancellationToken) => throw new NotImplementedException();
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
