using System.Text.Json;
using Domec.DPS.Application.Common;
using Domec.DPS.Application.Production;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Domain.Common;
using Domec.DPS.Domain.Production;
using Domec.DPS.Persistence.SqlSugar.Commands;
using Domec.DPS.Persistence.SqlSugar.Common;
using SqlSugar;

namespace Domec.DPS.Persistence.SqlSugar.Production;

internal sealed class SqlSugarInspectionRepository(
    ISqlSugarClient database,
    IDocumentNumberGenerator? documentNumberGenerator = null) : IInspectionRepository
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    // SqlSugar 对括号包裹的 OR 组翻译不可靠：机器人任务状态过滤统一用 In() 表达。
    private static readonly string[] ActiveRobotTaskStatuses = ["Submitted", "Executing"];
    private static readonly string[] UnfinishedRobotTaskStatuses = ["Planned", "Submitted", "Executing", "Unknown"];
    // 机械手仍实际持有纸箱的流程阶段：持箱、持箱待恢复放料。
    private static readonly string[] HeldBoxStages = ["HeldByRobot", "Placing"];

    private const string QrResultCursor = "qr-result";
    private const string WeightResultCursor = "weight-result";
    private const string RoutingResultCursor = "routing-result";

    public ValueTask<BarcodeLabel?> FindBarcodeLabelAsync(string barcode, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var identity = NormalizeBarcodeOrNull(barcode);
        if (identity is null)
        {
            return ValueTask.FromResult<BarcodeLabel?>(null);
        }
        var entity = database.Queryable<BarcodeLabelEntity>().InSingle(identity);
        return ValueTask.FromResult(entity is null ? null : entity.ToDomain(JsonOptions));
    }

    public ValueTask<BarcodeLabel?> FindFirstBarcodeLabelInStageAsync(LinePassStage stage, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var stageText = stage.ToString();
        var entity = database.Queryable<BarcodeLabelEntity>()
            .Where(item => item.LineStage == stageText)
            .OrderBy(item => item.UpdatedAt, OrderByType.Asc)
            .First();
        return ValueTask.FromResult(entity is null ? null : entity.ToDomain(JsonOptions));
    }

    public ValueTask<BarcodeLabel?> FindMatchingBarcodeLabelForCompletionAsync(
        string? barcode,
        WeightVerdict? physicalVerdict,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var stageText = LinePassStage.Judged.ToString();
        var identity = NormalizeBarcodeOrNull(barcode);

        // 1. 若显式携带条码，严格基于身份与阶段检索，绝不发生跨箱混淆
        if (identity is not null)
        {
            var entity = database.Queryable<BarcodeLabelEntity>()
                .Where(item => item.Barcode == identity && item.LineStage == stageText)
                .First();
            return ValueTask.FromResult(entity is null ? null : entity.ToDomain(JsonOptions));
        }

        // 2. 无条码时多条件匹配：
        //    第一优先级：Stage == Judged 且 Verdict == physicalVerdict（物理结果与上位机判定一致）
        //    第二优先级：Stage == Judged（容忍冲突比对，由领域层抛出 CompletionConflict）
        if (physicalVerdict is not null)
        {
            var verdictText = physicalVerdict.Value.ToString();
            var matched = database.Queryable<BarcodeLabelEntity>()
                .Where(item => item.LineStage == stageText && item.Verdict == verdictText)
                .OrderBy(item => item.UpdatedAt, OrderByType.Asc)
                .First();
            if (matched is not null)
            {
                return ValueTask.FromResult<BarcodeLabel?>(matched.ToDomain(JsonOptions));
            }
        }

        var fallback = database.Queryable<BarcodeLabelEntity>()
            .Where(item => item.LineStage == stageText)
            .OrderBy(item => item.UpdatedAt, OrderByType.Asc)
            .First();
        return ValueTask.FromResult(fallback is null ? null : fallback.ToDomain(JsonOptions));
    }

    public ValueTask<BarcodeLabel?> FindMatchingBarcodeLabelForRoutingCompletionAsync(
        string? barcode,
        PalletRoute? physicalRoute,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var stageText = LinePassStage.RouteCommitted.ToString();
        var identity = NormalizeBarcodeOrNull(barcode);

        // 1. 若显式携带条码，严格基于身份与阶段检索
        if (identity is not null)
        {
            var entity = database.Queryable<BarcodeLabelEntity>()
                .Where(item => item.Barcode == identity && item.LineStage == stageText)
                .First();
            return ValueTask.FromResult(entity is null ? null : entity.ToDomain(JsonOptions));
        }

        // 2. 无条码时多条件匹配：
        //    第一优先级：Stage == RouteCommitted 且 Route == physicalRoute
        //    第二优先级：Stage == RouteCommitted
        if (physicalRoute is not null)
        {
            var routeText = physicalRoute.Value.ToString();
            var matched = database.Queryable<BarcodeLabelEntity>()
                .Where(item => item.LineStage == stageText && item.Route == routeText)
                .OrderBy(item => item.UpdatedAt, OrderByType.Asc)
                .First();
            if (matched is not null)
            {
                return ValueTask.FromResult<BarcodeLabel?>(matched.ToDomain(JsonOptions));
            }
        }

        var fallback = database.Queryable<BarcodeLabelEntity>()
            .Where(item => item.LineStage == stageText)
            .OrderBy(item => item.UpdatedAt, OrderByType.Asc)
            .First();
        return ValueTask.FromResult(fallback is null ? null : fallback.ToDomain(JsonOptions));
    }

    public ValueTask<BarcodeLabelPage> ReadBarcodeLabelsAsync(BarcodeLabelQuery query, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var source = database.Queryable<BarcodeLabelEntity>();
        if (query.LineStage is not null)
        {
            var stage = query.LineStage.Value.ToString();
            source = source.Where(entity => entity.LineStage == stage);
        }
        if (query.Source is not null)
        {
            var src = query.Source.Value.ToString();
            source = source.Where(entity => entity.Source == src);
        }
        if (!string.IsNullOrWhiteSpace(query.BindingStatus))
        {
            var binding = query.BindingStatus.Trim();
            source = source.Where(entity => entity.MaterialBindingStatus == binding);
        }
        if (query.Status is not null)
        {
            var status = query.Status.Value.ToString();
            source = source.Where(entity => entity.LabelStatus == status);
        }
        if (!string.IsNullOrWhiteSpace(query.WorkOrderCode))
        {
            var workOrder = query.WorkOrderCode.Trim();
            source = source.Where(entity => entity.WorkOrderCode != null && entity.WorkOrderCode.Contains(workOrder));
        }
        if (!string.IsNullOrWhiteSpace(query.Keyword))
        {
            var kw = query.Keyword.Trim();
            source = source.Where(entity =>
                entity.Barcode.Contains(kw) ||
                (entity.WorkOrderCode != null && entity.WorkOrderCode.Contains(kw)) ||
                (entity.FinishedMaterialCode != null && entity.FinishedMaterialCode.Contains(kw)) ||
                (entity.FinishedMaterialName != null && entity.FinishedMaterialName.Contains(kw)));
        }

        var total = source.Count();
        var items = source
            .OrderBy(entity => entity.UpdatedAt, OrderByType.Desc)
            .OrderBy(entity => entity.Barcode, OrderByType.Desc)
            .ToPageList(query.Page, query.PageSize)
            .Select(entity => entity.ToDomain(JsonOptions))
            .ToArray();

        var pendingBindingCount = database.Queryable<BarcodeLabelEntity>()
            .Where(entity => entity.MaterialBindingStatus == "Pending" && entity.LabelStatus != "Voided")
            .Count();
        var boundCount = database.Queryable<BarcodeLabelEntity>()
            .Where(entity => entity.MaterialBindingStatus == "Bound" && entity.LabelStatus != "Voided")
            .Count();
        var inProgressCount = database.Queryable<BarcodeLabelEntity>()
            .Where(entity => entity.LabelStatus == "InProgress")
            .Count();

        return ValueTask.FromResult(new BarcodeLabelPage(
            items,
            query.Page,
            query.PageSize,
            total,
            pendingBindingCount,
            boundCount,
            inProgressCount));
    }

    public ValueTask<IReadOnlyList<BarcodeLabel>> ReadInFlightBarcodeLabelsAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var inProgressStatus = LabelStatus.InProgress.ToString();
        var items = database.Queryable<BarcodeLabelEntity>()
            .Where(entity => entity.LabelStatus == inProgressStatus)
            .OrderBy(entity => entity.UpdatedAt, OrderByType.Desc)
            .ToList()
            .Select(entity => entity.ToDomain(JsonOptions))
            .ToArray();
        return ValueTask.FromResult<IReadOnlyList<BarcodeLabel>>(items);
    }

    public ValueTask<long> CommitBarcodeLabelIdentityAsync(
        BarcodeLabel label,
        long? expectedExistingVersion,
        RuntimeEventCursor cursor,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        long resultSeq = 0;
        ExecuteAtomic(
            "BarcodeLabel identity transaction failed.",
            () =>
            {
                resultSeq = AllocateResultSeq(QrResultCursor);
                var entity = BarcodeLabelEntity.FromDomain(label, JsonOptions);
                if (expectedExistingVersion.HasValue)
                {
                    var updated = database.Updateable(entity)
                        .Where(current => current.Barcode == label.Id && current.Version == expectedExistingVersion.Value)
                        .ExecuteCommand();
                    if (updated != 1)
                    {
                        throw new DomainRuleException(
                            "BarcodeLabelVersionConflict",
                            $"BarcodeLabel '{label.Id}' no longer has expected version {expectedExistingVersion.Value}.");
                    }
                }
                else
                {
                    database.Insertable(entity).ExecuteCommand();
                }
                return true;
            },
            BarcodeLabelChangedOutbox(label, cursor),
            duplicateViolation: "UNIQUE constraint failed: barcode_labels",
            duplicateCode: "IdentityDuplicate",
            duplicateMessage: $"BarcodeLabel identity '{label.Id}' already exists in the active production window.");
        return ValueTask.FromResult(resultSeq);
    }

    public ValueTask<BarcodeLabelBatchUpsertResult> BatchUpsertBarcodeLabelsAsync(
        IReadOnlyList<BarcodeLabel> toInsert,
        IReadOnlyList<(BarcodeLabel Label, long ExpectedVersion)> toUpdate,
        RuntimeEventCursor cursor,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var representative = toInsert.Count > 0
            ? toInsert[0]
            : toUpdate.Count > 0
                ? toUpdate[0].Label
                : null;
        ExecuteAtomic(
            "BarcodeLabel batch upsert transaction failed.",
            () =>
            {
                if (toInsert.Count > 0)
                {
                    var insertEntities = toInsert.Select(l => BarcodeLabelEntity.FromDomain(l, JsonOptions)).ToArray();
                    database.Insertable(insertEntities).ExecuteCommand();
                }

                foreach (var (label, expectedVersion) in toUpdate)
                {
                    var entity = BarcodeLabelEntity.FromDomain(label, JsonOptions);
                    var updated = database.Updateable(entity)
                        .Where(current => current.Barcode == label.Id && current.Version == expectedVersion)
                        .ExecuteCommand();
                    if (updated != 1)
                    {
                        throw new DomainRuleException(
                            "BarcodeLabelVersionConflict",
                            $"条码标签「{label.Id}」状态已被并发更新（期望版本 {expectedVersion}），请刷新后重试。");
                    }
                }

                // ux_outbox_events_epoch_sequence 要求 (server_epoch, stream_sequence) 全局唯一；
                // 单次批量提交仅持有一个 cursor，因此仅写 1 条代表性 BarcodeLabelChanged 事件触发前端增量刷新。
                if (representative is not null)
                {
                    database.Insertable(BarcodeLabelChangedOutbox(representative, cursor)).ExecuteCommand();
                }
                return true;
            },
            null,
            duplicateViolation: "UNIQUE constraint failed: barcode_labels",
            duplicateCode: "IdentityDuplicate",
            duplicateMessage: "批量导入检测到重复条码（违反一物一码约束），请检查导入文件后重试。");

        return ValueTask.FromResult(new BarcodeLabelBatchUpsertResult(
            toInsert.Count,
            toUpdate.Count,
            0,
            []));
    }

    public ValueTask<InspectionRejectionCommit> TryCommitQrRejectionAsync(
        InspectionEvent inspectionEvent,
        RuntimeEventCursor cursor,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        long resultSeq = 0;
        var result = ExecuteAtomic(
            "Inspection QR rejection transaction failed.",
            () =>
            {
                resultSeq = AllocateResultSeq(QrResultCursor);
                InsertEvent(inspectionEvent, resultSeq);
                return true;
            },
            null);
        return ValueTask.FromResult(new InspectionRejectionCommit(result, resultSeq));
    }

    public ValueTask<bool> TryCommitScaleRequestAsync(
        BarcodeLabel flow,
        long expectedVersion,
        RuntimeEventCursor cursor,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(ExecuteAtomic(
            "Inspection scale request transaction failed.",
            () =>
            {
                var entity = BarcodeLabelEntity.FromDomain(flow, JsonOptions);
                var updated = database.Updateable(entity)
                    .Where(current => current.Barcode == entity.Barcode && current.Version == expectedVersion)
                    .ExecuteCommand();
                if (updated != 1)
                {
                    throw new DomainRuleException(
                        "BarcodeLabelVersionConflict",
                        $"BarcodeLabel '{flow.Id}' no longer has expected version {expectedVersion}.");
                }
                return true;
            },
            BarcodeLabelChangedOutbox(flow, cursor)));
    }

    public ValueTask<InspectionRejectionCommit> TryCommitScaleRejectionAsync(
        InspectionEvent inspectionEvent,
        RuntimeEventCursor cursor,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        long resultSeq = 0;
        var result = ExecuteAtomic(
            "Inspection scale rejection transaction failed.",
            () =>
            {
                resultSeq = AllocateResultSeq(WeightResultCursor);
                InsertEvent(inspectionEvent, resultSeq);
                return true;
            },
            null);
        return ValueTask.FromResult(new InspectionRejectionCommit(result, resultSeq));
    }

    public ValueTask<long> CommitWeightResultAsync(
        BarcodeLabel flow,
        long expectedVersion,
        RuntimeEventCursor cursor,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        long resultSeq = 0;
        ExecuteAtomic(
            "BarcodeLabel weight result transaction failed.",
            () =>
            {
                resultSeq = AllocateResultSeq(WeightResultCursor);
                var entity = BarcodeLabelEntity.FromDomain(flow, JsonOptions);
                var updated = database.Updateable(entity)
                    .Where(current => current.Barcode == entity.Barcode && current.Version == expectedVersion)
                    .ExecuteCommand();
                if (updated != 1)
                {
                    throw new DomainRuleException(
                        "BarcodeLabelVersionConflict",
                        $"BarcodeLabel '{flow.Id}' no longer has expected version {expectedVersion}.");
                }
                return true;
            },
            BarcodeLabelChangedOutbox(flow, cursor));
        return ValueTask.FromResult(resultSeq);
    }

    public ValueTask<bool> TryCommitCompletionEvidenceAsync(
        BarcodeLabel? flow,
        long? expectedVersion,
        InspectionEvent? inspectionEvent,
        RuntimeEventCursor cursor,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(ExecuteAtomic(
            "Inspection completion evidence transaction failed.",
            () =>
            {
                if (flow is not null)
                {
                    var entity = BarcodeLabelEntity.FromDomain(flow, JsonOptions);
                    var updated = database.Updateable(entity)
                        .Where(current => current.Barcode == entity.Barcode && current.Version == expectedVersion)
                        .ExecuteCommand();
                    if (updated != 1)
                    {
                        throw new DomainRuleException(
                            "BarcodeLabelVersionConflict",
                            $"BarcodeLabel '{flow.Id}' no longer has expected version {expectedVersion}.");
                    }
                }
                if (inspectionEvent is not null)
                {
                    InsertEvent(inspectionEvent);
                }
                return true;
            },
            flow is null ? null : BarcodeLabelChangedOutbox(flow, cursor)));
    }

    public ValueTask<bool> TryCommitRoutingRequestAsync(
        BarcodeLabel flow,
        long expectedVersion,
        RuntimeEventCursor cursor,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(ExecuteAtomic(
            "Inspection routing request transaction failed.",
            () =>
            {
                var entity = BarcodeLabelEntity.FromDomain(flow, JsonOptions);
                var updated = database.Updateable(entity)
                    .Where(current => current.Barcode == entity.Barcode && current.Version == expectedVersion)
                    .ExecuteCommand();
                if (updated != 1)
                {
                    throw new DomainRuleException(
                        "BarcodeLabelVersionConflict",
                        $"BarcodeLabel '{flow.Id}' no longer has expected version {expectedVersion}.");
                }
                return true;
            },
            BarcodeLabelChangedOutbox(flow, cursor)));
    }

    public ValueTask<InspectionRejectionCommit> TryCommitRoutingRejectionAsync(
        InspectionEvent inspectionEvent,
        RuntimeEventCursor cursor,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        long resultSeq = 0;
        var result = ExecuteAtomic(
            "Inspection routing rejection transaction failed.",
            () =>
            {
                resultSeq = AllocateResultSeq(RoutingResultCursor);
                InsertEvent(inspectionEvent, resultSeq);
                return true;
            },
            null);
        return ValueTask.FromResult(new InspectionRejectionCommit(result, resultSeq));
    }

    public ValueTask<long> CommitRouteDecisionAsync(
        BarcodeLabel flow,
        long expectedVersion,
        RuntimeEventCursor cursor,
        CancellationToken cancellationToken,
        PalletCycleStart? cycleStart = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        long resultSeq = 0;
        ExecuteAtomic(
            "BarcodeLabel route decision transaction failed.",
            () =>
            {
                if (cycleStart is not null)
                {
                    PersistPalletCycleStart(cycleStart, cancellationToken);
                }
                else if (flow.ReservedPalletCycleId is Guid reservedCycle)
                {
                    var cycleId = reservedCycle.ToString("D");
                    var ready = database.Queryable<PalletStationEntity>().Any(station =>
                        station.PalletStationId == flow.ReservedPalletStationId &&
                        station.CurrentCycleId == cycleId && station.State == "Active" &&
                        station.IsEnabled && station.IsPalletPresent);
                    if (!ready)
                    {
                        throw new DomainRuleException("PalletStationVersionConflict", "工位已更新，请重新筛选可用托盘。");
                    }
                }
                resultSeq = AllocateResultSeq(RoutingResultCursor);
                var entity = BarcodeLabelEntity.FromDomain(flow, JsonOptions);
                var updated = database.Updateable(entity)
                    .Where(current => current.Barcode == entity.Barcode && current.Version == expectedVersion)
                    .ExecuteCommand();
                if (updated != 1)
                {
                    throw new DomainRuleException(
                        "BarcodeLabelVersionConflict",
                        $"BarcodeLabel '{flow.Id}' no longer has expected version {expectedVersion}.");
                }
                return true;
            },
            BarcodeLabelChangedOutbox(flow, cursor),
            extraOutbox: cycleStart is null ? null :
                SqlSugarProductionRepository.PalletChangedOutbox(cycleStart.Station, cycleStart.Cursor));
        return ValueTask.FromResult(resultSeq);
    }

    public ValueTask<bool> TryCommitRoutingCompletionAsync(
        BarcodeLabel? flow,
        long? expectedVersion,
        InspectionEvent? inspectionEvent,
        RuntimeEventCursor cursor,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(ExecuteAtomic(
            "Inspection routing completion transaction failed.",
            () =>
            {
                if (flow is not null)
                {
                    var entity = BarcodeLabelEntity.FromDomain(flow, JsonOptions);
                    var updated = database.Updateable(entity)
                        .Where(current => current.Barcode == entity.Barcode && current.Version == expectedVersion)
                        .ExecuteCommand();
                    if (updated != 1)
                    {
                        throw new DomainRuleException(
                            "BarcodeLabelVersionConflict",
                            $"BarcodeLabel '{flow.Id}' no longer has expected version {expectedVersion}.");
                    }
                }
                if (inspectionEvent is not null)
                {
                    InsertEvent(inspectionEvent);
                }
                return true;
            },
            flow is null ? null : BarcodeLabelChangedOutbox(flow, cursor)));
    }

    public ValueTask<long> TryCommitPickRequestAsync(
        PickTask task,
        BarcodeLabel flow,
        long expectedFlowVersion,
        RuntimeEventCursor cursor,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        long taskSeq = 0;
        var committed = ExecuteAtomic(
            "Pick task creation transaction failed.",
            () =>
            {
                // 提交前在同一事务内再次核对机械手占用：持箱事实可能在上游准入之后才落库，
                // 这里命中说明本区仍有纸箱在机械手上，返回 0 由调用方保持本轮待取。
                if (HasUnfinishedTaskForRobot(task.RobotId) || HasHeldBoxForArea(task.Area))
                {
                    return false;
                }
                taskSeq = AllocateResultSeq("pick-task-seq");
                task.MarkSubmitted(taskSeq, DateTimeOffset.UtcNow);
                database.Insertable(PickTaskEntity.FromDomain(task)).ExecuteCommand();
                var entity = BarcodeLabelEntity.FromDomain(flow, JsonOptions);
                var updated = database.Updateable(entity)
                    .Where(current => current.Barcode == entity.Barcode && current.Version == expectedFlowVersion)
                    .ExecuteCommand();
                if (updated != 1)
                {
                    throw new DomainRuleException(
                        "BarcodeLabelVersionConflict",
                        $"BarcodeLabel '{flow.Id}' no longer has expected version {expectedFlowVersion}.");
                }
                return true;
            },
            BarcodeLabelChangedOutbox(flow, cursor));
        return ValueTask.FromResult(committed ? taskSeq : 0);
    }

    private bool HasUnfinishedTaskForRobot(string robotId) =>
        database.Queryable<PickTaskEntity>()
            .Where(item => item.RobotId == robotId)
            .In(item => item.Status, UnfinishedRobotTaskStatuses)
            .Any() ||
        database.Queryable<PlaceTaskEntity>()
            .Where(item => item.RobotId == robotId)
            .In(item => item.Status, UnfinishedRobotTaskStatuses)
            .Any();

    private bool HasHeldBoxForArea(PalletRoute area)
    {
        var routeText = area.ToString();
        if (database.Queryable<BarcodeLabelEntity>()
            .Where(item => item.Route == routeText)
            .In(item => item.LineStage, HeldBoxStages)
            .Any())
        {
            return true;
        }
        var placeFailed = LabelBlockReason.PlaceFailed.ToString();
        return database.Queryable<BarcodeLabelEntity>()
            .Where(item =>
                item.Route == routeText &&
                item.LineStage == "Blocked" &&
                item.BlockedReason == placeFailed)
            .Any();
    }

    public ValueTask<PickTask?> FindPickTaskAsync(Guid taskId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var entity = database.Queryable<PickTaskEntity>().InSingle(taskId.ToString("D"));
        return ValueTask.FromResult(entity is null ? null : entity.ToDomain());
    }

    public ValueTask<IReadOnlyList<PickTask>> ReadPickTasksByBarcodeAsync(string barcode, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var barcodeText = barcode.Trim();
        IReadOnlyList<PickTask> tasks = database.Queryable<PickTaskEntity>()
            .Where(item => item.Barcode == barcodeText)
            .OrderBy(item => item.UpdatedAt, OrderByType.Asc)
            .ToList()
            .Select(entity => entity.ToDomain())
            .ToArray();
        return ValueTask.FromResult(tasks);
    }

    public ValueTask<IReadOnlyList<PlaceTask>> ReadPlaceTasksByBarcodeAsync(string barcode, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var barcodeText = barcode.Trim();
        IReadOnlyList<PlaceTask> tasks = database.Queryable<PlaceTaskEntity>()
            .Where(item => item.Barcode == barcodeText)
            .OrderBy(item => item.UpdatedAt, OrderByType.Asc)
            .ToList()
            .Select(entity => entity.ToDomain())
            .ToArray();
        return ValueTask.FromResult(tasks);
    }

    public ValueTask<bool> HasUnfinishedTaskForRobotAsync(string robotId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(HasUnfinishedTaskForRobot(robotId));
    }

    public ValueTask<bool> HasHeldBoxForAreaAsync(PalletRoute area, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(HasHeldBoxForArea(area));
    }

    public ValueTask<bool> HasUnfinishedPlaceTaskForStationAsync(string palletStationId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(palletStationId))
        {
            return ValueTask.FromResult(false);
        }

        var normalized = palletStationId.Trim().ToUpperInvariant();
        // 历史数据或手工数据可能带空白/小写，按归一化后的工位号比较；
        // 任务状态集合与 FindActivePlaceTaskForRobotAsync 共用 UnfinishedRobotTaskStatuses，
        // 包含 Unknown（派发结果未知仍需人工确认）与尚未派发的 Planned。
        var statusList = string.Join(", ", UnfinishedRobotTaskStatuses.Select(status => $"'{status}'"));
        var unfinished = database.Ado.GetInt(
            $"""
            SELECT COUNT(*)
            FROM place_tasks
            WHERE UPPER(TRIM(pallet_station_id)) = @stationId
              AND status IN ({statusList});
            """,
            new SugarParameter("@stationId", normalized)) > 0;
        return ValueTask.FromResult(unfinished);
    }

    public ValueTask<PickTask?> FindActivePickTaskForRobotAsync(string robotId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var entity = database.Queryable<PickTaskEntity>()
            .Where(item => item.RobotId == robotId)
            .In(item => item.Status, ActiveRobotTaskStatuses)
            .OrderBy(item => item.UpdatedAt, OrderByType.Asc)
            .First();
        return ValueTask.FromResult(entity is null ? null : entity.ToDomain());
    }

    public ValueTask UpdatePickTaskAsync(
        PickTask task, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ExecuteAtomic(
            "Pick task update transaction failed.",
            () =>
            {
                var taskIdText = task.Id.ToString("D");
                var updated = database.Updateable(PickTaskEntity.FromDomain(task))
                    .Where(current => current.TaskId == taskIdText && current.Version == expectedVersion)
                    .ExecuteCommand();
                if (updated != 1)
                {
                    throw new DomainRuleException(
                        "RobotTaskVersionConflict",
                        $"PickTask '{task.Id}' no longer has expected version {expectedVersion}.");
                }
                return true;
            },
            null);
        return ValueTask.CompletedTask;
    }

    public ValueTask<BarcodeLabel> UpdateBarcodeLabelSimpleAsync(
        BarcodeLabel flow, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ExecuteAtomic(
            "BarcodeLabel update transaction failed.",
            () =>
            {
                var updated = database.Updateable(BarcodeLabelEntity.FromDomain(flow, JsonOptions))
                    .Where(current => current.Barcode == flow.Id && current.Version == expectedVersion)
                    .ExecuteCommand();
                if (updated != 1)
                {
                    throw new DomainRuleException(
                        "BarcodeLabelVersionConflict",
                        $"BarcodeLabel '{flow.Id}' no longer has expected version {expectedVersion}.");
                }
                return true;
            },
            BarcodeLabelChangedOutbox(flow, cursor));
        return ValueTask.FromResult(flow);
    }

    public ValueTask<bool> TryCommitPickDoneAsync(
        PickTask task,
        long expectedTaskVersion,
        BarcodeLabel flow,
        long expectedFlowVersion,
        ConveyorArrivalCycle? arrival,
        long? expectedArrivalVersion,
        RuntimeEventCursor cursor,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var committed = ExecuteAtomic(
            "Pick done atomic commit transaction failed.",
            () =>
            {
                var taskIdText = task.Id.ToString("D");
                var updatedTask = database.Updateable(PickTaskEntity.FromDomain(task))
                    .Where(current => current.TaskId == taskIdText && current.Version == expectedTaskVersion)
                    .ExecuteCommand();
                if (updatedTask != 1)
                {
                    throw new DomainRuleException(
                        "RobotTaskVersionConflict",
                        $"PickTask '{task.Id}' no longer has expected version {expectedTaskVersion}.");
                }

                var flowEntity = BarcodeLabelEntity.FromDomain(flow, JsonOptions);
                var updatedFlow = database.Updateable(flowEntity)
                    .Where(current => current.Barcode == flowEntity.Barcode && current.Version == expectedFlowVersion)
                    .ExecuteCommand();
                if (updatedFlow != 1)
                {
                    throw new DomainRuleException(
                        "BarcodeLabelVersionConflict",
                        $"BarcodeLabel '{flow.Id}' no longer has expected version {expectedFlowVersion}.");
                }

                if (arrival is not null && expectedArrivalVersion is { } arrivalVersion)
                {
                    var arrivalEntity = ConveyorArrivalCycleEntity.FromDomain(arrival);
                    var updatedArrival = database.Updateable(arrivalEntity)
                        .Where(current =>
                            current.ArrivalCycleId == arrivalEntity.ArrivalCycleId &&
                            current.Version == arrivalVersion)
                        .ExecuteCommand();
                    if (updatedArrival != 1)
                    {
                        throw new DomainRuleException(
                            "ArrivalCycleVersionConflict",
                            $"抓取位到位周期「{arrival.StationId}」状态已被并发推进，请核对现场实际状态后重试。");
                    }
                }

                return true;
            },
            BarcodeLabelChangedOutbox(flow, cursor));
        return ValueTask.FromResult(committed);
    }

    private void EnsureNoRobotTasksForPermanentDeletion(IReadOnlyList<string> barcodes)
    {
        if (barcodes.Count == 0)
        {
            return;
        }

        var pickConflict = database.Queryable<PickTaskEntity>()
            .Where(task => barcodes.Contains(task.Barcode))
            .Select(task => task.Barcode)
            .First();
        if (!string.IsNullOrEmpty(pickConflict))
        {
            throw new DomainRuleException(
                "BarcodeLabelHasRobotTasks",
                $"条码标签「{pickConflict}」已存在关联的机械手抓取追踪记录，禁止物理删除以保障追溯完整性，请改用软删除（作废）。");
        }

        var placeConflict = database.Queryable<PlaceTaskEntity>()
            .Where(task => barcodes.Contains(task.Barcode))
            .Select(task => task.Barcode)
            .First();
        if (!string.IsNullOrEmpty(placeConflict))
        {
            throw new DomainRuleException(
                "BarcodeLabelHasRobotTasks",
                $"条码标签「{placeConflict}」已存在关联的机械手放料追踪记录，禁止物理删除以保障追溯完整性，请改用软删除（作废）。");
        }
    }

    public ValueTask<bool> DeleteBarcodeLabelPermanentlyAsync(
        string barcode,
        RuntimeEventCursor cursor,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var deleted = ExecuteAtomic(
            "BarcodeLabel permanent deletion transaction failed.",
            () =>
            {
                EnsureNoRobotTasksForPermanentDeletion([barcode]);

                var count = database.Deleteable<BarcodeLabelEntity>()
                    .Where(entity => entity.Barcode == barcode)
                    .ExecuteCommand();
                return count > 0;
            },
            BarcodeLabelDeletedOutbox(barcode, cursor));
        return ValueTask.FromResult(deleted);
    }

    public ValueTask<BarcodeLabelBatchRemoveResult> BatchRemoveBarcodeLabelsAsync(
        IReadOnlyList<(BarcodeLabel Label, long ExpectedVersion)> toSoftVoid,
        IReadOnlyList<string> toPhysicalDelete,
        RuntimeEventCursor cursor,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        OutboxEventEntity? outbox = toSoftVoid.Count > 0
            ? BarcodeLabelChangedOutbox(toSoftVoid[0].Label, cursor)
            : toPhysicalDelete.Count > 0
                ? BarcodeLabelDeletedOutbox(toPhysicalDelete[0], cursor)
                : null;

        var deletedCount = 0;
        ExecuteAtomic(
            "BarcodeLabel batch removal transaction failed.",
            () =>
            {
                foreach (var (label, expectedVersion) in toSoftVoid)
                {
                    var updated = database.Updateable(BarcodeLabelEntity.FromDomain(label, JsonOptions))
                        .Where(current => current.Barcode == label.Id && current.Version == expectedVersion)
                        .ExecuteCommand();
                    if (updated != 1)
                    {
                        throw new DomainRuleException(
                            "BarcodeLabelVersionConflict",
                            $"条码标签「{label.Id}」状态已被并发更新（期望版本 {expectedVersion}），请刷新后重试。");
                    }
                }

                if (toPhysicalDelete.Count > 0)
                {
                    EnsureNoRobotTasksForPermanentDeletion(toPhysicalDelete);
                    deletedCount = database.Deleteable<BarcodeLabelEntity>()
                        .Where(entity => toPhysicalDelete.Contains(entity.Barcode))
                        .ExecuteCommand();
                }

                return toSoftVoid.Count > 0 || deletedCount > 0;
            },
            outbox);

        return ValueTask.FromResult(new BarcodeLabelBatchRemoveResult(toSoftVoid.Count, deletedCount));
    }

    public ValueTask<bool> HasPlaceDispatchAsync(Guid taskId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var id = taskId.ToString("D");
        // 待执行和在途记录仍由原派发器负责。只允许已终结且明确未派发的记录重新准入。
        var exists = database.Ado.GetInt("""
            SELECT EXISTS (
                SELECT 1 FROM device_outbox AS e
                WHERE e.operation_key IN ('PalletizerRobot.V1:Operation.WritePlaceTask', 'PlcHandshake.V1:Operation.WritePlaceTask')
                  AND json_extract(e.payload_json, '$.taskId') = @taskId COLLATE NOCASE
                  AND (e.state <> 'Completed' OR e.outcome IS NOT NULL OR NOT EXISTS (
                      SELECT 1 FROM device_dispatch_journal AS j
                      WHERE j.effect_id = e.effect_id AND j.attempt = e.attempt_count AND j.outcome = 'NotDispatched'
                  ))
            )
            """, new SugarParameter("@taskId", id));
        return ValueTask.FromResult(exists != 0);
    }

    public ValueTask<ArrivalHandshakeResetState> GetArrivalHandshakeResetStateAsync(
        Guid cycleId,
        DateTimeOffset? pickDoneAt,
        string scope,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var id = cycleId.ToString("D");
        // 同周期可发生多次取料请求与复位：查询全部候选记录，按 payload 锚定取料完成时刻或
        // created_at >= pickDoneAt 过滤出「本次取料完成之后」的复位记录，再取最近一条分类结果。
        // 所有列统一输出非空文本：SQLite 的 json_extract 在不同记录上可能分别返回 NULL 与文本，
        // DataTable 按首批行推断列类型时会把混合类型误判为二进制并抛异常。
        var table = database.Ado.GetDataTable("""
            SELECT e.effect_id,
                   COALESCE(e.state, '') AS state,
                   e.attempt_count,
                   COALESCE(e.outcome, '') AS outcome,
                   COALESCE(e.created_at, '') AS created_at,
                   COALESCE(CAST(json_extract(e.payload_json, '$.pickDoneAt') AS TEXT), '') AS payload_pick_done_at,
                   COALESCE((SELECT j.outcome FROM device_dispatch_journal AS j
                             WHERE j.effect_id = e.effect_id AND j.attempt = e.attempt_count
                             LIMIT 1), '') AS journal_outcome
            FROM device_outbox AS e
            WHERE e.operation_key = 'Conveyor.V1:Operation.StationArrivalHandshakeReset'
              AND json_extract(e.payload_json, '$.cycleId') = @cycleId COLLATE NOCASE
              AND json_extract(e.payload_json, '$.scope') = @scope
            ORDER BY e.created_at ASC, e.rowid ASC
            """,
            new SugarParameter("@cycleId", id),
            new SugarParameter("@scope", scope));

        string? latestState = null;
        string? latestOutcome = null;
        string? latestJournalOutcome = null;
        foreach (System.Data.DataRow row in table.Rows)
        {
            if (pickDoneAt is { } doneAt && !ResetBelongsToPickCompletion(row, doneAt))
            {
                continue;
            }
            latestState = row["state"] as string;
            latestOutcome = row["outcome"] as string;
            latestJournalOutcome = row["journal_outcome"] as string;
        }
        if (latestState is null)
        {
            // 该取料完成之后尚无复位记录：属于明确未派发，允许重启补偿。
            return ValueTask.FromResult(ArrivalHandshakeResetState.NotDispatched);
        }
        if (string.Equals(latestState, "Pending", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(latestState, "Dispatching", StringComparison.OrdinalIgnoreCase))
        {
            return ValueTask.FromResult(ArrivalHandshakeResetState.InFlight);
        }
        // Completed：优先按物理 outcome 区分，outcome 为空时回落到本次派发日志结果。
        var effectiveOutcome = !string.IsNullOrWhiteSpace(latestOutcome) ? latestOutcome : latestJournalOutcome;
        var state = effectiveOutcome switch
        {
            "Succeeded" => ArrivalHandshakeResetState.Succeeded,
            "DispatchedButUnknown" => ArrivalHandshakeResetState.Unknown,
            "ProtocolRejected" or "RemoteRejected" or "RemoteFailed" => ArrivalHandshakeResetState.Failed,
            "NotDispatched" or null or "" => ArrivalHandshakeResetState.NotDispatched,
            _ => ArrivalHandshakeResetState.Unknown,
        };
        return ValueTask.FromResult(state);
    }

    private static bool ResetBelongsToPickCompletion(System.Data.DataRow row, DateTimeOffset pickDoneAt)
    {
        var payloadDoneAt = row["payload_pick_done_at"] as string;
        if (!string.IsNullOrWhiteSpace(payloadDoneAt) &&
            DateTimeOffset.TryParse(payloadDoneAt, System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.RoundtripKind, out var anchored))
        {
            return anchored.UtcTicks == pickDoneAt.UtcTicks;
        }
        var createdAtText = row["created_at"] as string;
        return !string.IsNullOrWhiteSpace(createdAtText) &&
            DateTimeOffset.TryParse(createdAtText, System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.RoundtripKind, out var createdAt) &&
            createdAt.UtcTicks >= pickDoneAt.UtcTicks;
    }

    public ValueTask<long> TryCommitPlaceTaskAsync(
        PlaceTask task,
        BarcodeLabel flow,
        long expectedFlowVersion,
        RuntimeEventCursor cursor,
        CancellationToken cancellationToken,
        PalletCycleStart? cycleStart = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        long taskSeq = 0;
        var committed = ExecuteAtomic(
            "Place task creation transaction failed.",
            () =>
            {
                if (cycleStart is not null)
                {
                    PersistPalletCycleStart(cycleStart, cancellationToken);
                }
                taskSeq = AllocateResultSeq("place-task-seq");
                task.MarkSubmitted(taskSeq, DateTimeOffset.UtcNow);
                database.Insertable(PlaceTaskEntity.FromDomain(task)).ExecuteCommand();
                var entity = BarcodeLabelEntity.FromDomain(flow, JsonOptions);
                var updated = database.Updateable(entity)
                    .Where(current => current.Barcode == entity.Barcode && current.Version == expectedFlowVersion)
                    .ExecuteCommand();
                if (updated != 1)
                {
                    throw new DomainRuleException(
                        "BarcodeLabelVersionConflict",
                        $"BarcodeLabel '{flow.Id}' no longer has expected version {expectedFlowVersion}.");
                }
                return true;
            },
            BarcodeLabelChangedOutbox(flow, cursor), extraOutbox: cycleStart is null ? null :
                SqlSugarProductionRepository.PalletChangedOutbox(cycleStart.Station, cycleStart.Cursor));
        return ValueTask.FromResult(committed ? taskSeq : 0);
    }

    private void PersistPalletCycleStart(PalletCycleStart cycleStart, CancellationToken cancellationToken)
    {
        var station = PalletStationEntity.FromDomain(cycleStart.Station);
        if (database.Updateable(station).Where(current => current.PalletStationId == station.PalletStationId &&
            current.State == "Empty" && current.StateVersion == cycleStart.ExpectedStateVersion).ExecuteCommand() != 1)
        {
            throw new DomainRuleException("PalletStationVersionConflict", "工位已更新，请刷新工位状态后重试。");
        }
        var cycle = cycleStart.Station.CurrentCycle!;
        if (cycle.NeedsFormalDocumentNumber && documentNumberGenerator is not null)
        {
            var docNo = documentNumberGenerator is SqlSugarDocumentNumberGenerator sqlGen
                ? sqlGen.NextSync(DocumentNumberRule.ProductionOrder, cycle.StartedAt, cancellationToken)
                : documentNumberGenerator.NextAsync(
                    DocumentNumberRule.ProductionOrder, cycle.StartedAt, cancellationToken).AsTask().GetAwaiter().GetResult();
            cycle.AssignDocumentNo(docNo);
        }
        database.Insertable(PalletCycleEntity.FromDomain(cycle, JsonOptions)).ExecuteCommand();
    }

    public ValueTask<PlaceTask?> FindPlaceTaskAsync(Guid taskId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var entity = database.Queryable<PlaceTaskEntity>().InSingle(taskId.ToString("D"));
        return ValueTask.FromResult(entity is null ? null : entity.ToDomain());
    }

    public ValueTask<PlaceTask?> FindActivePlaceTaskForRobotAsync(string robotId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var entity = database.Queryable<PlaceTaskEntity>()
            .Where(item => item.RobotId == robotId)
            .In(item => item.Status, ActiveRobotTaskStatuses)
            .OrderBy(item => item.UpdatedAt, OrderByType.Asc)
            .First();
        return ValueTask.FromResult(entity is null ? null : entity.ToDomain());
    }

    public ValueTask<ConveyorArrivalCycle?> FindArrivalCycleAsync(
        string stationPoint, Guid cycleId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        // 归一为工位级键：DataReady 与 PickRequest 使用不同信号点位，查询必须收敛到同一周期。
        var key = ArrivalPointKeys.For(stationPoint);
        var cycleText = cycleId.ToString("D");
        var entity = database.Queryable<ConveyorArrivalCycleEntity>()
            .Where(item => item.StationPoint == key && item.CycleId == cycleText)
            .First();
        return ValueTask.FromResult(entity is null ? null : entity.ToDomain());
    }

    public ValueTask<ConveyorArrivalCycle?> FindOpenArrivalCycleAsync(
        string stationPoint, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var key = ArrivalPointKeys.For(stationPoint);
        var closed = ArrivalCycleStatus.Closed.ToString();
        var blocked = ArrivalCycleStatus.Blocked.ToString();
        var entity = database.Queryable<ConveyorArrivalCycleEntity>()
            .Where(item => item.StationPoint == key)
            .Where(item => item.Status != closed && item.Status != blocked)
            .OrderBy(item => item.UpdatedAt, OrderByType.Desc)
            .First();
        return ValueTask.FromResult(entity is null ? null : entity.ToDomain());
    }

    public ValueTask<ConveyorArrivalCycle?> FindCurrentArrivalCycleByBarcodeAsync(
        string barcode, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var closed = ArrivalCycleStatus.Closed.ToString();
        var entity = database.Queryable<ConveyorArrivalCycleEntity>()
            .Where(item => item.Barcode == barcode)
            .Where(item => item.Status != closed)
            .OrderBy(item => item.UpdatedAt, OrderByType.Desc)
            .First();
        return ValueTask.FromResult(entity is null ? null : entity.ToDomain());
    }

    public ValueTask<ConveyorArrivalCycle> UpsertArrivalDataAsync(
        ConveyorArrivalCycle cycle, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var entity = ConveyorArrivalCycleEntity.FromDomain(cycle);
        // 同工位同周期重放：唯一索引冲突即视为幂等命中，保留首份数据事实。
        var existing = database.Queryable<ConveyorArrivalCycleEntity>()
            .Where(item => item.StationPoint == entity.StationPoint && item.CycleId == entity.CycleId)
            .First();
        if (existing is null)
        {
            database.Insertable(entity).ExecuteCommand();
            return ValueTask.FromResult(cycle);
        }

        // 先收到取料请求、后收到数据：把数据补齐到同一周期，不丢弃本轮请求。
        var domain = existing.ToDomain();
        if (!domain.HasData &&
            domain.FillDataReady(
                cycle.Barcode,
                cycle.GrossWeightKg,
                cycle.NetWeightKg,
                cycle.BoxLengthMm,
                cycle.BoxWidthMm,
                cycle.BoxHeightMm,
                cycle.QualityFlag,
                cycle.DataReadyAt))
        {
            var updated = database.Updateable(ConveyorArrivalCycleEntity.FromDomain(domain))
                .Where(current => current.ArrivalCycleId == existing.ArrivalCycleId && current.Version == existing.Version)
                .ExecuteCommand();
            if (updated != 1)
            {
                throw new DomainRuleException(
                    "ArrivalCycleVersionConflict",
                    $"抓取位到位周期「{domain.StationId}」状态已被并发推进，请核对现场实际状态后重试。");
            }
            return ValueTask.FromResult(domain);
        }
        return ValueTask.FromResult(domain);
    }

    public ValueTask UpdateArrivalCycleAsync(
        ConveyorArrivalCycle cycle, long expectedVersion, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var entity = ConveyorArrivalCycleEntity.FromDomain(cycle);
        var updated = database.Updateable(entity)
            .Where(current => current.ArrivalCycleId == entity.ArrivalCycleId && current.Version == expectedVersion)
            .ExecuteCommand();
        if (updated != 1)
        {
            throw new DomainRuleException(
                "ArrivalCycleVersionConflict",
                $"抓取位到位周期「{cycle.StationId}」状态已被并发推进，请核对现场实际状态后重试。");
        }
        return ValueTask.CompletedTask;
    }

    public ValueTask<bool> TryMarkPickChannelReleasedAsync(
        ConveyorArrivalCycle cycle, long expectedVersion, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var entity = ConveyorArrivalCycleEntity.FromDomain(cycle);
        var updated = database.Updateable(entity)
            .Where(current => current.ArrivalCycleId == entity.ArrivalCycleId && current.Version == expectedVersion)
            .ExecuteCommand();
        return ValueTask.FromResult(updated == 1);
    }

    public ValueTask UpdatePlaceTaskAsync(
        PlaceTask task, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ExecuteAtomic(
            "Place task update transaction failed.",
            () =>
            {
                var taskIdText = task.Id.ToString("D");
                var updated = database.Updateable(PlaceTaskEntity.FromDomain(task))
                    .Where(current => current.TaskId == taskIdText && current.Version == expectedVersion)
                    .ExecuteCommand();
                if (updated != 1)
                {
                    throw new DomainRuleException(
                        "RobotTaskVersionConflict",
                        $"PlaceTask '{task.Id}' no longer has expected version {expectedVersion}.");
                }
                return true;
            },
            null);
        return ValueTask.CompletedTask;
    }

    public ValueTask<bool> TryCommitPlaceDoneAsync(
        PlaceTask task,
        long expectedTaskVersion,
        PalletStation station,
        long expectedStationVersion,
        BarcodeLabel flow,
        long expectedFlowVersion,
        RuntimeEventCursor cursor,
        RuntimeEventCursor stationCursor,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(ExecuteAtomic(
            "Place done atomic commit transaction failed.",
            () =>
            {
                var taskIdText = task.Id.ToString("D");
                var updatedTask = database.Updateable(PlaceTaskEntity.FromDomain(task))
                    .Where(current => current.TaskId == taskIdText && current.Version == expectedTaskVersion)
                    .ExecuteCommand();
                if (updatedTask != 1)
                {
                    throw new DomainRuleException(
                        "RobotTaskVersionConflict",
                        $"PlaceTask '{task.Id}' no longer has expected version {expectedTaskVersion}.");
                }
                var stationEntity = PalletStationEntity.FromDomain(station);
                var updatedStation = database.Updateable(stationEntity)
                    .Where(current =>
                        current.PalletStationId == stationEntity.PalletStationId &&
                        current.StateVersion == expectedStationVersion)
                    .ExecuteCommand();
                if (updatedStation != 1)
                {
                    throw new DomainRuleException(
                        "PalletStationVersionConflict",
                        $"PalletStation '{station.Id}' no longer has expected version {expectedStationVersion}.");
                }
                var cycle = station.CurrentCycle
                    ?? throw new DomainRuleException("PalletCycleRequired", "PalletStation has no current cycle.");
                PersistCyclePlacements(cycle);
                // 周期完成状态（Completed/ForceEnded 等）必须与工位事实同事务落库，避免重启对账读到 Active 旧投影。
                var cycleIdText = cycle.Id.ToString("D");
                var updatedCycle = database.Updateable(PalletCycleEntity.FromDomain(cycle, JsonOptions))
                    .Where(current => current.PalletCycleId == cycleIdText)
                    .ExecuteCommand();
                if (updatedCycle != 1)
                {
                    throw new DomainRuleException(
                        "PalletCycleVersionConflict",
                        $"PalletCycle '{cycle.Id}' could not be persisted on placement.");
                }
                var flowEntity = BarcodeLabelEntity.FromDomain(flow, JsonOptions);
                var updatedFlow = database.Updateable(flowEntity)
                    .Where(current => current.Barcode == flow.Id && current.Version == expectedFlowVersion)
                    .ExecuteCommand();
                if (updatedFlow != 1)
                {
                    throw new DomainRuleException(
                        "BarcodeLabelVersionConflict",
                        $"BarcodeLabel '{flow.Id}' no longer has expected version {expectedFlowVersion}.");
                }
                return true;
            },
            BarcodeLabelChangedOutbox(flow, cursor),
            extraOutbox: SqlSugarProductionRepository.PalletChangedOutbox(station, stationCursor)));
    }

    public ValueTask<bool> TryCommitPlaceFailureAsync(
        PlaceTask task,
        long expectedTaskVersion,
        BarcodeLabel flow,
        long expectedFlowVersion,
        string blockDetail,
        RuntimeEventCursor cursor,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(ExecuteAtomic(
            "Place failure commit transaction failed.",
            () =>
            {
                var taskIdText = task.Id.ToString("D");
                if (flow.LineStage == LinePassStage.HeldByRobot && database.Ado.GetInt("""
                    SELECT EXISTS (
                        SELECT 1 FROM device_outbox
                        WHERE operation_key IN ('PalletizerRobot.V1:Operation.WritePlaceTask', 'PlcHandshake.V1:Operation.WritePlaceTask')
                          AND json_extract(payload_json, '$.taskId') = @taskId COLLATE NOCASE
                          AND state <> 'Completed'
                    )
                    """, new SugarParameter("@taskId", taskIdText)) != 0)
                {
                    throw new DomainRuleException("PlaceDispatchPending", "原放料指令仍在等待派发或执行中，请先核对指令结果。");
                }
                var updatedTask = database.Updateable(PlaceTaskEntity.FromDomain(task))
                    .Where(current => current.TaskId == taskIdText && current.Version == expectedTaskVersion)
                    .ExecuteCommand();
                if (updatedTask != 1)
                {
                    throw new DomainRuleException(
                        "RobotTaskVersionConflict",
                        $"PlaceTask '{task.Id}' no longer has expected version {expectedTaskVersion}.");
                }
                var updatedFlow = database.Updateable(BarcodeLabelEntity.FromDomain(flow, JsonOptions))
                    .Where(current => current.Barcode == flow.Id && current.Version == expectedFlowVersion)
                    .ExecuteCommand();
                if (updatedFlow != 1)
                {
                    throw new DomainRuleException(
                        "BarcodeLabelVersionConflict",
                        $"BarcodeLabel '{flow.Id}' no longer has expected version {expectedFlowVersion}.");
                }
                return true;
            },
            BarcodeLabelChangedOutbox(flow, cursor)));
    }

    public ValueTask<bool> TryCommitPlaceTaskAbandonmentAsync(
        PlaceTask task,
        long expectedTaskVersion,
        BarcodeLabel flow,
        long expectedFlowVersion,
        RuntimeEventCursor cursor,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(ExecuteAtomic(
            "Place task abandonment commit transaction failed.",
            () =>
            {
                var taskIdText = task.Id.ToString("D");
                var updatedTask = database.Updateable(PlaceTaskEntity.FromDomain(task))
                    .Where(current => current.TaskId == taskIdText && current.Version == expectedTaskVersion)
                    .ExecuteCommand();
                if (updatedTask != 1)
                {
                    throw new DomainRuleException(
                        "RobotTaskVersionConflict",
                        $"PlaceTask '{task.Id}' no longer has expected version {expectedTaskVersion}.");
                }
                var updatedFlow = database.Updateable(BarcodeLabelEntity.FromDomain(flow, JsonOptions))
                    .Where(current => current.Barcode == flow.Id && current.Version == expectedFlowVersion)
                    .ExecuteCommand();
                if (updatedFlow != 1)
                {
                    throw new DomainRuleException(
                        "BarcodeLabelVersionConflict",
                        $"BarcodeLabel '{flow.Id}' no longer has expected version {expectedFlowVersion}.");
                }
                return true;
            },
            BarcodeLabelChangedOutbox(flow, cursor)));
    }

    public ValueTask<bool> TryCommitPickFailureAsync(
        PickTask task,
        long expectedTaskVersion,
        BarcodeLabel flow,
        long expectedFlowVersion,
        string blockDetail,
        RuntimeEventCursor cursor,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(ExecuteAtomic(
            "Pick failure commit transaction failed.",
            () =>
            {
                var taskIdText = task.Id.ToString("D");
                var updatedTask = database.Updateable(PickTaskEntity.FromDomain(task))
                    .Where(current => current.TaskId == taskIdText && current.Version == expectedTaskVersion)
                    .ExecuteCommand();
                if (updatedTask != 1)
                {
                    throw new DomainRuleException(
                        "RobotTaskVersionConflict",
                        $"PickTask '{task.Id}' no longer has expected version {expectedTaskVersion}.");
                }
                var updatedFlow = database.Updateable(BarcodeLabelEntity.FromDomain(flow, JsonOptions))
                    .Where(current => current.Barcode == flow.Id && current.Version == expectedFlowVersion)
                    .ExecuteCommand();
                if (updatedFlow != 1)
                {
                    throw new DomainRuleException(
                        "BarcodeLabelVersionConflict",
                        $"BarcodeLabel '{flow.Id}' no longer has expected version {expectedFlowVersion}.");
                }
                return true;
            },
            BarcodeLabelChangedOutbox(flow, cursor)));
    }

    public ValueTask<bool> TryCommitPickFailureAsync(
        PickTask task,
        long expectedTaskVersion,
        BarcodeLabel flow,
        long expectedFlowVersion,
        string blockDetail,
        RuntimeEventCursor cursor,
        ConveyorArrivalCycle? arrival,
        long? expectedArrivalVersion,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(ExecuteAtomic(
            "Pick failure commit with arrival reopen transaction failed.",
            () =>
            {
                var taskIdText = task.Id.ToString("D");
                var updatedTask = database.Updateable(PickTaskEntity.FromDomain(task))
                    .Where(current => current.TaskId == taskIdText && current.Version == expectedTaskVersion)
                    .ExecuteCommand();
                if (updatedTask != 1)
                {
                    throw new DomainRuleException(
                        "RobotTaskVersionConflict",
                        $"PickTask '{task.Id}' no longer has expected version {expectedTaskVersion}.");
                }
                var updatedFlow = database.Updateable(BarcodeLabelEntity.FromDomain(flow, JsonOptions))
                    .Where(current => current.Barcode == flow.Id && current.Version == expectedFlowVersion)
                    .ExecuteCommand();
                if (updatedFlow != 1)
                {
                    throw new DomainRuleException(
                        "BarcodeLabelVersionConflict",
                        $"BarcodeLabel '{flow.Id}' no longer has expected version {expectedFlowVersion}.");
                }
                if (arrival is not null && expectedArrivalVersion is { } arrivalVersion)
                {
                    var arrivalEntity = ConveyorArrivalCycleEntity.FromDomain(arrival);
                    var updatedArrival = database.Updateable(arrivalEntity)
                        .Where(current => current.ArrivalCycleId == arrivalEntity.ArrivalCycleId &&
                            current.Version == arrivalVersion)
                        .ExecuteCommand();
                    if (updatedArrival != 1)
                    {
                        throw new DomainRuleException(
                            "ArrivalCycleVersionConflict",
                            $"抓取位到位周期「{arrival.StationId}」状态已被并发推进，请核对现场实际状态后重试。");
                    }
                }
                return true;
            },
            BarcodeLabelChangedOutbox(flow, cursor)));
    }

    public ValueTask<bool> MarkRobotTaskUnknownAsync(
        Guid taskId,
        bool isPickTask,
        string detail,
        RuntimeEventCursor cursor,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (isPickTask)
        {
            var task = database.Queryable<PickTaskEntity>().InSingle(taskId.ToString("D"));
            if (task is null || task.Status is not ("Submitted" or "Executing"))
            {
                return ValueTask.FromResult(false);
            }
            var domain = task.ToDomain();
            domain.MarkUnknown(detail, DateTimeOffset.UtcNow);
            var pickTaskIdText = taskId.ToString("D");
            database.Updateable(PickTaskEntity.FromDomain(domain))
                .Where(current => current.TaskId == pickTaskIdText && current.Version == task.Version)
                .ExecuteCommand();
            return ValueTask.FromResult(true);
        }
        var place = database.Queryable<PlaceTaskEntity>().InSingle(taskId.ToString("D"));
        if (place is null || place.Status is not ("Submitted" or "Executing"))
        {
            return ValueTask.FromResult(false);
        }
        var placeDomain = place.ToDomain();
        placeDomain.MarkUnknown(detail, DateTimeOffset.UtcNow);
        var placeTaskIdText = taskId.ToString("D");
        database.Updateable(PlaceTaskEntity.FromDomain(placeDomain))
            .Where(current => current.TaskId == placeTaskIdText && current.Version == place.Version)
            .ExecuteCommand();
        return ValueTask.FromResult(true);
    }

    /// <summary>Place Done 原子提交内持久化周期占位（复用 R4 的位置唯一性边界）。</summary>
    private void PersistCyclePlacements(PalletCycle cycle)
    {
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
                continue;
            }
            database.Insertable(PalletPlacementEntity.FromDomain(cycle.Id, placement)).ExecuteCommand();
        }
    }


    private long AllocateResultSeq(string cursorKey)
    {
        var existing = database.Queryable<InspectionSeqCursorEntity>().InSingle(cursorKey);
        var next = (existing?.LastSeq ?? 0) + 1;
        if (existing is null)
        {
            database.Insertable(new InspectionSeqCursorEntity
            {
                CursorKey = cursorKey,
                LastSeq = next,
                UpdatedAt = CursorNow(),
            }).ExecuteCommand();
        }
        else
        {
            database.Updateable<InspectionSeqCursorEntity>()
                .SetColumns(item => item.LastSeq == next)
                .SetColumns(item => item.UpdatedAt == CursorNow())
                .Where(item => item.CursorKey == cursorKey)
                .ExecuteCommand();
        }
        return next;
    }

    private void InsertEvent(InspectionEvent inspectionEvent, long? resultSeq = null)
    {
        var eventSeq = inspectionEvent.Seq > 0
            ? inspectionEvent.Seq
            : AllocateResultSeq($"event-seq/{inspectionEvent.Kind}");
        database.Insertable(InspectionEventEntity.FromDomain(
            inspectionEvent with { Seq = eventSeq }, resultSeq)).ExecuteCommand();
    }

    private static string CursorNow() => DateTimeOffset.UtcNow.ToString("O");


    private static string? NormalizeBarcodeOrNull(string? barcode)
    {
        if (string.IsNullOrWhiteSpace(barcode))
        {
            return null;
        }
        var identity = barcode.Trim();
        return identity.Length is 0 or > 128 ? null : identity;
    }

    
    private bool ExecuteAtomic(
        string failureMessage,
        Func<bool> write,
        OutboxEventEntity? outbox,
        string? duplicateViolation = null,
        string? duplicateCode = null,
        string? duplicateMessage = null,
        OutboxEventEntity? extraOutbox = null)
    {
        var result = database.Ado.UseTran(() =>
        {
            var outcome = write();
            if (!outcome)
            {
                // 幂等短路：业务事实未变更时不写任何 Outbox 事件。
                return false;
            }
            if (outbox is not null)
            {
                database.Insertable(outbox).ExecuteCommand();
            }
            if (extraOutbox is not null)
            {
                database.Insertable(extraOutbox).ExecuteCommand();
            }
            return outcome;
        });
        if (result.IsSuccess)
        {
            return result.Data;
        }
        if (result.ErrorException is DomainRuleException domain)
        {
            throw domain;
        }
        var detail = result.ErrorException?.ToString() ?? string.Empty;
        if (duplicateViolation is not null &&
            detail.Contains(duplicateViolation, StringComparison.OrdinalIgnoreCase))
        {
            throw new DomainRuleException(duplicateCode!, duplicateMessage!);
        }
        throw new InvalidOperationException(failureMessage, result.ErrorException);
    }

    private static OutboxEventEntity BarcodeLabelChangedOutbox(BarcodeLabel label, RuntimeEventCursor cursor) => new()
    {
        EventId = Guid.NewGuid().ToString("D"),
        AggregateId = label.Id,
        AggregateType = "BarcodeLabel",
        EventType = "BarcodeLabelChanged",
        PayloadJson = JsonSerializer.Serialize(new
        {
            barcode = label.Id,
            label.Version,
            status = label.Status.ToString(),
            lineStage = label.LineStage.ToString(),
            verdict = label.Verdict?.ToString(),
            route = label.Route?.ToString(),
            blockedReason = label.BlockedReason?.ToString(),
        }, JsonOptions),
        OccurredAt = label.UpdatedAt.ToString("O"),
        ServerEpoch = cursor.ServerEpoch,
        SnapshotVersion = cursor.SnapshotVersion,
        StreamSequence = cursor.StreamSequence,
        Attempts = 0,
    };

    private static OutboxEventEntity BarcodeLabelDeletedOutbox(string barcode, RuntimeEventCursor cursor) => new()
    {
        EventId = Guid.NewGuid().ToString("D"),
        AggregateId = barcode,
        AggregateType = "BarcodeLabel",
        // 复用已注册的 BarcodeLabelChanged 实时事件类型，避免未注册事件类型导致 Outbox 发布器阻塞实时通道；
        // 前端收到 BarcodeLabelChanged 后会递增 labelProjectionRevision 自动刷新台账。
        EventType = "BarcodeLabelChanged",
        PayloadJson = JsonSerializer.Serialize(new
        {
            barcode,
            version = 1L,
            status = nameof(LabelStatus.Voided),
            lineStage = nameof(LinePassStage.Idle),
            verdict = (string?)null,
            route = (string?)null,
            blockedReason = (string?)null,
        }, JsonOptions),
        OccurredAt = DateTimeOffset.UtcNow.ToString("O"),
        ServerEpoch = cursor.ServerEpoch,
        SnapshotVersion = cursor.SnapshotVersion,
        StreamSequence = cursor.StreamSequence,
        Attempts = 0,
    };
}
