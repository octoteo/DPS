using Domec.DPS.Communication.Abstractions.Io;

namespace Domec.DPS.Communication.Runtime.Protocols;

/// <summary>
/// Protocol Driver Registry（文档 #14）：消除业务/运行时代码中的协议 if-else 分派。
/// 启动时由 DI 收集全部 <see cref="IProtocolDriver"/>，按 ProtocolId 建立只读索引。
/// </summary>
public sealed class ProtocolDriverRegistry
{
    private readonly IReadOnlyDictionary<string, IProtocolDriver> _drivers;

    public ProtocolDriverRegistry(IEnumerable<IProtocolDriver> drivers)
    {
        _drivers = drivers.ToDictionary(
            driver => driver.ProtocolId,
            driver => driver,
            StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>当前已注册的协议标识。</summary>
    public IReadOnlyCollection<string> RegisteredProtocolIds => _drivers.Keys.ToArray();

    /// <summary>解析协议驱动；不存在时抛 <see cref="DeviceIoException"/>（ConfigurationError）。</summary>
    public IProtocolDriver Resolve(string protocolId) =>
        TryResolve(protocolId, out var driver)
            ? driver
            : throw new DeviceIoException(
                DeviceIoFaultKind.ConfigurationError,
                $"未注册的协议驱动：{protocolId}（已注册：{string.Join(", ", _drivers.Keys.Order())}）");

    /// <summary>尝试解析协议驱动。</summary>
    public bool TryResolve(string protocolId, out IProtocolDriver driver) => _drivers.TryGetValue(protocolId, out driver!);
}
