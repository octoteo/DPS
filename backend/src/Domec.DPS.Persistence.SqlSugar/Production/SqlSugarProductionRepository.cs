using System.Text.Json;
using Domec.DPS.Application.Production;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Domain.Common;
using Domec.DPS.Domain.Production;
using Domec.DPS.Persistence.SqlSugar.Commands;
using SqlSugar;

namespace Domec.DPS.Persistence.SqlSugar.Production;

internal sealed class SqlSugarProductionRepository(
    ISqlSugarClient database, DatabasePalletStationTopologyProvider topology) : IProductionRepository
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public ValueTask<PalletStation?> FindPalletStationAsync(
        string palletStationId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(palletStationId)) return ValueTask.FromResult<PalletStation?>(null);
        var entity = database.Queryable<PalletStationEntity>().InSingle(palletStationId.Trim().ToUpperInvariant());
        return ValueTask.FromResult(entity is null ? null : ToDomain(entity));
    }

    public ValueTask<IReadOnlyList<PalletStation>> ReadPalletStationsAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        IReadOnlyList<PalletStation> stations = database.Queryable<PalletStationEntity>()
            .OrderBy(entity => entity.PalletStationId, OrderByType.Asc)
            .ToList()
            .Select(ToDomain)
            .ToArray();
        return ValueTask.FromResult(stations);
    }

    public ValueTask<IReadOnlyList<PalletStation>> ReadBoundPalletStationsAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var ids = topology.GetBoundStationIds().ToArray();
        if (ids.Length == 0) return ValueTask.FromResult<IReadOnlyList<PalletStation>>([]);
        IReadOnlyList<PalletStation> stations = database.Queryable<PalletStationEntity>()
            .Where(entity => entity.PlcIndex != null && ids.Contains(entity.PalletStationId))
            .OrderBy(entity => entity.PlcIndex)
            .ToList()
            .Select(ToDomain)
            .ToArray();
        return ValueTask.FromResult(stations);
    }

    public ValueTask<PalletCycle?> FindPalletCycleAsync(Guid palletCycleId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var entity = database.Queryable<PalletCycleEntity>().InSingle(palletCycleId.ToString("D"));
        return ValueTask.FromResult(entity is null ? null : ToDomain(entity));
    }

    public ValueTask<PalletCyclePage> ReadCompletedPalletCyclesAsync(int page, int pageSize, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var source = database.Queryable<PalletCycleEntity>().Where(entity => entity.EndedAt != null);
        var total = source.Count();
        var items = source.OrderByDescending(entity => entity.EndedAt).OrderByDescending(entity => entity.PalletCycleId)
            .ToPageList(page, pageSize).Select(ToDomain).ToArray();
        var materialTotals = database.Ado.SqlQuery<CompletedMaterialTotalRow>(
            """
            SELECT c.finished_material_code AS FinishedMaterialCode,
                   MAX(c.finished_material_name) AS FinishedMaterialName,
                   COUNT(DISTINCT c.pallet_cycle_id) AS Pallets,
                   COUNT(p.global_sequence) AS Boxes
            FROM pallet_cycles c
            LEFT JOIN pallet_placements p ON p.pallet_cycle_id = c.pallet_cycle_id
            WHERE c.ended_at IS NOT NULL
            GROUP BY c.finished_material_code COLLATE NOCASE
            ORDER BY Boxes DESC, FinishedMaterialCode;
            """).Select(row => new CompletedMaterialTotal(row.FinishedMaterialCode, row.FinishedMaterialName, row.Pallets, row.Boxes))
            .ToArray();
        return ValueTask.FromResult(new PalletCyclePage(items, page, pageSize, total, materialTotals));
    }

    public ValueTask RegisterPalletStationAsync(PalletStation station, RuntimeEventCursor cursor, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (database.Queryable<PalletStationEntity>().Any(entity => entity.PalletStationId == station.Id))
        {
            throw new DomainRuleException("StationAlreadyRegistered", $"工位「{station.Id}」已登记，请使用其他工位号。");
        }
        ExecuteAtomic("登记工位失败。",
            () => database.Insertable(PalletStationEntity.FromDomain(station)).ExecuteCommand(),
            PalletChangedOutbox(station, cursor));
        topology.Invalidate();
        return ValueTask.CompletedTask;
    }

    public ValueTask StartPalletCycleAsync(
        PalletStation station,
        long expectedStateVersion,
        RuntimeEventCursor cursor,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var cycle = station.CurrentCycle
            ?? throw new DomainRuleException("PalletCycleRequired", "PalletStation has no cycle to persist.");
        ExecuteAtomic(
            "PalletCycle start transaction failed.",
            () =>
            {
                database.Insertable(PalletCycleEntity.FromDomain(cycle, JsonOptions)).ExecuteCommand();
                var entity = PalletStationEntity.FromDomain(station);
                var updated = database.Updateable(entity)
                    .Where(current =>
                        current.PalletStationId == entity.PalletStationId &&
                        current.StateVersion == expectedStateVersion &&
                        current.State == "Empty")
                    .ExecuteCommand();
                if (updated != 1)
                {
                    throw PalletVersionConflict(station.Id, expectedStateVersion);
                }
            },
            PalletChangedOutbox(station, cursor));
        return ValueTask.CompletedTask;
    }

    public ValueTask UpdatePalletStationAsync(
        PalletStation station,
        long expectedStateVersion,
        RuntimeEventCursor cursor,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ExecuteAtomic(
            "PalletStation update transaction failed.",
            () =>
            {
                if (station.CurrentCycle is { } cycle)
                {
                    PersistCycle(cycle);
                }
                var entity = PalletStationEntity.FromDomain(station);
                var updated = database.Updateable(entity)
                    .Where(current =>
                        current.PalletStationId == entity.PalletStationId &&
                        current.StateVersion == expectedStateVersion)
                    .ExecuteCommand();
                if (updated != 1)
                {
                    throw PalletVersionConflict(station.Id, expectedStateVersion);
                }
            },
            PalletChangedOutbox(station, cursor));
        return ValueTask.CompletedTask;
    }

    public async ValueTask UpdatePalletStationConfigurationAsync(
        PalletStation station,
        long expectedStateVersion,
        RuntimeEventCursor cursor,
        CancellationToken cancellationToken)
    {
        await UpdatePalletStationAsync(station, expectedStateVersion, cursor, cancellationToken).ConfigureAwait(false);
        topology.Invalidate();
    }

    private sealed class CompletedMaterialTotalRow
    {
        public string FinishedMaterialCode { get; set; } = string.Empty;
        public string? FinishedMaterialName { get; set; }
        public int Pallets { get; set; }
        public long Boxes { get; set; }
    }

    private PalletStation ToDomain(PalletStationEntity station)
    {
        var cycle = station.CurrentCycleId is null
            ? null
            : database.Queryable<PalletCycleEntity>().InSingle(station.CurrentCycleId);
        return station.ToDomain(cycle is null ? null : ToDomain(cycle));
    }

    private PalletCycle ToDomain(PalletCycleEntity cycle)
    {
        var placements = database.Queryable<PalletPlacementEntity>()
            .Where(item => item.PalletCycleId == cycle.PalletCycleId)
            .OrderBy(item => item.GlobalSequence, OrderByType.Asc)
            .ToList();
        return cycle.ToDomain(placements, JsonOptions);
    }

    private void PersistCycle(PalletCycle cycle)
    {
        var current = database.Queryable<PalletCycleEntity>().InSingle(cycle.Id.ToString("D"))
            ?? throw new DomainRuleException("PalletCycleNotFound", $"PalletCycle '{cycle.Id}' was not found.");
        if (cycle.Version != current.Version)
        {
            if (cycle.Version != current.Version + 1)
            {
                throw new DomainRuleException(
                    "PalletCycleVersionConflict",
                    $"PalletCycle '{cycle.Id}' expected next version {current.Version + 1}, received {cycle.Version}.");
            }
            var entity = PalletCycleEntity.FromDomain(cycle, JsonOptions);
            var updated = database.Updateable(entity)
                .Where(item => item.PalletCycleId == entity.PalletCycleId && item.Version == current.Version)
                .ExecuteCommand();
            if (updated != 1)
            {
                throw new DomainRuleException("PalletCycleVersionConflict", $"PalletCycle '{cycle.Id}' changed concurrently.");
            }
        }

        foreach (var placement in cycle.Placements)
        {
            var persistedPlacementId = database.Ado.GetString(
                """
                SELECT placement_id
                FROM pallet_placements
                WHERE pallet_cycle_id = @cycleId
                  AND global_sequence = @globalSequence;
                """,
                new SugarParameter("@cycleId", cycle.Id.ToString("D")),
                new SugarParameter("@globalSequence", placement.GlobalSequence));
            if (!string.IsNullOrWhiteSpace(persistedPlacementId))
            {
                if (!string.Equals(
                    persistedPlacementId,
                    placement.PlacementId.ToString("D"),
                    StringComparison.Ordinal))
                {
                    throw new DomainRuleException(
                        "PalletPositionAlreadyOccupied",
                        $"Pallet position {placement.GlobalSequence} has a different persisted PlacementId.");
                }
                continue;
            }
            database.Insertable(PalletPlacementEntity.FromDomain(cycle.Id, placement)).ExecuteCommand();
        }
    }

    private void ExecuteAtomic(
        string failureMessage,
        Action write,
        OutboxEventEntity outbox)
    {
        var result = database.Ado.UseTran(() =>
        {
            write();
            database.Insertable(outbox).ExecuteCommand();
        });
        if (result.IsSuccess)
        {
            return;
        }
        if (result.ErrorException is DomainRuleException domain)
        {
            throw domain;
        }
        throw new InvalidOperationException(failureMessage, result.ErrorException);
    }

    internal static OutboxEventEntity PalletChangedOutbox(PalletStation station, RuntimeEventCursor cursor) => new()
    {
        EventId = Guid.NewGuid().ToString("D"),
        AggregateId = station.Id,
        AggregateType = "PalletStation",
        EventType = "PalletStationChanged",
        PayloadJson = JsonSerializer.Serialize(new
        {
            palletStationId = station.Id,
            station.StateVersion,
            state = station.State.ToString(),
            palletCycleId = station.CurrentCycle?.Id,
            totalPlacedCount = station.CurrentCycle?.TotalPlacedCount ?? 0,
            station.Configuration.IsEnabled,
            station.IsPalletPresent,
        }, JsonOptions),
        OccurredAt = station.UpdatedAt.ToString("O"),
        ServerEpoch = cursor.ServerEpoch,
        SnapshotVersion = cursor.SnapshotVersion,
        StreamSequence = cursor.StreamSequence,
        Attempts = 0,
    };

    private static DomainRuleException PalletVersionConflict(string stationId, long expectedVersion) => new(
        "PalletStationVersionConflict",
        $"PalletStation '{stationId}' no longer has expected StateVersion {expectedVersion}.");
}
