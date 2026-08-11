using Domec.DPS.Contracts.Commands;

namespace Domec.DPS.Contracts.Audit;

public sealed record CommandAuditPageResponse(
    IReadOnlyList<CommandAuditItemResponse> Items,
    int Page,
    int PageSize,
    int Total);

public sealed record CommandAuditItemResponse(
    Guid CommandId,
    string CommandType,
    CommandState State,
    string ActorUserId,
    string? Reason,
    long? ExpectedVersion,
    long Version,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    string CorrelationId,
    string? FailureCode);
