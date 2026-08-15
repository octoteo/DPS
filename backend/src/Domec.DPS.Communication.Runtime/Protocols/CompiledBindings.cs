using Domec.DPS.Communication.Abstractions.Bindings;
using Domec.DPS.Communication.Abstractions.Devices;

namespace Domec.DPS.Communication.Runtime.Protocols;

/// <summary>
/// 编译后的点绑定：Driver.Compile 产出，含 Device Profile 定义与 Driver 私有预解析数据槽 <see cref="Tag"/>
/// （如 OPC UA 已解析 NodeId、Modbus 已展开的寄存器序列、Custom TCP 已解析 Source）。
/// </summary>
public sealed record CompiledPointBinding(
    string PointKey,
    DevicePointDefinition Definition,
    PointBindingEntry Entry,
    object? Tag = null);

/// <summary>
/// 编译后的操作绑定：Driver.Compile 产出，含 Device Profile 操作定义与 Driver 私有预解析数据槽。
/// </summary>
public sealed record CompiledOperationBinding(
    string OperationKey,
    DeviceOperationDefinition Definition,
    OperationBindingEntry Entry,
    object? Tag = null);

/// <summary>
/// 一台设备的完整编译结果（文档 #16）：启动时由 Binding Compiler 产出，运行期只读、禁止修改（文档 #43）。
/// 注意：Driver.Compile 无台账上下文，<see cref="DeviceId"/> 由 BindingCompiler 按台账条目回填。
/// </summary>
public sealed record CompiledDeviceBindings(
    DeviceId DeviceId,
    string ProtocolId,
    string DeviceProfileId,
    IReadOnlyDictionary<string, CompiledPointBinding> Points,
    IReadOnlyDictionary<string, CompiledOperationBinding> Operations);
