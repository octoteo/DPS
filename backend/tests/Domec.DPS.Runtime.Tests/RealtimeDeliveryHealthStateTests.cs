using Microsoft.Extensions.Options;

namespace Domec.DPS.Runtime.Tests;

public sealed class RealtimeDeliveryHealthStateTests
{
    [Fact]
    public void RequiresSuccessfulCycleAndDetectsFailureStalenessAndRecovery()
    {
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 8, 11, 1, 0, 0, TimeSpan.Zero));
        var state = new Realtime.RealtimeDeliveryHealthState(
            clock,
            Options.Create(new RuntimeOptions
            {
                OutboxBatchSize = 32,
                OutboxPollIntervalMilliseconds = 10,
                OutboxHealthStaleAfterMilliseconds = 1_000,
            }));

        Assert.False(state.GetStatus().Ready);
        Assert.Equal("RealtimeDeliveryNotInitialized", state.GetStatus().DisabledReason);

        state.MarkSuccessfulCycle(batchSize: 32, batchSaturated: true);
        var ready = state.GetStatus();
        Assert.True(ready.Ready);
        Assert.Equal(32, ready.LastBatchSize);
        Assert.True(ready.LastBatchSaturated);

        state.MarkFailedCycle("RealtimeDeliveryPublishFailed");
        var failed = state.GetStatus();
        Assert.False(failed.Ready);
        Assert.Equal(1, failed.ConsecutiveFailures);
        Assert.Equal("RealtimeDeliveryPublishFailed", failed.DisabledReason);

        state.MarkSuccessfulCycle(batchSize: 0, batchSaturated: false);
        Assert.True(state.GetStatus().Ready);
        clock.Advance(TimeSpan.FromMilliseconds(1_001));
        Assert.Equal("RealtimeDeliveryStale", state.GetStatus().DisabledReason);

        state.MarkSuccessfulCycle(batchSize: 1, batchSaturated: false);
        Assert.True(state.GetStatus().Ready);
    }

    private sealed class MutableTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        private DateTimeOffset _utcNow = utcNow;

        public override DateTimeOffset GetUtcNow() => _utcNow;

        public void Advance(TimeSpan duration) => _utcNow = _utcNow.Add(duration);
    }
}
