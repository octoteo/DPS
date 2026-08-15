namespace Domec.DPS.Communication.Runtime.Ledger;

/// <summary>
/// 设备目录重载端口（文档 #43）：台账配置激活 Revision N+1 后触发 DeviceRuntimeHost
/// 重新加载 Ledger → 重建 DeviceCatalog → 滚动替换运行时。由 Runtime Host 实现；
/// Command Executor 通过本端口触发，不直接接触 Host 内部结构。
/// </summary>
public interface IDeviceCatalogReloader
{
    /// <summary>触发一次目录重载并等待完成（停旧→重编译→起新）。</summary>
    Task ReloadAsync(CancellationToken cancellationToken);
}
