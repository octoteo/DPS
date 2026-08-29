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
    ILogger<DeviceSideEffectDispatchWorker> logger) : BackgroundService
{
    private readonly ISideEffectResultObserver[] _resultObservers = resultObservers.ToArray();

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
            if (result.Outcome == SideEffectOutcome.NotDispatched)
            {
                await DelayAsync(stoppingToken).ConfigureAwait(false);
            }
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
