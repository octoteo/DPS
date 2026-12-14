using System.Text.Json;
using Domec.DPS.Application.Common;
using Domec.DPS.Application.Production;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Domain.Common;
using Domec.DPS.Domain.Pallets;
using Domec.DPS.Domain.Production;
using Domec.DPS.Persistence.SqlSugar.Commands;
using Domec.DPS.Persistence.SqlSugar.Common;
using Domec.DPS.Persistence.SqlSugar.Pallets;
using SqlSugar;

namespace Domec.DPS.Persistence.SqlSugar.Production;

internal sealed class SqlSugarProductionRepository(
    ISqlSugarClient database,
    DatabasePalletStationTopologyProvider topology,
    IDocumentNumberGenerator? documentNumberGenerator = null) : IProductionRepository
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
        var entities = database.Queryable<PalletStationEntity>()
            .OrderBy(entity => entity.PalletStationId, OrderByType.Asc)
            .ToList();
        return ValueTask.FromResult<IReadOnlyList<PalletStation>>(ToDomainBatch(entities));
    }

    public ValueTask<IReadOnlyList<PalletStation>> ReadBoundPalletStationsAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var ids = topology.GetBoundStationIds().ToArray();
        if (ids.Length == 0) return ValueTask.FromResult<IReadOnlyList<PalletStation>>([]);
        var entities = database.Queryable<PalletStationEntity>()
            .Where(entity => entity.PlcIndex != null && ids.Contains(entity.PalletStationId))
            .OrderBy(entity => entity.PlcIndex)
            .ToList();
        return ValueTask.FromResult<IReadOnlyList<PalletStation>>(ToDomainBatch(entities));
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

    public ValueTask<ProductionOrderPage> ReadProductionOrdersAsync(ProductionOrderQuery query, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var source = ApplyOrderFilters(database.Queryable<PalletCycleEntity>(), query);
        var total = source.Count();
        var entities = source
            .OrderByDescending(entity => entity.StartedAt)
            .OrderByDescending(entity => entity.PalletCycleId)
            .ToPageList(query.Page, query.PageSize);
        var items = ToCycleDomainBatch(entities);

        var summaryCycles = ApplyOrderFilters(database.Queryable<PalletCycleEntity>(), query)
            .Select(entity => entity.Status)
            .ToList();
        var activeCount = summaryCycles.Count(status =>
            status == nameof(PalletCycleStatus.Active) || status == nameof(PalletCycleStatus.Clearing));
        var completedCount = summaryCycles.Count(status =>
            status == nameof(PalletCycleStatus.Completed) || status == nameof(PalletCycleStatus.ForceEnded));
        var totalBoxes = CountFilteredBoxes(query);

        return ValueTask.FromResult(new ProductionOrderPage(
            items,
            query.Page,
            query.PageSize,
            total,
            new ProductionOrderSummary(summaryCycles.Count, activeCount, completedCount, totalBoxes)));
    }

    private static ISugarQueryable<PalletCycleEntity> ApplyOrderFilters(
        ISugarQueryable<PalletCycleEntity> source,
        ProductionOrderQuery query)
    {
        if (!string.IsNullOrWhiteSpace(query.BusinessDate))
        {
            var date = query.BusinessDate.Trim();
            source = source.Where(entity => entity.BusinessDate == date);
        }
        if (query.Status is { } status)
        {
            var statusStr = status.ToString();
            source = source.Where(entity => entity.Status == statusStr);
        }
        if (query.PalletId is { } palletId && palletId != Guid.Empty)
        {
            var palletIdStr = palletId.ToString("D");
            source = source.Where(entity => entity.PalletId == palletIdStr);
        }
        if (!string.IsNullOrWhiteSpace(query.PalletStationId))
        {
            var stationId = query.PalletStationId.Trim().ToUpperInvariant();
            source = source.Where(entity => entity.PalletStationId == stationId);
        }
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim();
            source = source.Where(entity =>
                (entity.DocumentNo != null && entity.DocumentNo.Contains(term)) ||
                entity.PalletStationId.Contains(term) ||
                entity.FinishedMaterialCode.Contains(term) ||
                (entity.FinishedMaterialName != null && entity.FinishedMaterialName.Contains(term)) ||
                (entity.PalletCode != null && entity.PalletCode.Contains(term)) ||
                (entity.PalletName != null && entity.PalletName.Contains(term)));
        }
        return source;
    }

    private long CountFilteredBoxes(ProductionOrderQuery query)
    {
        var conditions = new List<string>();
        var parameters = new List<SugarParameter>();
        if (!string.IsNullOrWhiteSpace(query.BusinessDate))
        {
            conditions.Add("c.business_date = @businessDate");
            parameters.Add(new SugarParameter("@businessDate", query.BusinessDate.Trim()));
        }
        if (query.Status is { } status)
        {
            conditions.Add("c.status = @status");
            parameters.Add(new SugarParameter("@status", status.ToString()));
        }
        if (query.PalletId is { } palletId && palletId != Guid.Empty)
        {
            conditions.Add("c.pallet_id = @palletId");
            parameters.Add(new SugarParameter("@palletId", palletId.ToString("D")));
        }
        if (!string.IsNullOrWhiteSpace(query.PalletStationId))
        {
            conditions.Add("c.pallet_station_id = @stationId");
            parameters.Add(new SugarParameter("@stationId", query.PalletStationId.Trim().ToUpperInvariant()));
        }
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            conditions.Add(
                """
                (INSTR(COALESCE(c.document_no, ''), @search) > 0
                 OR INSTR(c.pallet_station_id, @search) > 0
                 OR INSTR(c.finished_material_code, @search) > 0
                 OR INSTR(COALESCE(c.finished_material_name, ''), @search) > 0
                 OR INSTR(COALESCE(c.pallet_code, ''), @search) > 0
                 OR INSTR(COALESCE(c.pallet_name, ''), @search) > 0)
                """);
            parameters.Add(new SugarParameter("@search", query.Search.Trim()));
        }
        var whereSql = conditions.Count == 0 ? string.Empty : "WHERE " + string.Join(" AND ", conditions);
        return database.Ado.GetLong(
            $"""
            SELECT COUNT(p.global_sequence)
            FROM pallet_placements p
            INNER JOIN pallet_cycles c ON c.pallet_cycle_id = p.pallet_cycle_id
            {whereSql};
            """,
            parameters.ToArray());
    }

    private PalletCycle[] ToCycleDomainBatch(List<PalletCycleEntity> entities)
    {
        if (entities.Count == 0) return [];
        var cycleIds = entities.Select(entity => entity.PalletCycleId).ToArray();
        var placementLookup = database.Queryable<PalletPlacementEntity>()
            .Where(item => cycleIds.Contains(item.PalletCycleId))
            .OrderBy(item => item.GlobalSequence, OrderByType.Asc)
            .ToList()
            .ToLookup(item => item.PalletCycleId, StringComparer.OrdinalIgnoreCase);

        return entities.Select(entity =>
            entity.ToDomain(placementLookup[entity.PalletCycleId].ToArray(), JsonOptions)).ToArray();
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
                if (cycle.NeedsFormalDocumentNumber && documentNumberGenerator is not null)
                {
                    var docNo = documentNumberGenerator is SqlSugarDocumentNumberGenerator sqlGen
                        ? sqlGen.NextSync(DocumentNumberRule.ProductionOrder, cycle.StartedAt, cancellationToken)
                        : documentNumberGenerator.NextAsync(
                            DocumentNumberRule.ProductionOrder, cycle.StartedAt, cancellationToken).AsTask().GetAwaiter().GetResult();
                    cycle.AssignDocumentNo(docNo);
                }
                database.Insertable(PalletCycleEntity.FromDomain(cycle, JsonOptions)).ExecuteCommand();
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

    private PalletStation[] ToDomainBatch(List<PalletStationEntity> entities)
    {
        if (entities.Count == 0) return [];
        var palletIds = entities
            .Select(entity => entity.PalletId)
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var palletMap = palletIds.Length == 0
            ? new Dictionary<string, PalletStationPalletBinding>(StringComparer.OrdinalIgnoreCase)
            : database.Queryable<PalletEntity>()
                // 仅装配启用托盘：工位绑定的托盘停用后，binding 必须为空，
                // 否则前端会把该工位列为可开单候选（Boolean(s.pallet?.palletId) 成立），
                // 操作员选中后才被后端 RequireActivePalletSnapshotAsync 拒绝。
                // 这与后端开单校验保持同一语义，避免两处判定漂移。
                .Where(p => palletIds.Contains(p.PalletId) && p.Status == nameof(PalletStatus.Active))
                .ToList()
                .ToDictionary(
                    p => p.PalletId,
                    p => new PalletStationPalletBinding(
                        Guid.Parse(p.PalletId),
                        p.Code,
                        p.Name,
                        p.Area,
                        p.LengthMm is { } l ? (decimal)l : null,
                        p.WidthMm is { } w ? (decimal)w : null,
                        p.HeightMm is { } h ? (decimal)h : null,
                        p.MaxLoadKg is { } m ? (decimal)m : null),
                    StringComparer.OrdinalIgnoreCase);

        return entities.Select(entity =>
        {
            var cycle = entity.CurrentCycleId is null
                ? null
                : database.Queryable<PalletCycleEntity>().InSingle(entity.CurrentCycleId);
            PalletStationPalletBinding? binding = null;
            if (!string.IsNullOrWhiteSpace(entity.PalletId))
            {
                palletMap.TryGetValue(entity.PalletId, out binding);
            }
            return entity.ToDomain(cycle is null ? null : ToDomain(cycle), binding);
        }).ToArray();
    }

    private PalletStation ToDomain(PalletStationEntity station)
    {
        var cycle = station.CurrentCycleId is null
            ? null
            : database.Queryable<PalletCycleEntity>().InSingle(station.CurrentCycleId);
        PalletStationPalletBinding? binding = null;
        if (!string.IsNullOrWhiteSpace(station.PalletId))
        {
            // 同上：停用托盘不装配 binding，让前端与后端对「该工位能否开单」得出同一结论。
            var pallet = database.Queryable<PalletEntity>()
                .Where(p => p.PalletId == station.PalletId && p.Status == nameof(PalletStatus.Active))
                .First();
            if (pallet is not null)
            {
                binding = new PalletStationPalletBinding(
                    Guid.Parse(pallet.PalletId),
                    pallet.Code,
                    pallet.Name,
                    pallet.Area,
                    pallet.LengthMm is { } l ? (decimal)l : null,
                    pallet.WidthMm is { } w ? (decimal)w : null,
                    pallet.HeightMm is { } h ? (decimal)h : null,
                    pallet.MaxLoadKg is { } m ? (decimal)m : null);
            }
        }
        return station.ToDomain(cycle is null ? null : ToDomain(cycle), binding);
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
