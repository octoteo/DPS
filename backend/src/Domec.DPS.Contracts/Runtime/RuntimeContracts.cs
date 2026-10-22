using System.Text.Json.Serialization;

namespace Domec.DPS.Contracts.Runtime;

[JsonConverter(typeof(JsonStringEnumConverter<OperatingMode>))]
public enum OperatingMode
{
    Unknown,
    Manual,
    Automatic,
}

[JsonConverter(typeof(JsonStringEnumConverter<RuntimeState>))]
public enum RuntimeState
{
    Unknown,
    Initializing,
    Ready,
    Paused,
    Recovery,
    Faulted,
    Maintenance,
    Stopping,
}

[JsonConverter(typeof(JsonStringEnumConverter<DataQuality>))]
public enum DataQuality
{
    Unknown,
    Good,
    Uncertain,
    Bad,
    Stale,
}

[JsonConverter(typeof(JsonStringEnumConverter<FreshnessState>))]
public enum FreshnessState
{
    Unknown,
    Fresh,
    Aging,
    Stale,
}

public sealed record DeviceHealthResponse(
    string DeviceId,
    string RuntimeState,
    DataQuality Quality,
    FreshnessState Freshness,
    DateTimeOffset? SourceTimestamp,
    DateTimeOffset? ReceivedAt,
    long ConnectionEpoch,
    long Version,
    string? DisabledReason);

public sealed record RuntimeSnapshotResponse(
    string ServerEpoch,
    long SnapshotVersion,
    long LastStreamSeq,
    DateTimeOffset GeneratedAt,
    OperatingMode OperatingMode,
    RuntimeState RuntimeState,
    bool ServiceReady,
    bool OperationalReady,
    IReadOnlyList<string> OperationalDisabledReasons,
    IReadOnlyList<DeviceHealthResponse> Devices,
    int ActiveCommandCount,
    bool ActiveCommandsTruncated,
    IReadOnlyList<CommandProjectionResponse> ActiveCommands,
    IReadOnlyList<AlarmProjectionResponse> ActiveAlarms);

public sealed record CommandProjectionResponse(
    string CommandId,
    string CommandType,
    string State,
    long Version,
    DateTimeOffset UpdatedAt,
    string CorrelationId,
    string? FailureCode,
    string? FailureDetail);

public sealed record AlarmProjectionResponse(
    string AlarmId,
    string Severity,
    string Code,
    string Message,
    string Source,
    DateTimeOffset RaisedAt,
    bool Acknowledged,
    long Version,
    string State = "Active",
    DateTimeOffset? AcknowledgedAt = null,
    string? AcknowledgedBy = null,
    DateTimeOffset? ResetAt = null,
    string? ResetBy = null);

public sealed record RealtimeEnvelope<T>(
    string ServerEpoch,
    long SnapshotVersion,
    long StreamSeq,
    DateTimeOffset OccurredAt,
    string Type,
    T Data);
