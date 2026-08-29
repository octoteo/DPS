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

    private const string QrRequestCursor = InspectionSeqCursors.QrRequest;
    private const string ScaleRequestCursor = InspectionSeqCursors.ScaleRequest;
    private const string QrResultCursor = InspectionSeqCursors.QrResult;
    private const string WeightResultCursor = InspectionSeqCursors.WeightResult;
    private const string DoneEvidenceCursor = InspectionSeqCursors.DoneEvidence;
    private const string RoutingRequestCursor = InspectionSeqCursors.RoutingRequest;
    private const string RoutingResultCursor = InspectionSeqCursors.RoutingResult;
    private const string RoutingDoneCursor = InspectionSeqCursors.RoutingDone;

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

    private static string? NormalizeBarcodeOrNull(string barcode)
    {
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
        string? duplicateMessage = null)
    {
        var result = database.Ado.UseTran(() =>
        {
            var outcome = write();
            if (outbox is not null)
            {
                database.Insertable(outbox).ExecuteCommand();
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
