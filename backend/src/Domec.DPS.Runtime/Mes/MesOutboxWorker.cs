using System.Text.Json;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Production;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Communication.Abstractions.Mes;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Domec.DPS.Runtime.Mes;

/// <summary>
/// MES 事务性发件箱后台调度服务。
/// 持续提取未决报工事件，结合断路器状态实施指数退避重试，保障离线与网络抖动时 At-Least-Once 可靠投递。
/// </summary>
public sealed partial class MesOutboxWorker : BackgroundService
{
    public const string OutboxDeadLetterAlarmCode = "ALM-MES-OUTBOX-DEADLETTER";
    public const string OutboxDeadLetterAlarmId = "ALM-SYS-MES-OUTBOX-DEADLETTER";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly IMesOutboxStore _outboxStore;
    private readonly IMesIntegrationClient _mesClient;
    private readonly IAlarmStore? _alarmStore;
    private readonly IRuntimeVersionClock? _versionClock;
    private readonly ILogger<MesOutboxWorker> _logger;
    private readonly TimeProvider _timeProvider;

    private const int BatchSize = 20;
    private const int MaxRetryCount = 10;
    private static readonly TimeSpan IdleDelay = TimeSpan.FromSeconds(2);

    public MesOutboxWorker(
        IMesOutboxStore outboxStore,
        IMesIntegrationClient mesClient,
        ILogger<MesOutboxWorker> logger,
        IAlarmStore? alarmStore = null,
        IRuntimeVersionClock? versionClock = null,
        TimeProvider? timeProvider = null)
    {
        _outboxStore = outboxStore ?? throw new ArgumentNullException(nameof(outboxStore));
        _mesClient = mesClient ?? throw new ArgumentNullException(nameof(mesClient));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _alarmStore = alarmStore;
        _versionClock = versionClock;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        LogWorkerStarting(_logger);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                // 1. 检查断路器状态：熔断开启且尚未到期时快速休眠等待冷却，避免盲目消耗网络与 CPU
                if (_mesClient.State == CircuitBreakerState.Open)
                {
                    await Task.Delay(IdleDelay, _timeProvider, stoppingToken).ConfigureAwait(false);
                    continue;
                }

                // 2. 拉取当前到期的未决事件
                var now = _timeProvider.GetUtcNow();
                var pendingEvents = await _outboxStore.FetchPendingAsync(BatchSize, now, stoppingToken).ConfigureAwait(false);
                if (pendingEvents.Count == 0)
                {
                    await Task.Delay(IdleDelay, _timeProvider, stoppingToken).ConfigureAwait(false);
                    continue;
                }

                // 3. 逐项处理
                foreach (var evt in pendingEvents)
                {
                    if (stoppingToken.IsCancellationRequested) break;
                    await ProcessEventAsync(evt, stoppingToken).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                LogWorkerLoopError(_logger, ex.Message, ex);
                await Task.Delay(IdleDelay, _timeProvider, stoppingToken).ConfigureAwait(false);
            }
        }

        LogWorkerStopped(_logger);
    }

    /// <summary>
    /// 处理单条发件箱事件，支持由外部单元测试直接调用以精确验证投递与重试语义。
    /// </summary>
    public async Task ProcessEventAsync(MesOutboxEvent evt, CancellationToken ct)
    {
        try
        {
            MesReportResult result = evt.EventType switch
            {
                MesOutboxEventType.WeightReport => await DeliverWeightReportAsync(evt, ct).ConfigureAwait(false),
                MesOutboxEventType.PalletReport => await DeliverPalletReportAsync(evt, ct).ConfigureAwait(false),
                _ => throw new InvalidOperationException($"不支持的 MES 发件箱事件类型: {evt.EventType}")
            };

            if (result.Success || result.ResponseCode == 409)
            {
                await _outboxStore.MarkSucceededAsync(evt.Id, _timeProvider.GetUtcNow(), ct).ConfigureAwait(false);
                LogDeliverySucceeded(_logger, evt.Id, evt.EventType, result.ResponseCode);
            }
            else
            {
                var error = $"MES 服务端拒绝或失败 (Code: {result.ResponseCode}): {result.Message}";
                await HandleFailureAsync(evt, error, ct).ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            LogDeliveryError(_logger, evt.Id, ex.Message, ex);
            await HandleFailureAsync(evt, ex.Message, ct).ConfigureAwait(false);
        }
    }

    private async Task<MesReportResult> DeliverWeightReportAsync(MesOutboxEvent evt, CancellationToken ct)
    {
        var request = JsonSerializer.Deserialize<WeightReportRequest>(evt.PayloadJson, JsonOptions);
        if (request is null)
        {
            return MesReportResult.Failed(400, "发件箱事件 Payload 无法反序列化为 WeightReportRequest");
        }
        return await _mesClient.ReportWeightAsync(request, ct).ConfigureAwait(false);
    }

    private async Task<MesReportResult> DeliverPalletReportAsync(MesOutboxEvent evt, CancellationToken ct)
    {
        var request = JsonSerializer.Deserialize<PalletReportRequest>(evt.PayloadJson, JsonOptions);
        if (request is null)
        {
            return MesReportResult.Failed(400, "发件箱事件 Payload 无法反序列化为 PalletReportRequest");
        }
        return await _mesClient.ReportPalletCompletionAsync(request, ct).ConfigureAwait(false);
    }

    private async Task HandleFailureAsync(MesOutboxEvent evt, string error, CancellationToken ct)
    {
        var nextRetryCount = evt.RetryCount + 1;
        bool isDeadLetter = nextRetryCount >= MaxRetryCount;

        // 指数退避：min(2^retry * 2, 300) 秒
        var delaySec = Math.Min(Math.Pow(2, nextRetryCount) * 2, 300);
        var nextRetryAt = _timeProvider.GetUtcNow().AddSeconds(delaySec);

        await _outboxStore.MarkFailedAsync(
            evt.Id,
            nextRetryCount,
            nextRetryAt,
            error,
            isDeadLetter,
            ct).ConfigureAwait(false);

        if (isDeadLetter)
        {
            LogDeadLetterExceeded(_logger, evt.Id, evt.EventType, MaxRetryCount, error);
            await RaiseDeadLetterAlarmAsync(evt, error, ct).ConfigureAwait(false);
        }
        else
        {
            LogRetryScheduled(_logger, evt.Id, evt.EventType, nextRetryCount, delaySec, error);
        }
    }

    private async Task RaiseDeadLetterAlarmAsync(MesOutboxEvent evt, string error, CancellationToken ct)
    {
        if (_alarmStore is null) return;
        try
        {
            var now = _timeProvider.GetUtcNow();
            var cursor = CreateCursor();
            var record = new AlarmRecord(
                AlarmId: OutboxDeadLetterAlarmId,
                Code: OutboxDeadLetterAlarmCode,
                Severity: "Warning",
                Message: $"MES发件箱报工事件 [{evt.EventType}:{evt.AggregateId}] 投递进入死信队列: {error}",
                Source: "MesOutboxWorker",
                RaisedAt: now,
                AcknowledgedAt: null,
                AcknowledgedBy: null,
                ResetAt: null,
                ResetBy: null,
                State: AlarmStates.Active,
                Version: 1);

            await _alarmStore.RaiseAsync(record, cursor, ct).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            LogAlarmFailed(_logger, ex.Message, ex);
        }
    }

    private RuntimeEventCursor CreateCursor()
    {
        if (_versionClock is not null)
        {
            var (snapshotVer, streamSeq) = _versionClock.Advance();
            return new RuntimeEventCursor(_versionClock.ServerEpoch, snapshotVer, streamSeq);
        }
        return new RuntimeEventCursor("mes-outbox-worker", 0, 0);
    }

    [LoggerMessage(1201, LogLevel.Information, "MES outbox worker started.")]
    private static partial void LogWorkerStarting(ILogger logger);

    [LoggerMessage(1202, LogLevel.Information, "MES outbox worker stopped.")]
    private static partial void LogWorkerStopped(ILogger logger);

    [LoggerMessage(1203, LogLevel.Error, "MES outbox worker encountered exception in loop: {ErrorMessage}")]
    private static partial void LogWorkerLoopError(ILogger logger, string errorMessage, Exception ex);

    [LoggerMessage(1204, LogLevel.Information, "MES outbox event [{EventId}] ({EventType}) delivered successfully with response code {ResponseCode}.")]
    private static partial void LogDeliverySucceeded(ILogger logger, string eventId, string eventType, int responseCode);

    [LoggerMessage(1205, LogLevel.Warning, "MES outbox event [{EventId}] delivery threw exception: {ErrorMessage}")]
    private static partial void LogDeliveryError(ILogger logger, string eventId, string errorMessage, Exception ex);

    [LoggerMessage(1206, LogLevel.Error, "MES outbox event [{EventId}] ({EventType}) reached max retries ({MaxRetries}), moving to DeadLetter. Detail: {ErrorMessage}")]
    private static partial void LogDeadLetterExceeded(ILogger logger, string eventId, string eventType, int maxRetries, string errorMessage);

    [LoggerMessage(1207, LogLevel.Warning, "MES outbox event [{EventId}] ({EventType}) retry #{RetryCount} failed, scheduled next retry in {DelaySec}s. Reason: {ErrorMessage}")]
    private static partial void LogRetryScheduled(ILogger logger, string eventId, string eventType, int retryCount, double delaySec, string errorMessage);

    [LoggerMessage(1208, LogLevel.Error, "Failed to raise outbox dead letter alarm: {ErrorMessage}")]
    private static partial void LogAlarmFailed(ILogger logger, string errorMessage, Exception ex);
}
