using Domec.DPS.Communication.Abstractions.Bindings;
using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Communication.Abstractions.Io;

namespace Domec.DPS.Communication.Runtime.Protocols;

/// <summary>
/// Protocol Driver 契约（文档 #13）：协议扩展的唯一核心入口。
/// Driver 只负责协议语义（连接原语与绑定编译），不负责设备生命周期/重连/队列——那是 DeviceRuntime 的职责。
/// 安全边界：Emergency Stop / 安全门 / 安全停止不属于任何 Driver 的能力范围（文档 #36）。
/// </summary>
public interface IProtocolDriver
{
    /// <summary>协议标识（如 "OpcUa" / "ModbusTcp" / "CustomTcp"），与设备台账 Protocol 字段对应。</summary>
    string ProtocolId { get; }

    /// <summary>协议能力显式声明（文档 #15），Binding 编译校验据此拒绝能力不足的配置（文档 #17）。</summary>
    ProtocolCapabilities Capabilities { get; }

    /// <summary>
    /// 将 Binding Profile + Device Profile 编译为驱动私有的预解析绑定（文档 #16）。
    /// 编译结果在热路径直接使用，不再出现每次调用的 JSON 解析 / reflection。
    /// 实现方必须将解析产物放入 <see cref="CompiledPointBinding.Tag"/> / <see cref="CompiledOperationBinding.Tag"/> 数据槽。
    /// </summary>
    /// <exception cref="DeviceIoException">绑定无法编译时抛出 <see cref="DeviceIoFaultKind.ConfigurationError"/>。</exception>
    CompiledDeviceBindings Compile(
        BindingProfile profile,
        DeviceProfileDescriptor deviceProfile);

    /// <summary>建立协议连接；连接失败抛 <see cref="DeviceIoException"/>（ConnectionFailed 等分类见文档 #52）。</summary>
    ValueTask<IProtocolConnection> ConnectAsync(
        ProtocolConnectionOptions options,
        CancellationToken cancellationToken);
}
