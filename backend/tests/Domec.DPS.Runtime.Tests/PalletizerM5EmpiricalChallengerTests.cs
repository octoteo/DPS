#pragma warning disable CA1822 // Mark members as static
#pragma warning disable CA1305 // Specify IFormatProvider

using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.RegularExpressions;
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
/// Milestone 5 实证对抗性挑战测试套件 (Empirical Challenger Test Suite for Milestone 5)。
/// 覆盖要求：
/// 1. 400 点位（0..100位）报警字典纯正简体中文与零英文泄露实证（无 UNKNOWN, ERROR, EXCEPTION, FAIL, ALARM_BIT_）；
/// 2. 报警解析器边缘检测、全零/全满100点高并发、下降沿自动清除与差分实测；
/// 3. 模态弹窗协调器与执行器 300ms 防抖时序与异常/取消场景下 500ms 脉冲 finally 低电平保底实测。
/// </summary>
public sealed class PalletizerM5EmpiricalChallengerTests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 20, 12, 0, 0, TimeSpan.Zero);

    // =========================================================================
    // 维度 1: 400 点位字典完备性与零技术泄漏实测 (Completeness & Zero English Leak)
    // =========================================================================

    [Fact]
    public void M5_Challenger_D1_AlarmDictionary_400Points_PureSimplifiedChinese_ZeroEnglishLeak()
    {
        // 验证 A/B 双区 停机报警与警告报警 0..100 点位（共 404 点位）
        var chineseRegex = new Regex(@"[\u4e00-\u9fa5]", RegexOptions.Compiled);
        var forbiddenWords = new[]
        {
            "UNKNOWN",
            "ERROR",
            "EXCEPTION",
            "FAIL",
            "ALARM_BIT_",
            "NULL",
            "UNDEFINED"
        };

        var areas = new[] { "Upper", "Lower", "ZoneA", "ZoneB", "A", "B", "Robot1", "Robot2" };

        foreach (var area in areas)
        {
            for (int bitIndex = 0; bitIndex <= 100; bitIndex++)
            {
                var stopDesc = PalletizerAlarmDictionary.GetStopAlarmDescription(area, bitIndex);
                var warnDesc = PalletizerAlarmDictionary.GetWarningAlarmDescription(area, bitIndex);

                // 1. 非空与非空白断言
                Assert.False(string.IsNullOrWhiteSpace(stopDesc), $"Area '{area}' Stop bit {bitIndex} should not be empty.");
                Assert.False(string.IsNullOrWhiteSpace(warnDesc), $"Area '{area}' Warn bit {bitIndex} should not be empty.");

                // 2. 纯正简体中文断言（必须匹配中文汉字字符）
                Assert.Matches(chineseRegex, stopDesc);
                Assert.Matches(chineseRegex, warnDesc);

                // 3. 严格零英文泄漏断言 (严格排查 UNKNOWN, ERROR, EXCEPTION, FAIL, ALARM_BIT_)
                foreach (var forbidden in forbiddenWords)
                {
                    Assert.DoesNotContain(forbidden, stopDesc, StringComparison.OrdinalIgnoreCase);
                    Assert.DoesNotContain(forbidden, warnDesc, StringComparison.OrdinalIgnoreCase);
                }
            }
        }
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(101)]
    [InlineData(9999)]
    public void M5_Challenger_D1_AlarmDictionary_OutOrRangeIndices_FallbackSafely(int outOfRangeIndex)
    {
        // 越界点位安全回退验证，绝不抛出异常，且仍必须为纯中文无英文泄漏
        var stopDesc = PalletizerAlarmDictionary.GetStopAlarmDescription("Upper", outOfRangeIndex);
        var warnDesc = PalletizerAlarmDictionary.GetWarningAlarmDescription("Lower", outOfRangeIndex);

        Assert.False(string.IsNullOrWhiteSpace(stopDesc));
        Assert.False(string.IsNullOrWhiteSpace(warnDesc));
        Assert.Contains("A区", stopDesc);
        Assert.Contains("B区", warnDesc);
        Assert.Contains("停机报警", stopDesc);
        Assert.Contains("警告预警", warnDesc);
        Assert.DoesNotContain("UNKNOWN", stopDesc, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("ERROR", warnDesc, StringComparison.OrdinalIgnoreCase);
    }

    // =========================================================================
    // 维度 2: 报警解析器边缘检测、全零/100点并发与下降沿清除实测
    // =========================================================================

    [Fact]
    public void M5_Challenger_D2_AlarmParser_CleanState_YieldsZeroAlarms()
    {
        var channel = new ChallengerMockDeviceWriteChannel();
        var alarmStore = new ChallengerMockAlarmStore();
        var clock = new ChallengerMockVersionClock();
        var options = Options.Create(new InspectionRuntimeOptions { PlcDeviceId = "PLC-01" });
        using var parser = new PalletizerAlarmParserService(channel, alarmStore, clock, options, NullLogger<PalletizerAlarmParserService>.Instance);

        var allFalse = new bool[101];
        var stopAlarms = parser.ParseStopAlarms("Upper", allFalse);
        var warnAlarms = parser.ParseWarningAlarms("Upper", allFalse);

        Assert.Empty(stopAlarms);
        Assert.Empty(warnAlarms);
        Assert.False(parser.HasActiveStopAlarms("Upper"));
        Assert.False(parser.HasActiveStopAlarms("Lower"));
    }

    [Fact]
    public void M5_Challenger_D2_AlarmParser_Simultaneous100AlarmsActive_NoOomOrIndexOutOfRange()
    {
        var channel = new ChallengerMockDeviceWriteChannel();
        var alarmStore = new ChallengerMockAlarmStore();
        var clock = new ChallengerMockVersionClock();
        var options = Options.Create(new InspectionRuntimeOptions { PlcDeviceId = "PLC-01" });
        using var parser = new PalletizerAlarmParserService(channel, alarmStore, clock, options, NullLogger<PalletizerAlarmParserService>.Instance);

        // 101 个点位全部为 true（满负荷极端工况）
        var allTrue = new bool[101];
        Array.Fill(allTrue, true);

        var stopAlarmsA = parser.ParseStopAlarms("Upper", allTrue);
        var warnAlarmsA = parser.ParseWarningAlarms("Upper", allTrue);
        var stopAlarmsB = parser.ParseStopAlarms("Lower", allTrue);
        var warnAlarmsB = parser.ParseWarningAlarms("Lower", allTrue);

        Assert.Equal(101, stopAlarmsA.Count);
        Assert.Equal(101, warnAlarmsA.Count);
        Assert.Equal(101, stopAlarmsB.Count);
        Assert.Equal(101, warnAlarmsB.Count);

        // 验证每个点位解析结果格式规范
        for (int i = 0; i <= 100; i++)
        {
            Assert.Equal(i, stopAlarmsA[i].BitIndex);
            Assert.Equal($"STOP-A-{i:D2}", stopAlarmsA[i].Code);
            Assert.Equal("Critical", stopAlarmsA[i].Severity);

            Assert.Equal(i, stopAlarmsB[i].BitIndex);
            Assert.Equal($"STOP-B-{i:D2}", stopAlarmsB[i].Code);
            Assert.Equal("Critical", stopAlarmsB[i].Severity);
        }
    }

    [Fact]
    public async Task M5_Challenger_D2_AlarmParser_FallingEdge_ClearsAlarmsAndTriggersEvents()
    {
        var channel = new ChallengerMockDeviceWriteChannel();
        var alarmStore = new ChallengerMockAlarmStore();
        var clock = new ChallengerMockVersionClock();
        var options = Options.Create(new InspectionRuntimeOptions { PlcDeviceId = "PLC-01" });
        using var parser = new PalletizerAlarmParserService(channel, alarmStore, clock, options, NullLogger<PalletizerAlarmParserService>.Instance);

        var raised = new List<ParsedAlarmBit>();
        var cleared = new List<ParsedAlarmBit>();
        parser.OnAlarmRaised += a => raised.Add(a);
        parser.OnAlarmCleared += a => cleared.Add(a);

        // 阶段 1: 置位第 10、20、30 位停机报警
        var stopBits1 = new bool[101];
        stopBits1[10] = true;
        stopBits1[20] = true;
        stopBits1[30] = true;
        channel.SetPointValue(PalletizerRobotProfile.Status.AStopAlarms, stopBits1);

        await parser.ScanAlarmsAsync(CancellationToken.None);

        Assert.Equal(3, raised.Count);
        Assert.Empty(cleared);
        Assert.True(parser.HasActiveStopAlarms("Upper"));
        Assert.Equal(3, parser.GetActiveAlarms("Upper").Count);

        // 阶段 2: 消除第 20 位（下降沿）
        raised.Clear();
        var stopBits2 = new bool[101];
        stopBits2[10] = true;
        stopBits2[30] = true;
        channel.SetPointValue(PalletizerRobotProfile.Status.AStopAlarms, stopBits2);

        await parser.ScanAlarmsAsync(CancellationToken.None);

        Assert.Empty(raised);
        Assert.Single(cleared);
        Assert.Equal(20, cleared[0].BitIndex);
        Assert.Equal("STOP-A-20", cleared[0].Code);
        Assert.Equal(2, parser.GetActiveAlarms("Upper").Count);
        Assert.True(parser.HasActiveStopAlarms("Upper"));

        // 阶段 3: 消除剩余第 10 与 30 位
        cleared.Clear();
        var stopBits3 = new bool[101];
        channel.SetPointValue(PalletizerRobotProfile.Status.AStopAlarms, stopBits3);

        await parser.ScanAlarmsAsync(CancellationToken.None);

        Assert.Equal(2, cleared.Count);
        Assert.Empty(parser.GetActiveAlarms("Upper"));
        Assert.False(parser.HasActiveStopAlarms("Upper"));
    }

    [Fact]
    public async Task M5_Challenger_D2_AlarmParser_CyclicStress_NoMemoryLeakOrStateCorruption()
    {
        var channel = new ChallengerMockDeviceWriteChannel();
        var alarmStore = new ChallengerMockAlarmStore();
        var clock = new ChallengerMockVersionClock();
        var options = Options.Create(new InspectionRuntimeOptions { PlcDeviceId = "PLC-01" });
        using var parser = new PalletizerAlarmParserService(channel, alarmStore, clock, options, NullLogger<PalletizerAlarmParserService>.Instance);

        int raisedCount = 0;
        int clearedCount = 0;
        parser.OnAlarmRaised += _ => Interlocked.Increment(ref raisedCount);
        parser.OnAlarmCleared += _ => Interlocked.Increment(ref clearedCount);

        // 循环 10 次反复置高与清零所有 101 个点位
        var fullBits = new bool[101];
        Array.Fill(fullBits, true);
        var emptyBits = new bool[101];

        for (int cycle = 0; cycle < 10; cycle++)
        {
            channel.SetPointValue(PalletizerRobotProfile.Status.AStopAlarms, fullBits);
            await parser.ScanAlarmsAsync(CancellationToken.None);
            Assert.True(parser.HasActiveStopAlarms("Upper"));
            Assert.Equal(101, parser.GetActiveAlarms("Upper").Count);

            channel.SetPointValue(PalletizerRobotProfile.Status.AStopAlarms, emptyBits);
            await parser.ScanAlarmsAsync(CancellationToken.None);
            Assert.False(parser.HasActiveStopAlarms("Upper"));
            Assert.Empty(parser.GetActiveAlarms("Upper"));
        }

        Assert.Equal(101 * 10, raisedCount);
        Assert.Equal(101 * 10, clearedCount);
    }

    [Fact]
    public void M5_Challenger_D2_AlarmParser_DualZoneIsolation_AlarmsDoNotCrossInterfere()
    {
        var channel = new ChallengerMockDeviceWriteChannel();
        var alarmStore = new ChallengerMockAlarmStore();
        var clock = new ChallengerMockVersionClock();
        var options = Options.Create(new InspectionRuntimeOptions { PlcDeviceId = "PLC-01" });
        using var parser = new PalletizerAlarmParserService(channel, alarmStore, clock, options, NullLogger<PalletizerAlarmParserService>.Instance);

        // A 区产生报警，B 区保持干净
        var bits = new bool[101];
        bits[5] = true;

        var stopA = parser.ParseStopAlarms("Upper", bits);
        var stopB = parser.ParseStopAlarms("Lower", new bool[101]);

        Assert.Single(stopA);
        Assert.Equal("STOP-A-05", stopA[0].Code);
        Assert.Equal("Upper", stopA[0].Area);

        Assert.Empty(stopB);
    }

    // =========================================================================
    // 维度 3: 模态弹窗协调器与执行器 300ms 防抖与 Fail-Safe 复位实测
    // =========================================================================

    [Fact]
    public void M5_Challenger_D3_DialogCoordinator_300msDebounce_FirstSucceeds_SecondFails_After350msSucceeds()
    {
        var channel = new ChallengerMockDeviceWriteChannel();
        var alarmStore = new ChallengerMockAlarmStore();
        var clock = new ChallengerMockVersionClock();
        var options = Options.Create(new InspectionRuntimeOptions { PlcDeviceId = "PLC-01" });
        using var parser = new PalletizerAlarmParserService(channel, alarmStore, clock, options, NullLogger<PalletizerAlarmParserService>.Instance);
        var realtime = new ChallengerMockRealtimePublisher();
        var timeProvider = new ChallengerManualTimeProvider();
        using var coordinator = new PlcDialogCoordinator(channel, parser, realtime, clock, options, NullLogger<PlcDialogCoordinator>.Instance, timeProvider);

        // 1. 首次调用：成功
        Assert.True(coordinator.TryBeginPulse("Upper"));
        coordinator.EndPulse("Upper");

        // 2. 100ms 快速重试：严格被防抖拦截
        timeProvider.Advance(TimeSpan.FromMilliseconds(100));
        Assert.False(coordinator.TryBeginPulse("Upper"));

        // 3. 250ms 时再次尝试（距离首次 250ms < 300ms）：依然被拦截
        timeProvider.Advance(TimeSpan.FromMilliseconds(150));
        Assert.False(coordinator.TryBeginPulse("Upper"));

        // 4. 推进至 350ms（超过 300ms）：成功放行
        timeProvider.Advance(TimeSpan.FromMilliseconds(100));
        Assert.True(coordinator.TryBeginPulse("Upper"));
        coordinator.EndPulse("Upper");
    }

    [Fact]
    public async Task M5_Challenger_D3_CommandExecutor_DebounceRejection_ReturnsDuplicateClickDebounced()
    {
        var channel = new ChallengerMockDeviceWriteChannel();
        var alarmStore = new ChallengerMockAlarmStore();
        var clock = new ChallengerMockVersionClock();
        var options = Options.Create(new InspectionRuntimeOptions { PlcDeviceId = "PLC-01" });
        using var parser = new PalletizerAlarmParserService(channel, alarmStore, clock, options, NullLogger<PalletizerAlarmParserService>.Instance);
        var realtime = new ChallengerMockRealtimePublisher();
        var timeProvider = new ChallengerManualTimeProvider();
        using var coordinator = new PlcDialogCoordinator(channel, parser, realtime, clock, options, NullLogger<PlcDialogCoordinator>.Instance, timeProvider);

        var executor = new DeviceAcknowledgePlcDialogCommandExecutor(channel, coordinator, options);

        // 模拟 PLC 收到脉冲后立即撤销 Dialog 请求，使执行器快速完成
        channel.OnWritePoint = (key, val) =>
        {
            if (key == PalletizerRobotProfile.Status.AConfirmBtn.Key && (bool)val! == true)
            {
                channel.SetPointValue(PalletizerRobotProfile.Status.ADialog, false);
            }
        };

        var cmd1 = CreateTestCommand(JsonSerializer.Serialize(new DeviceAcknowledgePlcDialogIntent("Upper", true)));
        var res1 = await executor.ExecuteAsync(cmd1, CancellationToken.None);
        Assert.Equal(ProductionCommandStatus.Completed, res1.FinalState);

        // 100ms 快速重试下发命令
        timeProvider.Advance(TimeSpan.FromMilliseconds(100));
        var cmd2 = CreateTestCommand(JsonSerializer.Serialize(new DeviceAcknowledgePlcDialogIntent("Upper", true)));
        var res2 = await executor.ExecuteAsync(cmd2, CancellationToken.None);

        // 实证验证：必须以 DuplicateClickDebounced 受控失败，严禁重复下发高电平
        Assert.Equal(ProductionCommandStatus.Failed, res2.FinalState);
        Assert.Equal("DuplicateClickDebounced", res2.FailureCode);

        // 推进 250ms（累计 350ms > 300ms）后下发第三次命令：成功
        timeProvider.Advance(TimeSpan.FromMilliseconds(250));
        var cmd3 = CreateTestCommand(JsonSerializer.Serialize(new DeviceAcknowledgePlcDialogIntent("Upper", true)));
        var res3 = await executor.ExecuteAsync(cmd3, CancellationToken.None);
        Assert.Equal(ProductionCommandStatus.Completed, res3.FinalState);
    }

    [Fact]
    public async Task M5_Challenger_D3_CommandExecutor_FailSafeReset_CancelledDuringPulse_GuaranteesLowLevel()
    {
        var channel = new ChallengerMockDeviceWriteChannel();
        var alarmStore = new ChallengerMockAlarmStore();
        var clock = new ChallengerMockVersionClock();
        var options = Options.Create(new InspectionRuntimeOptions { PlcDeviceId = "PLC-01" });
        using var parser = new PalletizerAlarmParserService(channel, alarmStore, clock, options, NullLogger<PalletizerAlarmParserService>.Instance);
        var realtime = new ChallengerMockRealtimePublisher();
        var timeProvider = new ChallengerManualTimeProvider();
        using var coordinator = new PlcDialogCoordinator(channel, parser, realtime, clock, options, NullLogger<PlcDialogCoordinator>.Instance, timeProvider);

        var executor = new DeviceAcknowledgePlcDialogCommandExecutor(channel, coordinator, options);

        using var cts = new CancellationTokenSource();

        // 模拟执行到置高电平后立即触发外部 Cancel
        channel.OnWritePoint = (key, val) =>
        {
            if (key == PalletizerRobotProfile.Status.AConfirmBtn.Key && (bool)val! == true)
            {
                cts.Cancel(); // 在高电平建立后立刻取消
            }
        };

        var cmd = CreateTestCommand(JsonSerializer.Serialize(new DeviceAcknowledgePlcDialogIntent("Upper", true)));

        try
        {
            await executor.ExecuteAsync(cmd, cts.Token);
        }
        catch (OperationCanceledException)
        {
            // 预期捕获取消异常
        }

        // 实证验证：
        // 1. 无论外部何时 Cancellation，finally 必须执行低电平复位，杜绝按钮悬空在高电平！
        var finalValue = channel.GetLatest(PalletizerRobotProfile.Status.AConfirmBtn);
        Assert.False(finalValue, "Fail-safe: AConfirmBtn must be reset to false in finally block even when cancelled!");

        // 2. 检查写入序列中最后一次写入的值严格为 false
        var lastWrite = channel.WriteLog.Last(w => w.Key == PalletizerRobotProfile.Status.AConfirmBtn.Key);
        Assert.False((bool)lastWrite.Value!, "Last write to AConfirmBtn must be false.");

        // 3. 验证协调器锁已释放，下一个请求不会永久死锁
        timeProvider.Advance(TimeSpan.FromMilliseconds(350));
        Assert.True(coordinator.TryBeginPulse("Upper"), "Coordinator lock must be released after cancellation.");
        coordinator.EndPulse("Upper");
    }

    [Fact]
    public async Task M5_Challenger_D3_CommandExecutor_FailSafeReset_ChannelThrowsDuringDelay_GuaranteesLowLevel()
    {
        var channel = new ChallengerMockDeviceWriteChannel();
        var alarmStore = new ChallengerMockAlarmStore();
        var clock = new ChallengerMockVersionClock();
        var options = Options.Create(new InspectionRuntimeOptions { PlcDeviceId = "PLC-01" });
        using var parser = new PalletizerAlarmParserService(channel, alarmStore, clock, options, NullLogger<PalletizerAlarmParserService>.Instance);
        var realtime = new ChallengerMockRealtimePublisher();
        var timeProvider = new ChallengerManualTimeProvider();
        using var coordinator = new PlcDialogCoordinator(channel, parser, realtime, clock, options, NullLogger<PlcDialogCoordinator>.Instance, timeProvider);

        var executor = new DeviceAcknowledgePlcDialogCommandExecutor(channel, coordinator, options);

        // 模拟高电平建立后，后续读取点位发生通信异常
        bool highWritten = false;
        channel.OnWritePoint = (key, val) =>
        {
            if (key == PalletizerRobotProfile.Status.BCancelBtn.Key && (bool)val! == true)
            {
                highWritten = true;
            }
        };
        channel.SimulateReadException = true;

        var cmd = CreateTestCommand(JsonSerializer.Serialize(new DeviceAcknowledgePlcDialogIntent("Lower", false)));

        try
        {
            await executor.ExecuteAsync(cmd, CancellationToken.None);
        }
        catch (InvalidOperationException)
        {
            // 预期异常
        }

        // 实证验证：
        // 即使中间抛出异常，BCancelBtn 最终值必须安全回落到 false
        Assert.True(highWritten, "High level must have been written first.");
        var finalValue = channel.GetLatest(PalletizerRobotProfile.Status.BCancelBtn);
        Assert.False(finalValue, "Fail-safe: BCancelBtn must be reset to false even when exception occurs.");

        var lastWrite = channel.WriteLog.Last(w => w.Key == PalletizerRobotProfile.Status.BCancelBtn.Key);
        Assert.False((bool)lastWrite.Value!, "Last write to BCancelBtn must be false.");
    }

    // =========================================================================
    // 辅助设施
    // =========================================================================

    private static ProductionCommand CreateTestCommand(string payloadJson) =>
        ProductionCommand.Create(
            Guid.NewGuid(),
            CommandTypes.DeviceAcknowledgePlcDialog,
            payloadJson,
            "hash-m5-challenge",
            "operator",
            "corr-m5-challenge",
            "Challenger empirical test",
            null,
            Now);

    private sealed class ChallengerMockDeviceWriteChannel : IDeviceWriteChannel
    {
        private readonly ConcurrentDictionary<DevicePointKey, object?> _storage = new();
        public List<(DevicePointKey Key, object? Value, DateTimeOffset Time)> WriteLog { get; } = [];
        public Action<DevicePointKey, object?>? OnWritePoint { get; set; }
        public bool SimulateReadException { get; set; }

        public void SetPointValue<T>(DevicePoint<T> point, T value)
        {
            _storage[point.Key] = value;
        }

        public T? GetLatest<T>(DevicePoint<T> point) =>
            _storage.TryGetValue(point.Key, out var val) ? (T)val! : default;

        public ValueTask<DeviceWriteResult> WritePointAsync<T>(
            string deviceId,
            DevicePoint<T> point,
            T value,
            Guid commandId,
            CancellationToken cancellationToken = default)
        {
            _storage[point.Key] = value;
            WriteLog.Add((point.Key, value, DateTimeOffset.UtcNow));
            OnWritePoint?.Invoke(point.Key, value);
            return ValueTask.FromResult(new DeviceWriteResult(DeviceTransportStatus.ProtocolSucceeded, "OK", DateTimeOffset.UtcNow));
        }

        public ValueTask<DeviceValue<T>> ReadPointAsync<T>(
            string deviceId,
            DevicePoint<T> point,
            CancellationToken cancellationToken = default)
        {
            if (SimulateReadException)
            {
                throw new InvalidOperationException("Simulated IO communication failure during pulse.");
            }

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

    private sealed class ChallengerMockAlarmStore : IAlarmStore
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

    private sealed class ChallengerMockRealtimePublisher : IRealtimeEventPublisher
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

    private sealed class ChallengerMockVersionClock : IRuntimeVersionClock
    {
        private long _version;
        public string ServerEpoch => "epoch-m5-challenge";
        public long SnapshotVersion => _version;
        public long LastStreamSequence => _version;
        public long CurrentVersion => _version;

        public (long SnapshotVersion, long StreamSequence) Advance()
        {
            var next = Interlocked.Increment(ref _version);
            return (next, next);
        }
    }

    private sealed class ChallengerManualTimeProvider : TimeProvider
    {
        private DateTimeOffset _utcNow = new(2026, 10, 20, 12, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => _utcNow;

        public void Advance(TimeSpan delta)
        {
            _utcNow += delta;
        }
    }
}
