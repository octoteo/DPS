using System.Text.Json;
using Domec.DPS.Application.Production;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Domain.Common;
using Domec.DPS.Domain.Production;
using Domec.DPS.Persistence.SqlSugar.Commands;
using SqlSugar;

namespace Domec.DPS.Persistence.SqlSugar.Production;

internal sealed class SqlSugarProductionRepository(ISqlSugarClient database) : IProductionRepository
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public ValueTask<Batch?> FindBatchAsync(Guid batchId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(database.Queryable<BatchEntity>()
            .InSingle(batchId.ToString("D"))?.ToDomain(JsonOptions));
    }

    public ValueTask<Batch?> FindActiveBatchAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(database.Queryable<BatchEntity>()
            .Where(entity => entity.Status == "Active")
            .First()?.ToDomain(JsonOptions));
    }

    public ValueTask<BatchPage> ReadBatchesAsync(BatchQuery query, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var source = database.Queryable<BatchEntity>();
        if (query.Status is not null)
        {
            var status = query.Status.Value.ToString();
            source = source.Where(entity => entity.Status == status);
        }
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var search = query.Search.Trim();
            source = source.Where(entity => entity.Code.Contains(search) || entity.Source.Contains(search));
        }
        var total = source.Count();
        var items = source
            .OrderBy(entity => entity.UpdatedAt, OrderByType.Desc)
            .OrderBy(entity => entity.BatchId, OrderByType.Desc)
            .ToPageList(query.Page, query.PageSize)
            .Select(entity => entity.ToDomain(JsonOptions))
            .ToArray();
        return ValueTask.FromResult(new BatchPage(items, query.Page, query.PageSize, total));
    }

    public ValueTask CreateBatchAsync(
        Batch batch,
        RuntimeEventCursor cursor,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ExecuteAtomic(
            "Batch persistence transaction failed.",
            () => database.Insertable(BatchEntity.FromDomain(batch, JsonOptions)).ExecuteCommand(),
            BatchChangedOutbox(batch, cursor),
            batch.Id,
            codeConflict: true);
        return ValueTask.CompletedTask;
    }

    public ValueTask UpdateBatchAsync(
        Batch batch,
        long expectedVersion,
        RuntimeEventCursor cursor,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ExecuteAtomic(
            "Batch persistence transaction failed.",
            () =>
            {
                if (batch.Status == BatchStatus.Active)
                {
                    var activeId = database.Queryable<BatchEntity>()
                        .Where(entity => entity.Status == "Active" && entity.BatchId != batch.Id.ToString("D"))
                        .Select(entity => entity.BatchId)
                        .First();
                    if (!string.IsNullOrWhiteSpace(activeId))
                    {
                        throw new DomainRuleException(
                            "ActiveBatchConflict",
                            $"Batch '{activeId}' is already Active.");
                    }
                }
                var entity = BatchEntity.FromDomain(batch, JsonOptions);
                var updated = database.Updateable(entity)
                    .Where(current => current.BatchId == entity.BatchId && current.Version == expectedVersion)
                    .ExecuteCommand();
                if (updated != 1)
                {
                    throw new DomainRuleException(
                        "BatchVersionConflict",
                        $"Batch '{batch.Id}' no longer has expected version {expectedVersion}.");
                }
            },
            BatchChangedOutbox(batch, cursor),
            batch.Id,
            codeConflict: false);
        return ValueTask.CompletedTask;
    }

    public ValueTask<PalletStation?> FindPalletStationAsync(
        string palletStationId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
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

    public ValueTask<PalletCycle?> FindPalletCycleAsync(Guid palletCycleId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var entity = database.Queryable<PalletCycleEntity>().InSingle(palletCycleId.ToString("D"));
        return ValueTask.FromResult(entity is null ? null : ToDomain(entity));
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
            PalletChangedOutbox(station, cursor),
            cycle.Id,
            codeConflict: false);
        return ValueTask.CompletedTask;
    }

    public ValueTask UpdatePalletStationAsync(
        PalletStation station,
        long expectedStateVersion,
        RuntimeEventCursor cursor,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var cycle = station.CurrentCycle
            ?? throw new DomainRuleException("PalletCycleRequired", "PalletStation has no current cycle.");
        ExecuteAtomic(
            "PalletStation update transaction failed.",
            () =>
            {
                PersistCycle(cycle);
                var entity = PalletStationEntity.FromDomain(station);
                var updated = database.Updateable(entity)
                    .Where(current =>
                        current.PalletStationId == entity.PalletStationId &&
                        current.StateVersion == expectedStateVersion &&
                        current.CurrentCycleId == entity.CurrentCycleId)
                    .ExecuteCommand();
                if (updated != 1)
                {
                    throw PalletVersionConflict(station.Id, expectedStateVersion);
                }
            },
            PalletChangedOutbox(station, cursor),
            cycle.Id,
            codeConflict: false);
        return ValueTask.CompletedTask;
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
        OutboxEventEntity outbox,
        Guid aggregateId,
        bool codeConflict)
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
        var detail = result.ErrorException?.ToString() ?? string.Empty;
        if (detail.Contains("ux_batches_single_active", StringComparison.OrdinalIgnoreCase) ||
            detail.Contains("UNIQUE constraint failed: batches.status", StringComparison.OrdinalIgnoreCase))
        {
            throw new DomainRuleException("ActiveBatchConflict", "Another Batch is already Active.");
        }
        if (codeConflict && detail.Contains("UNIQUE constraint failed: batches", StringComparison.OrdinalIgnoreCase))
        {
            throw new DomainRuleException("BatchCodeConflict", $"Batch '{aggregateId}' conflicts with an existing code.");
        }
        throw new InvalidOperationException(failureMessage, result.ErrorException);
    }

    private static OutboxEventEntity BatchChangedOutbox(Batch batch, RuntimeEventCursor cursor) => new()
    {
        EventId = Guid.NewGuid().ToString("D"),
        AggregateId = batch.Id.ToString("D"),
        AggregateType = "Batch",
        EventType = "BatchChanged",
        PayloadJson = JsonSerializer.Serialize(new
        {
            batchId = batch.Id,
            batch.Version,
            status = batch.Status.ToString(),
            batch.ActualQuantity,
        }, JsonOptions),
        OccurredAt = batch.UpdatedAt.ToString("O"),
        ServerEpoch = cursor.ServerEpoch,
        SnapshotVersion = cursor.SnapshotVersion,
        StreamSequence = cursor.StreamSequence,
        Attempts = 0,
    };

    private static OutboxEventEntity PalletChangedOutbox(PalletStation station, RuntimeEventCursor cursor) => new()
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
