using Domec.DPS.Communication.Runtime.Health;

namespace Domec.DPS.Communication.Runtime.Ledger;

/// <summary>
/// 设备运行时健康读取端口（文档 #48）：供 Server HealthCheck / 观测投影读取
/// 全局就绪统计与每设备状态摘要。由 Runtime Host 实现。
/// </summary>
public interface IDeviceRuntimeHealthReader
{
    /// <summary>捕获当前全局健康快照。</summary>
    DeviceRuntimeHealthSnapshot CaptureSnapshot();
}
