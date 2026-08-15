using Microsoft.Extensions.Logging;

namespace Domec.DPS.Communication.Tcp;

/// <summary>Communication.Tcp 统一日志（LoggerMessage source generator，事件号 3001 起）。调用方式与 Communication.Runtime 一致：TcpCommunicationLog.方法名(logger, ...)。</summary>
internal static partial class TcpCommunicationLog
{
    // ---- TcpSession（传输层，#26.1）----

    [LoggerMessage(3001, LogLevel.Debug, "TCP 会话 {endpoint} 发送 {byteCount} 字节")]
    public static partial void SessionSentBytes(
        ILogger logger,
        string endpoint,
        int byteCount);

    [LoggerMessage(3002, LogLevel.Debug, "TCP 会话 {endpoint} 建立 TCP KeepAlive 失败（{reason}），继续无 KeepAlive")]
    public static partial void SessionKeepAliveUnavailable(
        ILogger logger,
        string endpoint,
        string reason);

    [LoggerMessage(3003, LogLevel.Warning, "TCP 会话 {endpoint} 断线：{reason}")]
    public static partial void SessionDisconnected(
        ILogger logger,
        string endpoint,
        string reason);

    [LoggerMessage(3004, LogLevel.Information, "TCP 会话 {endpoint} 空闲超过 {idleSeconds}s，判定连接失效（应用层 KeepAlive）")]
    public static partial void SessionIdleTimedOut(
        ILogger logger,
        string endpoint,
        double idleSeconds);

    // ---- CustomTcpConnection（请求关联与推送，#26）----

    [LoggerMessage(3011, LogLevel.Information, "设备 {deviceId} CustomTcp 连接建立（epoch {epoch}，codec {codecId}，{endpoint}）")]
    public static partial void ConnectionEstablished(
        ILogger logger,
        string deviceId,
        long epoch,
        string codecId,
        string endpoint);

    [LoggerMessage(3012, LogLevel.Warning, "设备 {deviceId} 连接丢失：{reason}")]
    public static partial void ConnectionLost(
        ILogger logger,
        string deviceId,
        string reason);

    [LoggerMessage(3013, LogLevel.Warning, "设备 {deviceId} 请求超时（id {correlationId}，{timeoutMs}ms）")]
    public static partial void RequestTimedOut(
        ILogger logger,
        string deviceId,
        long correlationId,
        int timeoutMs);

    [LoggerMessage(3014, LogLevel.Warning, "设备 {deviceId} 丢弃孤儿响应（id {correlationId}，cmd {command}）：无对应挂起请求")]
    public static partial void OrphanResponseDropped(
        ILogger logger,
        string deviceId,
        long correlationId,
        string? command);

    [LoggerMessage(3015, LogLevel.Warning, "设备 {deviceId} 帧解码失败：{error}（原始帧前缀 {prefix}）")]
    public static partial void FrameDecodeFailed(
        ILogger logger,
        string deviceId,
        string error,
        string prefix);

    [LoggerMessage(3016, LogLevel.Warning, "设备 {deviceId} 丢弃超长帧（{frameLength} 字节，上限 {maxFrameLength}）")]
    public static partial void OversizedFrameDropped(
        ILogger logger,
        string deviceId,
        long frameLength,
        long maxFrameLength);

    [LoggerMessage(3017, LogLevel.Debug, "设备 {deviceId} 收到设备主动推送（cmd {command}），匹配 {subscriberCount} 个订阅者")]
    public static partial void PushNotificationReceived(
        ILogger logger,
        string deviceId,
        string? command,
        int subscriberCount);

    [LoggerMessage(3018, LogLevel.Warning, "设备 {deviceId} 收到推送（cmd {command}）但无匹配 Source 订阅者，已丢弃")]
    public static partial void PushWithoutSubscriberDropped(
        ILogger logger,
        string deviceId,
        string? command);

    [LoggerMessage(3019, LogLevel.Warning, "设备 {deviceId} 收到设备端错误响应（id {correlationId}，cmd {command}）：{deviceError}")]
    public static partial void DeviceErrorReceived(
        ILogger logger,
        string deviceId,
        long correlationId,
        string? command,
        string deviceError);
}
