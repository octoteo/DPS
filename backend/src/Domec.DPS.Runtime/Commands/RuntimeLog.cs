using Microsoft.Extensions.Logging;

namespace Domec.DPS.Runtime.Commands;

internal static partial class RuntimeLog
{
    [LoggerMessage(1001, LogLevel.Error, "Production coordinator failed to process {workItemType}")]
    public static partial void CoordinatorWorkFailed(
        ILogger logger,
        string workItemType,
        Exception exception);

    [LoggerMessage(1002, LogLevel.Warning, "Outbox event {eventId} for command {commandId} failed on delivery attempt {attempt}")]
    public static partial void OutboxPublishFailed(
        ILogger logger,
        Guid eventId,
        Guid commandId,
        int attempt,
        Exception exception);

    [LoggerMessage(1003, LogLevel.Error, "Cannot execute command {commandId}; persisted command or executor is missing")]
    public static partial void CommandExecutorMissing(ILogger logger, Guid commandId);

    [LoggerMessage(1004, LogLevel.Error, "Command executor failed for {commandId}")]
    public static partial void CommandExecutorFailed(
        ILogger logger,
        Guid commandId,
        Exception exception);

    [LoggerMessage(1005, LogLevel.Error, "Failed to read pending realtime Outbox events")]
    public static partial void OutboxReadFailed(ILogger logger, Exception exception);

    [LoggerMessage(1006, LogLevel.Error, "Failed to persist delivery failure for Outbox event {eventId}")]
    public static partial void OutboxFailureRecordFailed(
        ILogger logger,
        Guid eventId,
        Exception exception);

    [LoggerMessage(1007, LogLevel.Warning, "Superseded {eventCount} pending Outbox events from an earlier ServerEpoch; current epoch is {serverEpoch}")]
    public static partial void OutboxEventsSuperseded(ILogger logger, int eventCount, string serverEpoch);

    [LoggerMessage(1008, LogLevel.Warning, "Recovered command {commandId} as {status}; authoritative reconciliation is required")]
    public static partial void CommandRecoveredAsUnknown(
        ILogger logger,
        Guid commandId,
        Domec.DPS.Domain.Commands.ProductionCommandStatus status);

    [LoggerMessage(1009, LogLevel.Error, "Command {commandId} infrastructure operation {operation} failed; retry attempt {attempt} will not re-execute the mechanical command")]
    public static partial void CommandInfrastructureRetry(
        ILogger logger,
        Guid commandId,
        string operation,
        int attempt,
        Exception exception);

    [LoggerMessage(1010, LogLevel.Critical, "Durable realtime Outbox payload invariant failed; stopping the process so clients leave Live and the next ServerEpoch resynchronizes from Snapshot")]
    public static partial void OutboxInvariantViolated(ILogger logger, Exception exception);

    [LoggerMessage(1011, LogLevel.Error, "Device '{deviceId}' ledger activation succeeded but the runtime catalog reload failed; the new revision applies on the next reload or restart")]
    public static partial void DeviceCatalogReloadFailed(
        ILogger logger,
        string deviceId,
        Exception exception);

    [LoggerMessage(1012, LogLevel.Error, "Device side effect {effectId} dispatch {dispatchId} failed after its Dispatch Journal was committed")]
    public static partial void SideEffectDispatchFailed(
        ILogger logger,
        Guid effectId,
        Guid dispatchId,
        Exception exception);

    [LoggerMessage(1013, LogLevel.Error, "Device side-effect infrastructure operation {operation} failed for effect {effectId}")]
    public static partial void SideEffectInfrastructureFailed(
        ILogger logger,
        Guid? effectId,
        string operation,
        Exception exception);

    [LoggerMessage(1014, LogLevel.Warning, "Inspection orchestration step {step} failed; it will be retried without advancing any sequence cursor")]
    public static partial void InspectionOrchestrationRetry(
        ILogger logger,
        string step,
        Exception exception);

    [LoggerMessage(1015, LogLevel.Warning, "Inspection signal {kind} seq {seq} submission failed; the startup recovery sweep will resubmit it")]
    public static partial void InspectionSignalSubmitFailed(
        ILogger logger,
        string kind,
        long seq,
        Exception exception);

    [LoggerMessage(1016, LogLevel.Warning, "Detected {pendingCount} pending device activation transactions; starting recovery state machine")]
    public static partial void DeviceActivationRecoveryDetected(ILogger logger, int pendingCount);

    [LoggerMessage(1017, LogLevel.Information, "Device '{deviceId}' is in Prepared phase: aborted candidate and recovered previous configuration (revision {revision})")]
    public static partial void DeviceActivationRecoveredPrevious(ILogger logger, string deviceId, int? revision);

    [LoggerMessage(1018, LogLevel.Warning, "Device '{deviceId}' is in CommitDecided phase: recovering candidate revision {revision}")]
    public static partial void DeviceActivationRecoveringCandidate(ILogger logger, string deviceId, int revision);

    [LoggerMessage(1019, LogLevel.Information, "Device '{deviceId}' recovered candidate and published new runtime graph successfully")]
    public static partial void DeviceActivationRecoveredCandidate(ILogger logger, string deviceId);

    [LoggerMessage(1020, LogLevel.Critical, "Device '{deviceId}' failed to recover candidate in CommitDecided phase: {reason}; operation gate remains suspended (fail-closed)")]
    public static partial void DeviceActivationRecoveryCandidateFailed(ILogger logger, string deviceId, string? reason);
}
