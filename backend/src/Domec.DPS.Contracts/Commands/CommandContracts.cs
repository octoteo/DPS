using System.Text.Json;
using System.Text.Json.Serialization;

namespace Domec.DPS.Contracts.Commands;

[JsonConverter(typeof(JsonStringEnumConverter<CommandState>))]
public enum CommandState
{
    Requested,
    Validating,
    Accepted,
    Executing,
    Completed,
    Rejected,
    Failed,
    TimedOut,
    Cancelled,
    Unknown,
}

public sealed record CommandRequest(
    Guid CommandId,
    long? ExpectedVersion,
    string? Reason,
    DateTimeOffset ClientTimestamp,
    JsonElement Payload);

public sealed record CommandAcceptedResponse(
    Guid CommandId,
    string CorrelationId,
    CommandState CurrentState,
    DateTimeOffset AcceptedAt,
    long Version,
    bool Duplicate);

public sealed record CommandStatusResponse(
    Guid CommandId,
    string CommandType,
    CommandState State,
    long Version,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    string CorrelationId,
    string? FailureCode,
    string? FailureDetail);

public sealed record CommandStateChanged(
    Guid CommandId,
    string CommandType,
    CommandState State,
    long Version,
    string CorrelationId,
    string? FailureCode,
    string? FailureDetail);
