using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Domain.Devices;

namespace Domec.DPS.Communication.Abstractions.Io;

/// <summary>
/// 观察流中的单点变化事件（文档 #28/#29 统一模型）：
/// SourceTimestamp 可空；ReceivedAt 必有。
/// </summary>
public sealed record DeviceChange(
    DeviceId DeviceId,
    DevicePointKey Point,
    object? Value,
    DeviceQuality Quality,
    DeviceFreshness Freshness,
    DateTimeOffset? SourceTimestamp,
    DateTimeOffset ReceivedAt,
    long ConnectionEpoch,
    long Version);
