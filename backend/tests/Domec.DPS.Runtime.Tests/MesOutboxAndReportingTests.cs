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
/// Feature 8: MES 报工契约抽象 (ISP) 与发件箱持久化 (Outbox) 测试套件。
/// </summary>
public sealed class MesOutboxAndReportingTests
{
    private sealed class MockAlarmStore : IAlarmStore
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

    private sealed class ConfigurableMockMesClient : IMesIntegrationClient
    {
        public CircuitBreakerState CurrentState { get; set; } = CircuitBreakerState.Closed;
        public CircuitBreakerState State => CurrentState;

        public Func<WeightReportRequest, MesReportResult>? WeightReportHandler { get; set; }
        public Func<PalletReportRequest, MesReportResult>? PalletReportHandler { get; set; }

        public Task<MesReportResult> ReportWeightAsync(WeightReportRequest request, CancellationToken cancellationToken = default)
        {
            if (WeightReportHandler is not null)
            {
                return Task.FromResult(WeightReportHandler(request));
            }
            return Task.FromResult(MesReportResult.Ok(200, "Mock weight reported"));
        }

        public Task<MesReportResult> ReportPalletCompletionAsync(PalletReportRequest request, CancellationToken cancellationToken = default)
        {
            if (PalletReportHandler is not null)
            {
                return Task.FromResult(PalletReportHandler(request));
            }
            return Task.FromResult(MesReportResult.Ok(200, "Mock pallet reported"));
        }

        public ValueTask<MesBarcodeResolution?> ResolveBarcodeAsync(
            string barcode,
            decimal? grossWeightKg = null,
            decimal? netWeightKg = null,
            CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<MesBarcodeResolution?>(null);

        public ValueTask<bool> PingAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(true);
    }

    [Fact]
    public async Task MesOutboxStore_EnqueueAndFetch_ReturnsPendingRecordsDue()
    {
        // Arrange
        var store = new InMemoryMesOutboxStore();
        var now = DateTimeOffset.UtcNow;

        var evtDue = MesOutboxEvent.CreateWeightReport("BOX-001", "{}", now.AddSeconds(-5));
        var evtFuture = MesOutboxEvent.CreateWeightReport("BOX-002", "{}", now.AddMinutes(5));

        await store.EnqueueAsync(evtDue);
        await store.EnqueueAsync(evtFuture);

        // Act
        var pending = await store.FetchPendingAsync(batchSize: 10, asOf: now);

        // Assert
        Assert.Single(pending);
        Assert.Equal("BOX-001", pending[0].AggregateId);
    }

    [Fact]
    public async Task MesOutboxStore_MarkSucceeded_UpdatesStatusAndProcessedAt()
    {
        // Arrange
        var store = new InMemoryMesOutboxStore();
        var now = DateTimeOffset.UtcNow;
        var evt = MesOutboxEvent.CreatePalletReport("PALLET-001", "{}", now);
        await store.EnqueueAsync(evt);

        // Act
        var processedAt = now.AddSeconds(1);
        await store.MarkSucceededAsync(evt.Id, processedAt);

        // Assert: 再次拉取已无待决事件
        var pending = await store.FetchPendingAsync(10, now.AddMinutes(1));
        Assert.Empty(pending);
    }

    [Fact]
    public async Task MesOutboxStore_MarkFailed_UpdatesRetryCountAndNextRetryAt()
    {
        // Arrange
        var store = new InMemoryMesOutboxStore();
        var now = DateTimeOffset.UtcNow;
        var evt = MesOutboxEvent.CreateWeightReport("BOX-ERR", "{}", now);
        await store.EnqueueAsync(evt);

        // Act: 模拟重试 1 次，推迟 4 秒重试
        var retryAt = now.AddSeconds(4);
        await store.MarkFailedAsync(evt.Id, 1, retryAt, "Network Timeout", isDeadLetter: false);

        // Assert: 在当前时间 asOf 拉取为空
        var pendingNow = await store.FetchPendingAsync(10, now);
        Assert.Empty(pendingNow);

        // 在 retryAt 时拉取命中
        var pendingRetry = await store.FetchPendingAsync(10, retryAt.AddSeconds(1));
        Assert.Single(pendingRetry);
        Assert.Equal(1, pendingRetry[0].RetryCount);
        Assert.Equal("Network Timeout", pendingRetry[0].LastError);
    }

    [Fact]
    public async Task MesOutboxWorker_ProcessEvent_WeightReportSuccess_MarksSucceeded()
    {
        // Arrange
        var store = new InMemoryMesOutboxStore();
        var mesClient = new ConfigurableMockMesClient();
        var timeProvider = TimeProvider.System;
        var worker = new MesOutboxWorker(
            store,
            mesClient,
            NullLogger<MesOutboxWorker>.Instance,
            timeProvider: timeProvider);

        var request = new WeightReportRequest("BOX-SUCCESS-01", 15.5m, "OK", timeProvider.GetUtcNow());
        var payloadJson = JsonSerializer.Serialize(request);
        var evt = MesOutboxEvent.CreateWeightReport(request.Barcode, payloadJson, timeProvider.GetUtcNow());
        await store.EnqueueAsync(evt);

        // Act
        await worker.ProcessEventAsync(evt, CancellationToken.None);

        // Assert
        var pending = await store.FetchPendingAsync(10, timeProvider.GetUtcNow().AddMinutes(10));
        Assert.Empty(pending);
    }

    [Fact]
    public async Task MesOutboxWorker_ProcessEvent_WhenMesReturns409Conflict_TreatsAsIdempotentSuccess()
    {
        // Arrange
        var store = new InMemoryMesOutboxStore();
        var mesClient = new ConfigurableMockMesClient
        {
            WeightReportHandler = _ => MesReportResult.Ok(409, "条码已报工过账（幂等确认）")
        };
        var timeProvider = TimeProvider.System;
        var worker = new MesOutboxWorker(
            store,
            mesClient,
            NullLogger<MesOutboxWorker>.Instance,
            timeProvider: timeProvider);

        var request = new WeightReportRequest("BOX-IDEMPOTENT-01", 12.0m, "OK", timeProvider.GetUtcNow());
        var evt = MesOutboxEvent.CreateWeightReport(request.Barcode, JsonSerializer.Serialize(request), timeProvider.GetUtcNow());
        await store.EnqueueAsync(evt);

        // Act
        await worker.ProcessEventAsync(evt, CancellationToken.None);

        // Assert: 状态被成功标记为 Succeeded，不再重发
        var pending = await store.FetchPendingAsync(10, timeProvider.GetUtcNow().AddMinutes(10));
        Assert.Empty(pending);
    }

    [Fact]
    public async Task MesOutboxWorker_ProcessEvent_WhenMaxRetriesExceeded_EntersDeadLetterAndRaisesAlarm()
    {
        // Arrange
        var store = new InMemoryMesOutboxStore();
        var alarmStore = new MockAlarmStore();
        var mesClient = new ConfigurableMockMesClient
        {
            PalletReportHandler = _ => MesReportResult.Failed(500, "Remote Database Error")
        };
        var timeProvider = TimeProvider.System;
        var worker = new MesOutboxWorker(
            store,
            mesClient,
            NullLogger<MesOutboxWorker>.Instance,
            alarmStore: alarmStore,
            timeProvider: timeProvider);

        var request = new PalletReportRequest("STATION-01", "BATCH-01", "RCP-01", 20, "PAL-DEAD-01", timeProvider.GetUtcNow());
        // 初始已有 9 次重试记录
        var evt = new MesOutboxEvent(
            Guid.NewGuid().ToString("N"),
            MesOutboxEventType.PalletReport,
            request.PalletCode,
            JsonSerializer.Serialize(request),
            MesOutboxStatus.Pending,
            RetryCount: 9,
            NextRetryAt: timeProvider.GetUtcNow(),
            CreatedAt: timeProvider.GetUtcNow());

        await store.EnqueueAsync(evt);

        // Act: 第 10 次投递失败，触发 DeadLetter
        await worker.ProcessEventAsync(evt, CancellationToken.None);

        // Assert 1: 不再处于 Pending 待重试队列
        var pending = await store.FetchPendingAsync(10, timeProvider.GetUtcNow().AddDays(1));
        Assert.Empty(pending);

        // Assert 2: 告警库中产生了死信告警
        Assert.True(alarmStore.Alarms.ContainsKey(MesOutboxWorker.OutboxDeadLetterAlarmId));
        var alarm = alarmStore.Alarms[MesOutboxWorker.OutboxDeadLetterAlarmId];
        Assert.Equal(MesOutboxWorker.OutboxDeadLetterAlarmCode, alarm.Code);
        Assert.Equal(AlarmStates.Active, alarm.State);
    }
}
