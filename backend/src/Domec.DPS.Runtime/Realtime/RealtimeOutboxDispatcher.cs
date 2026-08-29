using Domec.DPS.Application.Realtime;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Runtime.Commands;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Domec.DPS.Runtime.Realtime;

internal sealed class RealtimeOutboxDispatcher(
    IRealtimeOutboxStore outbox,
    IRealtimeEventPublisher publisher,
    IRuntimeVersionClock versionClock,
    TimeProvider timeProvider,
    IOptions<RuntimeOptions> options,
    RealtimeDeliveryHealthState deliveryHealth,
    IHostApplicationLifetime applicationLifetime,
    ILogger<RealtimeOutboxDispatcher> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var pollInterval = TimeSpan.FromMilliseconds(options.Value.OutboxPollIntervalMilliseconds);
        while (!stoppingToken.IsCancellationRequested)
        {
            var dispatchedAny = await DispatchBatchAsync(stoppingToken).ConfigureAwait(false);
            if (!dispatchedAny)
            {
                await Task.Delay(pollInterval, timeProvider, stoppingToken).ConfigureAwait(false);
            }
        }
    }

    private async Task<bool> DispatchBatchAsync(CancellationToken cancellationToken)
    {
        IReadOnlyList<PendingRealtimeNotification> pending;
        try
        {
            pending = await outbox.GetPendingAsync(
                versionClock.ServerEpoch,
                options.Value.OutboxBatchSize,
                cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (InvalidDataException exception)
        {
            deliveryHealth.MarkFailedCycle("RealtimeDeliveryInvariantViolated");
            RuntimeLog.OutboxInvariantViolated(logger, exception);
            applicationLifetime.StopApplication();
            return false;
        }
        catch (Exception exception)
        {
            deliveryHealth.MarkFailedCycle("RealtimeDeliveryReadFailed");
            RuntimeLog.OutboxReadFailed(logger, exception);
            return false;
        }

        foreach (var item in pending)
        {
            try
            {
                await publisher.PublishAsync(item.Notification, cancellationToken).ConfigureAwait(false);
                await outbox.MarkPublishedAsync(
                    item.EventId,
                    timeProvider.GetUtcNow(),
                    cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                deliveryHealth.MarkFailedCycle("RealtimeDeliveryPublishFailed");
                RuntimeLog.OutboxPublishFailed(
                    logger,
                    item.EventId,
                    NotificationId(item.Notification),
                    item.Attempts + 1,
                    exception);
                try
                {
                    await outbox.MarkFailedAsync(
                        item.EventId,
                        exception.Message,
                        cancellationToken).ConfigureAwait(false);
                }
                catch (Exception persistenceException) when (persistenceException is not OperationCanceledException)
                {
                    RuntimeLog.OutboxFailureRecordFailed(logger, item.EventId, persistenceException);
                }

                await Task.Delay(
                    RetryDelay(item.Attempts + 1),
                    timeProvider,
                    cancellationToken).ConfigureAwait(false);
                return false;
            }
        }

        deliveryHealth.MarkSuccessfulCycle(
            pending.Count,
            pending.Count == options.Value.OutboxBatchSize);
        return pending.Count > 0;
    }

    private TimeSpan RetryDelay(int attempt)
    {
        var exponent = Math.Min(Math.Max(attempt - 1, 0), 7);
        var delayMilliseconds = options.Value.OutboxPollIntervalMilliseconds * Math.Pow(2, exponent);
        return TimeSpan.FromMilliseconds(Math.Min(delayMilliseconds, 5_000));
    }

    private static Guid NotificationId(RealtimeNotification notification) => notification switch
    {
        CommandStateNotification command => command.CommandId,
        RecipeVersionNotification recipe => recipe.RecipeVersionId,
        BatchNotification batch => batch.BatchId,
        PalletStationNotification pallet => pallet.PalletCycleId ?? Guid.Empty,
        _ => Guid.Empty,
    };
}
