using Microsoft.Extensions.Logging;

namespace Domec.DPS.Communication.OpcUa;

/// <summary>OpcUaDriver 统一日志（LoggerMessage source generator，事件号 3001 起，避免与 Runtime 2001 段冲突）。</summary>
internal static partial class OpcUaLog
{
    [LoggerMessage(3001, LogLevel.Information, "设备 {deviceId} OPC UA 会话建立（epoch {epoch}，policy {securityPolicy}）")]
    public static partial void SessionEstablished(
        ILogger logger,
        string deviceId,
        long epoch,
        string securityPolicy);

    [LoggerMessage(3002, LogLevel.Warning, "设备 {deviceId} 建连失败：{reason}")]
    public static partial void ConnectFailed(
        ILogger logger,
        string deviceId,
        string reason);

    [LoggerMessage(3003, LogLevel.Warning, "设备 {deviceId} KeepAlive 失败（status {status}），启动 SDK 原生重连")]
    public static partial void KeepAliveFailed(
        ILogger logger,
        string deviceId,
        string status);

    [LoggerMessage(3004, LogLevel.Information, "设备 {deviceId} SDK 原生重连成功（epoch 递增为 {epoch}）")]
    public static partial void Reconnected(
        ILogger logger,
        string deviceId,
        long epoch);

    [LoggerMessage(3005, LogLevel.Warning, "设备 {deviceId} 重连失败，连接转入 Closed")]
    public static partial void ReconnectFailed(
        ILogger logger,
        string deviceId);

    [LoggerMessage(3006, LogLevel.Warning, "设备 {deviceId} 拒绝对端证书（subject {subject}，error {error}）；不自动信任（文档 #46）")]
    public static partial void PeerCertificateRejected(
        ILogger logger,
        string deviceId,
        string subject,
        string error);

    [LoggerMessage(3007, LogLevel.Information, "设备 {deviceId} 观察订阅建立：{itemCount} 个 MonitoredItem（publishing {publishingIntervalMs}ms，sampling {samplingIntervalMs}ms）")]
    public static partial void ObservationStarted(
        ILogger logger,
        string deviceId,
        int itemCount,
        int publishingIntervalMs,
        int samplingIntervalMs);

    [LoggerMessage(3008, LogLevel.Debug, "设备 {deviceId} 观察订阅关闭（移除 {itemCount} 个 MonitoredItem）")]
    public static partial void ObservationStopped(
        ILogger logger,
        string deviceId,
        int itemCount);

    [LoggerMessage(3009, LogLevel.Warning, "设备 {deviceId} 通知通道积压，丢弃最旧通知（累计丢弃 {droppedCount}）")]
    public static partial void NotificationDropped(
        ILogger logger,
        string deviceId,
        int droppedCount);

    [LoggerMessage(3010, LogLevel.Error, "设备 {deviceId} 连接关闭失败")]
    public static partial void CloseFailed(
        ILogger logger,
        string deviceId,
        Exception exception);

    [LoggerMessage(3011, LogLevel.Information, "设备 {deviceId} 端点选择：{endpointUrl}（policy {securityPolicy}）；拒绝 {rejectedCount} 个低于安全基线的候选端点")]
    public static partial void EndpointSelected(
        ILogger logger,
        string deviceId,
        string endpointUrl,
        string securityPolicy,
        int rejectedCount);

    [LoggerMessage(3012, LogLevel.Information, "OPC UA 客户端应用配置就绪（PKI 根目录 {pkiRootPath}；AutoAcceptUntrustedCertificates=false）")]
    public static partial void ApplicationConfigurationCreated(
        ILogger logger,
        string pkiRootPath);

    [LoggerMessage(3013, LogLevel.Warning, "设备 {deviceId} Method {methodNodeId} 父对象反查失败（{status}），回退 ObjectsFolder")]
    public static partial void MethodParentResolutionFailed(
        ILogger logger,
        string deviceId,
        string methodNodeId,
        string status);
}
