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

    public ValueTask<long> CommitScanIdentityAsync(
        BarcodeLabel label, long? expectedExistingVersion, long seq, RuntimeEventCursor cursor, CancellationToken cancellationToken) =>
        CommitIdentityAsync(label, expectedExistingVersion, seq, cursor, cancellationToken);

    public ValueTask<long> CommitBarcodeLabelIdentityAsync(
        BarcodeLabel label, long? expectedExistingVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken) =>
        CommitIdentityAsync(label, expectedExistingVersion, null, cursor, cancellationToken);

    private ValueTask<long> CommitIdentityAsync(
        BarcodeLabel label,
        long? expectedExistingVersion,
        long? scanSeq,
        RuntimeEventCursor cursor,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        long resultSeq = 0;
        ExecuteAtomic(
            "BarcodeLabel identity transaction failed.",
            () =>
            {
                if (scanSeq.HasValue)
                {
                    AdvanceCursor(InspectionSeqCursors.QrScanFor(label.Id), scanSeq.Value, CursorNow());
                }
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
        BarcodeLabel flow,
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
                var now = CursorNow();
                if (AdvanceCursor(ScaleRequestCursor, seq, now) == 0)
                {
                    return false;
                }
                AdvanceCursor(InspectionSeqCursors.ScaleRequestFor(flow.Id), seq, now);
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
        BarcodeLabel flow,
        long expectedVersion,
        RuntimeEventCursor cursor,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        long resultSeq = 0;
        ExecuteAtomic(
            "BarcodeLabel route decision transaction failed.",
            () =>
            {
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
            BarcodeLabelChangedOutbox(flow, cursor));
        return ValueTask.FromResult(resultSeq);
    }

    public ValueTask<bool> TryCommitRoutingCompletionAsync(
        BarcodeLabel? flow,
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

    public ValueTask<long> TryCommitPlaceTaskAsync(
        PlaceTask task,
        BarcodeLabel flow,
        long expectedFlowVersion,
        long seq,
        RuntimeEventCursor cursor,
        CancellationToken cancellationToken,
        PlaceTaskCycleStart? cycleStart = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        long taskSeq = 0;
        var committed = ExecuteAtomic(
            "Place task creation transaction failed.",
            () =>
            {
                if (seq > 0 && AdvanceCursor(InspectionSeqCursors.PickDone, seq, CursorNow()) == 0)
                {
                    return false;
                }
                if (cycleStart is not null)
                {
                    var station = PalletStationEntity.FromDomain(cycleStart.Station);
                    database.Insertable(PalletCycleEntity.FromDomain(cycleStart.Station.CurrentCycle!, JsonOptions)).ExecuteCommand();
                    if (database.Updateable(station).Where(current => current.PalletStationId == station.PalletStationId &&
                        current.State == "Empty" && current.StateVersion == cycleStart.ExpectedStateVersion).ExecuteCommand() != 1)
                    {
                        throw new DomainRuleException("PalletStationVersionConflict", "工位已更新，请刷新工位状态后重试。");
                    }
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
        BarcodeLabel flow,
        long expectedFlowVersion,
        long seq,
        RuntimeEventCursor cursor,
        RuntimeEventCursor stationCursor,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(ExecuteAtomic(
            "Place done atomic commit transaction failed.",
            () =>
            {
                if (seq > 0 && AdvanceCursor(PlaceDoneCursor, seq, CursorNow()) == 0)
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
        long seq,
        RuntimeEventCursor cursor,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(ExecuteAtomic(
            "Place failure commit transaction failed.",
            () =>
            {
                if (seq > 0 && AdvanceCursor(PlaceDoneCursor, seq, CursorNow()) == 0)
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
        long seq,
        RuntimeEventCursor cursor,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(ExecuteAtomic(
            "Pick failure commit transaction failed.",
            () =>
            {
                if (seq > 0 && AdvanceCursor(PickDoneCursor, seq, CursorNow()) == 0)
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
