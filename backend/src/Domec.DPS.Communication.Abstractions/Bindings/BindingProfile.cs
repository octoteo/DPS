using System.Text.Json.Serialization;

namespace Domec.DPS.Communication.Abstractions.Bindings;

/// <summary>
/// Modbus 数据区域（枚举值对齐 Modbus 读取功能码：01/02/03/04）。
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ModbusArea
{
    Coil = 1,
    DiscreteInput = 2,
    HoldingRegister = 3,
    InputRegister = 4,
}

/// <summary>
/// 逻辑点到协议地址的绑定条目（文档 #8/#9/#10）。
/// 单一 record 含 kind + 可空协议字段：OpcUa 用 NodeId，Modbus 用 Area/Address/DataType/WordOrder，
/// CustomTcp 用 Source；未使用的协议字段保持 null。
/// </summary>
public sealed record PointBindingEntry(
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("nodeId")] string? NodeId,
    [property: JsonPropertyName("area")] ModbusArea? Area,
    [property: JsonPropertyName("address")] ushort? Address,
    [property: JsonPropertyName("dataType")] string? DataType,
    [property: JsonPropertyName("wordOrder")] string? WordOrder,
    [property: JsonPropertyName("source")] string? Source,
    [property: JsonPropertyName("registerCount")] ushort? RegisterCountOverride = null,
    [property: JsonPropertyName("stringLength")] int? StringLength = null)
{
    public const string PointKind = "Point";

    /// <summary>OPC UA 点绑定（NodeId）。</summary>
    public static PointBindingEntry OpcUa(string nodeId) =>
        new(PointKind, nodeId, null, null, null, null, null);

    /// <summary>Modbus 点绑定（区域 + 地址 + 数据类型 + 可选字序 + 可选寄存器数量）。</summary>
    public static PointBindingEntry Modbus(ModbusArea area, ushort address, string dataType, string? wordOrder = null, ushort? registerCount = null) =>
        new(PointKind, null, area, address, dataType, wordOrder, null, registerCount);

    /// <summary>Custom TCP 点绑定（Codec 数据源名）。</summary>
    public static PointBindingEntry CustomTcp(string source) =>
        new(PointKind, null, null, null, null, null, source);

    /// <summary>
    /// Modbus 寄存器占用数量（优先使用显式 registerCount，否则按 DataType 推算）。
    /// 仅对 HoldingRegister/InputRegister 区域有意义；Coil/DiscreteInput 按位访问不占寄存器。
    /// </summary>
    [JsonIgnore]
    public ushort RegisterCount => (RegisterCountOverride.HasValue && RegisterCountOverride.Value > 0)
        ? RegisterCountOverride.Value
        : (DataType switch
        {
            "UInt16" or "Int16" => (ushort)1,
            "UInt32" or "Int32" or "Float32" => (ushort)2,
            "UInt64" or "Int64" or "Float64" or "Double" => (ushort)4,
            "String" => (ushort)64,
            _ => (ushort)1,
        });
}

/// <summary>
/// 逻辑操作到协议动作的绑定条目（文档 #12）：
/// OPC UA 用 Method NodeId 或写策略；Modbus 用写寄存器序列；Custom TCP 用 Codec 命令名。
/// </summary>
public sealed record OperationBindingEntry(
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("nodeId")] string? NodeId,
    [property: JsonPropertyName("writeStrategy")] string? WriteStrategy,
    [property: JsonPropertyName("writeSequence")] IReadOnlyList<ushort>? WriteSequence,
    [property: JsonPropertyName("command")] string? Command,
    [property: JsonPropertyName("writeValues")] IReadOnlyList<ushort>? WriteValues = null,
    [property: JsonPropertyName("useRequestAsInput")] bool? UseRequestAsInput = null)
{
    public const string OperationKind = "Operation";

    /// <summary>OPC UA 操作绑定：原生 Method 调用。</summary>
    public static OperationBindingEntry OpcUaMethod(string nodeId, bool useRequestAsInput = true) =>
        new(OperationKind, nodeId, null, null, null, UseRequestAsInput: useRequestAsInput);

    /// <summary>OPC UA 操作绑定：无原生 Method 时的写策略名（Invoke 映射为 Write，文档 #12）。</summary>
    public static OperationBindingEntry OpcUaWriteStrategy(string writeStrategy) =>
        new(OperationKind, null, writeStrategy, null, null);

    /// <summary>Modbus 操作绑定：按顺序写入的寄存器地址序列（请求携带写入字，如 ushort 字序列或标量）。</summary>
    public static OperationBindingEntry ModbusWriteSequence(IReadOnlyList<ushort> addresses) =>
        new(OperationKind, null, null, addresses, null);

    /// <summary>
    /// Modbus 操作绑定：寄存器地址序列 + 常量字值序列（Unit 请求的命令语义：如命令字 1=Start/2=Stop/3=Reset）。
    /// 两个序列长度必须一致；请求携带值时以请求值为准。
    /// </summary>
    public static OperationBindingEntry ModbusWriteSequence(IReadOnlyList<ushort> addresses, IReadOnlyList<ushort> values) =>
        new(OperationKind, null, null, addresses, null, values);

    /// <summary>Custom TCP 操作绑定：Codec 命令名。</summary>
    public static OperationBindingEntry CustomTcpCommand(string command) =>
        new(OperationKind, null, null, null, command);
}

/// <summary>
/// Binding Profile（文档 #8）：Logical Point/Operation 到 Protocol Binding 的映射，
/// 是协议可替换的关键解耦层。
/// </summary>
public sealed record BindingProfile(
    [property: JsonPropertyName("profileId")] string ProfileId,
    [property: JsonPropertyName("protocol")] string Protocol,
    [property: JsonPropertyName("points")] IReadOnlyDictionary<string, PointBindingEntry> Points,
    [property: JsonPropertyName("operations")] IReadOnlyDictionary<string, OperationBindingEntry> Operations);
