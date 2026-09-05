using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Runtime;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Domec.DPS.Runtime.Commands;

internal sealed class DeviceSideEffectDispatchWorker(
    IProductionSideEffectStore store,
    IDeviceSideEffectDispatcher dispatcher,
    IProductionCoordinator coordinator,
    IRuntimeVersionClock versionClock,
    IOptions<RuntimeOptions> options,
    TimeProvider timeProvider,
    IEnumerable<ISideEffectResultObserver> resultObservers,
    IAlarmStore? alarmStore,
    ILogger<DeviceSideEffectDispatchWorker> logger) : BackgroundService
{
    private readonly ISideEffectResultObserver[] _resultObservers = resultObservers.ToArray();
    private readonly IAlarmStore? _alarmStore = alarmStore;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (dispatcher is UnavailableDeviceSideEffectDispatcher)
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            DeviceSideEffectDispatch? dispatch;
            try
            {
                dispatch = await store.TryClaimPendingAsync(
                    versionClock.ServerEpoch,
                    timeProvider.GetUtcNow(),
                    stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                RuntimeLog.SideEffectInfrastructureFailed(logger, null, "Claim", exception);
                await DelayAsync(stoppingToken).ConfigureAwait(false);
                continue;
            }

            if (dispatch is null)
            {
                await DelayAsync(stoppingToken).ConfigureAwait(false);
                continue;
            }

            var result = await DispatchOnceAsync(dispatch, stoppingToken).ConfigureAwait(false);
            await RecordResultWithRetryAsync(result, stoppingToken).ConfigureAwait(false);
            await NotifyObserversAsync(dispatch, result, stoppingToken).ConfigureAwait(false);
            await RaiseOperationalAlarmAsync(dispatch, result, stoppingToken).ConfigureAwait(false);
            if (result.Outcome == SideEffectOutcome.NotDispatched)
            {
                await DelayAsync(stoppingToken).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// 操作性故障报警（R14）：派发结果不可证明（DispatchedButUnknown，Critical）或
    /// 设备远端明确失败（RemoteFailed，Warning）时确定性 Raise 幂等报警，供 HMI
    /// 报警中心确认/复位。确定性预派发拒绝（NotDispatched）与成功不产生报警。
    /// </summary>
    private async ValueTask RaiseOperationalAlarmAsync(
        DeviceSideEffectDispatch dispatch,
        SideEffectDispatchResult result,
        CancellationToken stoppingToken)
    {
        if (_alarmStore is null)
        {
            return;
        }
        var (severity, code) = result.Outcome switch
        {
            SideEffectOutcome.DispatchedButUnknown => ("Critical", "SideEffectUnknown"),
            SideEffectOutcome.RemoteFailed => ("Warning", "SideEffectRemoteFailed"),
            _ => (null, null),
        };
        if (severity is null || code is null)
        {
            return;
        }

        var alarmId = $"ALM-{dispatch.EffectId:N}-{result.Outcome}";
        var alarm = new AlarmRecord(
            alarmId,
            code,
            severity,
            $"Device '{dispatch.DeviceId}' operation '{dispatch.OperationKey}' reported {result.Outcome}: {result.Detail ?? "no detail"}",
            dispatch.DeviceId,
            result.CompletedAt,
            null,
            null,
            null,
            null,
            AlarmStates.Active,
            1);
        try
        {
            var (snapshotVersion, streamSequence) = versionClock.Advance();
            await _alarmStore.RaiseAsync(
                alarm,
                new RuntimeEventCursor(versionClock.ServerEpoch, snapshotVersion, streamSequence),
                stoppingToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            // 报警写入失败不得影响派发主流程；报警事实由 journal 保留可重放。
            RuntimeLog.SideEffectInfrastructureFailed(logger, dispatch.EffectId, "AlarmRaise", exception);
        }
    }

    private async ValueTask NotifyObserversAsync(
        DeviceSideEffectDispatch dispatch,
        SideEffectDispatchResult result,
        CancellationToken cancellationToken)
    {
        if (_resultObservers.Length == 0)
        {
            return;
        }
        foreach (var observer in _resultObservers)
        {
            try
            {
                await observer.OnSideEffectCompletedAsync(dispatch, result, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                RuntimeLog.SideEffectInfrastructureFailed(logger, dispatch.EffectId, "ResultObserver", exception);
            }
        }
    }

    private async ValueTask<SideEffectDispatchResult> DispatchOnceAsync(
        DeviceSideEffectDispatch dispatch,
        CancellationToken cancellationToken)
    {
        try
        {
            var result = await dispatcher.DispatchAsync(dispatch, cancellationToken).ConfigureAwait(false);
            if (result.DispatchId != dispatch.DispatchId ||
                result.EffectId != dispatch.EffectId ||
                result.CommandId != dispatch.CommandId)
            {
                return Unknown(
                    dispatch,
                    "The dispatcher returned identifiers that do not match the durable Dispatch Journal.",
                    "DispatcherIdentityMismatch");
            }

            return result;
        }
        catch (OperationCanceledException)
        {
            return Unknown(
                dispatch,
                "Cancellation occurred after the Dispatch Journal was committed; the physical result cannot be proven.");
        }
        catch (TimeoutException exception)
        {
            return Unknown(dispatch, exception.Message, "DispatchTimeout");
        }
        catch (Exception exception)
        {
            RuntimeLog.SideEffectDispatchFailed(logger, dispatch.EffectId, dispatch.DispatchId, exception);
            return Unknown(
                dispatch,
                "The dispatcher terminated after the Dispatch Journal was committed; reconciliation is required.",
                exception.GetType().Name);
        }
    }

    private async Task RecordResultWithRetryAsync(
        SideEffectDispatchResult result,
        CancellationToken stoppingToken)
    {
        var attempt = 0;
        while (true)
        {
            try
            {
                using var persistenceTimeout = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                persistenceTimeout.CancelAfter(TimeSpan.FromSeconds(5));
                await coordinator.RecordSideEffectResultAsync(result, persistenceTimeout.Token).ConfigureAwait(false);
                return;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                // Journal stays incomplete. Startup recovery will conservatively classify it as Unknown.
                return;
            }
            catch (Exception exception)
            {
                attempt++;
                RuntimeLog.SideEffectInfrastructureFailed(logger, result.EffectId, "PersistResult", exception);
                try
                {
                    await RetryDelayAsync(attempt, stoppingToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    return;
                }
            }
        }
    }

    private SideEffectDispatchResult Unknown(
        DeviceSideEffectDispatch dispatch,
        string detail,
        string? protocolCode = null) => new(
        Guid.NewGuid(),
        dispatch.DispatchId,
        dispatch.EffectId,
        dispatch.CommandId,
        SideEffectOutcome.DispatchedButUnknown,
        timeProvider.GetUtcNow(),
        protocolCode,
        detail);

    private Task DelayAsync(CancellationToken cancellationToken) =>
        Task.Delay(
            TimeSpan.FromMilliseconds(options.Value.OutboxPollIntervalMilliseconds),
            timeProvider,
            cancellationToken);

    private static Task RetryDelayAsync(int attempt, CancellationToken cancellationToken)
    {
        var exponent = Math.Min(Math.Max(attempt - 1, 0), 6);
        var delay = TimeSpan.FromMilliseconds(Math.Min(100 * Math.Pow(2, exponent), 5_000));
        return Task.Delay(delay, cancellationToken);
    }
}
