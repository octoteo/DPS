using System.Text.Json.Serialization;

namespace Domec.DPS.Communication.Abstractions.Bindings;

/// <summary>
/// Timing Profile（文档 #40）：
/// 采集/通讯时序不硬编码进协议 Driver，由设备台账按引用名配置。
/// OPC UA Driver 将其转换为 Subscription/MonitoredItem 参数；
/// Modbus Driver 将其转换为 Read Schedule。
/// 全部字段可空：null 表示未配置，由 Driver 按协议默认值处理。
/// </summary>
public sealed record TimingProfile(
    [property: JsonPropertyName("samplingIntervalMs")] int? SamplingIntervalMs,
    [property: JsonPropertyName("publishingIntervalMs")] int? PublishingIntervalMs,
    [property: JsonPropertyName("pollIntervalMs")] int? PollIntervalMs,
    [property: JsonPropertyName("requestTimeoutMs")] int? RequestTimeoutMs,
    [property: JsonPropertyName("reconnectMinMs")] int? ReconnectMinMs,
    [property: JsonPropertyName("reconnectMaxMs")] int? ReconnectMaxMs);

/// <summary>
/// 设备关键性等级（文档 #7）：影响队列调度、重连策略与告警级别。
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum DeviceCriticality
{
    Critical = 0,
    High = 1,
    Normal = 2,
    Low = 3,
}
