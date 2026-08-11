using Domec.DPS.Domain.Commands;

namespace Domec.DPS.Application.Auditing;

public interface ICommandAuditReader
{
    ValueTask<CommandAuditPage> ReadPageAsync(
        int page,
        int pageSize,
        CancellationToken cancellationToken);
}

public sealed record CommandAuditPage(
    IReadOnlyList<CommandAuditItem> Items,
    int Page,
    int PageSize,
    int Total);

public sealed record CommandAuditItem(
    Guid CommandId,
    string CommandType,
    ProductionCommandStatus State,
    string ActorUserId,
    string? Reason,
    long? ExpectedVersion,
    long Version,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    string CorrelationId,
    string? FailureCode);
