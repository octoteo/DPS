using Domec.DPS.Contracts.Runtime;

namespace Domec.DPS.Contracts.Observability;

public sealed record ObservabilityResponse(
    string ServerEpoch,
    long SnapshotVersion,
    long LastStreamSeq,
    DateTimeOffset GeneratedAt,
    OperatingMode OperatingMode,
    RuntimeState RuntimeState,
    bool ServiceReady,
    bool OperationalReady,
    IReadOnlyList<string> DisabledReasons,
    ObservabilityDatabaseResponse DpsDatabase,
    ObservabilityDatabaseResponse IdentityDatabase,
    RealtimeDeliveryResponse RealtimeDelivery,
    ProcessResourceResponse Process);

public sealed record ObservabilityDatabaseResponse(
    string SchemaVersion,
    bool Writable,
    string? DisabledReason);

public sealed record RealtimeDeliveryResponse(
    bool Ready,
    DateTimeOffset? LastSuccessfulCycleAt,
    DateTimeOffset? LastAttemptAt,
    int ConsecutiveFailures,
    int LastBatchSize,
    bool LastBatchSaturated,
    string? DisabledReason);

public sealed record ProcessResourceResponse(
    DateTimeOffset StartedAt,
    TimeSpan Uptime,
    long WorkingSetBytes,
    long ManagedHeapBytes,
    int ThreadCount);
