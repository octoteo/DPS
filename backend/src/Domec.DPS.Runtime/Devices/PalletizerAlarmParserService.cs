using System.Collections.Concurrent;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Runtime.Commands;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Domec.DPS.Runtime.Devices;

/// <summary>
/// 码垛机器人 PLC 400 点位报警数组订阅与解析服务 (Feature 15)。
/// 覆盖 A/B 双区各 100 位停机报警与 100 位警告报警，执行边缘检测、规范中文映射与持久化存储。
/// </summary>
public sealed partial class PalletizerAlarmParserService : BackgroundService, IPalletizerAlarmParserService
{
    private readonly IDeviceWriteChannel _channel;
    private readonly IAlarmStore _alarmStore;
    private readonly IRuntimeVersionClock _versionClock;
    private readonly IOptions<InspectionRuntimeOptions> _options;
    private readonly ILogger<PalletizerAlarmParserService> _logger;
    private readonly TimeProvider _timeProvider;

    private readonly ConcurrentDictionary<string, ParsedAlarmBit> _activeAlarms = new(StringComparer.OrdinalIgnoreCase);

    private readonly bool[] _prevAStop = new bool[101];
    private readonly bool[] _prevAWarn = new bool[101];
    private readonly bool[] _prevBStop = new bool[101];
    private readonly bool[] _prevBWarn = new bool[101];

    public event Action<ParsedAlarmBit>? OnAlarmRaised;
    public event Action<ParsedAlarmBit>? OnAlarmCleared;

    public PalletizerAlarmParserService(
        IDeviceWriteChannel channel,
        IAlarmStore alarmStore,
        IRuntimeVersionClock versionClock,
        IOptions<InspectionRuntimeOptions> options,
        ILogger<PalletizerAlarmParserService> logger,
        TimeProvider? timeProvider = null)
    {
        _channel = channel;
        _alarmStore = alarmStore;
        _versionClock = versionClock;
        _options = options;
        _logger = logger;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    private static bool IsZoneB(string area) =>
        string.Equals(area, "Lower", StringComparison.OrdinalIgnoreCase)
        || string.Equals(area, "B", StringComparison.OrdinalIgnoreCase)
        || string.Equals(area, "Robot2", StringComparison.OrdinalIgnoreCase)
        || string.Equals(area, "ZoneB", StringComparison.OrdinalIgnoreCase);

    public IReadOnlyList<ParsedAlarmBit> ParseStopAlarms(string area, bool[]? bits)
    {
        if (bits is null || bits.Length == 0) return [];
        var list = new List<ParsedAlarmBit>();
        bool isB = IsZoneB(area);
        string normArea = isB ? "Lower" : "Upper";
        string areaLetter = isB ? "B" : "A";
        int maxLen = Math.Min(bits.Length, 101);
        for (int i = 0; i < maxLen; i++)
        {
            if (bits[i])
            {
                string desc = PalletizerAlarmDictionary.GetStopAlarmDescription(normArea, i);
                string code = $"STOP-{areaLetter}-{i:D2}";
                list.Add(new ParsedAlarmBit(normArea, "Stop", i, code, "Critical", desc, _timeProvider.GetUtcNow()));
            }
        }
        return list;
    }

    public IReadOnlyList<ParsedAlarmBit> ParseWarningAlarms(string area, bool[]? bits)
    {
        if (bits is null || bits.Length == 0) return [];
        var list = new List<ParsedAlarmBit>();
        bool isB = IsZoneB(area);
        string normArea = isB ? "Lower" : "Upper";
        string areaLetter = isB ? "B" : "A";
        int maxLen = Math.Min(bits.Length, 101);
        for (int i = 0; i < maxLen; i++)
        {
            if (bits[i])
            {
                string desc = PalletizerAlarmDictionary.GetWarningAlarmDescription(normArea, i);
                string code = $"WARN-{areaLetter}-{i:D2}";
                list.Add(new ParsedAlarmBit(normArea, "Warning", i, code, "Warning", desc, _timeProvider.GetUtcNow()));
            }
        }
        return list;
    }

    public static (IReadOnlyList<int> Cleared, IReadOnlyList<int> Retained, IReadOnlyList<int> Added) ComputeAlarmDiff(
        IEnumerable<int> previousBitIndices,
        IEnumerable<int> currentBitIndices)
    {
        var prevSet = new HashSet<int>(previousBitIndices ?? []);
        var currSet = new HashSet<int>(currentBitIndices ?? []);
        var cleared = prevSet.Where(b => !currSet.Contains(b)).OrderBy(b => b).ToList();
        var retained = prevSet.Where(b => currSet.Contains(b)).OrderBy(b => b).ToList();
        var added = currSet.Where(b => !prevSet.Contains(b)).OrderBy(b => b).ToList();
        return (cleared, retained, added);
    }

    public IReadOnlyList<ParsedAlarmBit> GetActiveAlarms(string area)
    {
        bool isB = IsZoneB(area);
        string normArea = isB ? "Lower" : "Upper";
        return _activeAlarms.Values
            .Where(a => string.Equals(a.Area, normArea, StringComparison.OrdinalIgnoreCase))
            .OrderBy(a => a.RaisedAt)
            .ToList();
    }

    public bool HasActiveStopAlarms(string area)
    {
        bool isB = IsZoneB(area);
        string normArea = isB ? "Lower" : "Upper";
        return _activeAlarms.Values
            .Any(a => string.Equals(a.Area, normArea, StringComparison.OrdinalIgnoreCase) && a.AlarmType == "Stop");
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
                await ScanAlarmsAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                LogScanError(_logger, ex.Message);
            }
        }

        LogStopped(_logger);
    }

    /// <summary>
    /// 执行一次完整的 A/B 双区 4 大数组扫描与边缘比对。
    /// </summary>
    public async Task ScanAlarmsAsync(CancellationToken ct)
    {
        string robot1Id = _options.Value?.RobotDeviceId ?? "ROBOT-01";
        string robot2Id = _options.Value?.Robot2DeviceId ?? "ROBOT-02";

        try
        {
            var aStopVal = await _channel.ReadPointAsync(robot1Id, PalletizerRobotProfile.Status.AStopAlarms, ct).ConfigureAwait(false);
            if (aStopVal.Value is not null)
            {
                await ProcessBitArrayAsync("Upper", robot1Id, "Stop", aStopVal.Value, _prevAStop, "Critical", ct).ConfigureAwait(false);
            }

            var aWarnVal = await _channel.ReadPointAsync(robot1Id, PalletizerRobotProfile.Status.AWarningAlarms, ct).ConfigureAwait(false);
            if (aWarnVal.Value is not null)
            {
                await ProcessBitArrayAsync("Upper", robot1Id, "Warning", aWarnVal.Value, _prevAWarn, "Warning", ct).ConfigureAwait(false);
            }

            var bStopVal = await _channel.ReadPointAsync(robot2Id, PalletizerRobotProfile.Status.BStopAlarms, ct).ConfigureAwait(false);
            if (bStopVal.Value is not null)
            {
                await ProcessBitArrayAsync("Lower", robot2Id, "Stop", bStopVal.Value, _prevBStop, "Critical", ct).ConfigureAwait(false);
            }

            var bWarnVal = await _channel.ReadPointAsync(robot2Id, PalletizerRobotProfile.Status.BWarningAlarms, ct).ConfigureAwait(false);
            if (bWarnVal.Value is not null)
            {
                await ProcessBitArrayAsync("Lower", robot2Id, "Warning", bWarnVal.Value, _prevBWarn, "Warning", ct).ConfigureAwait(false);
            }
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

    private async Task ProcessBitArrayAsync(
        string area,
        string targetDeviceId,
        string kind,
        bool[]? currentBits,
        bool[] prevBits,
        string severity,
        CancellationToken ct)
    {
        if (currentBits is null) return;
        int maxLen = Math.Min(currentBits.Length, prevBits.Length);
        string areaLetter = area == "Upper" ? "A" : "B";

        for (int i = 0; i < maxLen; i++)
        {
            bool curr = currentBits[i];
            bool prev = prevBits[i];

            if (curr && !prev)
            {
                // 上升沿：报警发生
                prevBits[i] = true;
                string desc = kind == "Stop"
                    ? PalletizerAlarmDictionary.GetStopAlarmDescription(area, i)
                    : PalletizerAlarmDictionary.GetWarningAlarmDescription(area, i);

                string code = $"{(kind == "Stop" ? "STOP" : "WARN")}-{areaLetter}-{i:D2}";
                string alarmId = $"ALM-PLC-{areaLetter}-{kind.ToUpperInvariant()}-{i:D3}";

                var parsed = new ParsedAlarmBit(area, kind, i, code, severity, desc, _timeProvider.GetUtcNow());
                _activeAlarms[alarmId] = parsed;

                var record = new AlarmRecord(
                    alarmId,
                    code,
                    severity,
                    desc,
                    targetDeviceId,
                    parsed.RaisedAt,
                    null, null, null, null,
                    AlarmStates.Active,
                    1);

                var (snapshotVer, streamSeq) = _versionClock.Advance();
                var cursor = new RuntimeEventCursor(_versionClock.ServerEpoch, snapshotVer, streamSeq);
                await _alarmStore.RaiseAsync(record, cursor, ct).ConfigureAwait(false);

                OnAlarmRaised?.Invoke(parsed);
                LogAlarmRaised(_logger, code, severity, desc);
            }
            else if (!curr && prev)
            {
                // 下降沿：硬件信号恢复为正常低电平，触发报警清除并同步自愈归档
                prevBits[i] = false;
                string alarmId = $"ALM-PLC-{areaLetter}-{kind.ToUpperInvariant()}-{i:D3}";

                if (_activeAlarms.TryRemove(alarmId, out var removed))
                {
                    OnAlarmCleared?.Invoke(removed);
                    LogAlarmCleared(_logger, removed.Code, removed.Description);
                }

                var existing = await _alarmStore.FindAsync(alarmId, ct).ConfigureAwait(false);
                if (existing is not null && existing.State != AlarmStates.Reset)
                {
                    var (snapshotVer, streamSeq) = _versionClock.Advance();
                    var cursor = new RuntimeEventCursor(_versionClock.ServerEpoch, snapshotVer, streamSeq);
                    var resetRecord = existing with
                    {
                        State = AlarmStates.Reset,
                        ResetAt = _timeProvider.GetUtcNow(),
                        ResetBy = "PLC-HARDWARE-AUTO-CLEARED",
                        Version = existing.Version + 1
                    };
                    await _alarmStore.UpdateAsync(resetRecord, existing.Version, cursor, ct).ConfigureAwait(false);
                }
            }
        }
    }

    [LoggerMessage(1050, LogLevel.Information, "PalletizerAlarmParserService 后台报警解析服务已启动。")]
    private static partial void LogStarted(ILogger logger);

    [LoggerMessage(1051, LogLevel.Information, "PalletizerAlarmParserService 后台报警解析服务已停止。")]
    private static partial void LogStopped(ILogger logger);

    [LoggerMessage(1052, LogLevel.Error, "扫描解析 PLC 报警数组时发生未捕获异常: {Message}")]
    private static partial void LogScanError(ILogger logger, string message);

    [LoggerMessage(1053, LogLevel.Warning, "读取 PLC 报警数组点位失败: {Message}")]
    private static partial void LogReadWarning(ILogger logger, string message);

    [LoggerMessage(1054, LogLevel.Warning, "捕获 PLC 报警上升沿 [{Code}] {Severity}: {Description}")]
    private static partial void LogAlarmRaised(ILogger logger, string code, string severity, string description);

    [LoggerMessage(1055, LogLevel.Information, "PLC 报警自动清除 [{Code}]: {Description}")]
    private static partial void LogAlarmCleared(ILogger logger, string code, string description);
}
