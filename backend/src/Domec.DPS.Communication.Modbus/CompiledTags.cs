using Domec.DPS.Communication.Abstractions.Bindings;
using Domec.DPS.Communication.Modbus.Values;

namespace Domec.DPS.Communication.Modbus;

/// <summary>
/// Modbus 点绑定编译产物（放入 CompiledPointBinding.Tag 数据槽，文档 #16）：
/// 预解析的 Area + Address + 类型 + 字序 + 寄存器布局，热路径零字符串解析；
/// 同时作为 ModbusReadPlanner 的输入元数据（文档 #25.1）。
/// </summary>
internal sealed record ModbusPointTag(
    ModbusArea Area,
    ushort Address,
    ModbusValueType ValueType,
    ModbusWordOrder WordOrder)
{
    /// <summary>占用寄存器数（Bool 位区为 0，不占寄存器）。</summary>
    public ushort RegisterCount => ModbusValueCodec.RegisterCount(ValueType);

    /// <summary>是否位访问区域（Coil/DiscreteInput）。</summary>
    public bool IsBitArea => Area is ModbusArea.Coil or ModbusArea.DiscreteInput;
}

/// <summary>
/// Modbus 操作绑定编译产物：Invoke 映射为按顺序写入的寄存器地址序列（文档 #12 Write Sequence）。
/// <paramref name="ConstantWords"/> 为绑定声明的常量字值（Unit 请求的命令语义，如命令字 1=Start/2=Stop/3=Reset）；
/// 请求携带写入字时以请求值为准。
/// </summary>
internal sealed record ModbusOperationTag(
    IReadOnlyList<ushort> RegisterAddresses,
    IReadOnlyList<ushort>? ConstantWords = null);
