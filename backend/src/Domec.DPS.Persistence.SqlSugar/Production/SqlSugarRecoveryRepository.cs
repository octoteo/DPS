using System.Text.Json;
using Domec.DPS.Application.Production;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Domain.Common;
using Domec.DPS.Domain.Production;
using Domec.DPS.Persistence.SqlSugar.Commands;
using SqlSugar;

namespace Domec.DPS.Persistence.SqlSugar.Production;

internal sealed class SqlSugarRecoveryRepository(ISqlSugarClient database) : IRecoveryRepository
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public ValueTask<RecoveryCase?> FindCaseAsync(Guid caseId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var entity = database.Queryable<RecoveryCaseEntity>().InSingle(caseId.ToString("D"));
        return ValueTask.FromResult(entity is null ? null : entity.ToDomain());
    }

    public ValueTask<RecoveryCase?> FindOpenCaseForTargetAsync(
        RecoveryTargetKind targetKind, string targetId, RecoveryReason reason, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var kind = targetKind.ToString();
        var reasonText = reason.ToString();
        var entity = database.Queryable<RecoveryCaseEntity>()
            .Where(item => item.TargetKind == kind && item.TargetId == targetId &&
                item.Reason == reasonText && item.Status == "Open")
            .First();
        return ValueTask.FromResult(entity is null ? null : entity.ToDomain());
    }

    public ValueTask<RecoveryCase?> FindOpenCaseForTargetAsync(
        RecoveryTargetKind targetKind, string targetId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var kind = targetKind.ToString();
        var entity = database.Queryable<RecoveryCaseEntity>()
            .Where(item => item.TargetKind == kind && item.TargetId == targetId && item.Status == "Open")
            .First();
        return ValueTask.FromResult(entity is null ? null : entity.ToDomain());
    }

    public ValueTask<IReadOnlyList<RecoveryCase>> ReadOpenCasesAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        IReadOnlyList<RecoveryCase> cases = database.Queryable<RecoveryCaseEntity>()
            .Where(item => item.Status == "Open")
            .OrderBy(item => item.CreatedAt, OrderByType.Asc)
            .ToList()
            .Select(entity => entity.ToDomain())
            .ToArray();
        return ValueTask.FromResult(cases);
    }

    public ValueTask<RecoveryCasePage> ReadCasesAsync(RecoveryCaseQuery query, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var source = database.Queryable<RecoveryCaseEntity>();
        if (!string.IsNullOrWhiteSpace(query.Status))
        {
            var status = query.Status.Trim();
            source = source.Where(item => item.Status == status);
        }
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var search = query.Search.Trim();
            source = source.Where(item => item.TargetId.Contains(search) || (item.Barcode != null && item.Barcode.Contains(search)));
        }
        var total = source.Count();
        var items = source
            .OrderBy(item => item.UpdatedAt, OrderByType.Desc)
            .OrderBy(item => item.CaseId, OrderByType.Desc)
            .ToPageList(query.Page, query.PageSize)
            .Select(entity => entity.ToDomain())
            .ToArray();
        return ValueTask.FromResult(new RecoveryCasePage(items, query.Page, query.PageSize, total));
    }

    public ValueTask CreateCaseAsync(
        RecoveryCase recoveryCase, RuntimeEventCursor cursor, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ExecuteAtomic(
            "Recovery case creation transaction failed.",
            () =>
            {
                database.Insertable(RecoveryCaseEntity.FromDomain(recoveryCase)).ExecuteCommand();
                return true;
            },
            RecoveryCaseChangedOutbox(recoveryCase, cursor),
            duplicateViolation: null,
            duplicateCode: null,
            duplicateMessage: null);
        return ValueTask.CompletedTask;
    }

    public ValueTask UpdateCaseAsync(
        RecoveryCase recoveryCase, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ExecuteAtomic(
            "Recovery case update transaction failed.",
            () =>
            {
                var caseIdText = recoveryCase.Id.ToString("D");
                var updated = database.Updateable(RecoveryCaseEntity.FromDomain(recoveryCase))
                    .Where(current => current.CaseId == caseIdText && current.Version == expectedVersion)
                    .ExecuteCommand();
                if (updated != 1)
                {
                    throw new DomainRuleException(
                        "RecoveryCaseVersionConflict",
                        $"RecoveryCase '{recoveryCase.Id}' no longer has expected version {expectedVersion}.");
                }
                return true;
            },
            RecoveryCaseChangedOutbox(recoveryCase, cursor));
        return ValueTask.CompletedTask;
    }

    private static readonly string[] ActiveRobotTaskStatuses = ["Submitted", "Executing"];

    public ValueTask<IReadOnlyList<PickTask>> ReadActivePickTasksAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        IReadOnlyList<PickTask> tasks = database.Queryable<PickTaskEntity>()
            .In(item => item.Status, ActiveRobotTaskStatuses)
            .OrderBy(item => item.UpdatedAt, OrderByType.Asc)
            .ToList()
            .Select(entity => entity.ToDomain())
            .ToArray();
        return ValueTask.FromResult(tasks);
    }

    public ValueTask<IReadOnlyList<PlaceTask>> ReadActivePlaceTasksAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        IReadOnlyList<PlaceTask> tasks = database.Queryable<PlaceTaskEntity>()
            .In(item => item.Status, ActiveRobotTaskStatuses)
            .OrderBy(item => item.UpdatedAt, OrderByType.Asc)
            .ToList()
            .Select(entity => entity.ToDomain())
            .ToArray();
        return ValueTask.FromResult(tasks);
    }

    public ValueTask<IReadOnlyList<PickTask>> ReadUnknownPickTasksAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        IReadOnlyList<PickTask> tasks = database.Queryable<PickTaskEntity>()
            .Where(item => item.Status == "Unknown")
            .OrderBy(item => item.UpdatedAt, OrderByType.Asc)
            .ToList()
            .Select(entity => entity.ToDomain())
            .ToArray();
        return ValueTask.FromResult(tasks);
    }

    public ValueTask<IReadOnlyList<PlaceTask>> ReadUnknownPlaceTasksAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        IReadOnlyList<PlaceTask> tasks = database.Queryable<PlaceTaskEntity>()
            .Where(item => item.Status == "Unknown")
            .OrderBy(item => item.UpdatedAt, OrderByType.Asc)
            .ToList()
            .Select(entity => entity.ToDomain())
            .ToArray();
        return ValueTask.FromResult(tasks);
    }

    public ValueTask<IReadOnlyList<BarcodeLabel>> ReadStalledBarcodeLabelsAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        IReadOnlyList<BarcodeLabel> labels = database.Queryable<BarcodeLabelEntity>()
            .Where(item => item.LineStage == "Picking" || item.LineStage == "HeldByRobot" || item.LineStage == "Placing" || item.LineStage == "Blocked")
            .OrderBy(item => item.UpdatedAt, OrderByType.Asc)
            .ToList()
            .Select(entity => entity.ToDomain(JsonOptions))
            .ToArray();
        return ValueTask.FromResult(labels);
    }

    private void ExecuteAtomic(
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
            return;
        }
        if (result.ErrorException is DomainRuleException domain)
        {
            throw domain;
        }
        throw new InvalidOperationException(failureMessage, result.ErrorException);
    }

    private static OutboxEventEntity RecoveryCaseChangedOutbox(RecoveryCase recoveryCase, RuntimeEventCursor cursor) => new()
    {
        EventId = Guid.NewGuid().ToString("D"),
        AggregateId = recoveryCase.Id.ToString("D"),
        AggregateType = "RecoveryCase",
        EventType = "RecoveryCaseChanged",
        PayloadJson = JsonSerializer.Serialize(new
        {
            caseId = recoveryCase.Id,
            targetKind = recoveryCase.TargetKind.ToString(),
            targetId = recoveryCase.TargetId,
            status = recoveryCase.Status.ToString(),
            verdict = recoveryCase.Verdict?.ToString(),
        }, JsonOptions),
        OccurredAt = recoveryCase.UpdatedAt.ToString("O"),
        ServerEpoch = cursor.ServerEpoch,
        SnapshotVersion = cursor.SnapshotVersion,
        StreamSequence = cursor.StreamSequence,
        Attempts = 0,
    };
}
