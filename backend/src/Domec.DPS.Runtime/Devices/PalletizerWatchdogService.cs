using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Communication.Abstractions.Io;
using Domec.DPS.Runtime.Commands;
using Domec.DPS.Runtime.Watchdog;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Domec.DPS.Runtime.Devices;

/// <summary>
/// 1Hz 码垛机械手 PLC 上位机在线心跳看门狗服务 (Feature 12)。
/// 向 Watchdog.Heartbeat 写入心跳脉冲，支持溢出回绕、软重连、优雅退出并支持委托接入 UniversalWatchdogService。
/// </summary>
public sealed partial class PalletizerWatchdogService : BackgroundService, IWatchdogPulseManager
{
    private readonly IDeviceWriteChannel _channel;
    private readonly IOptions<InspectionRuntimeOptions> _options;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<PalletizerWatchdogService> _logger;
    private readonly IWatchdogPulseManager? _pulseManager;
    private int _heartbeatCounter;
    private int _consecutiveFailures;

    public int CurrentHeartbeat
    {
        get
        {
            if (_pulseManager != null)
            {
                var deviceId = _options.Value?.RobotDeviceId ?? "ROBOT-01";
                var lastVal = _pulseManager.GetTelemetry(deviceId)?.LastWrittenValue;
                if (lastVal is int intVal) return intVal;
                if (lastVal is short shortVal) return shortVal;
                if (lastVal is IConvertible convertible)
                {
                    try { return convertible.ToInt32(null); } catch { }
                }
            }
            return Volatile.Read(ref _heartbeatCounter);
        }
    }

    public bool IsHealthy
    {
        get
        {
            if (_pulseManager != null)
            {
                var deviceId = _options.Value?.RobotDeviceId ?? "ROBOT-01";
                return _pulseManager.IsHealthy(deviceId);
            }
            return Volatile.Read(ref _consecutiveFailures) < 3;
        }
    }

    public int ConsecutiveFailures
    {
        get
        {
            if (_pulseManager != null)
            {
                var deviceId = _options.Value?.RobotDeviceId ?? "ROBOT-01";
                return _pulseManager.GetConsecutiveFailures(deviceId);
            }
            return Volatile.Read(ref _consecutiveFailures);
        }
    }

    public PalletizerWatchdogService(
        IDeviceWriteChannel channel,
        IOptions<InspectionRuntimeOptions> options,
        ILogger<PalletizerWatchdogService> logger,
        TimeProvider? timeProvider = null,
        IWatchdogPulseManager? pulseManager = null)
    {
        _channel = channel;
        _options = options;
        _logger = logger;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _pulseManager = pulseManager;
    }

    bool IWatchdogPulseManager.IsHealthy(string deviceId)
    {
        if (_pulseManager != null)
        {
            return _pulseManager.IsHealthy(deviceId);
        }
        var targetDevice = _options.Value?.RobotDeviceId ?? "ROBOT-01";
        return string.Equals(deviceId, targetDevice, StringComparison.OrdinalIgnoreCase) && IsHealthy;
    }

    int IWatchdogPulseManager.GetConsecutiveFailures(string deviceId)
    {
        if (_pulseManager != null)
        {
            return _pulseManager.GetConsecutiveFailures(deviceId);
        }
        var targetDevice = _options.Value?.RobotDeviceId ?? "ROBOT-01";
        return string.Equals(deviceId, targetDevice, StringComparison.OrdinalIgnoreCase) ? ConsecutiveFailures : 0;
    }

    PulseTargetTelemetry? IWatchdogPulseManager.GetTelemetry(string deviceId)
    {
        if (_pulseManager != null)
        {
            return _pulseManager.GetTelemetry(deviceId);
        }
        var targetDevice = _options.Value?.RobotDeviceId ?? "ROBOT-01";
        if (!string.Equals(deviceId, targetDevice, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }
        return new PulseTargetTelemetry(
            targetDevice,
            PalletizerRobotProfile.Host.Heartbeat.Key.Key,
            TimeSpan.FromSeconds(1),
            CurrentHeartbeat,
            null,
            null,
            ConsecutiveFailures,
            IsHealthy,
            null);
    }

    IReadOnlyDictionary<string, PulseTargetTelemetry> IWatchdogPulseManager.GetAllTelemetries()
    {
        if (_pulseManager != null)
        {
            return _pulseManager.GetAllTelemetries();
        }
        var targetDevice = _options.Value?.RobotDeviceId ?? "ROBOT-01";
        var t = ((IWatchdogPulseManager)this).GetTelemetry(targetDevice);
        return t != null
            ? new Dictionary<string, PulseTargetTelemetry>(StringComparer.OrdinalIgnoreCase) { [targetDevice] = t }
            : new Dictionary<string, PulseTargetTelemetry>();
    }

    /// <summary>
    /// 设置心跳计数值（主要用于测试整型溢出回绕边界用例）。
    /// </summary>
    public void SetHeartbeatCounter(int value)
    {
        Interlocked.Exchange(ref _heartbeatCounter, value);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (_pulseManager != null)
        {
            // 已由 UniversalWatchdogService 统一驱动多设备心跳，本类作为兼容门面挂起等待关机，避免双写竞态
            try
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                // 优雅退出
            }
            return;
        }

        LogStarted(_logger);

        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1), _timeProvider);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (!await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
                {
                    break;
                }

                var nextVal = unchecked(Interlocked.Increment(ref _heartbeatCounter));
                if (nextVal <= 0 || nextVal > 32767)
                {
                    // 确保大于 0 且不超过 32767，严格保持 16 位 PLC 寄存器范围（1..32767）并在溢出时安全回绕为 1
                    Interlocked.Exchange(ref _heartbeatCounter, 1);
                    nextVal = 1;
                }

                var plcDeviceId = _options.Value?.RobotDeviceId ?? "ROBOT-01";
                var result = await _channel.WritePointAsync(
                    plcDeviceId,
                    PalletizerRobotProfile.Host.Heartbeat,
                    (short)nextVal,
                    Guid.NewGuid(),
                    stoppingToken).ConfigureAwait(false);

                if (result.TransportStatus == DeviceTransportStatus.ProtocolSucceeded)
                {
                    if (Volatile.Read(ref _consecutiveFailures) > 0)
                    {
                        LogRecovered(_logger, nextVal);
                    }
                    Volatile.Write(ref _consecutiveFailures, 0);
                }
                else
                {
                    RecordFailure(result.ProtocolStatus ?? "写入返回非成功状态");
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                RecordFailure(ex.Message);
            }
        }

        LogStopped(_logger);
    }

    private void RecordFailure(string error)
    {
        var fails = Interlocked.Increment(ref _consecutiveFailures);
        if (fails <= 3)
        {
            LogWriteWarning(_logger, fails, error);
        }
        else if (fails == 4)
        {
            LogWriteError(_logger, fails, error);
        }
    }

    [LoggerMessage(1040, LogLevel.Information, "PalletizerWatchdogService 启动，周期 1000ms。")]
    private static partial void LogStarted(ILogger logger);

    [LoggerMessage(1041, LogLevel.Information, "看门狗心跳通信已自愈恢复。Heartbeat={Heartbeat}")]
    private static partial void LogRecovered(ILogger logger, int heartbeat);

    [LoggerMessage(1042, LogLevel.Information, "PalletizerWatchdogService 优雅退出完成。")]
    private static partial void LogStopped(ILogger logger);

    [LoggerMessage(1043, LogLevel.Warning, "看门狗心跳写入失败（连续 {Fails} 次）: {Error}")]
    private static partial void LogWriteWarning(ILogger logger, int fails, string error);

    [LoggerMessage(1044, LogLevel.Error, "看门狗心跳写入严重降级（连续 {Fails} 次失败）: {Error}")]
    private static partial void LogWriteError(ILogger logger, int fails, string error);
}
