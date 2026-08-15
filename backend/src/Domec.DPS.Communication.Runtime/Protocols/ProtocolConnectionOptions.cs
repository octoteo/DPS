using Domec.DPS.Communication.Abstractions.Bindings;
using Domec.DPS.Communication.Abstractions.Devices;

namespace Domec.DPS.Communication.Runtime.Protocols;

/// <summary>
/// 建连参数（文档 #40）：设备台账的 ConnectionProfile/TimingProfile 解析结果。
/// Driver 将其转换为协议特定的连接设置；重连调度由 DeviceRuntime 用 DeviceRuntimeOptions 驱动。
/// </summary>
public sealed record ProtocolConnectionOptions(
    DeviceId DeviceId,
    ConnectionProfileDescriptor ConnectionProfile,
    TimingProfile Timing,
    ConnectionRetryPolicy? RetryPolicy = null);

/// <summary>
/// 协议层建连重试策略（附加信息，供 Driver 参考使用）。
/// Runtime 的重连状态机以 <see cref="Runtime.DeviceRuntimeOptions"/> 为准，两者不冲突。
/// </summary>
public sealed record ConnectionRetryPolicy(
    int MaxAttempts = 3,
    int MinBackoffMs = 1000,
    int MaxBackoffMs = 30000);
