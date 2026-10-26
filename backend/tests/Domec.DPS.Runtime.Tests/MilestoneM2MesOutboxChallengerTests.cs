using System.Collections.Concurrent;
using System.Text.Json;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Production;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Communication.Abstractions.Mes;
using Domec.DPS.Runtime.Mes;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Domec.DPS.Runtime.Tests;

/// <summary>
/// Challenger M2.2 实证对抗性测试套件：
/// 针对 Feature 8 (MES 报工抽象与事务性发件箱 Outbox) 进行调度自愈、指数退避、409 幂等与死信告警压力实证。
/// </summary>
public sealed class MilestoneM2MesOutboxChallengerTests
{
    private sealed class ChallengerMockAlarmStore : IAlarmStore
    {
        public ConcurrentDictionary<string, AlarmRecord> Alarms { get; } = new(StringComparer.OrdinalIgnoreCase);

        public ValueTask RaiseAsync(AlarmRecord alarm, RuntimeEventCursor cursor, CancellationToken cancellationToken)
        {
            Alarms[alarm.AlarmId] = alarm;
            return ValueTask.CompletedTask;
        }

        public ValueTask<AlarmRecord?> FindAsync(string alarmId, CancellationToken cancellationToken) =>
            ValueTask.FromResult(Alarms.TryGetValue(alarmId, out var record) ? record : null);

        public ValueTask<IReadOnlyList<AlarmRecord>> ListActiveAsync(int limit, CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlyList<AlarmRecord>>(Alarms.Values.Where(a => a.State == AlarmStates.Active).Take(limit).ToList());

        public ValueTask UpdateAsync(AlarmRecord alarm, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken)
        {
            Alarms[alarm.AlarmId] = alarm;
            return ValueTask.CompletedTask;
        }
    }

    private sealed class FlakyMesClient : IMesIntegrationClient
    {
        public CircuitBreakerState CurrentState { get; set; } = CircuitBreakerState.Closed;
        public CircuitBreakerState State => CurrentState;

        public bool IsOnline { get; set; } = true;
        public int ResponseCode { get; set; } = 200;
        public int CallCount { get; private set; }

        public Task<MesReportResult> ReportWeightAsync(WeightReportRequest request, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _callCount);
            if (!IsOnline)
            {
                return Task.FromResult(MesReportResult.Failed(503, "Network Disconnected"));
            }
            if (ResponseCode == 409)
            {
                return Task.FromResult(MesReportResult.Ok(409, "Idempotent duplicate"));
            }
            if (ResponseCode != 200)
            {
                return Task.FromResult(MesReportResult.Failed(ResponseCode, "MES Remote Error"));
            }
            return Task.FromResult(MesReportResult.Ok(200, "Success"));
        }

        private int _callCount;
        public int WeightCallCount => _callCount;

        public Task<MesReportResult> ReportPalletCompletionAsync(PalletReportRequest request, CancellationToken cancellationToken = default)
        {
            if (!IsOnline)
            {
                return Task.FromResult(MesReportResult.Failed(503, "Network Disconnected"));
            }
            return Task.FromResult(MesReportResult.Ok(200, "Success"));
        }

        public ValueTask<MesBarcodeResolution?> ResolveBarcodeAsync(
            string barcode, decimal? grossWeightKg = null, decimal? netWeightKg = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<MesBarcodeResolution?>(null);

        public ValueTask<bool> PingAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(IsOnline);
    }

    [Fact]
    public async Task WorkerStress_NetworkRecovery_SelfHealsAndDeliversAllBacklogEvents()
    {
        // 场景 1: 断网时积压 50 个报工事件，网络恢复后自愈全量投递无丢包
        var store = new InMemoryMesOutboxStore();
        var mesClient = new FlakyMesClient { IsOnline = false };
        var timeProvider = TimeProvider.System;
        var worker = new MesOutboxWorker(store, mesClient, NullLogger<MesOutboxWorker>.Instance, timeProvider: timeProvider);

        const int eventCount = 50;
        for (int i = 1; i <= eventCount; i++)
        {
            var req = new WeightReportRequest($"BOX-STRESS-{i:D3}", 10.0m + i, "OK", timeProvider.GetUtcNow());
            var evt = MesOutboxEvent.CreateWeightReport(req.Barcode, JsonSerializer.Serialize(req), timeProvider.GetUtcNow());
            await store.EnqueueAsync(evt);
        }

        // 断网下首次处理：全部投递失败，触发重试调度
        var pendingBefore = await store.FetchPendingAsync(eventCount, timeProvider.GetUtcNow().AddMinutes(1));
        Assert.Equal(eventCount, pendingBefore.Count);

        foreach (var evt in pendingBefore)
        {
            await worker.ProcessEventAsync(evt, CancellationToken.None);
        }

        // 验证失败后 retry_count 变为 1
        var afterFailed = await store.FetchPendingAsync(eventCount, timeProvider.GetUtcNow().AddDays(1));
        Assert.Equal(eventCount, afterFailed.Count);
        Assert.All(afterFailed, e => Assert.Equal(1, e.RetryCount));

        // 模拟网络恢复
        mesClient.IsOnline = true;

        // 网络恢复后再次执行投递
        foreach (var evt in afterFailed)
        {
            await worker.ProcessEventAsync(evt, CancellationToken.None);
        }

        // 验证所有事件 100% 投递成功，发件箱清空
        var finalPending = await store.FetchPendingAsync(eventCount, timeProvider.GetUtcNow().AddDays(10));
        Assert.Empty(finalPending);
    }

    [Fact]
    public async Task Worker_ExponentialBackoff_StrictlyFollowsPowerOfTwoCappedAt300()
    {
        // 场景 2: 验证指数退避延迟调度数学公式 Math.Min(2^retry * 2, 300) 秒
        var store = new InMemoryMesOutboxStore();
        var mesClient = new FlakyMesClient { IsOnline = false };
        var now = DateTimeOffset.UtcNow;
        var worker = new MesOutboxWorker(store, mesClient, NullLogger<MesOutboxWorker>.Instance);

        var req = new WeightReportRequest("BOX-BACKOFF", 10.0m, "OK", now);
        var evt = MesOutboxEvent.CreateWeightReport(req.Barcode, JsonSerializer.Serialize(req), now);
        await store.EnqueueAsync(evt);

        // 重试 1: delay = 2^1 * 2 = 4s
        await worker.ProcessEventAsync(evt, CancellationToken.None);
        var pending1 = await store.FetchPendingAsync(1, now.AddDays(1));
        Assert.Equal(1, pending1[0].RetryCount);
        var delay1 = (pending1[0].NextRetryAt - now).TotalSeconds;
        Assert.InRange(delay1, 3.5, 5.0);

        // 模拟已重试 7 次，下一次第 8 次：2^8 * 2 = 512s，应被截断为 300s
        var evt7 = evt with { RetryCount = 7 };
        await worker.ProcessEventAsync(evt7, CancellationToken.None);
        var pending8 = await store.FetchPendingAsync(1, now.AddDays(1));
        Assert.Equal(8, pending8[0].RetryCount);
        var delay8 = (pending8[0].NextRetryAt - now).TotalSeconds;
        Assert.InRange(delay8, 298.0, 302.0); // 严格截断在 300 秒
    }

    [Fact]
    public async Task Worker_Http409Conflict_IsHandledAsIdempotentSuccess()
    {
        // 场景 3: MES 返回 409 Conflict（条码已过账），发件箱视为幂等成功并不再重发
        var store = new InMemoryMesOutboxStore();
        var mesClient = new FlakyMesClient { IsOnline = true, ResponseCode = 409 };
        var timeProvider = TimeProvider.System;
        var worker = new MesOutboxWorker(store, mesClient, NullLogger<MesOutboxWorker>.Instance, timeProvider: timeProvider);

        var req = new WeightReportRequest("BOX-409", 15.0m, "OK", timeProvider.GetUtcNow());
        var evt = MesOutboxEvent.CreateWeightReport(req.Barcode, JsonSerializer.Serialize(req), timeProvider.GetUtcNow());
        await store.EnqueueAsync(evt);

        // Act
        await worker.ProcessEventAsync(evt, CancellationToken.None);

        // Assert: 标记为成功，不再处于 Pending 状态
        var pending = await store.FetchPendingAsync(1, timeProvider.GetUtcNow().AddDays(1));
        Assert.Empty(pending);
    }

    [Fact]
    public async Task Worker_TenConsecutiveFailures_TransitionsToDeadLetterAndRaisesAlarm()
    {
        // 场景 4: 连续 10 次投递失败，转入死信队列并向 AlarmStore 注入 Warning 告警
        var store = new InMemoryMesOutboxStore();
        var alarmStore = new ChallengerMockAlarmStore();
        var mesClient = new FlakyMesClient { IsOnline = false };
        var timeProvider = TimeProvider.System;
        var worker = new MesOutboxWorker(
            store,
            mesClient,
            NullLogger<MesOutboxWorker>.Instance,
            alarmStore: alarmStore,
            timeProvider: timeProvider);

        var req = new PalletReportRequest("STATION-01", "BATCH-01", "RCP-01", 30, "PAL-DEAD-99", timeProvider.GetUtcNow());
        var evt = new MesOutboxEvent(
            Guid.NewGuid().ToString("N"),
            MesOutboxEventType.PalletReport,
            req.PalletCode,
            JsonSerializer.Serialize(req),
            MesOutboxStatus.Pending,
            RetryCount: 9, // 当前已 9 次重试
            NextRetryAt: timeProvider.GetUtcNow(),
            CreatedAt: timeProvider.GetUtcNow());

        await store.EnqueueAsync(evt);

        // 第 10 次失败
        await worker.ProcessEventAsync(evt, CancellationToken.None);

        // Assert 1: 死信不应再被拉取
        var pending = await store.FetchPendingAsync(1, timeProvider.GetUtcNow().AddDays(30));
        Assert.Empty(pending);

        // Assert 2: 告警中心收到死信告警
        Assert.True(alarmStore.Alarms.ContainsKey(MesOutboxWorker.OutboxDeadLetterAlarmId));
        var alarm = alarmStore.Alarms[MesOutboxWorker.OutboxDeadLetterAlarmId];
        Assert.Equal(MesOutboxWorker.OutboxDeadLetterAlarmCode, alarm.Code);
        Assert.Equal("Warning", alarm.Severity);
        Assert.Equal(AlarmStates.Active, alarm.State);
        Assert.Contains("PAL-DEAD-99", alarm.Message);
    }

    [Fact]
    public async Task Worker_MalformedPayloadJson_HandledGracefullyWithoutUnhandledException()
    {
        // 场景 5: Payload 非法 JSON 或类型不匹配，安全捕获并标记为投递失败
        var store = new InMemoryMesOutboxStore();
        var mesClient = new FlakyMesClient { IsOnline = true };
        var timeProvider = TimeProvider.System;
        var worker = new MesOutboxWorker(store, mesClient, NullLogger<MesOutboxWorker>.Instance, timeProvider: timeProvider);

        var evt = new MesOutboxEvent(
            Guid.NewGuid().ToString("N"),
            MesOutboxEventType.WeightReport,
            "CORRUPTED",
            "INVALID_NOT_JSON",
            MesOutboxStatus.Pending,
            RetryCount: 0,
            NextRetryAt: timeProvider.GetUtcNow(),
            CreatedAt: timeProvider.GetUtcNow());

        await store.EnqueueAsync(evt);

        // Act: 不会抛出未捕获异常
        await worker.ProcessEventAsync(evt, CancellationToken.None);

        // Assert: 记录了失败错误信息
        var pending = await store.FetchPendingAsync(1, timeProvider.GetUtcNow().AddDays(1));
        Assert.Single(pending);
        Assert.Equal(1, pending[0].RetryCount);
        Assert.NotNull(pending[0].LastError);
    }
}
