using System.Collections.Concurrent;
using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Communication.Runtime.Catalog;
using Domec.DPS.Communication.Runtime.Health;
using Domec.DPS.Communication.Runtime.Runtime;

namespace Domec.DPS.Communication.Runtime.Runtime;

/// <summary>
/// 运行时注册表：Host 激活（单一写入方），DeviceIoService/Health 读取。
/// 持有当前 DeviceCatalog 与 per-device DeviceRuntime 的活跃映射。
/// </summary>
internal sealed class DeviceRuntimeRegistry
{
    private readonly ConcurrentDictionary<DeviceId, DeviceRuntime> _runtimes = new();
    private volatile DeviceCatalog? _catalog;
    private volatile DeviceRuntime[] _activationOrder = [];

    /// <summary>当前激活目录（编译失败设备不在其中）。</summary>
    public DeviceCatalog? CurrentCatalog => _catalog;

    /// <summary>激活新目录与运行时集合（原子替换）。</summary>
    public void Activate(DeviceCatalog catalog, IReadOnlyList<DeviceRuntime> runtimesInActivationOrder)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(runtimesInActivationOrder);

        _catalog = catalog;
        _activationOrder = runtimesInActivationOrder.ToArray();
        _runtimes.Clear();
        foreach (var runtime in _activationOrder)
        {
            _runtimes[runtime.DeviceId] = runtime;
        }
    }

    /// <summary>按启动顺序的运行时快照（停机时逆序使用）。</summary>
    public DeviceRuntime[] ActivationOrder => _activationOrder;

    public bool TryGet(DeviceId device, out DeviceRuntime runtime) => _runtimes.TryGetValue(device, out runtime!);

    /// <summary>健康快照（文档 #48）。</summary>
    public DeviceRuntimeHealthSnapshot CaptureHealthSnapshot(TimeProvider timeProvider) =>
        new(
            timeProvider.GetUtcNow(),
            ActivationOrder.Select(runtime => runtime.CaptureHealth()).ToArray());
}
