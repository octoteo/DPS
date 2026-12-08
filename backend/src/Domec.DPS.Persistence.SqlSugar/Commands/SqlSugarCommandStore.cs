using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Domain.Commands;
using Domec.DPS.Persistence.SqlSugar.Production;
using SqlSugar;

namespace Domec.DPS.Persistence.SqlSugar.Commands;

internal sealed class SqlSugarCommandStore(ISqlSugarClient database) : ICommandStore
{
    public ValueTask<CommandAcceptance> AcceptAsync(
        ProductionCommand command,
        RuntimeEventCursor cursor,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var id = command.Id.ToString("D");
        var existing = database.Queryable<CommandRecordEntity>().InSingle(id);
        if (existing is not null)
        {
            var existingCommand = existing.ToDomain();
            var kind = existingCommand.MatchesRequest(
                    command.CommandType,
                    command.PayloadHash,
                    command.ActorUserId,
                    command.ExpectedVersion,
                    command.Reason)
                ? CommandAcceptanceKind.Duplicate
                : CommandAcceptanceKind.Conflict;
            return ValueTask.FromResult(new CommandAcceptance(kind, existingCommand));
        }

        var entity = CommandRecordEntity.FromDomain(command);
        var outbox = CommandRealtimeOutboxFactory.Create(command, "CommandAccepted", cursor);
        var result = database.Ado.UseTran(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            database.Insertable(entity).ExecuteCommand();
            SqlSugarConveyorCheckpoints.Record(database, command);
            database.Insertable(outbox).ExecuteCommand();
            cancellationToken.ThrowIfCancellationRequested();
        });

        if (!result.IsSuccess)
        {
            cancellationToken.ThrowIfCancellationRequested();
            throw new InvalidOperationException("Failed to accept the production command transaction.", result.ErrorException);
        }

        return ValueTask.FromResult(new CommandAcceptance(CommandAcceptanceKind.Created, command));
    }

    public ValueTask UpdateAsync(
        ProductionCommand command,
        string eventType,
        RuntimeEventCursor cursor,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var entity = CommandRecordEntity.FromDomain(command);
        var expectedPreviousVersion = command.Version - 1;
        var outbox = CommandRealtimeOutboxFactory.Create(command, eventType, cursor);
        var updatedRows = 0;

        var result = database.Ado.UseTran(() =>
        {
            updatedRows = database.Updateable(entity)
                .Where(record => record.CommandId == entity.CommandId && record.Version == expectedPreviousVersion)
                .ExecuteCommand();
            if (updatedRows != 1)
            {
                throw new InvalidOperationException(
                    $"Command version conflict for {command.Id}. Expected persisted version {expectedPreviousVersion}.");
            }

            database.Insertable(outbox).ExecuteCommand();
        });

        if (!result.IsSuccess)
        {
            throw new InvalidOperationException("Failed to update the production command transaction.", result.ErrorException);
        }

        return ValueTask.CompletedTask;
    }

    public ValueTask<ProductionCommand?> FindAsync(Guid commandId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var entity = database.Queryable<CommandRecordEntity>().InSingle(commandId.ToString("D"));
        return ValueTask.FromResult(entity?.ToDomain());
    }

    public ValueTask<ActiveCommandPage> GetActiveAsync(int limit, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        var query = ActiveCommandQuery();
        var totalCount = query.Count();
        var entities = query
            .OrderBy(record => record.UpdatedAt, OrderByType.Desc)
            .Take(limit)
            .ToList();
        IReadOnlyList<ProductionCommand> commands = entities.Select(entity => entity.ToDomain()).ToArray();
        return ValueTask.FromResult(new ActiveCommandPage(commands, totalCount));
    }

    public ValueTask<IReadOnlyList<ProductionCommand>> GetRecoveryCandidatesAsync(
        int batchSize,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentOutOfRangeException.ThrowIfLessThan(batchSize, 1);
        var entities = database.Queryable<CommandRecordEntity>()
            .Where(record => record.Status == "Accepted" || record.Status == "Executing")
            .OrderBy(record => record.UpdatedAt, OrderByType.Asc)
            .Take(batchSize)
            .ToList();
        IReadOnlyList<ProductionCommand> commands = entities.Select(entity => entity.ToDomain()).ToArray();
        return ValueTask.FromResult(commands);
    }

    private ISugarQueryable<CommandRecordEntity> ActiveCommandQuery() =>
        database.Queryable<CommandRecordEntity>()
            .Where(record =>
                record.Status != "Completed" &&
                record.Status != "Rejected" &&
                record.Status != "Failed" &&
                record.Status != "TimedOut" &&
                record.Status != "Cancelled");

}
