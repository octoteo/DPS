using Domec.DPS.Domain.Common;

namespace Domec.DPS.Domain.Commands;

public sealed class ProductionCommand
{
    private static readonly Dictionary<ProductionCommandStatus, ProductionCommandStatus[]> AllowedTransitions =
        new Dictionary<ProductionCommandStatus, ProductionCommandStatus[]>
        {
            [ProductionCommandStatus.Requested] = [ProductionCommandStatus.Validating, ProductionCommandStatus.Rejected],
            [ProductionCommandStatus.Validating] = [ProductionCommandStatus.Accepted, ProductionCommandStatus.Rejected],
            [ProductionCommandStatus.Accepted] = [ProductionCommandStatus.Executing, ProductionCommandStatus.Cancelled, ProductionCommandStatus.Failed, ProductionCommandStatus.Unknown],
            [ProductionCommandStatus.Executing] = [ProductionCommandStatus.Completed, ProductionCommandStatus.Rejected, ProductionCommandStatus.Failed, ProductionCommandStatus.TimedOut, ProductionCommandStatus.Cancelled, ProductionCommandStatus.Unknown],
            [ProductionCommandStatus.Unknown] = [ProductionCommandStatus.Executing, ProductionCommandStatus.Completed, ProductionCommandStatus.Failed, ProductionCommandStatus.Cancelled],
            [ProductionCommandStatus.TimedOut] = [ProductionCommandStatus.Unknown],
            [ProductionCommandStatus.Cancelled] = [ProductionCommandStatus.Unknown],
        };

    private ProductionCommand()
    {
    }

    public Guid Id { get; private init; }
    public string CommandType { get; private init; } = string.Empty;
    public string PayloadJson { get; private init; } = string.Empty;
    public string PayloadHash { get; private init; } = string.Empty;
    public string ActorUserId { get; private init; } = string.Empty;
    public string CorrelationId { get; private init; } = string.Empty;
    public string? TerminalId { get; private init; }
    public string? Reason { get; private init; }
    public long? ExpectedVersion { get; private init; }
    public ProductionCommandStatus Status { get; private set; }
    public long Version { get; private set; }
    public DateTimeOffset CreatedAt { get; private init; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public string? FailureCode { get; private set; }
    public string? FailureDetail { get; private set; }

    public static ProductionCommand Create(
        Guid id,
        string commandType,
        string payloadJson,
        string payloadHash,
        string actorUserId,
        string correlationId,
        string? reason,
        long? expectedVersion,
        DateTimeOffset now,
        string? terminalId = null)
    {
        if (id == Guid.Empty)
        {
            throw new DomainRuleException("CommandIdRequired", "CommandId must not be empty.");
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(commandType);
        ArgumentException.ThrowIfNullOrWhiteSpace(payloadHash);
        ArgumentException.ThrowIfNullOrWhiteSpace(actorUserId);
        ArgumentException.ThrowIfNullOrWhiteSpace(correlationId);

        return new ProductionCommand
        {
            Id = id,
            CommandType = commandType,
            PayloadJson = payloadJson,
            PayloadHash = payloadHash,
            ActorUserId = actorUserId,
            CorrelationId = correlationId,
            TerminalId = string.IsNullOrWhiteSpace(terminalId) ? null : terminalId.Trim(),
            Reason = reason,
            ExpectedVersion = expectedVersion,
            Status = ProductionCommandStatus.Requested,
            Version = 1,
            CreatedAt = now,
            UpdatedAt = now,
        };
    }

    public static ProductionCommand Rehydrate(
        Guid id,
        string commandType,
        string payloadJson,
        string payloadHash,
        string actorUserId,
        string correlationId,
        string? reason,
        long? expectedVersion,
        ProductionCommandStatus status,
        long version,
        DateTimeOffset createdAt,
        DateTimeOffset updatedAt,
        string? failureCode,
        string? failureDetail,
        string? terminalId = null) =>
        new()
        {
            Id = id,
            CommandType = commandType,
            PayloadJson = payloadJson,
            PayloadHash = payloadHash,
            ActorUserId = actorUserId,
            CorrelationId = correlationId,
            TerminalId = string.IsNullOrWhiteSpace(terminalId) ? null : terminalId.Trim(),
            Reason = reason,
            ExpectedVersion = expectedVersion,
            Status = status,
            Version = version,
            CreatedAt = createdAt,
            UpdatedAt = updatedAt,
            FailureCode = failureCode,
            FailureDetail = failureDetail,
        };

    public void TransitionTo(
        ProductionCommandStatus next,
        DateTimeOffset now,
        string? failureCode = null,
        string? failureDetail = null)
    {
        if (Status == next)
        {
            return;
        }

        if (!AllowedTransitions.TryGetValue(Status, out var allowed) || !allowed.Contains(next))
        {
            throw new DomainRuleException(
                "InvalidCommandTransition",
                $"Command cannot transition from {Status} to {next}.");
        }

        Status = next;
        Version++;
        UpdatedAt = now;
        FailureCode = failureCode;
        FailureDetail = failureDetail;
    }

    public bool Matches(string commandType, string payloadHash, string actorUserId) =>
        string.Equals(CommandType, commandType, StringComparison.Ordinal) &&
        string.Equals(PayloadHash, payloadHash, StringComparison.Ordinal) &&
        string.Equals(ActorUserId, actorUserId, StringComparison.Ordinal);

    public bool MatchesRequest(
        string commandType,
        string payloadHash,
        string actorUserId,
        long? expectedVersion,
        string? reason) =>
        Matches(commandType, payloadHash, actorUserId) &&
        ExpectedVersion == expectedVersion &&
        string.Equals(Reason, reason, StringComparison.Ordinal);
}
