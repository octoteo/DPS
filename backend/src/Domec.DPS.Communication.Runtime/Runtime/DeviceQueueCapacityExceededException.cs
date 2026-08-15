using Domec.DPS.Communication.Abstractions.Devices;

namespace Domec.DPS.Communication.Runtime.Runtime;

/// <summary>
/// 设备命令队列容量超限：调用方等待入队超过背压时限仍未成功。
/// 这是明确的错误类型（区别于配置错误）：调用方可据此停止生产该设备的命令。
/// </summary>
public sealed class DeviceQueueCapacityExceededException(
    DeviceId deviceId,
    int queueDepth,
    string message) : Exception(message)
{
    /// <summary>目标设备。</summary>
    public DeviceId DeviceId { get; } = deviceId;

    /// <summary>触发限流时的队列深度。</summary>
    public int QueueDepth { get; } = queueDepth;
}
