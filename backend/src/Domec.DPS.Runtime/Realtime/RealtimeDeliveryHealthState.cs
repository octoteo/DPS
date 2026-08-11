using Domec.DPS.Application.Realtime;
using Microsoft.Extensions.Options;

namespace Domec.DPS.Runtime.Realtime;

internal sealed class RealtimeDeliveryHealthState(
    TimeProvider timeProvider,
    IOptions<RuntimeOptions> options) : IRealtimeDeliveryHealthReader
{
    private readonly Lock _gate = new();
    private DateTimeOffset? _lastSuccessfulCycleAt;
    private DateTimeOffset? _lastAttemptAt;
    private int _consecutiveFailures;
    private int _lastBatchSize;
    private bool _lastBatchSaturated;
    private string? _failureCode;

    public RealtimeDeliveryHealth GetStatus()
    {
        lock (_gate)
        {
            var now = timeProvider.GetUtcNow();
            var staleAfter = TimeSpan.FromMilliseconds(options.Value.OutboxHealthStaleAfterMilliseconds);
            if (_consecutiveFailures > 0)
            {
                return Snapshot(ready: false, _failureCode ?? "RealtimeDeliveryFailed");
            }

            if (_lastSuccessfulCycleAt is null)
            {
                return Snapshot(ready: false, "RealtimeDeliveryNotInitialized");
            }

            if (now - _lastSuccessfulCycleAt > staleAfter)
            {
                return Snapshot(ready: false, "RealtimeDeliveryStale");
            }

            return Snapshot(ready: true, disabledReason: null);
        }
    }

    internal void MarkSuccessfulCycle(int batchSize, bool batchSaturated)
    {
        lock (_gate)
        {
            var now = timeProvider.GetUtcNow();
            _lastSuccessfulCycleAt = now;
            _lastAttemptAt = now;
            _consecutiveFailures = 0;
            _lastBatchSize = batchSize;
            _lastBatchSaturated = batchSaturated;
            _failureCode = null;
        }
    }

    internal void MarkFailedCycle(string failureCode)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(failureCode);
        lock (_gate)
        {
            _lastAttemptAt = timeProvider.GetUtcNow();
            _consecutiveFailures++;
            _failureCode = failureCode;
        }
    }

    private RealtimeDeliveryHealth Snapshot(bool ready, string? disabledReason) => new(
        ready,
        _lastSuccessfulCycleAt,
        _lastAttemptAt,
        _consecutiveFailures,
        _lastBatchSize,
        _lastBatchSaturated,
        disabledReason);
}
