using System.Text.Json;
using Domec.DPS.Application.Production;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Domain.Common;
using Domec.DPS.Domain.Production;
using Domec.DPS.Persistence.SqlSugar.Commands;
using SqlSugar;

namespace Domec.DPS.Persistence.SqlSugar.Production;

internal sealed class SqlSugarControlLeaseRepository(ISqlSugarClient database) : IControlLeaseRepository
{
    public ValueTask<ControlLease?> FindCurrentLeaseAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var entity = database.Queryable<ControlLeaseEntity>()
            .OrderBy(item => item.UpdatedAt, OrderByType.Desc)
            .First();
        return ValueTask.FromResult(entity is null ? null : entity.ToDomain());
    }

    public ValueTask CreateLeaseAsync(
        ControlLease lease, RuntimeEventCursor cursor, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ExecuteAtomic(
            "Control lease creation transaction failed.",
            () =>
            {
                database.Insertable(ControlLeaseEntity.FromDomain(lease)).ExecuteCommand();
                return true;
            },
            ControlLeaseChangedOutbox(lease, cursor, remoteControlEnabled: null));
        return ValueTask.CompletedTask;
    }

    public ValueTask UpdateLeaseAsync(
        ControlLease lease, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ExecuteAtomic(
            "Control lease update transaction failed.",
            () =>
            {
                var leaseIdText = lease.Id.ToString("D");
                var updated = database.Updateable(ControlLeaseEntity.FromDomain(lease))
                    .Where(current => current.LeaseId == leaseIdText && current.Version == expectedVersion)
                    .ExecuteCommand();
                if (updated != 1)
                {
                    throw new DomainRuleException(
                        "ControlLeaseVersionConflict",
                        $"ControlLease '{lease.Id}' no longer has expected version {expectedVersion}.");
                }
                return true;
            },
            ControlLeaseChangedOutbox(lease, cursor, remoteControlEnabled: null));
        return ValueTask.CompletedTask;
    }

    public ValueTask<RemoteControlPolicyState?> FindRemoteControlPolicyAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var entity = database.Queryable<RemoteControlPolicyEntity>().InSingle(1);
        return ValueTask.FromResult(entity is null ? null : entity.ToDomain());
    }

    public ValueTask UpsertRemoteControlPolicyAsync(
        RemoteControlPolicyState policy, RuntimeEventCursor cursor, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var entity = RemoteControlPolicyEntity.FromDomain(policy);
        ExecuteAtomic(
            "Remote control policy update transaction failed.",
            () =>
            {
                var existing = database.Queryable<RemoteControlPolicyEntity>().InSingle(1);
                if (existing is null)
                {
                    database.Insertable(entity).ExecuteCommand();
                }
                else
                {
                    database.Updateable(entity).Where(current => current.Id == 1).ExecuteCommand();
                }
                return true;
            },
            RemoteControlPolicyChangedOutbox(policy, cursor));
        return ValueTask.CompletedTask;
    }

    private static OutboxEventEntity ControlLeaseChangedOutbox(
        ControlLease lease,
        RuntimeEventCursor cursor,
        bool? remoteControlEnabled) => new()
    {
        EventId = Guid.NewGuid().ToString("D"),
        AggregateId = lease.Id.ToString("D"),
        AggregateType = "ControlLease",
        EventType = "ControlLeaseChanged",
        PayloadJson = JsonSerializer.Serialize(new ControlLeaseOutboxPayload(
            lease.Id,
            lease.Target,
            lease.OwnerUserId,
            lease.Status.ToString(),
            lease.LastHeartbeatAt.ToString("O"),
            lease.EndedAt?.ToString("O"),
            lease.Version,
            remoteControlEnabled), JsonOptions),
        OccurredAt = lease.UpdatedAt.ToString("O"),
        ServerEpoch = cursor.ServerEpoch,
        SnapshotVersion = cursor.SnapshotVersion,
        StreamSequence = cursor.StreamSequence,
        Attempts = 0,
    };

    private static OutboxEventEntity RemoteControlPolicyChangedOutbox(
        RemoteControlPolicyState policy,
        RuntimeEventCursor cursor) => new()
    {
        EventId = Guid.NewGuid().ToString("D"),
        AggregateId = "remote-control-policy",
        AggregateType = "RemoteControlPolicy",
        EventType = "ControlLeaseChanged",
        PayloadJson = JsonSerializer.Serialize(new ControlLeaseOutboxPayload(
            null, null, null, null, null, null, null, policy.Enabled), JsonOptions),
        OccurredAt = policy.ChangedAt.ToString("O"),
        ServerEpoch = cursor.ServerEpoch,
        SnapshotVersion = cursor.SnapshotVersion,
        StreamSequence = cursor.StreamSequence,
        Attempts = 0,
    };

    private void ExecuteAtomic(
        string failureMessage,
        Func<bool> write,
        OutboxEventEntity? outbox = null)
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


    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
}
