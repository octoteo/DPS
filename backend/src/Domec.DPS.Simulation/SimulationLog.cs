using Microsoft.Extensions.Logging;

namespace Domec.DPS.Simulation;

/// <summary>Domec.DPS.Simulation 统一日志（LoggerMessage source generator，事件号 5001 起）。</summary>
internal static partial class SimulationLog
{
    // ---- Modbus（5001~5010） -----------------------------------------------

    [LoggerMessage(5001, LogLevel.Information, "Modbus 模拟器已启动 device={deviceId} endpoint={host}:{port} unitId={unitId}")]
    public static partial void ModbusStarted(ILogger logger, string deviceId, string host, int port, int unitId);

    [LoggerMessage(5002, LogLevel.Warning, "Modbus 故障注入 device={deviceId} kind=global-exception code={code}")]
    public static partial void ModbusGlobalExceptionInjected(ILogger logger, string deviceId, string code);

    [LoggerMessage(5003, LogLevel.Warning, "Modbus 故障注入 device={deviceId} kind=exception-rule fc={functionCode} address={address} code={code}")]
    public static partial void ModbusExceptionRuleInjected(
        ILogger logger, string deviceId, string functionCode, string address, string code);

    [LoggerMessage(5004, LogLevel.Information, "Modbus 故障清除 device={deviceId} kind=exception")]
    public static partial void ModbusExceptionCleared(ILogger logger, string deviceId);

    [LoggerMessage(5005, LogLevel.Warning, "Modbus 故障注入 device={deviceId} kind=latency delayMs={delayMs}")]
    public static partial void ModbusLatencyInjected(ILogger logger, string deviceId, double delayMs);

    [LoggerMessage(5006, LogLevel.Warning, "Modbus 故障注入 device={deviceId} kind=silent enabled={enabled}")]
    public static partial void ModbusSilentDropInjected(ILogger logger, string deviceId, bool enabled);

    [LoggerMessage(5007, LogLevel.Warning, "Modbus 故障注入 device={deviceId} kind=disconnect clients={count}")]
    public static partial void ModbusDisconnectInjected(ILogger logger, string deviceId, int count);

    [LoggerMessage(5008, LogLevel.Information, "Modbus 模拟器恢复正常 device={deviceId}")]
    public static partial void ModbusResumed(ILogger logger, string deviceId);

    [LoggerMessage(5009, LogLevel.Debug, "Modbus 请求 UnitId 不匹配 device={deviceId} expected={expected} actual={actual}")]
    public static partial void ModbusUnitIdMismatched(ILogger logger, string deviceId, int expected, int actual);

    [LoggerMessage(5010, LogLevel.Information, "Modbus 模拟器已停止 device={deviceId}")]
    public static partial void ModbusStopped(ILogger logger, string deviceId);

    // ---- CustomTcp（5020~5035） --------------------------------------------

    [LoggerMessage(5020, LogLevel.Information, "CustomTcp 模拟器已启动 device={deviceId} endpoint={host}:{port} preset={preset} pushIntervalMs={pushIntervalMs}")]
    public static partial void CustomTcpStarted(
        ILogger logger, string deviceId, string host, int port, string preset, int pushIntervalMs);

    [LoggerMessage(5021, LogLevel.Warning, "CustomTcp 故障注入 device={deviceId} kind=noreply count={count}")]
    public static partial void CustomTcpNoReplyInjected(ILogger logger, string deviceId, int count);

    [LoggerMessage(5022, LogLevel.Warning, "CustomTcp 故障注入 device={deviceId} kind=delay delayMs={delayMs}")]
    public static partial void CustomTcpDelayInjected(ILogger logger, string deviceId, double delayMs);

    [LoggerMessage(5023, LogLevel.Warning, "CustomTcp 故障注入 device={deviceId} kind=duplicate")]
    public static partial void CustomTcpDuplicateInjected(ILogger logger, string deviceId);

    [LoggerMessage(5024, LogLevel.Warning, "CustomTcp 故障注入 device={deviceId} kind=garbage")]
    public static partial void CustomTcpGarbageInjected(ILogger logger, string deviceId);

    [LoggerMessage(5025, LogLevel.Warning, "CustomTcp 故障注入 device={deviceId} kind=split delayMs={delayMs}")]
    public static partial void CustomTcpSplitInjected(ILogger logger, string deviceId, double delayMs);

    [LoggerMessage(5026, LogLevel.Warning, "CustomTcp 故障注入 device={deviceId} kind=sticky")]
    public static partial void CustomTcpStickyInjected(ILogger logger, string deviceId);

    [LoggerMessage(5027, LogLevel.Warning, "CustomTcp 故障注入 device={deviceId} kind=disconnect sessions={count}")]
    public static partial void CustomTcpDisconnectInjected(ILogger logger, string deviceId, int count);

    [LoggerMessage(5028, LogLevel.Information, "CustomTcp 模拟器恢复正常 device={deviceId}")]
    public static partial void CustomTcpResumed(ILogger logger, string deviceId);

    [LoggerMessage(5029, LogLevel.Information, "CustomTcp 会话建立 device={deviceId} session={sessionId}")]
    public static partial void CustomTcpSessionOpened(ILogger logger, string deviceId, int sessionId);

    [LoggerMessage(5030, LogLevel.Information, "CustomTcp 会话结束 device={deviceId} session={sessionId}")]
    public static partial void CustomTcpSessionClosed(ILogger logger, string deviceId, int sessionId);

    [LoggerMessage(5031, LogLevel.Debug, "CustomTcp 丢弃非法/非对象帧 device={deviceId} length={length}")]
    public static partial void CustomTcpInvalidFrameDropped(ILogger logger, string deviceId, int length);

    [LoggerMessage(5032, LogLevel.Debug, "CustomTcp 忽略缺少 cmd/id 的请求帧 device={deviceId}")]
    public static partial void CustomTcpUnaddressedFrameDropped(ILogger logger, string deviceId);

    [LoggerMessage(5033, LogLevel.Information, "CustomTcp 模拟器已停止 device={deviceId}")]
    public static partial void CustomTcpStopped(ILogger logger, string deviceId);

    // ---- OpcUa（5040~5045） ------------------------------------------------

    [LoggerMessage(5040, LogLevel.Information, "OpcUa 模拟器已启动 device={deviceId} endpoint={endpointUrl} namespace={namespaceUri} namespaceIndex={namespaceIndex}")]
    public static partial void OpcUaStarted(
        ILogger logger, string deviceId, string endpointUrl, string namespaceUri, int namespaceIndex);

    [LoggerMessage(5043, LogLevel.Information, "OpcUa 剧本 device={deviceId} {message}")]
    public static partial void OpcUaScript(ILogger logger, string deviceId, string message);

    [LoggerMessage(5044, LogLevel.Information, "CustomTcp NG 注入 device={deviceId} boxSeq={boxSeq}（重量偏离标称，由 DPS 判定阻断）")]
    public static partial void CustomTcpNgInjected(ILogger logger, string deviceId, long boxSeq);

    [LoggerMessage(5041, LogLevel.Warning, "OpcUa 模拟器已停止（模拟断连）device={deviceId} endpoint={endpointUrl}")]
    public static partial void OpcUaStopped(ILogger logger, string deviceId, string endpointUrl);

    [LoggerMessage(5042, LogLevel.Information, "OpcUa 模拟器已释放 device={deviceId}")]
    public static partial void OpcUaDisposed(ILogger logger, string deviceId);

    // ---- 宿主（5050~5055） -------------------------------------------------

    [LoggerMessage(5050, LogLevel.Information, "设备模拟宿主就绪：{count} 台虚拟设备（输入 help 查看控制台命令）")]
    public static partial void HostReady(ILogger logger, int count);

    [LoggerMessage(5051, LogLevel.Error, "OpcUa 模拟器重启失败 device={deviceId}")]
    public static partial void OpcUaRestartFailed(ILogger logger, Exception exception, string deviceId);

    [LoggerMessage(5052, LogLevel.Information, "设备模拟宿主已停止（共 {count} 台虚拟设备）")]
    public static partial void HostStopped(ILogger logger, int count);

    [LoggerMessage(5053, LogLevel.Information, "控制台输入已关闭（EOF），模拟器宿主开始优雅停机。")]
    public static partial void HostConsoleInputClosed(ILogger logger);

    [LoggerMessage(5054, LogLevel.Information, "模拟器 HTTP 控制服务已启动：{serverUrl}")]
    public static partial void HttpServerStarted(ILogger logger, string serverUrl);

    [LoggerMessage(5055, LogLevel.Warning, "无法启动模拟器 HTTP 服务（端口 {port}）：{message}")]
    public static partial void HttpServerStartFailed(ILogger logger, int port, string message);

    [LoggerMessage(5056, LogLevel.Warning, "HTTP 请求分发异常：{message}")]
    public static partial void HttpRequestFailed(ILogger logger, string message);

    [LoggerMessage(5057, LogLevel.Warning, "故障注入失败 device={deviceId} kind={kind}: {message}")]
    public static partial void FaultInjectionFailed(ILogger logger, string deviceId, string kind, string message);
}
