using Domec.DPS.Runtime.Devices;
using Xunit;

namespace Domec.DPS.Runtime.Tests;

public sealed class PalletPresenceObservationStoreTests
{
    private sealed class ManualTimeProvider : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 12, 16, 8, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan duration) => _now += duration;
    }

    [Fact]
    public void MissingOrUnknownObservationReturnsNull()
    {
        var time = new ManualTimeProvider();
        var store = new PalletPresenceObservationStore(time);

        Assert.Null(store.GetObservedPresent("A101"));

        store.Record("A101", null, time.GetUtcNow());
        Assert.Null(store.GetObservedPresent("A101"));
    }

    [Fact]
    public void GoodObservationExpiresAfterMaxAge()
    {
        var time = new ManualTimeProvider();
        var store = new PalletPresenceObservationStore(time);
        store.Record("B110", true, time.GetUtcNow());

        Assert.True(store.GetObservedPresent("b110"));

        time.Advance(PalletPresenceObservationStore.MaxObservationAge + TimeSpan.FromMilliseconds(1));
        Assert.Null(store.GetObservedPresent("B110"));
    }
}
