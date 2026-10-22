#pragma warning disable CA1822 // Mark members as static
#pragma warning disable CA1305 // Specify IFormatProvider

using System.Collections.Concurrent;
using System.Text.Json;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Devices;
using Domec.DPS.Application.Production;
using Domec.DPS.Application.Realtime;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Communication.Abstractions.Io;
using Domec.DPS.Domain.Commands;
using Domec.DPS.Domain.Devices;
using Domec.DPS.Domain.Production;
using Domec.DPS.Runtime.Commands;
using Domec.DPS.Runtime.Devices;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Domec.DPS.Runtime.Tests;

/// <summary>
/// Milestone 5: PLC 报警中心解析与模态弹窗双向确认闭环全面单元与集成测试套件。
/// 覆盖 Feature 15 (双区 400 点位报警位数组解析)、Feature 16 (PLC 模态弹窗双向协同)、Feature 17 (操作门禁矩阵与执行器)。
/// </summary>
public sealed class PalletizerRobotM5Tests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 20, 12, 0, 0, TimeSpan.Zero);

    // =========================================================================
    // 1. Feature 15: 双区 400 点位报警位数组解析与边缘检测 (ALM-PARSER-01 ~ 07)
    // =========================================================================

    [Fact]
    public void ALM_PARSER_01_KnownStopBits_MapToChineseFaults()
    {
        var channel = new M5MockDeviceWriteChannel();
        var alarmStore = new M5MockAlarmStore();
        var clock = new M5MockVersionClock();
        var options = Options.Create(new InspectionRuntimeOptions { PlcDeviceId = "PLC-01" });
        using var parser = new PalletizerAlarmParserService(channel, alarmStore, clock, options, NullLogger<PalletizerAlarmParserService>.Instance);

        // A区（Upper）第 1 位（主电源）、第 5 位（急停）、第 12 位（伺服故障）
        var bitsA = new bool[100];
        bitsA[1] = true;
        bitsA[5] = true;
        bitsA[12] = true;

        var resultA = parser.ParseStopAlarms("Upper", bitsA);
        Assert.Equal(3, resultA.Count);
        Assert.Equal("STOP-A-01", resultA[0].Code);
        Assert.Equal("Critical", resultA[0].Severity);
        Assert.Contains("主电源", resultA[0].Description);
        Assert.Equal("STOP-A-05", resultA[1].Code);
        Assert.Contains("急停", resultA[1].Description);
        Assert.Equal("STOP-A-12", resultA[2].Code);
        Assert.Contains("伺服", resultA[2].Description);

        // B区（Lower）第 1 位
        var bitsB = new bool[100];
        bitsB[1] = true;

        var resultB = parser.ParseStopAlarms("Lower", bitsB);
        Assert.Single(resultB);
        Assert.Equal("STOP-B-01", resultB[0].Code);
        Assert.Equal("Critical", resultB[0].Severity);
        Assert.Contains("B区", resultB[0].Description);
    }

    [Fact]
    public void ALM_PARSER_02_KnownWarningBits_MapToChineseWarnings()
    {
        var channel = new M5MockDeviceWriteChannel();
        var alarmStore = new M5MockAlarmStore();
        var clock = new M5MockVersionClock();
        var options = Options.Create(new InspectionRuntimeOptions { PlcDeviceId = "PLC-01" });
        using var parser = new PalletizerAlarmParserService(channel, alarmStore, clock, options, NullLogger<PalletizerAlarmParserService>.Instance);

        // A区（Upper）第 3 位（气压偏低预警）
        var bits = new bool[100];
        bits[3] = true;

        var result = parser.ParseWarningAlarms("Upper", bits);
        Assert.Single(result);
        Assert.Equal("WARN-A-03", result[0].Code);
        Assert.Equal("Warning", result[0].Severity);
        Assert.Contains("气压", result[0].Description);
    }

    [Fact]
    public void ALM_PARSER_03_AllZeroBits_YieldsZeroAlarms()
    {
        var channel = new M5MockDeviceWriteChannel();
        var alarmStore = new M5MockAlarmStore();
        var clock = new M5MockVersionClock();
        var options = Options.Create(new InspectionRuntimeOptions { PlcDeviceId = "PLC-01" });
        using var parser = new PalletizerAlarmParserService(channel, alarmStore, clock, options, NullLogger<PalletizerAlarmParserService>.Instance);

        var allFalse = new bool[100];
        var stopAlarms = parser.ParseStopAlarms("Upper", allFalse);
        var warnAlarms = parser.ParseWarningAlarms("Upper", allFalse);

        Assert.Empty(stopAlarms);
        Assert.Empty(warnAlarms);
        Assert.False(parser.HasActiveStopAlarms("Upper"));
    }

    [Fact]
    public void ALM_PARSER_04_BoundaryIndices_HandledDefensively()
    {
        // 验证 0..99 以及越界点位防御
        var desc0 = PalletizerAlarmDictionary.GetStopAlarmDescription("Upper", 0);
        var desc99 = PalletizerAlarmDictionary.GetStopAlarmDescription("Upper", 99);
        var descNegative = PalletizerAlarmDictionary.GetStopAlarmDescription("Upper", -1);
        var descOverflow = PalletizerAlarmDictionary.GetStopAlarmDescription("Upper", 100);

        Assert.False(string.IsNullOrWhiteSpace(desc0));
        Assert.False(string.IsNullOrWhiteSpace(desc99));
        Assert.Contains("A区", descNegative);
        Assert.Contains("A区", descOverflow);
    }

    [Fact]
    public void ALM_PARSER_05_PureSimplifiedChineseAudit()
    {
        // 严格审查双区 400 点位无英文技术泄露与无空值
        var forbiddenSubstrings = new[] { "Unknown", "Error", "Exception", "fail", "null", "undefined" };

        for (int i = 0; i <= 99; i++)
        {
            var aStop = PalletizerAlarmDictionary.GetStopAlarmDescription("Upper", i);
            var aWarn = PalletizerAlarmDictionary.GetWarningAlarmDescription("Upper", i);
            var bStop = PalletizerAlarmDictionary.GetStopAlarmDescription("Lower", i);
            var bWarn = PalletizerAlarmDictionary.GetWarningAlarmDescription("Lower", i);

            foreach (var desc in new[] { aStop, aWarn, bStop, bWarn })
            {
                Assert.False(string.IsNullOrWhiteSpace(desc));
                foreach (var forbidden in forbiddenSubstrings)
                {
                    Assert.DoesNotContain(forbidden, desc, StringComparison.OrdinalIgnoreCase);
                }
            }
        }
    }

    [Fact]
    public void ALM_PARSER_06_NullOrTruncatedArray_DoesNotThrow()
    {
        var channel = new M5MockDeviceWriteChannel();
        var alarmStore = new M5MockAlarmStore();
        var clock = new M5MockVersionClock();
        var options = Options.Create(new InspectionRuntimeOptions { PlcDeviceId = "PLC-01" });
        using var parser = new PalletizerAlarmParserService(channel, alarmStore, clock, options, NullLogger<PalletizerAlarmParserService>.Instance);

        Assert.Empty(parser.ParseStopAlarms("Upper", null));
        Assert.Empty(parser.ParseWarningAlarms("Upper", null));
        Assert.Empty(parser.ParseStopAlarms("Upper", []));

        // 仅传 5 个点位
        var shortArray = new bool[] { true, false, true };
        var shortParsed = parser.ParseStopAlarms("Upper", shortArray);
        Assert.Equal(2, shortParsed.Count);
    }

    [Fact]
    public async Task ALM_PARSER_07_AlarmDiffAndEdgeDetection()
    {
        // 1. 纯集合差分算法校验
        var (cleared, retained, added) = PalletizerAlarmParserService.ComputeAlarmDiff(
            [1, 2, 3],
            [2, 3, 4]);

        Assert.Equal([1], cleared);
        Assert.Equal([2, 3], retained);
        Assert.Equal([4], added);

        // 2. 边缘检测与 IAlarmStore 写入校验
        var channel = new M5MockDeviceWriteChannel();
        var alarmStore = new M5MockAlarmStore();
        var clock = new M5MockVersionClock();
        var options = Options.Create(new InspectionRuntimeOptions { PlcDeviceId = "PLC-01" });
        using var parser = new PalletizerAlarmParserService(channel, alarmStore, clock, options, NullLogger<PalletizerAlarmParserService>.Instance);

        var raisedEvents = new List<ParsedAlarmBit>();
        var clearedEvents = new List<ParsedAlarmBit>();
        parser.OnAlarmRaised += a => raisedEvents.Add(a);
        parser.OnAlarmCleared += a => clearedEvents.Add(a);

        // 首次扫描：位 5 置为 true
        var stopBits1 = new bool[101];
        stopBits1[5] = true;
        channel.SetPointValue(PalletizerRobotProfile.Status.AStopAlarms, stopBits1);

        await parser.ScanAlarmsAsync(CancellationToken.None);

        Assert.Single(raisedEvents);
        Assert.Equal(5, raisedEvents[0].BitIndex);
        Assert.Empty(clearedEvents);
        Assert.Single(alarmStore.RaisedAlarms);
        Assert.Equal(1, clock.CurrentVersion);

        // 第二次扫描：保持位 5（稳态高电平，不重复写入或触发）
        raisedEvents.Clear();
        await parser.ScanAlarmsAsync(CancellationToken.None);
        Assert.Empty(raisedEvents);
        Assert.Single(alarmStore.RaisedAlarms);

        // 第三次扫描：位 5 清零（下降沿触发清除）
        var stopBits2 = new bool[101];
        channel.SetPointValue(PalletizerRobotProfile.Status.AStopAlarms, stopBits2);
        await parser.ScanAlarmsAsync(CancellationToken.None);

        Assert.Single(clearedEvents);
        Assert.Equal(5, clearedEvents[0].BitIndex);
        Assert.False(parser.HasActiveStopAlarms("Upper"));
    }

    // =========================================================================
    // 2. Feature 16: PLC 模态弹窗全生命周期协调 (COORD-01 ~ 06)
    // =========================================================================

    [Fact]
    public async Task COORD_01_RisingEdge_TriggersDialogEventAndBroadcasts()
    {
        var channel = new M5MockDeviceWriteChannel();
        var alarmStore = new M5MockAlarmStore();
        var clock = new M5MockVersionClock();
        var options = Options.Create(new InspectionRuntimeOptions { PlcDeviceId = "PLC-01" });
        using var parser = new PalletizerAlarmParserService(channel, alarmStore, clock, options, NullLogger<PalletizerAlarmParserService>.Instance);
        var realtime = new M5MockRealtimeEventPublisher();
        using var coordinator = new PlcDialogCoordinator(channel, parser, realtime, clock, options, NullLogger<PlcDialogCoordinator>.Instance);

        // 模拟 A区弹窗上升沿
        await coordinator.EvaluateZoneDialogAsync("Upper", true, CancellationToken.None);

        var current = coordinator.GetCurrentDialog("Upper");
        Assert.NotNull(current);
        Assert.Equal("Upper", current.Area);
        Assert.True(current.IsRequested);
        Assert.Single(realtime.DialogNotifications);
        Assert.True(realtime.DialogNotifications[0].IsRequested);
        Assert.Equal("Upper", realtime.DialogNotifications[0].Area);
    }

    [Fact]
    public async Task COORD_02_SteadyHigh_SuppressesDuplicateBroadcast()
    {
        var channel = new M5MockDeviceWriteChannel();
        var alarmStore = new M5MockAlarmStore();
        var clock = new M5MockVersionClock();
        var options = Options.Create(new InspectionRuntimeOptions { PlcDeviceId = "PLC-01" });
        using var parser = new PalletizerAlarmParserService(channel, alarmStore, clock, options, NullLogger<PalletizerAlarmParserService>.Instance);
        var realtime = new M5MockRealtimeEventPublisher();
        using var coordinator = new PlcDialogCoordinator(channel, parser, realtime, clock, options, NullLogger<PlcDialogCoordinator>.Instance);

        // 连续两次高电平
        await coordinator.EvaluateZoneDialogAsync("Upper", true, CancellationToken.None);
        await coordinator.EvaluateZoneDialogAsync("Upper", true, CancellationToken.None);

        Assert.Single(realtime.DialogNotifications);
    }

    [Fact]
    public async Task COORD_03_FallingEdge_DismissesDialogAndBroadcasts()
    {
        var channel = new M5MockDeviceWriteChannel();
        var alarmStore = new M5MockAlarmStore();
        var clock = new M5MockVersionClock();
        var options = Options.Create(new InspectionRuntimeOptions { PlcDeviceId = "PLC-01" });
        using var parser = new PalletizerAlarmParserService(channel, alarmStore, clock, options, NullLogger<PalletizerAlarmParserService>.Instance);
        var realtime = new M5MockRealtimeEventPublisher();
        using var coordinator = new PlcDialogCoordinator(channel, parser, realtime, clock, options, NullLogger<PlcDialogCoordinator>.Instance);

        await coordinator.EvaluateZoneDialogAsync("Upper", true, CancellationToken.None);
        await coordinator.EvaluateZoneDialogAsync("Upper", false, CancellationToken.None);

        var current = coordinator.GetCurrentDialog("Upper");
        Assert.Null(current);
        Assert.Equal(2, realtime.DialogNotifications.Count);
        Assert.False(realtime.DialogNotifications[1].IsRequested);
    }

    [Fact]
    public void COORD_04_ConfirmPulse_AcquiresLockAndReleases()
    {
        var channel = new M5MockDeviceWriteChannel();
        var alarmStore = new M5MockAlarmStore();
        var clock = new M5MockVersionClock();
        var options = Options.Create(new InspectionRuntimeOptions { PlcDeviceId = "PLC-01" });
        using var parser = new PalletizerAlarmParserService(channel, alarmStore, clock, options, NullLogger<PalletizerAlarmParserService>.Instance);
        var realtime = new M5MockRealtimeEventPublisher();
        using var coordinator = new PlcDialogCoordinator(channel, parser, realtime, clock, options, NullLogger<PlcDialogCoordinator>.Instance);

        Assert.True(coordinator.TryBeginPulse("Upper"));
        // 在同一个锁周期内不可重入
        Assert.False(coordinator.TryBeginPulse("Upper"));

        coordinator.EndPulse("Upper");
    }

    [Fact]
    public void COORD_05_DebounceWindow_300ms_RejectsRapidClicks()
    {
        var channel = new M5MockDeviceWriteChannel();
        var alarmStore = new M5MockAlarmStore();
        var clock = new M5MockVersionClock();
        var options = Options.Create(new InspectionRuntimeOptions { PlcDeviceId = "PLC-01" });
        using var parser = new PalletizerAlarmParserService(channel, alarmStore, clock, options, NullLogger<PalletizerAlarmParserService>.Instance);
        var realtime = new M5MockRealtimeEventPublisher();
        var timeProvider = new ManualTimeProvider();
        using var coordinator = new PlcDialogCoordinator(channel, parser, realtime, clock, options, NullLogger<PlcDialogCoordinator>.Instance, timeProvider);

        Assert.True(coordinator.TryBeginPulse("Upper"));
        coordinator.EndPulse("Upper");

        // 立即尝试再次点击（100ms < 300ms）
        timeProvider.Advance(TimeSpan.FromMilliseconds(100));
        Assert.False(coordinator.TryBeginPulse("Upper"));

        // 超过 300ms（推进 250ms，总计 350ms）
        timeProvider.Advance(TimeSpan.FromMilliseconds(250));
        Assert.True(coordinator.TryBeginPulse("Upper"));
        coordinator.EndPulse("Upper");
    }

    [Fact]
    public async Task COORD_06_ZoneB_AreaNormalization()
    {
        var channel = new M5MockDeviceWriteChannel();
        var alarmStore = new M5MockAlarmStore();
        var clock = new M5MockVersionClock();
        var options = Options.Create(new InspectionRuntimeOptions { PlcDeviceId = "PLC-01" });
        using var parser = new PalletizerAlarmParserService(channel, alarmStore, clock, options, NullLogger<PalletizerAlarmParserService>.Instance);
        var realtime = new M5MockRealtimeEventPublisher();
        using var coordinator = new PlcDialogCoordinator(channel, parser, realtime, clock, options, NullLogger<PlcDialogCoordinator>.Instance);

        // 传递 "Robot2" / "ZoneB" / "B" 均应归一化为 "Lower"
        await coordinator.EvaluateZoneDialogAsync("ZoneB", true, CancellationToken.None);
        var current = coordinator.GetCurrentDialog("B");

        Assert.NotNull(current);
        Assert.Equal("Lower", current.Area);
        Assert.Contains("B区", current.DialogMessage);
    }

    // =========================================================================
    // 3. Feature 17: DeviceAcknowledgePlcDialogCommandExecutor (EXEC-01 ~ 05)
    // =========================================================================

    private static ProductionCommand CreateTestCommand(string payloadJson) =>
        ProductionCommand.Create(
            Guid.NewGuid(),
            CommandTypes.DeviceAcknowledgePlcDialog,
            payloadJson,
            "hash-1",
            "operator",
            "corr-1",
            "Operator confirm",
            null,
            Now);

    [Fact]
    public async Task EXEC_01_ConfirmCommand_SendsPulseToConfirmBtn()
    {
        var channel = new M5MockDeviceWriteChannel();
        var alarmStore = new M5MockAlarmStore();
        var clock = new M5MockVersionClock();
        var options = Options.Create(new InspectionRuntimeOptions { PlcDeviceId = "PLC-01" });
        using var parser = new PalletizerAlarmParserService(channel, alarmStore, clock, options, NullLogger<PalletizerAlarmParserService>.Instance);
        var realtime = new M5MockRealtimeEventPublisher();
        using var coordinator = new PlcDialogCoordinator(channel, parser, realtime, clock, options, NullLogger<PlcDialogCoordinator>.Instance);

        var executor = new DeviceAcknowledgePlcDialogCommandExecutor(channel, coordinator, options);

        var cmd = CreateTestCommand(JsonSerializer.Serialize(new DeviceAcknowledgePlcDialogIntent("Upper", true)));

        var result = await executor.ExecuteAsync(cmd, CancellationToken.None);
        Assert.Equal(ProductionCommandStatus.Completed, result.FinalState);

        // 校验脉冲前沿与后沿写入日志
        var writes = channel.WriteLog.Where(w => w.Key == PalletizerRobotProfile.Status.AConfirmBtn.Key).ToList();
        Assert.Equal(2, writes.Count);
        Assert.True((bool)writes[0].Value!); // 高电平
        Assert.False((bool)writes[1].Value!); // 低电平复位
    }

    [Fact]
    public async Task EXEC_02_CancelCommand_SendsPulseToCancelBtn()
    {
        var channel = new M5MockDeviceWriteChannel();
        var alarmStore = new M5MockAlarmStore();
        var clock = new M5MockVersionClock();
        var options = Options.Create(new InspectionRuntimeOptions { PlcDeviceId = "PLC-01" });
        using var parser = new PalletizerAlarmParserService(channel, alarmStore, clock, options, NullLogger<PalletizerAlarmParserService>.Instance);
        var realtime = new M5MockRealtimeEventPublisher();
        using var coordinator = new PlcDialogCoordinator(channel, parser, realtime, clock, options, NullLogger<PlcDialogCoordinator>.Instance);

        var executor = new DeviceAcknowledgePlcDialogCommandExecutor(channel, coordinator, options);

        var cmd = CreateTestCommand(JsonSerializer.Serialize(new DeviceAcknowledgePlcDialogIntent("Upper", false)));

        var result = await executor.ExecuteAsync(cmd, CancellationToken.None);
        Assert.Equal(ProductionCommandStatus.Completed, result.FinalState);

        var writes = channel.WriteLog.Where(w => w.Key == PalletizerRobotProfile.Status.ACancelBtn.Key).ToList();
        Assert.Equal(2, writes.Count);
        Assert.True((bool)writes[0].Value!);
        Assert.False((bool)writes[1].Value!);
    }

    [Fact]
    public async Task EXEC_03_ZoneB_RoutesToBButtons()
    {
        var channel = new M5MockDeviceWriteChannel();
        var alarmStore = new M5MockAlarmStore();
        var clock = new M5MockVersionClock();
        var options = Options.Create(new InspectionRuntimeOptions { PlcDeviceId = "PLC-01" });
        using var parser = new PalletizerAlarmParserService(channel, alarmStore, clock, options, NullLogger<PalletizerAlarmParserService>.Instance);
        var realtime = new M5MockRealtimeEventPublisher();
        using var coordinator = new PlcDialogCoordinator(channel, parser, realtime, clock, options, NullLogger<PlcDialogCoordinator>.Instance);

        var executor = new DeviceAcknowledgePlcDialogCommandExecutor(channel, coordinator, options);

        var cmd = CreateTestCommand(JsonSerializer.Serialize(new DeviceAcknowledgePlcDialogIntent("Lower", true)));

        var result = await executor.ExecuteAsync(cmd, CancellationToken.None);
        Assert.Equal(ProductionCommandStatus.Completed, result.FinalState);

        var writes = channel.WriteLog.Where(w => w.Key == PalletizerRobotProfile.Status.BConfirmBtn.Key).ToList();
        Assert.Equal(2, writes.Count);
        Assert.True((bool)writes[0].Value!);
        Assert.False((bool)writes[1].Value!);
    }

    [Fact]
    public async Task EXEC_04_InvalidArea_ReturnsControlledFailure()
    {
        var channel = new M5MockDeviceWriteChannel();
        var alarmStore = new M5MockAlarmStore();
        var clock = new M5MockVersionClock();
        var options = Options.Create(new InspectionRuntimeOptions { PlcDeviceId = "PLC-01" });
        using var parser = new PalletizerAlarmParserService(channel, alarmStore, clock, options, NullLogger<PalletizerAlarmParserService>.Instance);
        var realtime = new M5MockRealtimeEventPublisher();
        using var coordinator = new PlcDialogCoordinator(channel, parser, realtime, clock, options, NullLogger<PlcDialogCoordinator>.Instance);

        var executor = new DeviceAcknowledgePlcDialogCommandExecutor(channel, coordinator, options);

        var cmd = CreateTestCommand(JsonSerializer.Serialize(new DeviceAcknowledgePlcDialogIntent("InvalidZone999", true)));

        var result = await executor.ExecuteAsync(cmd, CancellationToken.None);
        Assert.Equal(ProductionCommandStatus.Failed, result.FinalState);
        Assert.Equal("InvalidArea", result.FailureCode);
    }

    [Fact]
    public async Task EXEC_05_DebounceRejection_ReturnsControlledFailure()
    {
        var channel = new M5MockDeviceWriteChannel();
        var alarmStore = new M5MockAlarmStore();
        var clock = new M5MockVersionClock();
        var options = Options.Create(new InspectionRuntimeOptions { PlcDeviceId = "PLC-01" });
        using var parser = new PalletizerAlarmParserService(channel, alarmStore, clock, options, NullLogger<PalletizerAlarmParserService>.Instance);
        var realtime = new M5MockRealtimeEventPublisher();
        var timeProvider = new ManualTimeProvider();
        using var coordinator = new PlcDialogCoordinator(channel, parser, realtime, clock, options, NullLogger<PlcDialogCoordinator>.Instance, timeProvider);

        var executor = new DeviceAcknowledgePlcDialogCommandExecutor(channel, coordinator, options);

        // 人工先抢占锁
        Assert.True(coordinator.TryBeginPulse("Upper"));

        var cmd = CreateTestCommand(JsonSerializer.Serialize(new DeviceAcknowledgePlcDialogIntent("Upper", true)));

        var result = await executor.ExecuteAsync(cmd, CancellationToken.None);
        Assert.Equal(ProductionCommandStatus.Failed, result.FinalState);
        Assert.Equal("DuplicateClickDebounced", result.FailureCode);
    }

    // =========================================================================
    // Mock 辅助设施
    // =========================================================================

    private sealed class M5MockDeviceWriteChannel : IDeviceWriteChannel
    {
        private readonly ConcurrentDictionary<DevicePointKey, object?> _storage = new();
        public List<(DevicePointKey Key, object? Value, DateTimeOffset Time)> WriteLog { get; } = [];

        public void SetPointValue<T>(DevicePoint<T> point, T value)
        {
            _storage[point.Key] = value;
        }

        public ValueTask<DeviceWriteResult> WritePointAsync<T>(
            string deviceId,
            DevicePoint<T> point,
            T value,
            Guid commandId,
            CancellationToken cancellationToken = default)
        {
            _storage[point.Key] = value;
            WriteLog.Add((point.Key, value, DateTimeOffset.UtcNow));
            return ValueTask.FromResult(new DeviceWriteResult(DeviceTransportStatus.ProtocolSucceeded, "OK", DateTimeOffset.UtcNow));
        }

        public ValueTask<DeviceValue<T>> ReadPointAsync<T>(
            string deviceId,
            DevicePoint<T> point,
            CancellationToken cancellationToken = default)
        {
            if (_storage.TryGetValue(point.Key, out var val))
            {
                return ValueTask.FromResult(new DeviceValue<T>((T)val!, DeviceQuality.Good, DeviceFreshness.Fresh, null, DateTimeOffset.UtcNow, 1, 1, null));
            }
            return ValueTask.FromResult(new DeviceValue<T>(default!, DeviceQuality.Bad, DeviceFreshness.Stale, null, DateTimeOffset.UtcNow, 1, 1, null));
        }

        public ValueTask<DeviceWriteResult> ResetAllJogBitsAsync(string robotId, Guid commandId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new DeviceWriteResult(DeviceTransportStatus.ProtocolSucceeded, "OK", DateTimeOffset.UtcNow));

        public ValueTask<bool> IsEmergencyStopActiveAsync(string robotId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(false);

        public ValueTask<(decimal X, decimal Y, decimal Z, decimal R)> GetCurrentPositionAsync(string robotId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult((1000m, 500m, 850m, 0m));

        public ValueTask SetCurrentPositionAsync(string robotId, decimal x, decimal y, decimal z, decimal r, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        public ValueTask<DeviceWriteResult> SetSuctionAsync(string robotId, int suctionCups, string action, Guid commandId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new DeviceWriteResult(DeviceTransportStatus.ProtocolSucceeded, "OK", DateTimeOffset.UtcNow));

        public ValueTask<DeviceWriteResult> MoveToPositionAsync(string robotId, decimal x, decimal y, decimal z, decimal r, decimal speed, Guid commandId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new DeviceWriteResult(DeviceTransportStatus.ProtocolSucceeded, "OK", DateTimeOffset.UtcNow));

        public ValueTask<DeviceWriteResult> HomeAsync(string robotId, decimal safeHeightZ, Guid commandId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new DeviceWriteResult(DeviceTransportStatus.ProtocolSucceeded, "OK", DateTimeOffset.UtcNow));

        public ValueTask<DeviceWriteResult> ParkAsync(string robotId, decimal safeHeightZ, Guid commandId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new DeviceWriteResult(DeviceTransportStatus.ProtocolSucceeded, "OK", DateTimeOffset.UtcNow));
    }

    private sealed class M5MockAlarmStore : IAlarmStore
    {
        public List<AlarmRecord> RaisedAlarms { get; } = [];

        public ValueTask RaiseAsync(AlarmRecord alarm, RuntimeEventCursor cursor, CancellationToken cancellationToken)
        {
            RaisedAlarms.Add(alarm);
            return ValueTask.CompletedTask;
        }

        public ValueTask<AlarmRecord?> FindAsync(string alarmId, CancellationToken cancellationToken) =>
            ValueTask.FromResult(RaisedAlarms.FirstOrDefault(a => a.AlarmId == alarmId));

        public ValueTask<IReadOnlyList<AlarmRecord>> ListActiveAsync(int limit, CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlyList<AlarmRecord>>(RaisedAlarms);

        public ValueTask UpdateAsync(AlarmRecord alarm, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken) =>
            ValueTask.CompletedTask;
    }

    private sealed class M5MockRealtimeEventPublisher : IRealtimeEventPublisher
    {
        public List<PlcDialogNotification> DialogNotifications { get; } = [];

        public ValueTask PublishCommandChangedAsync(CommandStateNotification notification, CancellationToken cancellationToken) =>
            ValueTask.CompletedTask;

        public ValueTask PublishAsync(RealtimeNotification notification, CancellationToken cancellationToken)
        {
            if (notification is PlcDialogNotification dialog)
            {
                DialogNotifications.Add(dialog);
            }
            return ValueTask.CompletedTask;
        }
    }

    private sealed class M5MockVersionClock : IRuntimeVersionClock
    {
        private long _version;
        public string ServerEpoch => "epoch-1";
        public long SnapshotVersion => _version;
        public long LastStreamSequence => _version;
        public long CurrentVersion => _version;

        public (long SnapshotVersion, long StreamSequence) Advance()
        {
            var next = Interlocked.Increment(ref _version);
            return (next, next);
        }
    }

    private sealed class ManualTimeProvider : TimeProvider
    {
        private DateTimeOffset _utcNow = new(2026, 10, 20, 12, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => _utcNow;

        public void Advance(TimeSpan delta)
        {
            _utcNow += delta;
        }
    }
}
