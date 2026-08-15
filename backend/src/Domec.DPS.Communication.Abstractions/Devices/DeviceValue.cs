using Domec.DPS.Domain.Devices;

namespace Domec.DPS.Communication.Abstractions.Devices;

/// <summary>
/// 设备数据统一模型（文档 #28/#29）：
/// 所有协议的读/观察结果最终统一成 DeviceValue。
/// SourceTimestamp 可空（协议无设备源时间时为 null）；ReceivedAt 必有。
/// ProtocolStatus 保留原始诊断信息（如 OPC UA BadNodeIdUnknown、Modbus Exception Code）。
/// </summary>
public sealed record DeviceValue<T>(
    T? Value,
    DeviceQuality Quality,
    DeviceFreshness Freshness,
    DateTimeOffset? SourceTimestamp,
    DateTimeOffset ReceivedAt,
    long ConnectionEpoch,
    long Version,
    string? ProtocolStatus);
