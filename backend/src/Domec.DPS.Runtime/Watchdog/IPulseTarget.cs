using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Communication.Abstractions.Io;
using Domec.DPS.Runtime.Devices;

namespace Domec.DPS.Runtime.Watchdog;

/// <summary>
/// 目标看门狗脉冲的运行期遥测信息。
/// </summary>
public sealed record PulseTargetTelemetry(
    string DeviceId,
    string PointKey,
    TimeSpan Interval,
    object? LastWrittenValue,
    DateTimeOffset? LastSucceededAt,
    DateTimeOffset? LastFailedAt,
    int ConsecutiveFailures,
    bool IsHealthy,
    string? LastError);

/// <summary>
/// 设备看门狗脉冲调度目标抽象接口。
/// </summary>
public interface IPulseTarget
{
    /// <summary>目标设备标识（如 ROBOT-01, CONVEYOR-01）。</summary>
    string DeviceId { get; }

    /// <summary>写入的目标点位键名。</summary>
    string PointKey { get; }

    /// <summary>脉冲周期时间间隔（默认 1000ms）。</summary>
    TimeSpan Interval { get; }

    /// <summary>判定非健康的连续失败阈值次数（默认 3 次）。</summary>
    int FailureThreshold { get; }

    /// <summary>是否启用该目标的脉冲任务。</summary>
    bool Enabled { get; }

    /// <summary>最近一次下发的脉冲数值。</summary>
    object? LastWrittenValue { get; }

    /// <summary>
    /// 执行单个脉冲周期的写入动作。
    /// </summary>
    ValueTask<DeviceWriteResult> ExecuteTickAsync(
        IDeviceWriteChannel channel,
        Guid commandId,
        CancellationToken cancellationToken);
}

/// <summary>
/// 强类型通用看门狗脉冲目标实现。
/// </summary>
/// <typeparam name="T">点位值数据类型。</typeparam>
public sealed class PulseTarget<T>(
    string deviceId,
    DevicePoint<T> point,
    IPulseGenerator<T> generator,
    TimeSpan? interval = null,
    int failureThreshold = 3,
    bool enabled = true) : IPulseTarget
{
    private readonly IPulseGenerator<T> _generator = generator ?? throw new ArgumentNullException(nameof(generator));

    public string DeviceId { get; } = deviceId ?? throw new ArgumentNullException(nameof(deviceId));

    public DevicePoint<T> Point { get; } = point ?? throw new ArgumentNullException(nameof(point));

    public string PointKey => Point.Key.Key;

    public TimeSpan Interval { get; } = interval ?? TimeSpan.FromSeconds(1);

    public int FailureThreshold { get; } = failureThreshold;

    public bool Enabled { get; set; } = enabled;

    public object? LastWrittenValue { get; private set; }

    public IPulseGenerator<T> Generator => _generator;

    public async ValueTask<DeviceWriteResult> ExecuteTickAsync(
        IDeviceWriteChannel channel,
        Guid commandId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(channel);
        var value = _generator.NextValue();
        LastWrittenValue = value;
        return await channel.WritePointAsync(DeviceId, Point, value, commandId, cancellationToken).ConfigureAwait(false);
    }
}
