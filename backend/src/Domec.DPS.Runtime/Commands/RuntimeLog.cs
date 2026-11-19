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

    [LoggerMessage(1021, LogLevel.Error, "PLC rejected task for {robotId}: {description} (code {errorCode}, replyCmd {replyCmd})")]
    public static partial void PalletizerTaskRejected(ILogger logger, string robotId, string description, int errorCode, int replyCmd);

    [LoggerMessage(1022, LogLevel.Error, "Echo mismatch for {robotId}: {reason}")]
    public static partial void PalletizerEchoMismatch(ILogger logger, string robotId, string reason);

    [LoggerMessage(1023, LogLevel.Information, "Echo verification passed for {robotId}, advancing to Executing")]
    public static partial void PalletizerEchoPassed(ILogger logger, string robotId);

    [LoggerMessage(1024, LogLevel.Information, "PLC reported TaskStatus {status} ({statusName}) for {robotId}")]
    public static partial void PalletizerTaskStatusDone(ILogger logger, int status, string statusName, string robotId);

    [LoggerMessage(1025, LogLevel.Warning, "PLC reported TaskStatus 30 (PickFailed) for {robotId}: {description}")]
    public static partial void PalletizerTaskStatusFailed(ILogger logger, string robotId, string description);

    [LoggerMessage(1026, LogLevel.Warning, "PLC alert on {robotId}: {description} (code {errorCode})")]
    public static partial void PalletizerAlert(ILogger logger, string robotId, string description, int errorCode);

    [LoggerMessage(1027, LogLevel.Warning, "PalletizerOrchestrationWorker observe error, retrying in 3 seconds")]
    public static partial void PalletizerObserveError(ILogger logger, Exception exception);

    [LoggerMessage(1028, LogLevel.Warning, "No submitted active task found for {robotId} upon ReplyRequest")]
    public static partial void PalletizerNoActiveTask(ILogger logger, string robotId);

    [LoggerMessage(1029, LogLevel.Debug, "Reset Request signal to false for {zone}")]
    public static partial void PalletizerRequestReset(ILogger logger, string zone);

    [LoggerMessage(1030, LogLevel.Warning, "CAM-01 物理通信失败: 无法连接至相机 {host}:{port} 或套接字被拒绝 (耗时 {latencyMs}ms)")]
    public static partial void CameraConnectFailed(ILogger logger, string host, int port, long latencyMs);

    [LoggerMessage(1031, LogLevel.Warning, "CAM-01 清零水印写入异常，套接字重置 (耗时 {latencyMs}ms)")]
    public static partial void CameraWatermarkFailed(ILogger logger, long latencyMs, Exception exception);

    [LoggerMessage(1032, LogLevel.Debug, "CAM-01 指令通道触发警告，降级依赖保持寄存器")]
    public static partial void CameraCommandChannelWarn(ILogger logger, Exception exception);

    [LoggerMessage(1033, LogLevel.Warning, "CAM-01 轮询期间网络断开 (耗时 {latencyMs}ms)")]
    public static partial void CameraPollDisconnected(ILogger logger, long latencyMs, Exception exception);

    [LoggerMessage(1034, LogLevel.Warning, "CAM-01 软触发超时: 在 {timeoutMs}ms 内未检测到条码数据写入 (总耗时 {latencyMs}ms)")]
    public static partial void CameraTriggerTimeout(ILogger logger, int timeoutMs, long latencyMs);

    [LoggerMessage(1035, LogLevel.Error, "CAM-01 发生未处理异常 (耗时 {latencyMs}ms)")]
    public static partial void CameraUnexpectedError(ILogger logger, long latencyMs, Exception exception);

    [LoggerMessage(1036, LogLevel.Warning, "CAM-01 受管长连接建立失败: {host}:{port}")]
    public static partial void CameraSessionConnectFailed(ILogger logger, string host, int port, Exception exception);

    [LoggerMessage(1037, LogLevel.Information, "CAM-01 受管长连接成功建立并激活: {host} (Modbus:{modbusPort}, Command:{cmdPort})")]
    public static partial void CameraSessionConnected(ILogger logger, string host, int modbusPort, int cmdPort);

    [LoggerMessage(1038, LogLevel.Information, "四步握手看门狗自愈触发: 3011 工位残留完成标志超过 {timeoutMs}ms，强制清零")]
    public static partial void WatchdogScanDoneCleared(ILogger logger, double timeoutMs);

    [LoggerMessage(1039, LogLevel.Information, "四步握手看门狗自愈触发: 3012 工位残留称重完成标志超过 {timeoutMs}ms，强制清零")]
    public static partial void WatchdogScaleDoneCleared(ILogger logger, double timeoutMs);

    [LoggerMessage(1040, LogLevel.Debug, "四步握手看门狗巡检等待或跳过")]
    public static partial void WatchdogCheckDebug(ILogger logger, Exception exception);

    [LoggerMessage(1041, LogLevel.Warning, "设备交互日志批量落库异常")]
    public static partial void DeviceInteractionFlushError(ILogger logger, Exception exception);

    [LoggerMessage(1042, LogLevel.Warning, "设备交互日志滚动淘汰清理周期异常")]
    public static partial void DeviceInteractionRetentionError(ILogger logger, Exception exception);

    [LoggerMessage(1043, LogLevel.Information, "设备交互日志防膨胀清理完成: TTL淘汰={deletedTtl}行(保留{retentionDays}天), 容量熔断淘汰={deletedCap}行(硬上限{maxRows}行)")]
    public static partial void DeviceInteractionRetentionSummary(ILogger logger, int deletedTtl, int deletedCap, int retentionDays, int maxRows);

    [LoggerMessage(1044, LogLevel.Warning, "设备交互日志数据库批量落库重试耗尽，已紧急转储 {count} 条日志至本地磁盘: {filePath}")]
    public static partial void DeviceInteractionSpilloverSaved(ILogger logger, int count, string filePath);

    [LoggerMessage(1045, LogLevel.Error, "设备交互日志紧急本地转储失败")]
    public static partial void DeviceInteractionSpilloverError(ILogger logger, Exception exception);

    [LoggerMessage(1046, LogLevel.Information, "设备交互日志本地容灾文件已成功补偿补录入库: {count} 行, 文件={filePath}")]
    public static partial void DeviceInteractionSpilloverReplayed(ILogger logger, int count, string filePath);

    [LoggerMessage(1047, LogLevel.Information, "设备交互历史日志已流式压缩归档: 文件={filePath}, 条数={count}, 压缩体积={bytes}字节")]
    public static partial void DeviceInteractionArchived(ILogger logger, string filePath, int count, long bytes);
}

