using System.Collections.Concurrent;
using Domec.DPS.Application.Realtime;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Runtime.Commands;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Domec.DPS.Runtime.Devices;

/// <summary>
/// PLC 模态报警弹窗全生命周期协调服务 (Feature 16)。
/// 负责监听 PLC 弹窗请求、关联最高优先级停机报警、SignalR 广播、下降沿关闭及 300ms 防抖脉冲排他保护。
/// </summary>
public sealed partial class PlcDialogCoordinator : BackgroundService, IPlcDialogCoordinator
{
    private readonly IDeviceWriteChannel _channel;
    private readonly IPalletizerAlarmParserService _alarmParser;
    private readonly IRealtimeEventPublisher _realtimePublisher;
    private readonly IRuntimeVersionClock _versionClock;
    private readonly IOptions<InspectionRuntimeOptions> _options;
    private readonly ILogger<PlcDialogCoordinator> _logger;
    private readonly TimeProvider _timeProvider;

    private readonly ConcurrentDictionary<string, PlcDialogState> _dialogStates = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, DateTimeOffset> _lastPulseTimes = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _areaLocks = new(StringComparer.OrdinalIgnoreCase);

    private bool _prevADialog;
    private bool _prevBDialog;

    public PlcDialogCoordinator(
        IDeviceWriteChannel channel,
        IPalletizerAlarmParserService alarmParser,
        IRealtimeEventPublisher realtimePublisher,
        IRuntimeVersionClock versionClock,
        IOptions<InspectionRuntimeOptions> options,
        ILogger<PlcDialogCoordinator> logger,
        TimeProvider? timeProvider = null)
    {
        _channel = channel;
        _alarmParser = alarmParser;
        _realtimePublisher = realtimePublisher;
        _versionClock = versionClock;
        _options = options;
        _logger = logger;
        _timeProvider = timeProvider ?? TimeProvider.System;

        _areaLocks["Upper"] = new SemaphoreSlim(1, 1);
        _areaLocks["Lower"] = new SemaphoreSlim(1, 1);
    }

    private static string NormalizeArea(string area)
    {
        bool isB = string.Equals(area, "Lower", StringComparison.OrdinalIgnoreCase)
                || string.Equals(area, "B", StringComparison.OrdinalIgnoreCase)
                || string.Equals(area, "Robot2", StringComparison.OrdinalIgnoreCase)
                || string.Equals(area, "ZoneB", StringComparison.OrdinalIgnoreCase);
        return isB ? "Lower" : "Upper";
    }

    public PlcDialogState? GetCurrentDialog(string area) =>
        _dialogStates.TryGetValue(NormalizeArea(area), out var state) ? state : null;

    public bool TryBeginPulse(string area)
    {
        string normArea = NormalizeArea(area);
        var now = _timeProvider.GetUtcNow();

        if (_lastPulseTimes.TryGetValue(normArea, out var lastTime) && now - lastTime < TimeSpan.FromMilliseconds(300))
        {
            return false; // 300ms 快速点击防抖
        }

        if (_areaLocks.TryGetValue(normArea, out var sem) && sem.Wait(0))
        {
            _lastPulseTimes[normArea] = now;
            return true;
        }

        return false;
    }

    public void EndPulse(string area)
    {
        string normArea = NormalizeArea(area);
        if (_areaLocks.TryGetValue(normArea, out var sem))
        {
            try
            {
                sem.Release();
            }
            catch (SemaphoreFullException)
            {
                // 已经释放
            }
        }
    }

    public void CompleteOperatorResponse(string area, bool confirmed)
    {
        string normArea = NormalizeArea(area);
        LogOperatorResponse(_logger, normArea, confirmed);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        LogStarted(_logger);

        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(100), _timeProvider);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (!await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false)) break;
                await CheckDialogRequestsAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                LogCoordinationError(_logger, ex.Message);
            }
        }

        LogStopped(_logger);
    }

    private async Task CheckDialogRequestsAsync(CancellationToken ct)
    {
        string robot1Id = _options.Value?.RobotDeviceId ?? "ROBOT-01";
        string robot2Id = _options.Value?.Robot2DeviceId ?? "ROBOT-02";

        try
        {
            var aDialog = await _channel.ReadPointAsync(robot1Id, PalletizerRobotProfile.Status.ADialog, ct).ConfigureAwait(false);
            await EvaluateZoneDialogAsync("Upper", aDialog.Value, ct).ConfigureAwait(false);

            var bDialog = await _channel.ReadPointAsync(robot2Id, PalletizerRobotProfile.Status.BDialog, ct).ConfigureAwait(false);
            await EvaluateZoneDialogAsync("Lower", bDialog.Value, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // 正常取消
        }
        catch (Exception ex)
        {
            LogReadWarning(_logger, ex.Message);
        }
    }

    public async Task EvaluateZoneDialogAsync(string area, bool isRequested, CancellationToken ct)
    {
        string normArea = NormalizeArea(area);
        bool isAreaB = normArea == "Lower";
        ref bool prev = ref (isAreaB ? ref _prevBDialog : ref _prevADialog);

        if (isRequested && !prev)
        {
            // 上升沿：PLC 发起模态弹窗请求
            prev = true;

            // 关联当前工区最高优先级停机报警
            var activeAlarms = _alarmParser.GetActiveAlarms(normArea);
            var topStop = activeAlarms.FirstOrDefault(a => a.AlarmType == "Stop");

            string areaPrefix = normArea == "Upper" ? "A区" : "B区";
            string areaLetter = normArea == "Upper" ? "A" : "B";
            string code = topStop?.Code ?? $"ALM-{areaLetter}-REQ";
            string type = topStop is not null ? "StopAlarm" : "GeneralInterlock";
            string msg = topStop is not null
                ? $"{topStop.Description}，请排查现场安全条件后确认。"
                : $"{areaPrefix}机械手触发严重故障停机报警，请排查现场安全条件后确认。";

            var state = new PlcDialogState(normArea, true, code, type, msg, _timeProvider.GetUtcNow());
            _dialogStates[normArea] = state;

            var (snapshotVer, streamSeq) = _versionClock.Advance();
            var notification = new PlcDialogNotification(
                normArea,
                code,
                type,
                msg,
                true,
                state.RequestedAt,
                snapshotVer,
                streamSeq);

            await _realtimePublisher.PublishAsync(notification, ct).ConfigureAwait(false);
            LogDialogTriggered(_logger, normArea, code, msg);
        }
        else if (!isRequested && prev)
        {
            // 下降沿：PLC 撤销弹窗请求
            prev = false;
            if (_dialogStates.TryRemove(normArea, out var oldState))
            {
                var (snapshotVer, streamSeq) = _versionClock.Advance();
                var notification = new PlcDialogNotification(
                    normArea,
                    oldState.DialogCode,
                    oldState.DialogType,
                    oldState.DialogMessage,
                    false, // isRequested = false
                    _timeProvider.GetUtcNow(),
                    snapshotVer,
                    streamSeq);

                await _realtimePublisher.PublishAsync(notification, ct).ConfigureAwait(false);
                LogDialogDismissed(_logger, normArea);
            }
        }
    }

    [LoggerMessage(1060, LogLevel.Information, "PlcDialogCoordinator 模态弹窗协调服务已启动。")]
    private static partial void LogStarted(ILogger logger);

    [LoggerMessage(1061, LogLevel.Information, "PlcDialogCoordinator 模态弹窗协调服务已停止。")]
    private static partial void LogStopped(ILogger logger);

    [LoggerMessage(1062, LogLevel.Error, "协调 PLC 模态弹窗时发生未捕获异常: {Message}")]
    private static partial void LogCoordinationError(ILogger logger, string message);

    [LoggerMessage(1063, LogLevel.Warning, "读取 PLC 报警弹窗请求点位失败: {Message}")]
    private static partial void LogReadWarning(ILogger logger, string message);

    [LoggerMessage(1064, LogLevel.Information, "操作员已完成对 [{Area}] 模态弹窗的响应: Confirmed={Confirmed}")]
    private static partial void LogOperatorResponse(ILogger logger, string area, bool confirmed);

    [LoggerMessage(1065, LogLevel.Warning, "PLC 模态弹窗请求触发: [{Area}] {Code} - {Message}")]
    private static partial void LogDialogTriggered(ILogger logger, string area, string code, string message);

    [LoggerMessage(1066, LogLevel.Information, "PLC 模态弹窗请求撤回: [{Area}]")]
    private static partial void LogDialogDismissed(ILogger logger, string area);
}
