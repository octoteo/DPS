using System.Collections.Concurrent;
using Domec.DPS.Communication.Abstractions.Devices;
using Microsoft.Extensions.Logging;

namespace Domec.DPS.Runtime.Devices;

/// <summary>
/// 服务端点动安全看门狗协调器 (Feature F-01)。
/// 为连续点动（Hold-to-Jog）提供服务端 3000ms 租约式超时保底熔断保护。
/// 当客户端因断网、崩溃、进程异常退出等原因未能发送 StopJog 命令时，
/// 看门狗将在租约到期后自动强制拉低 PLC 上的所有点动位，杜绝机械手高速冲撞物理限位的毁机事故。
/// </summary>
internal static partial class JogWatchdogCoordinator
{
    private static readonly ConcurrentDictionary<string, CancellationTokenSource> ActiveJogs = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 默认点动看门狗超时时间 (3000ms)。
    /// </summary>
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromMilliseconds(3000);

    /// <summary>
    /// 为指定机械手注册一次点动安全租约。若此前已存在活动租约，将先取消前置租约。
    /// </summary>
    /// <param name="robotId">机械手标识（如 "Robot1" / "Robot2" / "Upper" / "Lower"）。</param>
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

        Cancel(robotId);

        var duration = timeout ?? DefaultTimeout;
        var cts = new CancellationTokenSource();
        ActiveJogs[robotId] = cts;

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(duration, cts.Token).ConfigureAwait(false);

                // 超时触发强制熔断
                if (logger is not null)
                {
                    LogJogTimeout(logger, robotId, duration.TotalMilliseconds);
                }

                await channel.ResetAllJogBitsAsync(robotId, Guid.NewGuid(), CancellationToken.None).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // 正常被客户端 StopJog 取消，安全退出
            }
            catch (Exception ex)
            {
                if (logger is not null)
                {
                    LogJogResetError(logger, robotId, ex);
                }
            }
            finally
            {
                if (ActiveJogs.TryGetValue(robotId, out var current) && ReferenceEquals(current, cts))
                {
                    ActiveJogs.TryRemove(robotId, out _);
                }

                cts.Dispose();
            }
        });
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

        if (ActiveJogs.TryRemove(robotId, out var cts))
        {
            try
            {
                cts.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // 已释放忽略
            }
            finally
            {
                cts.Dispose();
            }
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

        return ActiveJogs.ContainsKey(robotId);
    }

    /// <summary>
    /// 清除所有活动租约（主要用于单元测试与系统重置）。
    /// </summary>
    public static void ClearAll()
    {
        foreach (var key in ActiveJogs.Keys)
        {
            Cancel(key);
        }
    }

    [LoggerMessage(1060, LogLevel.Warning, "机械手 {RobotId} 点动安全看门狗租约超时 ({TimeoutMs}ms)，客户端未主动发送 StopJog，触发服务端强制切断。")]
    private static partial void LogJogTimeout(ILogger logger, string robotId, double timeoutMs);

    [LoggerMessage(1061, LogLevel.Error, "机械手 {RobotId} 点动安全看门狗强制复位点动位时发生异常。")]
    private static partial void LogJogResetError(ILogger logger, string robotId, Exception ex);
}
