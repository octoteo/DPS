using System.Globalization;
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
    private static readonly JsonSerializerOptions JsonOptions = CreateJsonOptions();

    /// <summary>
    /// 与 PalletCycleEntity / RecipeVersionEntity 的序列化配置保持一致。
    ///
    /// 为何必须加 JsonStringEnumConverter：
    /// recipe_snapshot_json 里的 rotation 等字段存的是枚举名字符串（如 "Deg0"）。
    /// 若读取时没有该转换器，ToDomain 会在反序列化阶段直接抛 JsonException。
    /// 此前的写路径都用实体自带的 options（含转换器），读路径却用这份裸 options，
    /// 导致“写得进读不出”的不对称缺陷。
    /// </summary>
    private static JsonSerializerOptions CreateJsonOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        options.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter());
        return options;
    }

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
        else if (!query.IncludeDeleted)
        {
            // 未显式指定状态且不要求包含已删除 → 台账默认视图排除软删除单据。
            // 为何放在 else 分支：若调用方显式查询 status=Deleted，必须能查到，
            // 无条件排除会让追溯查询永远返回空。
            source = source.Where(entity => entity.Status != "Deleted");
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
        else if (!query.IncludeDeleted)
        {
            // 与 ApplyOrderFilters 保持完全一致的口径，否则箱数合计会与列表条目对不上。
            conditions.Add("c.status <> 'Deleted'");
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

    /// <summary>
    /// 保存单据编辑结果（托盘改绑 / 成品变更 / 备注）。
    ///
    /// 为何不直接复用 PersistCycle：PersistCycle 面向「码放过程中随工位一起保存」的场景，
    /// 需要一个已存在的工位聚合根来构造 Outbox 事件。单据编辑不涉及工位状态变更，
    /// 但必须受 expectedVersion 乐观锁保护，否则并发编辑会覆盖对方的修改。
    /// 同时在同一事务内写入 PalletStationChanged 实时事件，让其他终端即时刷新台账。
    /// </summary>
    public ValueTask UpdatePalletCycleAsync(
        PalletCycle cycle,
        long expectedVersion,
        RuntimeEventCursor cursor,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var stationEntity = database.Queryable<PalletStationEntity>()
            .InSingle(cycle.PalletStationId.Trim().ToUpperInvariant());
        if (stationEntity is null)
        {
            throw new DomainRuleException(
                "PalletStationNotFound",
                $"未找到单据所属工位「{cycle.PalletStationId}」，无法保存编辑。");
        }
        // 事件载荷必须描述工位「当前实际承载的周期」：编辑历史单据时工位可能已运行新周期，
        // 若把被编辑单据的箱数填进当前周期的 palletCycleId 会产生自相矛盾的投影。
        var stationPlacedCount = CountCurrentCyclePlacements(stationEntity.CurrentCycleId);
        var outbox = PalletChangedOutbox(stationEntity, stationPlacedCount, cycle.UpdatedAt, cursor);
        ExecuteAtomic(
            "单据编辑保存事务失败，已回滚。",
            () =>
            {
                var entity = PalletCycleEntity.FromDomain(cycle, JsonOptions);
                var updated = database.Updateable(entity)
                    .Where(current => current.PalletCycleId == entity.PalletCycleId && current.Version == expectedVersion)
                    .ExecuteCommand();
                if (updated != 1)
                {
                    throw new DomainRuleException(
                        "PalletCycleVersionConflict",
                        "该单据已被其他操作员修改，请刷新台账后重试。");
                }
            },
            outbox);
        return ValueTask.CompletedTask;
    }

    /// <summary>
    /// 批量软删除/物理删除单据。
    ///
    /// 两个不可省略的步骤（Why）：
    /// 1. 物理删除前必须先清 pallet_placements——该表对 pallet_cycles 的外键是
    ///    onDelete=NO ACTION，先删主行会直接触发外键报错。
    /// 2. 删除后必须复位引用该单据的工位——pallet_stations.current_cycle_id 指向单据，
    ///    只删单据会让工位永久卡在 Active，再也无法开新单。这是最隐蔽且后果最严重的陷阱。
    /// </summary>
    public ValueTask<IReadOnlyList<string>> BatchDeletePalletCyclesAsync(
        IReadOnlyList<(PalletCycle Cycle, long ExpectedVersion)> toSoftDelete,
        IReadOnlyList<(PalletCycle Cycle, long ExpectedVersion)> toPhysicalDelete,
        string actorUserId,
        string reason,
        RuntimeEventCursor cursor,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (toSoftDelete.Count == 0 && toPhysicalDelete.Count == 0)
        {
            return ValueTask.FromResult<IReadOnlyList<string>>([]);
        }

        var now = DateTimeOffset.UtcNow;
        var nowText = now.ToString("O");
        var affectedStations = new List<string>();
        var result = database.Ado.UseTran(() =>
        {
            foreach (var (cycle, expectedVersion) in toSoftDelete)
            {
                var cycleId = cycle.Id.ToString("D");
                var updated = database.Ado.ExecuteCommand(
                    """
                    UPDATE pallet_cycles
                    SET status = 'Deleted',
                        deleted_by = @deletedBy,
                        delete_reason = @reason,
                        deleted_at = @now,
                        updated_at = @now,
                        version = version + 1
                    WHERE pallet_cycle_id = @id AND version = @expectedVersion;
                    """,
                    new SugarParameter("@id", cycleId),
                    new SugarParameter("@expectedVersion", expectedVersion),
                    new SugarParameter("@deletedBy", actorUserId),
                    new SugarParameter("@reason", reason),
                    new SugarParameter("@now", nowText));
                if (updated != 1)
                {
                    throw new DomainRuleException(
                        "PalletCycleVersionConflict",
                        $"单据「{cycle.DocumentNo}」已被其他操作员修改，请刷新台账后重试。");
                }

                // 软删除后工位不再持有有效作业，同样需要复位，否则工位无法开新单。
                var resetStationId = ResetStationsReferencing(cycleId, nowText);
                if (resetStationId is not null)
                {
                    affectedStations.Add(resetStationId);
                }
            }

            foreach (var (cycle, expectedVersion) in toPhysicalDelete)
            {
                var cycleId = cycle.Id.ToString("D");

                // 先校验版本，避免删掉别人刚改过的单据。
                // 为何用 SELECT 而不是 GetLong：GetLong 走的是非事务连接，
                // 在 UseTran 内部会拿到事务外的快照，导致版本判定与实际删除不一致。
                var versionScalar = database.Ado.GetScalar(
                    "SELECT version FROM pallet_cycles WHERE pallet_cycle_id = @id;",
                    new SugarParameter("@id", cycleId));
                if (versionScalar is null || versionScalar == DBNull.Value)
                {
                    throw new DomainRuleException(
                        "PalletCycleNotFound",
                        $"单据「{cycle.DocumentNo}」已不存在，可能已被其他操作员删除，请刷新台账后重试。");
                }
                var currentVersion = Convert.ToInt64(versionScalar, CultureInfo.InvariantCulture);
                if (currentVersion != expectedVersion)
                {
                    throw new DomainRuleException(
                        "PalletCycleVersionConflict",
                        $"单据「{cycle.DocumentNo}」已被其他操作员修改，请刷新台账后重试。");
                }

                // 顺序不可颠倒：先清子表，再删主表，否则触发外键约束。
                database.Ado.ExecuteCommand(
                    "DELETE FROM pallet_placements WHERE pallet_cycle_id = @id;",
                    new SugarParameter("@id", cycleId));
                var deleted = database.Ado.ExecuteCommand(
                    "DELETE FROM pallet_cycles WHERE pallet_cycle_id = @id AND version = @expectedVersion;",
                    new SugarParameter("@id", cycleId),
                    new SugarParameter("@expectedVersion", expectedVersion));
                if (deleted != 1)
                {
                    throw new DomainRuleException(
                        "PalletCycleVersionConflict",
                        $"单据「{cycle.DocumentNo}」删除时已被其他操作员修改，请刷新台账后重试。");
                }

                var resetStationId = ResetStationsReferencing(cycleId, nowText);
                if (resetStationId is not null)
                {
                    affectedStations.Add(resetStationId);
                }
            }

            // 在同一事务内写入 PalletStationChanged 实时事件：
            // 其他终端据此刷新台账/工位投影，避免只能靠手动刷新感知编辑或删除。
            // ux_outbox_events_epoch_sequence 要求 (server_epoch, stream_sequence) 全局唯一，
            // 批量删除只持有一个 cursor，因此按现有架构（同条码/物料清单批量）仅发一个代表事件；
            // 前端对任意 PalletStationChanged 递增全局 palletProjectionRevision 并重拉台账/工位全量投影，
            // 所以一个代表工位事件即可覆盖多工位变化，不能为每个工位复用同一序号。
            // 代表工位优先取实际被复位的工位；若删除的是历史单据且没有任何工位被复位，
            // 则取首条单据所属工位仅作为刷新脉冲（载荷读取其当前真实状态，不伪造变更）。
            var representativeStationId = affectedStations.FirstOrDefault()
                ?? toSoftDelete.Select(item => item.Cycle.PalletStationId).FirstOrDefault()
                ?? toPhysicalDelete.Select(item => item.Cycle.PalletStationId).FirstOrDefault();
            if (!string.IsNullOrWhiteSpace(representativeStationId))
            {
                var stationEntity = database.Queryable<PalletStationEntity>()
                    .InSingle(representativeStationId.Trim().ToUpperInvariant());
                if (stationEntity is not null)
                {
                    var totalPlaced = CountCurrentCyclePlacements(stationEntity.CurrentCycleId);
                    database.Insertable(PalletChangedOutbox(stationEntity, totalPlaced, now, cursor)).ExecuteCommand();
                }
            }
        });

        if (result.IsSuccess)
        {
            topology.Invalidate();
            return ValueTask.FromResult<IReadOnlyList<string>>(
                affectedStations.Distinct(StringComparer.OrdinalIgnoreCase).ToArray());
        }
        if (result.ErrorException is DomainRuleException domain)
        {
            throw domain;
        }
        throw new InvalidOperationException("单据删除事务失败，已回滚。", result.ErrorException);
    }

    /// <summary>
    /// 将引用指定单据的工位复位为空闲。
    ///
    /// 保留 is_pallet_present 与 pallet_id：托盘物理上仍在工位上，
    /// 只是不再承载任何作业。若一并清掉，操作员会看到“托盘消失”的假象。
    /// </summary>
    private string? ResetStationsReferencing(string palletCycleId, string now)
    {
        // 使用 GetScalar 而非 GetString：无行时 GetString 会返回 null 或抛异常，
        // 而 GetScalar 明确返回 null/DBNull，便于安全处理“无工位引用”的正常场景。
        var stationScalar = database.Ado.GetScalar(
            "SELECT pallet_station_id FROM pallet_stations WHERE current_cycle_id = @id LIMIT 1;",
            new SugarParameter("@id", palletCycleId));
        var stationId = stationScalar is null || stationScalar == DBNull.Value
            ? null
            : Convert.ToString(stationScalar, CultureInfo.InvariantCulture);
        database.Ado.ExecuteCommand(
            """
            UPDATE pallet_stations
            SET state = 'Empty',
                current_cycle_id = NULL,
                blocked_reason = NULL,
                state_version = state_version + 1,
                updated_at = @now
            WHERE current_cycle_id = @id;
            """,
            new SugarParameter("@id", palletCycleId),
            new SugarParameter("@now", now));
        return string.IsNullOrWhiteSpace(stationId) ? null : stationId.Trim().ToUpperInvariant();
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

    private static OutboxEventEntity PalletChangedOutbox(
        PalletStationEntity station,
        int totalPlacedCount,
        DateTimeOffset occurredAt,
        RuntimeEventCursor cursor) => new()
    {
        EventId = Guid.NewGuid().ToString("D"),
        AggregateId = station.PalletStationId,
        AggregateType = "PalletStation",
        EventType = "PalletStationChanged",
        PayloadJson = JsonSerializer.Serialize(new
        {
            palletStationId = station.PalletStationId,
            StateVersion = station.StateVersion,
            state = station.State,
            palletCycleId = station.CurrentCycleId,
            totalPlacedCount,
            IsEnabled = station.IsEnabled,
            IsPalletPresent = station.IsPalletPresent,
        }, JsonOptions),
        OccurredAt = occurredAt.ToString("O"),
        ServerEpoch = cursor.ServerEpoch,
        SnapshotVersion = cursor.SnapshotVersion,
        StreamSequence = cursor.StreamSequence,
        Attempts = 0,
    };

    private int CountCurrentCyclePlacements(string? currentCycleId)
    {
        if (string.IsNullOrWhiteSpace(currentCycleId))
        {
            return 0;
        }

        return database.Ado.GetInt(
            "SELECT COUNT(*) FROM pallet_placements WHERE pallet_cycle_id = @cycleId;",
            new SugarParameter("@cycleId", currentCycleId));
    }

    private static DomainRuleException PalletVersionConflict(string stationId, long expectedVersion) => new(
        "PalletStationVersionConflict",
        $"PalletStation '{stationId}' no longer has expected StateVersion {expectedVersion}.");
}
