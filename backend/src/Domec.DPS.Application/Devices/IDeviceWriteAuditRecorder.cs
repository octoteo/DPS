using Domec.DPS.Communication.Abstractions.Auditing;

namespace Domec.DPS.Application.Devices;

/// <summary>
/// 设备写操作审计记录端口（文档 #47）：把 DeviceRuntime 队列消费路径产生的写审计
/// 持久化到业务库（device_write_audit）。实现必须走 Single Writer 写路径且不包含敏感凭证。
/// </summary>
public interface IDeviceWriteAuditRecorder
{
    /// <summary>追加一条写操作审计记录。</summary>
    ValueTask AppendAsync(DeviceWriteAuditEntry entry, CancellationToken cancellationToken);
}
