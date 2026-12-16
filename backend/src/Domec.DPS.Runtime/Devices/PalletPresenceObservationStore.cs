using System.Collections.Concurrent;
using Domec.DPS.Application.Production;

namespace Domec.DPS.Runtime.Devices;

/// <summary>
/// 保留观察器最近一次读取结果。超过有效时限后不再给出旧值，由调用方显示为未知。
/// </summary>
public sealed class PalletPresenceObservationStore : IPalletPresenceObservationStore
{
    public static readonly TimeSpan MaxObservationAge = TimeSpan.FromSeconds(3);

    private sealed record Entry(bool? ObservedPresent, DateTimeOffset ObservedAt);

    private readonly ConcurrentDictionary<string, Entry> _entries =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly TimeProvider _timeProvider;

    public PalletPresenceObservationStore(TimeProvider timeProvider)
    {
        _timeProvider = timeProvider;
    }

    public void Record(string palletStationId, bool? observedPresent, DateTimeOffset observedAt)
    {
        if (string.IsNullOrWhiteSpace(palletStationId))
        {
            return;
        }

        _entries[palletStationId.Trim()] = new Entry(observedPresent, observedAt);
    }

    public bool? GetObservedPresent(string palletStationId)
    {
        if (string.IsNullOrWhiteSpace(palletStationId) ||
            !_entries.TryGetValue(palletStationId.Trim(), out var entry) ||
            entry.ObservedPresent is null)
        {
            return null;
        }

        var age = _timeProvider.GetUtcNow() - entry.ObservedAt;
        return age <= MaxObservationAge ? entry.ObservedPresent : null;
    }
}
