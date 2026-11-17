using System.Collections.Concurrent;
using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Communication.Abstractions.Io;
using Domec.DPS.Runtime.Devices;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Domec.DPS.Runtime.Watchdog;

/// <summary>
/// 通用设备心跳脉冲看门狗托管服务。
/// 支持对多个工业控制器（如机器人 PLC、输送线 PLC）启动完全物理隔离的并发周期性脉冲写入，
/// 实现统一的连续失败退避、自愈恢复通知以及集中化健康状态感知。
/// </summary>
public sealed partial class UniversalWatchdogService : BackgroundService, IWatchdogPulseManager
{
    private sealed class TargetRuntimeState(IPulseTarget target)
    {
        public IPulseTarget Target { get; } = target;
        public int ConsecutiveFailures;
        public object? LastWrittenValue;
        public DateTimeOffset? LastSucceededAt;
        public DateTimeOffset? LastFailedAt;
        public string? LastError;

        public bool IsHealthy => Volatile.Read(ref ConsecutiveFailures) < Target.FailureThreshold;
    }

    private readonly IDeviceWriteChannel _channel;
    private readonly ConcurrentDictionary<string, TargetRuntimeState> _states = new(StringComparer.OrdinalIgnoreCase);
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<UniversalWatchdogService> _logger;

    public UniversalWatchdogService(
        IDeviceWriteChannel channel,
        IEnumerable<IPulseTarget> targets,
        ILogger<UniversalWatchdogService> logger,
        TimeProvider? timeProvider = null)
    {
        _channel = channel ?? throw new ArgumentNullException(nameof(channel));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _timeProvider = timeProvider ?? TimeProvider.System;

        if (targets is not null)
        {
            foreach (var target in targets)
            {
                _states[target.DeviceId] = new TargetRuntimeState(target);
            }
        }
    }

    /// <summary>
    /// 注册或动态更新心跳目标（主要用于测试或动态设备接入）。
    /// </summary>
    public void RegisterTarget(IPulseTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);
        _states[target.DeviceId] = new TargetRuntimeState(target);
    }

    public bool IsHealthy(string deviceId)
    {
        return _states.TryGetValue(deviceId, out var state) && state.IsHealthy;
    }

    public int GetConsecutiveFailures(string deviceId)
    {
        return _states.TryGetValue(deviceId, out var state) ? Volatile.Read(ref state.ConsecutiveFailures) : 0;
    }

    public PulseTargetTelemetry? GetTelemetry(string deviceId)
    {
        if (!_states.TryGetValue(deviceId, out var state))
        {
            return null;
        }

        return new PulseTargetTelemetry(
            state.Target.DeviceId,
            state.Target.PointKey,
            state.Target.Interval,
            state.LastWrittenValue,
            state.LastSucceededAt,
            state.LastFailedAt,
            Volatile.Read(ref state.ConsecutiveFailures),
            state.IsHealthy,
            state.LastError);
    }

    public IReadOnlyDictionary<string, PulseTargetTelemetry> GetAllTelemetries()
    {
        var result = new Dictionary<string, PulseTargetTelemetry>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, state) in _states)
        {
            result[key] = new PulseTargetTelemetry(
                state.Target.DeviceId,
                state.Target.PointKey,
                state.Target.Interval,
                state.LastWrittenValue,
                state.LastSucceededAt,
                state.LastFailedAt,
                Volatile.Read(ref state.ConsecutiveFailures),
                state.IsHealthy,
                state.LastError);
        }
        return result;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        LogStarted(_logger, _states.Count);

        var workerTasks = new List<Task>();
        foreach (var state in _states.Values)
        {
            if (state.Target.Enabled)
            {
                workerTasks.Add(RunWorkerLoopAsync(state, stoppingToken));
            }
        }

        try
        {
            await Task.WhenAll(workerTasks).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // 正常关机取消
        }

        LogStopped(_logger);
    }

    private async Task RunWorkerLoopAsync(TargetRuntimeState state, CancellationToken stoppingToken)
    {
        var target = state.Target;
        using var timer = new PeriodicTimer(target.Interval, _timeProvider);

        LogWorkerStarted(_logger, target.DeviceId, target.PointKey, (int)target.Interval.TotalMilliseconds);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (!await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
                {
                    break;
                }

                var commandId = Guid.NewGuid();
                var result = await target.ExecuteTickAsync(_channel, commandId, stoppingToken).ConfigureAwait(false);
                state.LastWrittenValue = target.LastWrittenValue;

                if (result.TransportStatus == DeviceTransportStatus.ProtocolSucceeded)
                {
                    state.LastSucceededAt = _timeProvider.GetUtcNow();
                    var previousFailures = Interlocked.Exchange(ref state.ConsecutiveFailures, 0);
                    if (previousFailures > 0)
                    {
                        LogRecovered(_logger, target.DeviceId, target.PointKey);
                    }
                }
                else
                {
                    var error = result.ProtocolStatus ?? "写入返回非成功状态";
                    RecordFailure(state, error);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                RecordFailure(state, ex.Message);
            }
        }
    }

    private void RecordFailure(TargetRuntimeState state, string error)
    {
        state.LastFailedAt = _timeProvider.GetUtcNow();
        state.LastError = error;
        var fails = Interlocked.Increment(ref state.ConsecutiveFailures);

        if (fails <= state.Target.FailureThreshold)
        {
            LogWriteWarning(_logger, state.Target.DeviceId, state.Target.PointKey, fails, error);
        }
        else if (fails == state.Target.FailureThreshold + 1)
        {
            LogWriteError(_logger, state.Target.DeviceId, state.Target.PointKey, fails, error);
        }
    }

    [LoggerMessage(1050, LogLevel.Information, "UniversalWatchdogService 启动，已注册 {Count} 个看门狗目标。")]
    private static partial void LogStarted(ILogger logger, int count);

    [LoggerMessage(1051, LogLevel.Information, "设备 {DeviceId} 看门狗工作线程启动，周期 {IntervalMs}ms，目标点位: {PointKey}。")]
    private static partial void LogWorkerStarted(ILogger logger, string deviceId, string pointKey, int intervalMs);

    [LoggerMessage(1052, LogLevel.Information, "设备 {DeviceId} 看门狗通信已自愈恢复 (点位: {PointKey})。")]
    private static partial void LogRecovered(ILogger logger, string deviceId, string pointKey);

    [LoggerMessage(1053, LogLevel.Information, "UniversalWatchdogService 优雅退出完成。")]
    private static partial void LogStopped(ILogger logger);

    [LoggerMessage(1054, LogLevel.Warning, "设备 {DeviceId} 看门狗心跳写入失败（连续 {Fails} 次，点位: {PointKey}）: {Error}")]
    private static partial void LogWriteWarning(ILogger logger, string deviceId, string pointKey, int fails, string error);

    [LoggerMessage(1055, LogLevel.Error, "设备 {DeviceId} 看门狗心跳写入严重降级（连续 {Fails} 次失败，点位: {PointKey}）: {Error}")]
    private static partial void LogWriteError(ILogger logger, string deviceId, string pointKey, int fails, string error);
}
