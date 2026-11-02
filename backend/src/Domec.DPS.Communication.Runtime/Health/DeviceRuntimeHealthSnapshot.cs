using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Communication.Runtime.Runtime;

namespace Domec.DPS.Communication.Runtime.Health;

/// <summary>单设备运行时健康条目（包含真实通信链路质量指标）。</summary>
public sealed record DeviceRuntimeHealthEntry(
    DeviceId DeviceId,
    string ProtocolId,
    DeviceRuntimeState State,
    long ConnectionEpoch,
    int QueueDepth,
    string? LastError,
    DateTimeOffset? ConnectedSince,
    int ReconnectCount = 0,
    int ConsecutiveFailures = 0,
    DateTimeOffset? LastHeartbeatUtc = null,
    double LatencyMs = 0);

/// <summary>
/// 全局设备通信健康快照：每设备 State/Epoch/队列深度/最后错误 + 全局就绪统计。
/// 结构 only：HealthCheck / SignalR 投影的注册在后续任务完成。
/// </summary>
public sealed record DeviceRuntimeHealthSnapshot(
    DateTimeOffset CapturedAt,
    IReadOnlyList<DeviceRuntimeHealthEntry> Devices)
{
    /// <summary>设备总数。</summary>
    public int TotalDeviceCount => Devices.Count;

    /// <summary>Ready 状态设备数。</summary>
    public int ReadyDeviceCount => Devices.Count(entry => entry.State == DeviceRuntimeState.Ready);

    /// <summary>降级/故障设备数。</summary>
    public int UnhealthyDeviceCount => Devices.Count(entry =>
        entry.State is DeviceRuntimeState.Degraded
            or DeviceRuntimeState.Reconnecting
            or DeviceRuntimeState.Faulted);
}
