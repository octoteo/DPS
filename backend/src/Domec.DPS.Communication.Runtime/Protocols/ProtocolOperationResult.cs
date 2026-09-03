using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Communication.Abstractions.Io;
using Domec.DPS.Domain.Devices;

namespace Domec.DPS.Communication.Runtime.Protocols;

/// <summary>
/// 协议原语操作结果：DeviceTransportStatus + 值 + 协议状态 + 源时间戳 + 质量（文档 #28/#29 统一模型）。
/// Driver 尽量以结果状态（而非异常）表达协议层拒绝/超时；连接级故障可抛 <see cref="Communication.Abstractions.Io.DeviceIoException"/>。
/// </summary>
public sealed record ProtocolOperationResult(
    DeviceTransportStatus TransportStatus,
    object? Value = null,
    string? ProtocolStatus = null,
    DateTimeOffset? SourceTimestamp = null,
    DeviceQuality Quality = DeviceQuality.Good,
    DeviceIoFaultKind? FaultKind = null);

/// <summary>
/// 观察流单点通知（文档 #12/#23）：
/// Driver 的原生 Subscription（OPC UA）或受控周期读（Modbus）最终都以该统一形式产出。
/// ConnectionEpoch 由产生该通知的会话标记——Runtime 据此丢弃旧会话的迟到通知（文档 #23）。
/// </summary>
public sealed record ProtocolNotification(
    string PointKey,
    object? Value,
    DeviceQuality Quality,
    long ConnectionEpoch,
    DateTimeOffset? SourceTimestamp,
    DateTimeOffset ReceivedAt,
    string? ProtocolStatus = null);
