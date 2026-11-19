using System.Collections.Concurrent;
using Domec.DPS.Communication.Abstractions.Devices;
using Microsoft.Extensions.Logging;

namespace Domec.DPS.Runtime.Devices;

/// <summary>
/// 服务端点动安全看门狗协调器 (Feature F-01 & P1-2)。
/// 为连续点动（Hold-to-Jog）提供服务端 3000ms 滑动窗口租约保底熔断保护。
/// 当客户端因断网、崩溃、进程异常退出等原因未能持续续租或发送 StopJog 命令时，
/// 看门狗将在租约到期后自动强制拉低 PLC 上的所有点动位，杜绝机械手高速冲撞物理限位的毁机事故。
/// </summary>
public static partial class JogWatchdogCoordinator
{
    private static readonly ConcurrentDictionary<string, JogLease> ActiveLeases = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 默认点动看门狗超时时间 (3000ms)。
    /// </summary>
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromMilliseconds(3000);

    /// <summary>
    /// 为指定机械手注册一次点动安全租约。若此前已存在活动租约，将先取消前置租约。
    /// </summary>
    /// <param name="robotId">机械手标识（如 "Robot1" / "Robot2" / "ROBOT-01" / "ROBOT-02"）。</param>
    /// <param name="channel">底层设备写入通道。</param>
    /// <param name="timeout">点动超时熔断时长，未指定则使用 3000ms 默认值。</param>
    /// <param name="logger">日志输出器。</param>
    public static void Register(
        string robotId,
        IDeviceWriteChannel channel,
        TimeSpan? timeout = null,
        ILogger? logger = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(robotId);
        ArgumentNullException.ThrowIfNull(channel);

        var key = DeviceWriteChannel.NormalizeRobotKey(robotId);
        var duration = timeout ?? DefaultTimeout;

        if (ActiveLeases.TryRemove(key, out var oldLease))
        {
            oldLease.Dispose();
        }

        var lease = new JogLease(key, robotId, channel, duration, logger);
        ActiveLeases[key] = lease;
    }

    /// <summary>
    /// 为指定机械手的活动点动租约进行滑动窗口顺延续期（P1-2: 轻量级心跳通道调用）。
    /// </summary>
    /// <param name="robotId">机械手标识。</param>
    /// <param name="timeout">续期间隔时长，默认 3000ms。</param>
    /// <returns>若存在活动租约并成功续期返回 true；若无活动租约返回 false。</returns>
    public static bool Renew(string robotId, TimeSpan? timeout = null)
    {
        if (string.IsNullOrWhiteSpace(robotId))
        {
            return false;
        }

        var key = DeviceWriteChannel.NormalizeRobotKey(robotId);
        if (ActiveLeases.TryGetValue(key, out var lease))
        {
            return lease.Renew(timeout);
        }

        return false;
    }

    /// <summary>
    /// 取消指定机械手当前的活动点动租约（在收到客户端 StopJog 时调用）。
    /// </summary>
    public static void Cancel(string robotId)
    {
        if (string.IsNullOrWhiteSpace(robotId))
        {
            return;
        }

        var key = DeviceWriteChannel.NormalizeRobotKey(robotId);
        if (ActiveLeases.TryRemove(key, out var lease))
        {
            lease.Dispose();
        }
    }

    /// <summary>
    /// 检查指定机械手当前是否存在活动点动看门狗租约。
    /// </summary>
    public static bool IsJogActive(string robotId)
    {
        if (string.IsNullOrWhiteSpace(robotId))
        {
            return false;
        }

        var key = DeviceWriteChannel.NormalizeRobotKey(robotId);
        return ActiveLeases.ContainsKey(key);
    }

    /// <summary>
    /// 清除所有活动租约（主要用于单元测试与系统重置）。
    /// </summary>
    public static void ClearAll()
    {
        foreach (var key in ActiveLeases.Keys)
        {
            if (ActiveLeases.TryRemove(key, out var lease))
            {
                lease.Dispose();
            }
        }
    }

    private sealed class JogLease : IDisposable
    {
        private readonly object _syncRoot = new();
        private readonly string _normalizedKey;
        private readonly string _originalRobotId;
        private readonly IDeviceWriteChannel _channel;
        private readonly TimeSpan _duration;
        private readonly ILogger? _logger;
        private readonly Timer _timer;
        private bool _disposed;
        private DateTimeOffset _expiresAtUtc;

        public JogLease(string normalizedKey, string originalRobotId, IDeviceWriteChannel channel, TimeSpan duration, ILogger? logger)
        {
            _normalizedKey = normalizedKey;
            _originalRobotId = originalRobotId;
            _channel = channel;
            _duration = duration;
            _logger = logger;
            _expiresAtUtc = DateTimeOffset.UtcNow.Add(duration);
            _timer = new Timer(OnTimerElapsed, null, duration, Timeout.InfiniteTimeSpan);
        }

        public bool Renew(TimeSpan? extension = null)
        {
            lock (_syncRoot)
            {
                if (_disposed) return false;
                var ext = extension ?? _duration;
                _expiresAtUtc = DateTimeOffset.UtcNow.Add(ext);
                _timer.Change(ext, Timeout.InfiniteTimeSpan);
                return true;
            }
        }

        private void OnTimerElapsed(object? state)
        {
            lock (_syncRoot)
            {
                if (_disposed) return;
                _disposed = true;
            }

            ActiveLeases.TryRemove(_normalizedKey, out _);

            _ = Task.Run(async () =>
            {
                try
                {
                    if (_logger is not null)
                    {
                        LogJogTimeout(_logger, _originalRobotId, _duration.TotalMilliseconds);
                    }

                    await _channel.ResetAllJogBitsAsync(_originalRobotId, Guid.NewGuid(), CancellationToken.None).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    if (_logger is not null)
                    {
                        LogJogResetError(_logger, _originalRobotId, ex);
                    }
                }
                finally
                {
                    Dispose();
                }
            });
        }

        public void Dispose()
        {
            lock (_syncRoot)
            {
                if (_disposed) return;
                _disposed = true;
            }

            _timer.Dispose();
        }
    }

    [LoggerMessage(1060, LogLevel.Warning, "机械手 {RobotId} 点动安全看门狗租约超时 ({TimeoutMs}ms)，客户端未主动发送 StopJog，触发服务端强制切断。")]
    private static partial void LogJogTimeout(ILogger logger, string robotId, double timeoutMs);

    [LoggerMessage(1061, LogLevel.Error, "机械手 {RobotId} 点动安全看门狗强制复位点动位时发生异常。")]
    private static partial void LogJogResetError(ILogger logger, string robotId, Exception ex);
}
