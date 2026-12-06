using Domec.DPS.Domain.Production;
using SqlSugar;

namespace Domec.DPS.Persistence.SqlSugar.Production;

internal sealed class DatabasePalletStationTopologyProvider(ISqlSugarClient database) : IPalletStationTopologyProvider
{
    private readonly object _gate = new();
    private Topology? _snapshot;

    public IReadOnlyList<string> GetAllStationIds() => Read().StationIds;

    public IReadOnlyList<string> GetBoundStationIds() => Read().BoundStationIds;

    public bool TryGetIndex(string? stationId, out int index) =>
        Read().StationIndexes.TryGetValue(stationId?.Trim() ?? string.Empty, out index);

    public int GetIndex(string? stationId) =>
        TryGetIndex(stationId, out var index) ? index : throw new ArgumentOutOfRangeException(nameof(stationId));

    public string GetStationId(int index) =>
        Read().IndexedStations.TryGetValue(index, out var stationId)
            ? stationId
            : throw new ArgumentOutOfRangeException(nameof(index));

    public bool IsValidIndex(int index) => Read().IndexedStations.ContainsKey(index);

    internal void Invalidate()
    {
        lock (_gate)
        {
            _snapshot = null;
        }
    }

    private Topology Read()
    {
        lock (_gate)
        {
            if (_snapshot is not null) return _snapshot;

            var stations = database.Queryable<PalletStationEntity>()
                .OrderBy(station => station.DisplayOrder)
                .OrderBy(station => station.PalletStationId)
                .Select(station => new PalletStationEntity
                {
                    PalletStationId = station.PalletStationId,
                    PlcIndex = station.PlcIndex,
                })
                .ToList();
            var indexedStations = stations.Where(station => station.PlcIndex.HasValue)
                .ToDictionary(station => station.PlcIndex!.Value, station => station.PalletStationId);
            _snapshot = new Topology(
                Array.AsReadOnly(stations.Select(station => station.PalletStationId).ToArray()),
                Array.AsReadOnly(indexedStations.OrderBy(entry => entry.Key).Select(entry => entry.Value).ToArray()),
                indexedStations.ToDictionary(entry => entry.Value, entry => entry.Key, StringComparer.OrdinalIgnoreCase),
                indexedStations);
            return _snapshot;
        }
    }

    private sealed record Topology(
        IReadOnlyList<string> StationIds,
        IReadOnlyList<string> BoundStationIds,
        IReadOnlyDictionary<string, int> StationIndexes,
        IReadOnlyDictionary<int, string> IndexedStations);
}
