using System.Text.Json;
using Domec.DPS.Application.Production;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Domain.Common;
using Domec.DPS.Domain.Production;
using Domec.DPS.Persistence.SqlSugar.Commands;
using SqlSugar;

namespace Domec.DPS.Persistence.SqlSugar.Production;

internal sealed class SqlSugarInspectionRepository(ISqlSugarClient database) : IInspectionRepository
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    // SqlSugar 对括号包裹的 OR 组翻译不可靠：机器人任务状态过滤统一用 In() 表达。
    private static readonly string[] ActiveRobotTaskStatuses = ["Submitted", "Executing"];
    private static readonly string[] UnfinishedRobotTaskStatuses = ["Planned", "Submitted", "Executing", "Unknown"];

    private const string QrRequestCursor = InspectionSeqCursors.QrRequest;
    private const string ScaleRequestCursor = InspectionSeqCursors.ScaleRequest;
    private const string QrResultCursor = InspectionSeqCursors.QrResult;
    private const string WeightResultCursor = InspectionSeqCursors.WeightResult;
    private const string DoneEvidenceCursor = InspectionSeqCursors.DoneEvidence;
    private const string RoutingRequestCursor = InspectionSeqCursors.RoutingRequest;
    private const string RoutingResultCursor = InspectionSeqCursors.RoutingResult;
    private const string RoutingDoneCursor = InspectionSeqCursors.RoutingDone;
    private const string PickRequestCursor = InspectionSeqCursors.PickRequest;
    private const string PickAcceptedCursor = InspectionSeqCursors.PickAccepted;
    private const string PickDoneCursor = InspectionSeqCursors.PickDone;
    private const string PlaceAcceptedCursor = InspectionSeqCursors.PlaceAccepted;
    private const string PlaceDoneCursor = InspectionSeqCursors.PlaceDone;

    public ValueTask<BoxFlow?> FindBoxFlowAsync(string barcode, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var identity = NormalizeBarcodeOrNull(barcode);
        if (identity is null)
        {
            return ValueTask.FromResult<BoxFlow?>(null);
        }
        var entity = database.Queryable<BoxFlowEntity>().InSingle(identity);
        return ValueTask.FromResult(entity is null ? null : entity.ToDomain(JsonOptions));
    }

    public ValueTask<BoxFlow?> FindFirstBoxFlowInStageAsync(BoxFlowStage stage, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var stageText = stage.ToString();
        var entity = database.Queryable<BoxFlowEntity>()
            .Where(item => item.Stage == stageText)
            .OrderBy(item => item.UpdatedAt, OrderByType.Asc)
            .First();
        return ValueTask.FromResult(entity is null ? null : entity.ToDomain(JsonOptions));
    }

    public ValueTask<BoxFlow?> FindMatchingBoxFlowForCompletionAsync(
        string? barcode,
        WeightVerdict? physicalVerdict,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var stageText = BoxFlowStage.Judged.ToString();
        var identity = NormalizeBarcodeOrNull(barcode);

        // 1. 若显式携带条码，严格基于身份与阶段检索，绝不发生跨箱混淆
        if (identity is not null)
        {
            var entity = database.Queryable<BoxFlowEntity>()
                .Where(item => item.Barcode == identity && item.Stage == stageText)
                .First();
            return ValueTask.FromResult(entity is null ? null : entity.ToDomain(JsonOptions));
        }

        // 2. 无条码时多条件匹配：
        //    第一优先级：Stage == Judged 且 Verdict == physicalVerdict（物理结果与上位机判定一致）
        //    第二优先级：Stage == Judged（容忍冲突比对，由领域层抛出 CompletionConflict）
        if (physicalVerdict is not null)
        {
            var verdictText = physicalVerdict.Value.ToString();
            var matched = database.Queryable<BoxFlowEntity>()
                .Where(item => item.Stage == stageText && item.Verdict == verdictText)
                .OrderBy(item => item.WeightResultSeq ?? long.MaxValue, OrderByType.Asc)
                .OrderBy(item => item.UpdatedAt, OrderByType.Asc)
                .First();
            if (matched is not null)
            {
                return ValueTask.FromResult<BoxFlow?>(matched.ToDomain(JsonOptions));
            }
        }

        var fallback = database.Queryable<BoxFlowEntity>()
            .Where(item => item.Stage == stageText)
            .OrderBy(item => item.WeightResultSeq ?? long.MaxValue, OrderByType.Asc)
            .OrderBy(item => item.UpdatedAt, OrderByType.Asc)
            .First();
        return ValueTask.FromResult(fallback is null ? null : fallback.ToDomain(JsonOptions));
    }

    public ValueTask<BoxFlow?> FindMatchingBoxFlowForRoutingCompletionAsync(
        string? barcode,
        PalletRoute? physicalRoute,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var stageText = BoxFlowStage.RouteCommitted.ToString();
        var identity = NormalizeBarcodeOrNull(barcode);

        // 1. 若显式携带条码，严格基于身份与阶段检索
        if (identity is not null)
        {
            var entity = database.Queryable<BoxFlowEntity>()
                .Where(item => item.Barcode == identity && item.Stage == stageText)
                .First();
            return ValueTask.FromResult(entity is null ? null : entity.ToDomain(JsonOptions));
        }

        // 2. 无条码时多条件匹配：
        //    第一优先级：Stage == RouteCommitted 且 Route == physicalRoute
        //    第二优先级：Stage == RouteCommitted
        if (physicalRoute is not null)
        {
            var routeText = physicalRoute.Value.ToString();
            var matched = database.Queryable<BoxFlowEntity>()
                .Where(item => item.Stage == stageText && item.Route == routeText)
                .OrderBy(item => item.RouteResultSeq ?? long.MaxValue, OrderByType.Asc)
                .OrderBy(item => item.UpdatedAt, OrderByType.Asc)
                .First();
            if (matched is not null)
            {
                return ValueTask.FromResult<BoxFlow?>(matched.ToDomain(JsonOptions));
            }
        }

        var fallback = database.Queryable<BoxFlowEntity>()
            .Where(item => item.Stage == stageText)
            .OrderBy(item => item.RouteResultSeq ?? long.MaxValue, OrderByType.Asc)
            .OrderBy(item => item.UpdatedAt, OrderByType.Asc)
            .First();
        return ValueTask.FromResult(fallback is null ? null : fallback.ToDomain(JsonOptions));
    }

    public ValueTask<BoxFlowPage> ReadBoxFlowsAsync(BoxFlowQuery query, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var source = database.Queryable<BoxFlowEntity>();
        if (query.Stage is not null)
        {
            var stage = query.Stage.Value.ToString();
            source = source.Where(entity => entity.Stage == stage);
        }
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var search = query.Search.Trim();
            source = source.Where(entity => entity.Barcode.Contains(search));
        }
        var total = source.Count();
        var items = source
            .OrderBy(entity => entity.UpdatedAt, OrderByType.Desc)
            .OrderBy(entity => entity.Barcode, OrderByType.Desc)
            .ToPageList(query.Page, query.PageSize)
            .Select(entity => entity.ToDomain(JsonOptions))
            .ToArray();
        return ValueTask.FromResult(new BoxFlowPage(items, query.Page, query.PageSize, total));
    }

    public ValueTask<IReadOnlyList<BoxFlow>> ReadInFlightBoxFlowsAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var placedStage = BoxFlowStage.Placed.ToString();
        var rejectedNgStage = BoxFlowStage.RejectedNg.ToString();
        var items = database.Queryable<BoxFlowEntity>()
            .Where(entity => entity.Stage != placedStage && entity.Stage != rejectedNgStage)
            .OrderBy(entity => entity.UpdatedAt, OrderByType.Desc)
            .Take(100)
            .ToList()
            .Select(entity => entity.ToDomain(JsonOptions))
            .ToArray();
        return ValueTask.FromResult<IReadOnlyList<BoxFlow>>(items);
    }

    public ValueTask<bool> IsSeqProcessedAsync(string cursorKey, long seq, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var cursor = database.Queryable<InspectionSeqCursorEntity>().InSingle(cursorKey);
        return ValueTask.FromResult(cursor is not null && cursor.LastSeq >= seq);
    }

    public ValueTask<bool> TryCommitQrTriggerAsync(long seq, RuntimeEventCursor cursor, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(ExecuteAtomic(
            "Inspection QR trigger transaction failed.",
            () =>
            {
                if (AdvanceCursor(QrRequestCursor, seq, CursorNow()) == 0)
                {
                    return false;
                }
                InsertEvent(new InspectionEvent(
                    Guid.NewGuid(),
                    InspectionEventKinds.QrTriggered,
                    seq,
                    null,
                    "QrTriggerAccepted",
                    $"QR arrival request seq {seq} accepted; CAM-01 trigger staged.",
                    DateTimeOffset.UtcNow));
                return true;
            },
            null));
    }

    public ValueTask<long> CommitBoxFlowIdentityAsync(
        BoxFlow flow,
        RuntimeEventCursor cursor,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        long resultSeq = 0;
        ExecuteAtomic(
            "BoxFlow identity transaction failed.",
            () =>
            {
                resultSeq = AllocateResultSeq(QrResultCursor);
                SetQrResultSeq(flow, resultSeq);
                database.Insertable(BoxFlowEntity.FromDomain(flow, JsonOptions)).ExecuteCommand();
                return true;
            },
            BoxFlowChangedOutbox(flow, cursor),
            duplicateViolation: "UNIQUE constraint failed: box_flows",
            duplicateCode: "IdentityDuplicate",
            duplicateMessage: $"BoxFlow identity '{flow.Id}' already exists in the active production window.");
        return ValueTask.FromResult(resultSeq);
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
                var existing = database.Queryable<InspectionEventEntity>()
                    .Where(item => item.Kind == inspectionEvent.Kind && item.Seq == inspectionEvent.Seq)
                    .First();
                if (existing is not null)
                {
                    resultSeq = existing.ResultSeq ?? 0;
                    return false;
                }
                resultSeq = AllocateResultSeq(QrResultCursor);
                InsertEvent(inspectionEvent, resultSeq);
                return true;
            },
            null);
        return ValueTask.FromResult(new InspectionRejectionCommit(result, resultSeq));
    }

    public ValueTask<bool> TryCommitScaleRequestAsync(
        BoxFlow flow,
        long expectedVersion,
        long seq,
        RuntimeEventCursor cursor,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(ExecuteAtomic(
            "Inspection scale request transaction failed.",
            () =>
            {
                if (AdvanceCursor(ScaleRequestCursor, seq, CursorNow()) == 0)
                {
                    return false;
                }
                var entity = BoxFlowEntity.FromDomain(flow, JsonOptions);
                var updated = database.Updateable(entity)
                    .Where(current => current.Barcode == entity.Barcode && current.Version == expectedVersion)
                    .ExecuteCommand();
                if (updated != 1)
                {
                    throw new DomainRuleException(
                        "BoxFlowVersionConflict",
                        $"BoxFlow '{flow.Id}' no longer has expected version {expectedVersion}.");
                }
                return true;
            },
            BoxFlowChangedOutbox(flow, cursor)));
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
                var existing = database.Queryable<InspectionEventEntity>()
                    .Where(item => item.Kind == inspectionEvent.Kind && item.Seq == inspectionEvent.Seq)
                    .First();
                if (existing is not null)
                {
                    resultSeq = existing.ResultSeq ?? 0;
                    return false;
                }
                resultSeq = AllocateResultSeq(WeightResultCursor);
                InsertEvent(inspectionEvent, resultSeq);
                return true;
            },
            null);
        return ValueTask.FromResult(new InspectionRejectionCommit(result, resultSeq));
    }

    public ValueTask<long> CommitWeightResultAsync(
        BoxFlow flow,
        long expectedVersion,
        RuntimeEventCursor cursor,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        long resultSeq = 0;
        ExecuteAtomic(
            "BoxFlow weight result transaction failed.",
            () =>
            {
                resultSeq = AllocateResultSeq(WeightResultCursor);
                SetWeightResultSeq(flow, resultSeq);
                var entity = BoxFlowEntity.FromDomain(flow, JsonOptions);
                var updated = database.Updateable(entity)
                    .Where(current => current.Barcode == entity.Barcode && current.Version == expectedVersion)
                    .ExecuteCommand();
                if (updated != 1)
                {
                    throw new DomainRuleException(
                        "BoxFlowVersionConflict",
                        $"BoxFlow '{flow.Id}' no longer has expected version {expectedVersion}.");
                }
                return true;
            },
            BoxFlowChangedOutbox(flow, cursor));
        return ValueTask.FromResult(resultSeq);
    }

    public ValueTask<bool> TryCommitCompletionEvidenceAsync(
        BoxFlow? flow,
        long? expectedVersion,
        InspectionEvent? inspectionEvent,
        long seq,
        RuntimeEventCursor cursor,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(ExecuteAtomic(
            "Inspection completion evidence transaction failed.",
            () =>
            {
                if (AdvanceCursor(DoneEvidenceCursor, seq, CursorNow()) == 0)
                {
                    return false;
                }
                if (flow is not null)
                {
                    var entity = BoxFlowEntity.FromDomain(flow, JsonOptions);
                    var updated = database.Updateable(entity)
                        .Where(current => current.Barcode == entity.Barcode && current.Version == expectedVersion)
                        .ExecuteCommand();
                    if (updated != 1)
                    {
                        throw new DomainRuleException(
                            "BoxFlowVersionConflict",
                            $"BoxFlow '{flow.Id}' no longer has expected version {expectedVersion}.");
                    }
                }
                if (inspectionEvent is not null)
                {
                    InsertEvent(inspectionEvent);
                }
                return true;
            },
            flow is null ? null : BoxFlowChangedOutbox(flow, cursor)));
    }

    public ValueTask<bool> TryCommitRoutingRequestAsync(
        BoxFlow flow,
        long expectedVersion,
        long seq,
        RuntimeEventCursor cursor,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(ExecuteAtomic(
            "Inspection routing request transaction failed.",
            () =>
            {
                if (AdvanceCursor(RoutingRequestCursor, seq, CursorNow()) == 0)
                {
                    return false;
                }
                var entity = BoxFlowEntity.FromDomain(flow, JsonOptions);
                var updated = database.Updateable(entity)
                    .Where(current => current.Barcode == entity.Barcode && current.Version == expectedVersion)
                    .ExecuteCommand();
                if (updated != 1)
                {
                    throw new DomainRuleException(
                        "BoxFlowVersionConflict",
                        $"BoxFlow '{flow.Id}' no longer has expected version {expectedVersion}.");
                }
                return true;
            },
            BoxFlowChangedOutbox(flow, cursor)));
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
                var existing = database.Queryable<InspectionEventEntity>()
                    .Where(item => item.Kind == inspectionEvent.Kind && item.Seq == inspectionEvent.Seq)
                    .First();
                if (existing is not null)
                {
                    resultSeq = existing.ResultSeq ?? 0;
                    return false;
                }
                resultSeq = AllocateResultSeq(RoutingResultCursor);
                InsertEvent(inspectionEvent, resultSeq);
                return true;
            },
            null);
        return ValueTask.FromResult(new InspectionRejectionCommit(result, resultSeq));
    }

    public ValueTask<long> CommitRouteDecisionAsync(
        BoxFlow flow,
        long expectedVersion,
        RuntimeEventCursor cursor,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        long resultSeq = 0;
        ExecuteAtomic(
            "BoxFlow route decision transaction failed.",
            () =>
            {
                resultSeq = AllocateResultSeq(RoutingResultCursor);
                flow.MarkRouteResultSeqAllocated(resultSeq);
                var entity = BoxFlowEntity.FromDomain(flow, JsonOptions);
                var updated = database.Updateable(entity)
                    .Where(current => current.Barcode == entity.Barcode && current.Version == expectedVersion)
                    .ExecuteCommand();
                if (updated != 1)
                {
                    throw new DomainRuleException(
                        "BoxFlowVersionConflict",
                        $"BoxFlow '{flow.Id}' no longer has expected version {expectedVersion}.");
                }
                return true;
            },
            BoxFlowChangedOutbox(flow, cursor));
        return ValueTask.FromResult(resultSeq);
    }

    public ValueTask<bool> TryCommitRoutingCompletionAsync(
        BoxFlow? flow,
        long? expectedVersion,
        InspectionEvent? inspectionEvent,
        long seq,
        RuntimeEventCursor cursor,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(ExecuteAtomic(
            "Inspection routing completion transaction failed.",
            () =>
            {
                if (AdvanceCursor(RoutingDoneCursor, seq, CursorNow()) == 0)
                {
                    return false;
                }
                if (flow is not null)
                {
                    var entity = BoxFlowEntity.FromDomain(flow, JsonOptions);
                    var updated = database.Updateable(entity)
                        .Where(current => current.Barcode == entity.Barcode && current.Version == expectedVersion)
                        .ExecuteCommand();
                    if (updated != 1)
                    {
                        throw new DomainRuleException(
                            "BoxFlowVersionConflict",
                            $"BoxFlow '{flow.Id}' no longer has expected version {expectedVersion}.");
                    }
                }
                if (inspectionEvent is not null)
                {
                    InsertEvent(inspectionEvent);
                }
                return true;
            },
            flow is null ? null : BoxFlowChangedOutbox(flow, cursor)));
    }

    public ValueTask<long> TryCommitPickRequestAsync(
        PickTask task,
        BoxFlow flow,
        long expectedFlowVersion,
        long seq,
        RuntimeEventCursor cursor,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        long taskSeq = 0;
        var committed = ExecuteAtomic(
            "Pick task creation transaction failed.",
            () =>
            {
                if (AdvanceCursor(PickRequestCursor, seq, CursorNow()) == 0)
                {
                    return false;
                }
                taskSeq = AllocateResultSeq("pick-task-seq");
                task.MarkSubmitted(taskSeq, DateTimeOffset.UtcNow);
                database.Insertable(PickTaskEntity.FromDomain(task)).ExecuteCommand();
                var entity = BoxFlowEntity.FromDomain(flow, JsonOptions);
                var updated = database.Updateable(entity)
                    .Where(current => current.Barcode == entity.Barcode && current.Version == expectedFlowVersion)
                    .ExecuteCommand();
                if (updated != 1)
                {
                    throw new DomainRuleException(
                        "BoxFlowVersionConflict",
                        $"BoxFlow '{flow.Id}' no longer has expected version {expectedFlowVersion}.");
                }
                return true;
            },
            BoxFlowChangedOutbox(flow, cursor));
        return ValueTask.FromResult(committed ? taskSeq : 0);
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
        var pickUnfinished = database.Queryable<PickTaskEntity>()
            .Where(item => item.RobotId == robotId)
            .In(item => item.Status, UnfinishedRobotTaskStatuses)
            .Any();
        var placeUnfinished = database.Queryable<PlaceTaskEntity>()
            .Where(item => item.RobotId == robotId)
            .In(item => item.Status, UnfinishedRobotTaskStatuses)
            .Any();
        return ValueTask.FromResult(pickUnfinished || placeUnfinished);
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

    public ValueTask<BoxFlow> UpdateBoxFlowSimpleAsync(
        BoxFlow flow, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ExecuteAtomic(
            "BoxFlow update transaction failed.",
            () =>
            {
                var updated = database.Updateable(BoxFlowEntity.FromDomain(flow, JsonOptions))
                    .Where(current => current.Barcode == flow.Id && current.Version == expectedVersion)
                    .ExecuteCommand();
                if (updated != 1)
                {
                    throw new DomainRuleException(
                        "BoxFlowVersionConflict",
                        $"BoxFlow '{flow.Id}' no longer has expected version {expectedVersion}.");
                }
                return true;
            },
            BoxFlowChangedOutbox(flow, cursor));
        return ValueTask.FromResult(flow);
    }

    public ValueTask<long> TryCommitPlaceTaskAsync(
        PlaceTask task,
        BoxFlow flow,
        long expectedFlowVersion,
        long seq,
        RuntimeEventCursor cursor,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        long taskSeq = 0;
        var committed = ExecuteAtomic(
            "Place task creation transaction failed.",
            () =>
            {
                taskSeq = AllocateResultSeq("place-task-seq");
                task.MarkSubmitted(taskSeq, DateTimeOffset.UtcNow);
                database.Insertable(PlaceTaskEntity.FromDomain(task)).ExecuteCommand();
                var entity = BoxFlowEntity.FromDomain(flow, JsonOptions);
                var updated = database.Updateable(entity)
                    .Where(current => current.Barcode == entity.Barcode && current.Version == expectedFlowVersion)
                    .ExecuteCommand();
                if (updated != 1)
                {
                    throw new DomainRuleException(
                        "BoxFlowVersionConflict",
                        $"BoxFlow '{flow.Id}' no longer has expected version {expectedFlowVersion}.");
                }
                return true;
            },
            BoxFlowChangedOutbox(flow, cursor));
        return ValueTask.FromResult(committed ? taskSeq : 0);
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
        BoxFlow flow,
        long expectedFlowVersion,
        long seq,
        RuntimeEventCursor cursor,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(ExecuteAtomic(
            "Place done atomic commit transaction failed.",
            () =>
            {
                if (AdvanceCursor(PlaceDoneCursor, seq, CursorNow()) == 0)
                {
                    return false;
                }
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
                var flowEntity = BoxFlowEntity.FromDomain(flow, JsonOptions);
                var updatedFlow = database.Updateable(flowEntity)
                    .Where(current => current.Barcode == flow.Id && current.Version == expectedFlowVersion)
                    .ExecuteCommand();
                if (updatedFlow != 1)
                {
                    throw new DomainRuleException(
                        "BoxFlowVersionConflict",
                        $"BoxFlow '{flow.Id}' no longer has expected version {expectedFlowVersion}.");
                }
                return true;
            },
            BoxFlowChangedOutbox(flow, cursor),
            extraOutbox: PalletStationChangedOutbox(station, DeriveCursor(cursor))));
    }

    public ValueTask<bool> TryCommitPlaceFailureAsync(
        PlaceTask task,
        long expectedTaskVersion,
        BoxFlow flow,
        long expectedFlowVersion,
        string blockDetail,
        long seq,
        RuntimeEventCursor cursor,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(ExecuteAtomic(
            "Place failure commit transaction failed.",
            () =>
            {
                if (AdvanceCursor(PlaceDoneCursor, seq, CursorNow()) == 0)
                {
                    return false;
                }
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
                var updatedFlow = database.Updateable(BoxFlowEntity.FromDomain(flow, JsonOptions))
                    .Where(current => current.Barcode == flow.Id && current.Version == expectedFlowVersion)
                    .ExecuteCommand();
                if (updatedFlow != 1)
                {
                    throw new DomainRuleException(
                        "BoxFlowVersionConflict",
                        $"BoxFlow '{flow.Id}' no longer has expected version {expectedFlowVersion}.");
                }
                return true;
            },
            BoxFlowChangedOutbox(flow, cursor)));
    }

    public ValueTask<bool> TryCommitPickFailureAsync(
        PickTask task,
        long expectedTaskVersion,
        BoxFlow flow,
        long expectedFlowVersion,
        string blockDetail,
        long seq,
        RuntimeEventCursor cursor,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(ExecuteAtomic(
            "Pick failure commit transaction failed.",
            () =>
            {
                if (AdvanceCursor(PickDoneCursor, seq, CursorNow()) == 0)
                {
                    return false;
                }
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
                var updatedFlow = database.Updateable(BoxFlowEntity.FromDomain(flow, JsonOptions))
                    .Where(current => current.Barcode == flow.Id && current.Version == expectedFlowVersion)
                    .ExecuteCommand();
                if (updatedFlow != 1)
                {
                    throw new DomainRuleException(
                        "BoxFlowVersionConflict",
                        $"BoxFlow '{flow.Id}' no longer has expected version {expectedFlowVersion}.");
                }
                return true;
            },
            BoxFlowChangedOutbox(flow, cursor)));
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

    private static OutboxEventEntity PalletStationChangedOutbox(PalletStation station, RuntimeEventCursor cursor) => new()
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

    private int AdvanceCursor(string cursorKey, long seq, string now)
    {
        var updated = database.Updateable<InspectionSeqCursorEntity>()
            .SetColumns(item => item.LastSeq == seq)
            .SetColumns(item => item.UpdatedAt == now)
            .Where(item => item.CursorKey == cursorKey && item.LastSeq < seq)
            .ExecuteCommand();
        if (updated == 1)
        {
            return 1;
        }
        var existing = database.Queryable<InspectionSeqCursorEntity>().InSingle(cursorKey);
        if (existing is null)
        {
            database.Insertable(new InspectionSeqCursorEntity
            {
                CursorKey = cursorKey,
                LastSeq = seq,
                UpdatedAt = now,
            }).ExecuteCommand();
            return 1;
        }
        return 0;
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

    private void InsertEvent(InspectionEvent inspectionEvent, long? resultSeq = null) =>
        database.Insertable(InspectionEventEntity.FromDomain(inspectionEvent, resultSeq)).ExecuteCommand();

    private static string CursorNow() => DateTimeOffset.UtcNow.ToString("O");

    /// <summary>同一事务内第二个 Outbox 事件需要独立的 stream sequence。</summary>
    private static RuntimeEventCursor DeriveCursor(RuntimeEventCursor cursor) =>
        new(cursor.ServerEpoch, cursor.SnapshotVersion, cursor.StreamSequence + 1);

    private static string? NormalizeBarcodeOrNull(string? barcode)
    {
        if (string.IsNullOrWhiteSpace(barcode))
        {
            return null;
        }
        var identity = barcode.Trim();
        return identity.Length is 0 or > 128 ? null : identity;
    }

    private static void SetQrResultSeq(BoxFlow flow, long resultSeq) =>
        flow.MarkQrResultSeqAllocated(resultSeq);

    private static void SetWeightResultSeq(BoxFlow flow, long resultSeq) =>
        flow.MarkWeightResultSeqAllocated(resultSeq);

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

    private static OutboxEventEntity BoxFlowChangedOutbox(BoxFlow flow, RuntimeEventCursor cursor) => new()
    {
        EventId = Guid.NewGuid().ToString("D"),
        AggregateId = flow.Id,
        AggregateType = "BoxFlow",
        EventType = "BoxFlowChanged",
        PayloadJson = JsonSerializer.Serialize(new
        {
            barcode = flow.Id,
            flow.Version,
            stage = flow.Stage.ToString(),
            verdict = flow.Verdict?.ToString(),
            route = flow.Route?.ToString(),
            blockedReason = flow.BlockedReason?.ToString(),
        }, JsonOptions),
        OccurredAt = flow.UpdatedAt.ToString("O"),
        ServerEpoch = cursor.ServerEpoch,
        SnapshotVersion = cursor.SnapshotVersion,
        StreamSequence = cursor.StreamSequence,
        Attempts = 0,
    };
}
