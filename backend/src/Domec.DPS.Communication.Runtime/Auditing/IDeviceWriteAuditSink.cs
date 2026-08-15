using Domec.DPS.Communication.Abstractions.Auditing;

namespace Domec.DPS.Communication.Runtime.Auditing;

/// <summary>
/// 设备写操作审计下沉端口（文档 #47）：由 DeviceRuntime 在队列消费任务上下文中调用
/// （非协议回调线程，文档 #30）；生产实现位于 Persistence（写 device_write_audit 表）。
/// 实现不得抛出影响设备命令执行路径的异常（审计失败仅记录日志）。
/// </summary>
public interface IDeviceWriteAuditSink
{
    /// <summary>记录一次 Write/Invoke 的完成审计。</summary>
    ValueTask RecordAsync(DeviceWriteAuditEntry entry, CancellationToken cancellationToken);
}

/// <summary>空实现（未注册持久化实现时的缺省，保证设备命令路径不受审计缺失影响）。</summary>
public sealed class NullDeviceWriteAuditSink : IDeviceWriteAuditSink
{
    /// <inheritdoc />
    public ValueTask RecordAsync(DeviceWriteAuditEntry entry, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.CompletedTask;
    }
}
