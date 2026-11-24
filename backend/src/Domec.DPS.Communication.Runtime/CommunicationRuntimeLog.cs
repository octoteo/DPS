using Microsoft.Extensions.Logging;

namespace Domec.DPS.Communication.Runtime;

/// <summary>Communication.Runtime 统一日志（LoggerMessage source generator，事件号 2001 起）。</summary>
internal static partial class CommunicationRuntimeLog
{
    [LoggerMessage(2001, LogLevel.Debug, "设备 {deviceId} 状态转移 {from} -> {to}（{reason}）")]
    public static partial void StateTransition(
        ILogger logger,
        string deviceId,
        string from,
        string to,
        string reason);

    [LoggerMessage(2002, LogLevel.Information, "设备 {deviceId} 连接建立（epoch {epoch}）")]
    public static partial void ConnectionEstablished(
        ILogger logger,
        string deviceId,
        long epoch);

    [LoggerMessage(2003, LogLevel.Warning, "设备 {deviceId} 连接丢失（epoch {epoch}）：{reason}")]
    public static partial void ConnectionLost(
        ILogger logger,
        string deviceId,
        long epoch,
        string reason);

    [LoggerMessage(2004, LogLevel.Warning, "设备 {deviceId} 计划第 {attempt} 次重连（退避 {delayMs}ms）")]
    public static partial void ReconnectScheduled(
        ILogger logger,
        string deviceId,
        int attempt,
        int delayMs);

    [LoggerMessage(2005, LogLevel.Error, "设备 {deviceId} 进入 Faulted：{reason}；需要授权重试（RequestAuthorizedRetry）")]
    public static partial void DeviceFaulted(
        ILogger logger,
        string deviceId,
        string reason);

    [LoggerMessage(2006, LogLevel.Debug, "设备 {deviceId} 命令 {commandId}（{priority}）完成：{status}")]
    public static partial void CommandCompleted(
        ILogger logger,
        string deviceId,
        Guid commandId,
        string priority,
        string status);

    [LoggerMessage(2007, LogLevel.Error, "设备 {deviceId} 绑定编译失败，跳过激活：{errors}")]
    public static partial void CompileFailed(
        ILogger logger,
        string deviceId,
        string errors);

    [LoggerMessage(2008, LogLevel.Warning, "设备 {deviceId} 丢弃旧 Epoch（{epoch}）迟到通知（当前 {currentEpoch}）")]
    public static partial void StaleNotificationDropped(
        ILogger logger,
        string deviceId,
        long epoch,
        long currentEpoch);

    [LoggerMessage(2009, LogLevel.Warning, "设备 {deviceId} 订阅者消费过慢，丢弃最旧通知（累计丢弃 {droppedCount}）")]
    public static partial void SubscriberBackpressure(
        ILogger logger,
        string deviceId,
        long droppedCount);

    [LoggerMessage(2010, LogLevel.Warning, "设备 {deviceId} 同步完成但部分点位质量异常（bad {badCount}/{total}），进入 Degraded")]
    public static partial void SyncDegraded(
        ILogger logger,
        string deviceId,
        int badCount,
        int total);

    [LoggerMessage(2011, LogLevel.Information, "设备通信运行时启动完成：就绪 {readyCount}/{total}（失败设备 {failedCount}）")]
    public static partial void HostStartupSummary(
        ILogger logger,
        int readyCount,
        int total,
        int failedCount);

    [LoggerMessage(2012, LogLevel.Warning, "设备 {deviceId} 启动等待 Ready 超时（当前状态 {state}）；后台继续重连，不阻塞启动")]
    public static partial void WaitForReadyTimeout(
        ILogger logger,
        string deviceId,
        string state);

    [LoggerMessage(2013, LogLevel.Error, "设备通信运行时宿主发生未处理异常")]
    public static partial void HostFatal(
        ILogger logger,
        Exception exception);

    [LoggerMessage(2014, LogLevel.Warning, "设备 {deviceId} 停止时等待运行循环退出超时，继续执行有序停机")]
    public static partial void StopTimedOut(
        ILogger logger,
        string deviceId);

    [LoggerMessage(2015, LogLevel.Error, "设备 {deviceId} 停止失败")]
    public static partial void StopFailed(
        ILogger logger,
        string deviceId,
        Exception exception);

    [LoggerMessage(2016, LogLevel.Warning, "设备 {deviceId} 状态存储拒绝迟到更新（epoch {epoch}，version {version}）")]
    public static partial void StoreStaleUpdateDropped(
        ILogger logger,
        string deviceId,
        long epoch,
        long version);

    [LoggerMessage(2017, LogLevel.Error, "设备 {deviceId} 写操作审计写入失败（命令 {commandId}）；不影响命令执行结果")]
    public static partial void WriteAuditFailed(
        ILogger logger,
        string deviceId,
        Guid commandId,
        Exception exception);

    [LoggerMessage(2018, LogLevel.Information, "设备目录重载完成：就绪 {readyCount}/{total}（失败设备 {failedCount}）")]
    public static partial void HostReloadSummary(
        ILogger logger,
        int readyCount,
        int total,
        int failedCount);

    [LoggerMessage(2019, LogLevel.Information, "设备 {deviceId} 处于 Faulted 状态，触发周期自愈探测（周期 {intervalMs}ms）")]
    public static partial void DeviceProbeScheduled(
        ILogger logger,
        string deviceId,
        int intervalMs);

    [LoggerMessage(2020, LogLevel.Warning, "非关键设备启动未就绪（{unreadyDevices}），但关键主控设备均已就绪。整图降级上线，非关键设备在后台持续重连")]
    public static partial void HostStartupNonCriticalDegraded(
        ILogger logger,
        string unreadyDevices);

    [LoggerMessage(2021, LogLevel.Error, "关键主控设备启动未就绪（{criticalDevices}），整图拒绝上线并回滚连接")]
    public static partial void HostStartupCriticalUnready(
        ILogger logger,
        string criticalDevices);
}
