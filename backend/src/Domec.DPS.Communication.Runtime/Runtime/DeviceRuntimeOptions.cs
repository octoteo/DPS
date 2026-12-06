namespace Domec.DPS.Communication.Runtime.Runtime;

/// <summary>每设备运行时选项（队列/重连/同步时序，文档 #36/#40）。</summary>
public sealed record DeviceRuntimeOptions
{
    /// <summary>Active Runtime Graph 绑定的设备通信 Contract Version。</summary>
    public string RuntimeGraphContractVersion { get; init; } = "3.0.0-candidate";

    /// <summary>每优先级命令通道容量（每设备共有 5 个优先级通道，各取该容量）。</summary>
    public int QueueCapacity { get; init; } = 256;

    /// <summary>重连退避下限（毫秒）。</summary>
    public int ReconnectMinMs { get; init; } = 1000;

    /// <summary>重连退避上限（毫秒）。</summary>
    public int ReconnectMaxMs { get; init; } = 30000;

    /// <summary>连续重连失败次数达到该阈值后进入 Faulted（需授权重试，文档 #22）。</summary>
    public int MaxConsecutiveReconnects { get; init; } = 10;

    /// <summary>连续重试超限进入 Faulted 后，是否启用后台低频自愈探测（默认 true）。</summary>
    public bool EnableBackgroundFaultRecovery { get; init; } = true;

    /// <summary>Faulted 状态下的后台低频自愈探测间隔（毫秒，默认 30000ms 即 30 秒）。</summary>
    public int FaultedProbeIntervalMs { get; init; } = 30000;

    /// <summary>同步（Synchronizing）整体超时（毫秒）。</summary>
    public int SyncTimeoutMs { get; init; } = 5000;
}
