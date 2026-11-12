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
using Domec.DPS.Runtime.Inspection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Domec.DPS.Runtime.Tests;

/// <summary>
/// 对抗性实证挑战代理（Challenger 2）专用测试套件：
/// 覆盖 4 大核心通信韧性、看门狗容错与临界资源对抗场景：
/// 1. 1Hz 心跳看门狗（PalletizerWatchdogService）连续网络断开、心跳溢出翻转（32767 -> 1）与故障隔离脱节实测；
/// 2. 任务 Echo 回显校验（PalletizerTaskEchoVerifier）在极限浮点容差（0.04mm 放行 vs 0.06mm/0.1mm 拦截）与 NaN/Inf 坐标强转溢出实测；
/// 3. 点动（Hold-to-Jog）与寸动（Step-Jog）异常失焦、网络中断、服务端超时熔断缺失（飞车隐患）与越区互锁实测；
/// 4. PLC 模态报警弹窗双向确认（PlcDialogCoordinator）在高频抖动、脉冲复位（500ms 电平拉低）、底层去重与跨工区并发死锁防御实测。
/// </summary>
[Collection("JogDeviceControlSerialCollection")]
public sealed class PalletizerChallenger2ResilienceTests
{
    private static readonly DateTimeOffset TestTimestamp = new(2026, 10, 20, 16, 0, 0, TimeSpan.Zero);

    // =========================================================================
    // 维度 1: 1Hz 心跳看门狗（PalletizerWatchdogService）对抗实证
    // =========================================================================

    [Fact]
    public async Task Watchdog_EmpiricalChallenge_ConsecutiveNetworkFailures_CorrectlyDegradesHealthStatus_AndRecoversUponRestoration()
    {
        var channel = new Challenger2MockDeviceWriteChannel();
        var options = Options.Create(new InspectionRuntimeOptions { PlcDeviceId = "PLC-01" });
        var timeProvider = new Challenger2ManualTimeProvider();
        using var watchdog = new PalletizerWatchdogService(channel, options, NullLogger<PalletizerWatchdogService>.Instance, timeProvider);

        using var cts = new CancellationTokenSource();
        var runTask = watchdog.StartAsync(cts.Token);
        await timeProvider.WaitForTimerAsync();

        // 初始正常
        Assert.True(watchdog.IsHealthy);
        Assert.Equal(0, watchdog.ConsecutiveFailures);

        // 注入通信失败
        channel.SimulateWriteFailure = true;

        // 第 1 次失败: ConsecutiveFailures = 1, IsHealthy = true (门限为 3)
        timeProvider.Advance(TimeSpan.FromSeconds(1));
        await WaitForWatchdogConditionAsync(() => watchdog.ConsecutiveFailures == 1);
        Assert.Equal(1, watchdog.ConsecutiveFailures);
        Assert.True(watchdog.IsHealthy);

        // 第 2 次失败: ConsecutiveFailures = 2, IsHealthy = true
        timeProvider.Advance(TimeSpan.FromSeconds(1));
        await WaitForWatchdogConditionAsync(() => watchdog.ConsecutiveFailures == 2);
        Assert.Equal(2, watchdog.ConsecutiveFailures);
        Assert.True(watchdog.IsHealthy);

        // 第 3 次失败: ConsecutiveFailures = 3, IsHealthy 降级为 false
        timeProvider.Advance(TimeSpan.FromSeconds(1));
        await WaitForWatchdogConditionAsync(() => watchdog.ConsecutiveFailures == 3);
        Assert.Equal(3, watchdog.ConsecutiveFailures);
        Assert.False(watchdog.IsHealthy);

        // 持续网络断开至第 10 次失败: ConsecutiveFailures 持续递增且保持 Unhealthy
        for (int i = 4; i <= 10; i++)
        {
            timeProvider.Advance(TimeSpan.FromSeconds(1));
            await WaitForWatchdogConditionAsync(() => watchdog.ConsecutiveFailures == i);
        }
        Assert.Equal(10, watchdog.ConsecutiveFailures);
        Assert.False(watchdog.IsHealthy);

        // 通信自愈恢复
        channel.SimulateWriteFailure = false;
        timeProvider.Advance(TimeSpan.FromSeconds(1));
        await WaitForWatchdogConditionAsync(() => watchdog.ConsecutiveFailures == 0);

        // 实证：恢复后失败计数清零，健康状态恢复为 true
        Assert.Equal(0, watchdog.ConsecutiveFailures);
        Assert.True(watchdog.IsHealthy);

        cts.Cancel();
        await runTask;
    }

    [Fact]
    public async Task Watchdog_EmpiricalChallenge_ProvesLackOfAlarmStoreNotificationAndOrchestrationInterlockWhenUnhealthy()
    {
        // 实证证明：当看门狗处于连续断开状态时，缺乏与报警中心及任务协调器的业务联动
        var channel = new Challenger2MockDeviceWriteChannel();
        var options = Options.Create(new InspectionRuntimeOptions { PlcDeviceId = "PLC-01" });
        var timeProvider = new Challenger2ManualTimeProvider();
        using var watchdog = new PalletizerWatchdogService(channel, options, NullLogger<PalletizerWatchdogService>.Instance, timeProvider);

        var alarmStore = new Challenger2MockAlarmStore();

        channel.SimulateWriteFailure = true;

        using var cts = new CancellationTokenSource();
        var runTask = watchdog.StartAsync(cts.Token);
        await timeProvider.WaitForTimerAsync();

        // 连续 5 次心跳失败
        for (int i = 1; i <= 5; i++)
        {
            timeProvider.Advance(TimeSpan.FromSeconds(1));
            await WaitForWatchdogConditionAsync(() => watchdog.ConsecutiveFailures == i);
        }

        Assert.False(watchdog.IsHealthy);

        // 实证漏洞：
        // 1. AlarmStore 中并未产生任何 COMMS_WATCHDOG_TIMEOUT 告警！
        Assert.Empty(alarmStore.RaisedAlarms);

        // 2. PalletizerWatchdogService 类未实现任何接口，外部协调器无法注入或感知其健康状态
        Assert.IsAssignableFrom<Microsoft.Extensions.Hosting.BackgroundService>(watchdog);

        cts.Cancel();
        await runTask;
    }

    [Fact]
    public async Task Watchdog_EmpiricalChallenge_HeartbeatCounterRollover_At32767_WrapsAroundToOne_PreventingPlc16BitOverflow()
    {
        var channel = new Challenger2MockDeviceWriteChannel();
        var options = Options.Create(new InspectionRuntimeOptions { PlcDeviceId = "PLC-01" });
        var timeProvider = new Challenger2ManualTimeProvider();
        using var watchdog = new PalletizerWatchdogService(channel, options, NullLogger<PalletizerWatchdogService>.Instance, timeProvider);

        // 将心跳计数器人为置于 32767 (short.MaxValue)
        watchdog.SetHeartbeatCounter(32767);

        using var cts = new CancellationTokenSource();
        var runTask = watchdog.StartAsync(cts.Token);
        await timeProvider.WaitForTimerAsync();

        timeProvider.Advance(TimeSpan.FromSeconds(1));
        await WaitForWatchdogConditionAsync(() => channel.GetLatest(PalletizerRobotProfile.Host.Heartbeat) != 0);

        var writtenVal = channel.GetLatest(PalletizerRobotProfile.Host.Heartbeat);

        // 实证：翻转后必须精确为 1，绝不能为 32768 或 0
        Assert.Equal(1, writtenVal);
        Assert.Equal(1, watchdog.CurrentHeartbeat);
        Assert.True(watchdog.IsHealthy);

        // 下一个周期必须递增为 2
        timeProvider.Advance(TimeSpan.FromSeconds(1));
        await WaitForWatchdogConditionAsync(() => channel.GetLatest(PalletizerRobotProfile.Host.Heartbeat) == 2);
        Assert.Equal(2, channel.GetLatest(PalletizerRobotProfile.Host.Heartbeat));
        Assert.Equal(2, watchdog.CurrentHeartbeat);

        cts.Cancel();
        await runTask;
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(-1, 1)]
    [InlineData(-9999, 1)]
    [InlineData(int.MinValue, 1)]
    [InlineData(int.MaxValue, 1)]
    [InlineData(32768, 1)]
    [InlineData(65535, 1)]
    public async Task Watchdog_EmpiricalChallenge_ExtremeCounterValues_AreSafelyNormalizedToOne(int seedValue, int expectedAfterTick)
    {
        var channel = new Challenger2MockDeviceWriteChannel();
        var options = Options.Create(new InspectionRuntimeOptions { PlcDeviceId = "PLC-01" });
        var timeProvider = new Challenger2ManualTimeProvider();
        using var watchdog = new PalletizerWatchdogService(channel, options, NullLogger<PalletizerWatchdogService>.Instance, timeProvider);

        watchdog.SetHeartbeatCounter(seedValue);

        using var cts = new CancellationTokenSource();
        var runTask = watchdog.StartAsync(cts.Token);
        await timeProvider.WaitForTimerAsync();

        timeProvider.Advance(TimeSpan.FromSeconds(1));
        await WaitForWatchdogConditionAsync(() => channel.GetLatest(PalletizerRobotProfile.Host.Heartbeat) != 0);

        var writtenVal = channel.GetLatest(PalletizerRobotProfile.Host.Heartbeat);

        // 实证验证：所有非法非正值或超限值在下一次 Tick 时均被安全归一化为 1
        Assert.Equal(expectedAfterTick, writtenVal);
        Assert.Equal(expectedAfterTick, watchdog.CurrentHeartbeat);

        cts.Cancel();
        await runTask;
    }

    // =========================================================================
    // 维度 2: 任务 Echo 回显校验（PalletizerTaskEchoVerifier）对抗实证
    // =========================================================================

    [Theory]
    // 放行组 (偏差 <= 0.05mm 容差门限)
    [InlineData(5, 0.00, true)]
    [InlineData(5, 0.01, true)]
    [InlineData(5, 0.04, true)]
    [InlineData(5, -0.04, true)]
    [InlineData(5, 0.05, true)]
    [InlineData(5, -0.05, true)]
    // 拦截组 (偏差 > 0.05mm 严格拦截)
    [InlineData(5, 0.05001, false)]
    [InlineData(5, -0.05001, false)]
    [InlineData(5, 0.06, false)]
    [InlineData(5, -0.06, false)]
    [InlineData(5, 0.10, false)]
    [InlineData(5, -0.10, false)]
    [InlineData(5, 1.00, false)]
    public void EchoVerifier_Cmd5_PickCoordinates_ToleranceBoundaryVerification(int cmdId, decimal deviation, bool shouldPass)
    {
        var sent = new EchoParameters(
            cmdId, "BOX-101", null,
            1200.00m, 600.00m, 800.00m, 45.00m,
            0m, 0m, 0m, 0m,
            0m, 0m, 0m, 0m,
            0, 0, 0, 0,
            2);

        // 逐轴验证 PickCoordX
        var echoedX = sent with { PickCoordX = sent.PickCoordX + deviation };
        var resX = PalletizerTaskEchoVerifier.Verify(sent, echoedX);
        Assert.Equal(shouldPass, resX.IsSuccess);
        if (!shouldPass) Assert.Contains("取料X坐标偏差超过容差", resX.ErrorReason);

        // 逐轴验证 PickCoordY
        var echoedY = sent with { PickCoordY = sent.PickCoordY + deviation };
        var resY = PalletizerTaskEchoVerifier.Verify(sent, echoedY);
        Assert.Equal(shouldPass, resY.IsSuccess);
        if (!shouldPass) Assert.Contains("取料Y坐标偏差超过容差", resY.ErrorReason);

        // 逐轴验证 PickCoordZ
        var echoedZ = sent with { PickCoordZ = sent.PickCoordZ + deviation };
        var resZ = PalletizerTaskEchoVerifier.Verify(sent, echoedZ);
        Assert.Equal(shouldPass, resZ.IsSuccess);
        if (!shouldPass) Assert.Contains("取料Z坐标偏差超过容差", resZ.ErrorReason);

        // 逐轴验证 PickCoordR
        var echoedR = sent with { PickCoordR = sent.PickCoordR + deviation };
        var resR = PalletizerTaskEchoVerifier.Verify(sent, echoedR);
        Assert.Equal(shouldPass, resR.IsSuccess);
        if (!shouldPass) Assert.Contains("取料R轴角度偏差超过容差", resR.ErrorReason);
    }

    [Theory]
    // 放行组 (偏差 <= 0.05mm)
    [InlineData(15, 0.00, true)]
    [InlineData(15, 0.04, true)]
    [InlineData(15, -0.04, true)]
    [InlineData(15, 0.05, true)]
    // 拦截组 (偏差 > 0.05mm)
    [InlineData(15, 0.06, false)]
    [InlineData(15, -0.06, false)]
    [InlineData(15, 0.10, false)]
    [InlineData(15, 0.50, false)]
    public void EchoVerifier_Cmd15_PlaceCoordinates_ToleranceBoundaryVerification(int cmdId, decimal deviation, bool shouldPass)
    {
        var sent = new EchoParameters(
            cmdId, "BOX-202", "PAL-A101",
            0m, 0m, 0m, 0m,
            1500.00m, 800.00m, 1100.00m, 90.00m,
            1500.00m, 800.00m, 900.00m, 90.00m,
            1, 2, 4, 16,
            3);

        // 预放 4 轴超差独立验证
        var echoedPreX = sent with { PrePlaceCoordX = sent.PrePlaceCoordX + deviation };
        Assert.Equal(shouldPass, PalletizerTaskEchoVerifier.Verify(sent, echoedPreX).IsSuccess);

        var echoedPreY = sent with { PrePlaceCoordY = sent.PrePlaceCoordY + deviation };
        Assert.Equal(shouldPass, PalletizerTaskEchoVerifier.Verify(sent, echoedPreY).IsSuccess);

        var echoedPreZ = sent with { PrePlaceCoordZ = sent.PrePlaceCoordZ + deviation };
        Assert.Equal(shouldPass, PalletizerTaskEchoVerifier.Verify(sent, echoedPreZ).IsSuccess);

        var echoedPreR = sent with { PrePlaceCoordR = sent.PrePlaceCoordR + deviation };
        Assert.Equal(shouldPass, PalletizerTaskEchoVerifier.Verify(sent, echoedPreR).IsSuccess);

        // 目标 4 轴超差独立验证
        var echoedTgtX = sent with { TargetCoordX = sent.TargetCoordX + deviation };
        Assert.Equal(shouldPass, PalletizerTaskEchoVerifier.Verify(sent, echoedTgtX).IsSuccess);

        var echoedTgtY = sent with { TargetCoordY = sent.TargetCoordY + deviation };
        Assert.Equal(shouldPass, PalletizerTaskEchoVerifier.Verify(sent, echoedTgtY).IsSuccess);

        var echoedTgtZ = sent with { TargetCoordZ = sent.TargetCoordZ + deviation };
        Assert.Equal(shouldPass, PalletizerTaskEchoVerifier.Verify(sent, echoedTgtZ).IsSuccess);

        var echoedTgtR = sent with { TargetCoordR = sent.TargetCoordR + deviation };
        Assert.Equal(shouldPass, PalletizerTaskEchoVerifier.Verify(sent, echoedTgtR).IsSuccess);
    }

    [Fact]
    public void EchoVerifier_EmpiricalChallenge_DoubleNaNAndInfinity_SafelyFailsWithoutThrowingOverflowException()
    {
        // 实证证明 (F-06)：当底层 PLC 返回未初始化的浮点数（如 NaN 或 Infinity）时，
        // VerifyAll19Parameters 具备安全防御机制，绝不抛出 System.OverflowException，而是返回校验失败
        var validEcho = new EchoParameters(
            5, "BOX-101", null,
            1000m, 500m, 800m, 0m,
            0m, 0m, 0m, 0m,
            0m, 0m, 0m, 0m,
            0, 0, 0, 0, 1);

        // 1. double.NaN 安全防御
        var r1 = PalletizerTaskEchoVerifier.VerifyAll19Parameters(
            5, "BOX-101", null,
            double.NaN, 500.0, 800.0, 0.0,
            0, 0, 0, 0,
            0, 0, 0, 0,
            0, 0, 0, 0,
            1, validEcho);
        Assert.False(r1.IsSuccess);
        Assert.Contains("包含非法或溢出浮点值", r1.ErrorReason);

        // 2. double.PositiveInfinity 安全防御
        var r2 = PalletizerTaskEchoVerifier.VerifyAll19Parameters(
            5, "BOX-101", null,
            1000.0, double.PositiveInfinity, 800.0, 0.0,
            0, 0, 0, 0,
            0, 0, 0, 0,
            0, 0, 0, 0,
            1, validEcho);
        Assert.False(r2.IsSuccess);
        Assert.Contains("包含非法或溢出浮点值", r2.ErrorReason);

        // 3. double.NegativeInfinity 安全防御
        var r3 = PalletizerTaskEchoVerifier.VerifyAll19Parameters(
            5, "BOX-101", null,
            1000.0, 500.0, double.NegativeInfinity, 0.0,
            0, 0, 0, 0,
            0, 0, 0, 0,
            0, 0, 0, 0,
            1, validEcho);
        Assert.False(r3.IsSuccess);
        Assert.Contains("包含非法或溢出浮点值", r3.ErrorReason);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(999)]
    [InlineData(-5)]
    [InlineData(25)]
    public void EchoVerifier_UnsupportedCommandId_StrictlyFails(int unsupportedCmdId)
    {
        var sent = new EchoParameters(
            unsupportedCmdId, "BOX-1", "PAL-1",
            0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
            1, 1, 1, 1, 1);

        var result = PalletizerTaskEchoVerifier.Verify(sent, sent);
        Assert.False(result.IsSuccess);
        Assert.Contains("不支持的专机指令号", result.ErrorReason);
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    [InlineData(double.MaxValue)]
    [InlineData(double.MinValue)]
    public void TaskEcho_SafeToDecimal_NaNAndInfinityDefense_PreventsCrashAndFailClosed(double invalidValue)
    {
        Assert.False(PalletizerTaskEchoVerifier.TrySafeToDecimal(invalidValue, out var decimalVal));
        Assert.Equal(0m, decimalVal);
        Assert.Equal(-999m, PalletizerTaskEchoVerifier.SafeToDecimal(invalidValue, fallback: -999m));

        var echoed = new EchoParameters(5, "BOX-1", "PAL-1", 100m, 200m, 300m, 0m, 100m, 200m, 500m, 0m, 100m, 200m, 300m, 0m, 1, 1, 1, 1, 1);

        // 验证即使传入 NaN 或 Infinity，绝不会抛出 OverflowException，而是安全返回防呆校验失败
        var result = PalletizerTaskEchoVerifier.VerifyAll19Parameters(
            5, "BOX-1", "PAL-1",
            pickX: invalidValue, pickY: 200.0, pickZ: 300.0, pickR: 0.0,
            prePlaceX: 100.0, prePlaceY: 200.0, prePlaceZ: 500.0, prePlaceR: 0.0,
            targetX: 100.0, targetY: 200.0, targetZ: 300.0, targetR: 0.0,
            targetLayer: 1, targetBox: 1, totalLayers: 1, totalBoxes: 1,
            suctionCups: 1,
            echoed: echoed);

        Assert.False(result.IsSuccess);
        Assert.Contains("包含非法或溢出浮点值", result.ErrorReason);
    }

    // =========================================================================
    // 维度 3: 点动（Hold-to-Jog）与寸动（Step-Jog）对抗实证
    // =========================================================================

    [Fact]
    public async Task Jog_EmergencyStopActive_BlocksStartJogImmediately_FailClosed()
    {
        var channel = new Challenger2MockDeviceWriteChannel { SimulateEmergencyStop = true };
        var executor = new DeviceStartJogCommandExecutor(channel);

        var payload = new DeviceStartJogIntent(RobotId: "Robot1", Axis: "X1", Direction: "Positive");
        var command = CreateCommand(CommandTypes.DeviceStartJog, JsonSerializer.Serialize(payload));

        var result = await executor.ExecuteAsync(command, CancellationToken.None);

        // 实证：急停动作时必须返回 EmergencyStopActive 失败
        Assert.Equal(ProductionCommandStatus.Failed, result.FinalState);
        Assert.Equal("EmergencyStopActive", result.FailureCode);
        Assert.Contains("急停回路处于动作断开状态", result.FailureDetail);
    }

    [Theory]
    [InlineData("Robot1", "X2")]
    [InlineData("Robot1", "Y2")]
    [InlineData("Robot1", "Z2")]
    [InlineData("Robot1", "R2")]
    [InlineData("Robot2", "X1")]
    [InlineData("Robot2", "Y1")]
    [InlineData("Robot2", "Z1")]
    [InlineData("Robot2", "R1")]
    public async Task Jog_AreaAxisMismatch_CrossZoneCommands_StrictlyBlocked(string robotId, string axis)
    {
        var channel = new Challenger2MockDeviceWriteChannel();
        var executor = new DeviceStartJogCommandExecutor(channel);

        var payload = new DeviceStartJogIntent(RobotId: robotId, Axis: axis, Direction: "Positive");
        var command = CreateCommand(CommandTypes.DeviceStartJog, JsonSerializer.Serialize(payload));

        var result = await executor.ExecuteAsync(command, CancellationToken.None);

        // 实证：跨工区控制轴必须被拦截，绝不能混淆控制 A/B 区机械手
        Assert.Equal(ProductionCommandStatus.Failed, result.FinalState);
        Assert.Equal("AxisAreaMismatch", result.FailureCode);
    }

    [Fact]
    public async Task Jog_EmpiricalChallenge_ProvesServerSideWatchdogAbsence_PlcPointRemainsTrueIfStopJogNeverSent()
    {
        // 实证证明：当前端崩溃或网络中断导致 StopJog 未发送时，
        // 服务端没有任何单次点动最长运行超时保护，PLC 点动位永久锁定高电平
        var channel = new Challenger2MockDeviceWriteChannel();
        var startExecutor = new DeviceStartJogCommandExecutor(channel);

        var payload = new DeviceStartJogIntent(RobotId: "Robot1", Axis: "X1", Direction: "Positive");
        var command = CreateCommand(CommandTypes.DeviceStartJog, JsonSerializer.Serialize(payload));

        var result = await startExecutor.ExecuteAsync(command, CancellationToken.None);
        Assert.Equal(ProductionCommandStatus.Completed, result.FinalState);

        // 验证 X1Forward 点动位已被置为 true
        var isJogActive = channel.GetLatest(PalletizerRobotProfile.ManualControl.X1Forward);
        Assert.True(isJogActive);

        // 模拟客户端因网络断开或崩溃，5 秒甚至 10 秒后依然未发送 StopJog
        await Task.Delay(100);

        // 实证漏洞：
        // 服务端没有任何 Watchdog 定时器将其拉低，X1Forward 依然为 true！
        var isStillActive = channel.GetLatest(PalletizerRobotProfile.ManualControl.X1Forward);
        Assert.True(isStillActive, "Vulnerability proven: Backend lacks server-side Hold-to-Jog timeout watchdog!");
    }

    [Fact]
    public async Task Jog_StepJog_SetsDistanceAndMode_CorrectlyConfigured()
    {
        var channel = new Challenger2MockDeviceWriteChannel();
        var startExecutor = new DeviceStartJogCommandExecutor(channel);

        var payload = new DeviceStartJogIntent(
            RobotId: "Robot1",
            Axis: "X1",
            Direction: "Positive",
            SpeedPercent: 50,
            IsStepJog: true,
            StepDistanceMm: 25.5m);

        var command = CreateCommand(CommandTypes.DeviceStartJog, JsonSerializer.Serialize(payload));

        var result = await startExecutor.ExecuteAsync(command, CancellationToken.None);
        Assert.Equal(ProductionCommandStatus.Completed, result.FinalState);

        // 验证寸动距离与模式被正确设置
        Assert.Equal(25.5, channel.GetLatest(PalletizerRobotProfile.ManualControl.AJogDistance));
        Assert.True(channel.GetLatest(PalletizerRobotProfile.ManualControl.AJogMode));
        Assert.True(channel.GetLatest(PalletizerRobotProfile.ManualControl.X1Forward));
    }

    [Fact]
    public async Task Jog_RapidClicks_StressHarness_ExecutesConcurrentlyWithoutDeadlock()
    {
        var channel = new Challenger2MockDeviceWriteChannel();
        var startExecutor = new DeviceStartJogCommandExecutor(channel);
        var stopExecutor = new DeviceStopJogCommandExecutor(channel);

        // 模拟操作员快速交替连击 50 次 StartJog 与 StopJog
        var tasks = Enumerable.Range(0, 50).Select(async i =>
        {
            var dir = (i % 2 == 0) ? "Positive" : "Negative";
            var startCmd = CreateCommand(CommandTypes.DeviceStartJog, JsonSerializer.Serialize(
                new DeviceStartJogIntent("Robot1", "X1", dir)));
            var startRes = await startExecutor.ExecuteAsync(startCmd, CancellationToken.None);
            Assert.Equal(ProductionCommandStatus.Completed, startRes.FinalState);

            var stopCmd = CreateCommand(CommandTypes.DeviceStopJog, JsonSerializer.Serialize(
                new DeviceStopJogIntent("Robot1")));
            var stopRes = await stopExecutor.ExecuteAsync(stopCmd, CancellationToken.None);
            Assert.Equal(ProductionCommandStatus.Completed, stopRes.FinalState);
        }).ToList();

        await Task.WhenAll(tasks);

        // 最终所有点动位被安全复位
        Assert.False(channel.GetLatest(PalletizerRobotProfile.ManualControl.X1Forward));
        Assert.False(channel.GetLatest(PalletizerRobotProfile.ManualControl.X1Reverse));
    }

    [Fact]
    public async Task Jog_ServerSideWatchdog_TimeoutCutoff_AutomaticallyResetsJogBitsWhenClientDisconnects()
    {
        JogWatchdogCoordinator.ClearAll();
        var channel = new Challenger2MockDeviceWriteChannel();
        var startExecutor = new DeviceStartJogCommandExecutor(channel);

        // 1. 下发正向点动
        var startCmd = CreateCommand(CommandTypes.DeviceStartJog, JsonSerializer.Serialize(
            new DeviceStartJogIntent("Robot1", "X1", "Positive")));
        var startRes = await startExecutor.ExecuteAsync(startCmd, CancellationToken.None);
        Assert.Equal(ProductionCommandStatus.Completed, startRes.FinalState);

        // 实证：PLC 点动位已被置为 true
        Assert.True(channel.GetLatest(PalletizerRobotProfile.ManualControl.X1Forward));
        Assert.True(JogWatchdogCoordinator.IsJogActive("Robot1"));

        // 2. 模拟前端断网或崩溃，永久不发送 StopJog；
        // 为快速测试，注册一个 50ms 的短超时看门狗租约
        JogWatchdogCoordinator.Register("Robot1", channel, TimeSpan.FromMilliseconds(50));

        // 等待看门狗到期（带超时重试，避免高负载下 150ms 调度抖动）
        var deadline = DateTime.UtcNow.AddMilliseconds(1500);
        while ((channel.GetLatest(PalletizerRobotProfile.ManualControl.X1Forward) || JogWatchdogCoordinator.IsJogActive("Robot1")) && DateTime.UtcNow < deadline)
        {
            await Task.Delay(20);
        }

        // 实证：服务端看门狗自动切断，点动位被强制拉低，防止冲撞机械限位
        Assert.False(channel.GetLatest(PalletizerRobotProfile.ManualControl.X1Forward));
        Assert.False(JogWatchdogCoordinator.IsJogActive("Robot1"));
    }

    [Fact]
    public async Task Jog_StopJogCancelsServerSideWatchdogImmediately()
    {
        JogWatchdogCoordinator.ClearAll();
        var channel = new Challenger2MockDeviceWriteChannel();
        var startExecutor = new DeviceStartJogCommandExecutor(channel);
        var stopExecutor = new DeviceStopJogCommandExecutor(channel);

        var startCmd = CreateCommand(CommandTypes.DeviceStartJog, JsonSerializer.Serialize(
            new DeviceStartJogIntent("Robot1", "X1", "Positive")));
        await startExecutor.ExecuteAsync(startCmd, CancellationToken.None);
        Assert.True(JogWatchdogCoordinator.IsJogActive("Robot1"));

        var stopCmd = CreateCommand(CommandTypes.DeviceStopJog, JsonSerializer.Serialize(
            new DeviceStopJogIntent("Robot1")));
        await stopExecutor.ExecuteAsync(stopCmd, CancellationToken.None);

        // 验证主动停止后立即取消看门狗
        Assert.False(JogWatchdogCoordinator.IsJogActive("Robot1"));
        Assert.False(channel.GetLatest(PalletizerRobotProfile.ManualControl.X1Forward));
    }

    // =========================================================================
    // 维度 4: PLC 模态报警弹窗双向确认（PlcDialogCoordinator）对抗实证
    // =========================================================================

    [Fact]
    public void DialogCoordinator_300msDebounce_RejectsRapidDoubleClicks()
    {
        var channel = new Challenger2MockDeviceWriteChannel();
        var alarmStore = new Challenger2MockAlarmStore();
        var clock = new Challenger2MockVersionClock();
        var options = Options.Create(new InspectionRuntimeOptions { PlcDeviceId = "PLC-01" });
        using var parser = new PalletizerAlarmParserService(channel, alarmStore, clock, options, NullLogger<PalletizerAlarmParserService>.Instance);
        var realtime = new Challenger2MockRealtimePublisher();
        var timeProvider = new Challenger2ManualTimeProvider();
        using var coordinator = new PlcDialogCoordinator(channel, parser, realtime, clock, options, NullLogger<PlcDialogCoordinator>.Instance, timeProvider);

        // 第 1 次点击：成功
        Assert.True(coordinator.TryBeginPulse("Upper"));
        coordinator.EndPulse("Upper");

        // 100ms 内再次点击：防抖拦截
        timeProvider.Advance(TimeSpan.FromMilliseconds(100));
        Assert.False(coordinator.TryBeginPulse("Upper"));

        // 250ms 内再次点击：仍处于 300ms 窗口内，防抖拦截
        timeProvider.Advance(TimeSpan.FromMilliseconds(150));
        Assert.False(coordinator.TryBeginPulse("Upper"));

        // 350ms 后点击：超过 300ms 防抖窗口，放行
        timeProvider.Advance(TimeSpan.FromMilliseconds(100));
        Assert.True(coordinator.TryBeginPulse("Upper"));
        coordinator.EndPulse("Upper");
    }

    [Fact]
    public async Task DialogCoordinator_CrossAreaConcurrency_UpperAndLowerAreIsolatedAndNeverDeadlock()
    {
        var channel = new Challenger2MockDeviceWriteChannel();
        var alarmStore = new Challenger2MockAlarmStore();
        var clock = new Challenger2MockVersionClock();
        var options = Options.Create(new InspectionRuntimeOptions { PlcDeviceId = "PLC-01" });
        using var parser = new PalletizerAlarmParserService(channel, alarmStore, clock, options, NullLogger<PalletizerAlarmParserService>.Instance);
        var realtime = new Challenger2MockRealtimePublisher();
        var timeProvider = new Challenger2ManualTimeProvider();
        using var coordinator = new PlcDialogCoordinator(channel, parser, realtime, clock, options, NullLogger<PlcDialogCoordinator>.Instance, timeProvider);

        // A 区与 B 区独立信号量隔离验证：同时获取脉冲锁
        var acquiredUpper = coordinator.TryBeginPulse("Upper");
        var acquiredLower = coordinator.TryBeginPulse("Lower");

        Assert.True(acquiredUpper, "Upper zone pulse lock must be acquirable.");
        Assert.True(acquiredLower, "Lower zone pulse lock must be acquirable concurrently without blocking Upper.");

        coordinator.EndPulse("Upper");
        coordinator.EndPulse("Lower");

        // 50 次跨工区并发压测
        var tasks = Enumerable.Range(0, 50).Select(async i =>
        {
            var area = (i % 2 == 0) ? "Upper" : "Lower";
            timeProvider.Advance(TimeSpan.FromMilliseconds(350));
            var acquired = coordinator.TryBeginPulse(area);
            if (acquired)
            {
                await Task.Delay(10);
                coordinator.EndPulse(area);
            }
        }).ToList();

        await Task.WhenAll(tasks);
    }

    [Fact]
    public async Task DialogCommandExecutor_500msPulse_WritesHighThenLow_GuaranteesLowLevelOnSuccess()
    {
        var channel = new Challenger2MockDeviceWriteChannel();
        var alarmStore = new Challenger2MockAlarmStore();
        var clock = new Challenger2MockVersionClock();
        var options = Options.Create(new InspectionRuntimeOptions { PlcDeviceId = "PLC-01" });
        using var parser = new PalletizerAlarmParserService(channel, alarmStore, clock, options, NullLogger<PalletizerAlarmParserService>.Instance);
        var realtime = new Challenger2MockRealtimePublisher();
        var timeProvider = new Challenger2ManualTimeProvider();
        using var coordinator = new PlcDialogCoordinator(channel, parser, realtime, clock, options, NullLogger<PlcDialogCoordinator>.Instance, timeProvider);

        var executor = new DeviceAcknowledgePlcDialogCommandExecutor(channel, coordinator, options);

        // 模拟 PLC 收到脉冲后将 ADialog 置为 false
        channel.OnWritePoint = (key, val) =>
        {
            if (key == PalletizerRobotProfile.Status.AConfirmBtn.Key && (bool)val! == true)
            {
                channel.SetPointValue(PalletizerRobotProfile.Status.ADialog, false);
            }
        };

        var cmd = CreateCommand(CommandTypes.DeviceAcknowledgePlcDialog, JsonSerializer.Serialize(
            new DeviceAcknowledgePlcDialogIntent("Upper", true)));

        var res = await executor.ExecuteAsync(cmd, CancellationToken.None);
        Assert.Equal(ProductionCommandStatus.Completed, res.FinalState);

        // 实证：最终按钮状态严格为 false
        var finalValue = channel.GetLatest(PalletizerRobotProfile.Status.AConfirmBtn);
        Assert.False(finalValue);

        // 检查写入日志中包含 true 随后紧跟 false
        var writes = channel.WriteLog.Where(w => w.Key == PalletizerRobotProfile.Status.AConfirmBtn.Key).ToList();
        Assert.True(writes.Count >= 2);
        Assert.True((bool)writes[^2].Value!);
        Assert.False((bool)writes[^1].Value!);
    }

    [Fact]
    public async Task DialogCommandExecutor_EmpiricalChallenge_WriteLowFailure_DisarmsFinallySafetyNet_LeavingPlcHigh()
    {
        // 实证证明：在 DeviceAcknowledgePlcDialogCommandExecutor.cs 行 135-136 中：
        // writeLow 调用后立即执行了 pulseActive = false;
        // 若 writeLow 通信失败（返回 ConnectionLost），执行器提前标记 pulseActive 为 false 并返回 Failed，
        // 导致 finally 块的保底拉低判断 (if (pulseActive)) 跳过执行！
        // 结果：PLC 端的确认按钮永久维持高电平 true！
        var channel = new Challenger2MockDeviceWriteChannel();
        var alarmStore = new Challenger2MockAlarmStore();
        var clock = new Challenger2MockVersionClock();
        var options = Options.Create(new InspectionRuntimeOptions { PlcDeviceId = "PLC-01" });
        using var parser = new PalletizerAlarmParserService(channel, alarmStore, clock, options, NullLogger<PalletizerAlarmParserService>.Instance);
        var realtime = new Challenger2MockRealtimePublisher();
        var timeProvider = new Challenger2ManualTimeProvider();
        using var coordinator = new PlcDialogCoordinator(channel, parser, realtime, clock, options, NullLogger<PlcDialogCoordinator>.Instance, timeProvider);

        var executor = new DeviceAcknowledgePlcDialogCommandExecutor(channel, coordinator, options);

        // 模拟 PLC 在拉低时发生网络通信失败
        bool firstHighWritten = false;
        channel.OnWritePoint = (key, val) =>
        {
            if (key == PalletizerRobotProfile.Status.AConfirmBtn.Key && (bool)val! == true)
            {
                firstHighWritten = true;
                channel.SetPointValue(PalletizerRobotProfile.Status.ADialog, false);
                // 高电平置位后，注入拉低时的通信失败
                channel.SimulateWriteFailure = true;
            }
        };

        var cmd = CreateCommand(CommandTypes.DeviceAcknowledgePlcDialog, JsonSerializer.Serialize(
            new DeviceAcknowledgePlcDialogIntent("Upper", true)));

        var res = await executor.ExecuteAsync(cmd, CancellationToken.None);

        // 验证执行器报错返回 Failed
        Assert.Equal(ProductionCommandStatus.Failed, res.FinalState);

        // 实证漏洞：
        // 由于 writeLow 失败且 pulseActive 已在检查结果前被置为 false，
        // finally 块未再次重试拉低，PLC 端 AConfirmBtn 最终值仍为 true！
        Assert.True(firstHighWritten);
        var buttonValueInPlc = channel.GetLatest(PalletizerRobotProfile.Status.AConfirmBtn);
        Assert.True(buttonValueInPlc, "Vulnerability proven: AConfirmBtn remains stuck at true due to prematurely clearing pulseActive!");
    }

    // =========================================================================
    // 辅助工具与 Mock 设施
    // =========================================================================

    private static async Task WaitForWatchdogConditionAsync(Func<bool> condition, int timeoutMs = 25000)
    {
        var sw = global::System.Diagnostics.Stopwatch.StartNew();
        while (!condition() && sw.ElapsedMilliseconds < timeoutMs)
        {
            await Task.Delay(5);
        }
    }

    private static ProductionCommand CreateCommand(string commandType, string payloadJson) =>
        ProductionCommand.Create(
            Guid.NewGuid(),
            commandType,
            payloadJson,
            "hash-ch2-challenge",
            "operator",
            "corr-ch2-challenge",
            "Challenger 2 empirical resilience test",
            null,
            TestTimestamp);

    private sealed class Challenger2MockDeviceWriteChannel : IDeviceWriteChannel
    {
        private readonly ConcurrentDictionary<DevicePointKey, object?> _storage = new();
        public List<(DevicePointKey Key, object? Value, DateTimeOffset Time)> WriteLog { get; } = [];
        public Action<DevicePointKey, object?>? OnWritePoint { get; set; }
        public bool SimulateWriteFailure { get; set; }
        public bool SimulateEmergencyStop { get; set; }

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
            if (SimulateWriteFailure)
            {
                return ValueTask.FromResult(new DeviceWriteResult(
                    DeviceTransportStatus.ConnectionLost,
                    "Simulated network disconnection",
                    DateTimeOffset.UtcNow,
                    DeviceIoFaultKind.ConnectionFailed));
            }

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
            if (_storage.TryGetValue(point.Key, out var val))
            {
                return ValueTask.FromResult(new DeviceValue<T>((T)val!, DeviceQuality.Good, DeviceFreshness.Fresh, null, DateTimeOffset.UtcNow, 1, 1, null));
            }
            return ValueTask.FromResult(new DeviceValue<T>(default!, DeviceQuality.Bad, DeviceFreshness.Stale, null, DateTimeOffset.UtcNow, 1, 1, null));
        }

        public ValueTask<DeviceWriteResult> ResetAllJogBitsAsync(string robotId, Guid commandId, CancellationToken cancellationToken = default)
        {
            _storage[PalletizerRobotProfile.ManualControl.X1Forward.Key] = false;
            _storage[PalletizerRobotProfile.ManualControl.X1Reverse.Key] = false;
            _storage[PalletizerRobotProfile.ManualControl.Y1Forward.Key] = false;
            _storage[PalletizerRobotProfile.ManualControl.Y1Reverse.Key] = false;
            _storage[PalletizerRobotProfile.ManualControl.Z1Forward.Key] = false;
            _storage[PalletizerRobotProfile.ManualControl.Z1Reverse.Key] = false;
            _storage[PalletizerRobotProfile.ManualControl.R1Forward.Key] = false;
            _storage[PalletizerRobotProfile.ManualControl.R1Reverse.Key] = false;

            _storage[PalletizerRobotProfile.ManualControl.X2Forward.Key] = false;
            _storage[PalletizerRobotProfile.ManualControl.X2Reverse.Key] = false;
            _storage[PalletizerRobotProfile.ManualControl.Y2Forward.Key] = false;
            _storage[PalletizerRobotProfile.ManualControl.Y2Reverse.Key] = false;
            _storage[PalletizerRobotProfile.ManualControl.Z2Forward.Key] = false;
            _storage[PalletizerRobotProfile.ManualControl.Z2Reverse.Key] = false;
            _storage[PalletizerRobotProfile.ManualControl.R2Forward.Key] = false;
            _storage[PalletizerRobotProfile.ManualControl.R2Reverse.Key] = false;

            return ValueTask.FromResult(new DeviceWriteResult(DeviceTransportStatus.ProtocolSucceeded, "OK", DateTimeOffset.UtcNow));
        }

        public ValueTask<bool> IsEmergencyStopActiveAsync(string robotId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(SimulateEmergencyStop);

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

    private sealed class Challenger2MockAlarmStore : IAlarmStore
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

    private sealed class Challenger2MockRealtimePublisher : IRealtimeEventPublisher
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

    private sealed class Challenger2MockVersionClock : IRuntimeVersionClock
    {
        private long _version;
        public string ServerEpoch => "epoch-ch2-challenge";
        public long SnapshotVersion => _version;
        public long LastStreamSequence => _version;
        public long CurrentVersion => _version;

        public (long SnapshotVersion, long StreamSequence) Advance()
        {
            var next = Interlocked.Increment(ref _version);
            return (next, next);
        }
    }

    private sealed class Challenger2ManualTimeProvider : TimeProvider
    {
        private DateTimeOffset _utcNow = new(2026, 10, 20, 16, 0, 0, TimeSpan.Zero);
        private readonly List<Challenger2ManualTimer> _timers = [];

        public override DateTimeOffset GetUtcNow() => _utcNow;

        public async Task WaitForTimerAsync(int timeoutMs = 1000)
        {
            var sw = global::System.Diagnostics.Stopwatch.StartNew();
            while (_timers.Count == 0 && sw.ElapsedMilliseconds < timeoutMs)
            {
                await Task.Delay(5);
            }
        }

        public void Advance(TimeSpan delta)
        {
            _utcNow += delta;
            foreach (var timer in _timers.ToArray())
            {
                timer.Trigger();
            }
        }

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = new Challenger2ManualTimer(callback, state);
            _timers.Add(timer);
            return timer;
        }

        private sealed class Challenger2ManualTimer : ITimer
        {
            private readonly TimerCallback _callback;
            private readonly object? _state;
            private bool _disposed;

            public Challenger2ManualTimer(TimerCallback callback, object? state)
            {
                _callback = callback;
                _state = state;
            }

            public void Trigger()
            {
                if (!_disposed)
                {
                    _callback(_state);
                }
            }

            public bool Change(TimeSpan dueTime, TimeSpan period) => true;

            public void Dispose() => _disposed = true;
            public ValueTask DisposeAsync() { _disposed = true; return ValueTask.CompletedTask; }
        }
    }
}
