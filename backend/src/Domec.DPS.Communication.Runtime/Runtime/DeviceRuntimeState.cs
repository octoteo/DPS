using Domec.DPS.Communication.Abstractions.Devices;

// 与 Domain 的 DeviceRuntimeState（Domec.DPS.Domain.Devices）刻意分属两个命名空间：
// 通信层状态机自包含于 Communication.Runtime（L3），不与业务侧状态机混用。

namespace Domec.DPS.Communication.Runtime.Runtime;

/// <summary>
/// 设备运行时状态（文档 #22 状态机）。
/// 注意：与 Application 层命令状态机（Requested/Accepted/...）完全独立，不得混用（文档 #34）。
/// </summary>
public enum DeviceRuntimeState
{
    /// <summary>已禁用（初始态）。</summary>
    Disabled = 0,

    /// <summary>已使能、未启动。</summary>
    Stopped = 1,

    /// <summary>建连中。</summary>
    Connecting = 2,

    /// <summary>已连接、必需状态同步中。</summary>
    Synchronizing = 3,

    /// <summary>就绪。</summary>
    Ready = 4,

    /// <summary>降级（部分点位质量异常）。</summary>
    Degraded = 5,

    /// <summary>重连中（指数退避）。</summary>
    Reconnecting = 6,

    /// <summary>故障（重试超限/契约错误），需授权重试。</summary>
    Faulted = 7,

    /// <summary>停止中。</summary>
    Stopping = 8,
}

/// <summary>一次状态转移记录（可观测：状态通道 + 日志）。</summary>
public sealed record DeviceRuntimeStateChange(
    DeviceId DeviceId,
    DeviceRuntimeState From,
    DeviceRuntimeState To,
    DateTimeOffset Timestamp,
    string? Reason,
    long Epoch = 0);
