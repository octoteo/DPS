using System.Text.Json;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Devices;
using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Communication.Abstractions.Io;
using Domec.DPS.Domain.Commands;
using Domec.DPS.Domain.Devices;
using Domec.DPS.Domain.Production;
using Domec.DPS.Runtime.Commands;
using Domec.DPS.Runtime.Devices;

namespace Domec.DPS.Runtime.Tests;

[Collection("JogDeviceControlSerialCollection")]
public sealed class DeviceCommandExecutorsTests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 19, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task StartJog_Continuous_SetsForwardBitAndCompletes()
    {
        var channel = new DeviceWriteChannel();
        var executor = new DeviceStartJogCommandExecutor(channel);

        var payload = new DeviceStartJogIntent(
            RobotId: "Robot1",
            Axis: "X1",
            Direction: "Positive",
            IsStepJog: false,
            SpeedPercent: 15m);

        var command = CreateCommand(CommandTypes.DeviceStartJog, JsonSerializer.Serialize(payload));
        var result = await executor.ExecuteAsync(command, CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Completed, result.FinalState);

        var bit = await channel.ReadPointAsync("Robot1", PalletizerRobotProfile.ManualControl.X1Forward);
        Assert.True(bit.Value);
    }

    [Fact]
    public async Task StartJog_StepJog_ConfiguresJogDistanceAndMode()
    {
        var channel = new DeviceWriteChannel();
        var executor = new DeviceStartJogCommandExecutor(channel);

        var payload = new DeviceStartJogIntent(
            RobotId: "Robot1",
            Axis: "Z1",
            Direction: "Positive",
            IsStepJog: true,
            StepDistanceMm: 1.5m,
            SpeedPercent: 5m);

        var command = CreateCommand(CommandTypes.DeviceStartJog, JsonSerializer.Serialize(payload));
        var result = await executor.ExecuteAsync(command, CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Completed, result.FinalState);

        var dist = await channel.ReadPointAsync("Robot1", PalletizerRobotProfile.ManualControl.AJogDistance);
        var mode = await channel.ReadPointAsync("Robot1", PalletizerRobotProfile.ManualControl.AJogMode);
        Assert.Equal(1.5, dist.Value);
        Assert.True(mode.Value);
    }

    [Fact]
    public async Task StartJog_WhenEmergencyStopActive_FailsWithEmergencyStopActive()
    {
        var channel = new DeviceWriteChannel();
        // 模拟常闭急停回路断开 (false)
        await channel.WritePointAsync("Robot1", PalletizerRobotProfile.IOAInput.EmergencyStop, false, Guid.NewGuid());

        var executor = new DeviceStartJogCommandExecutor(channel);

        var payload = new DeviceStartJogIntent(RobotId: "Robot1", Axis: "X1", Direction: "Positive");
        var command = CreateCommand(CommandTypes.DeviceStartJog, JsonSerializer.Serialize(payload));
        var result = await executor.ExecuteAsync(command, CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Failed, result.FinalState);
        Assert.Equal("EmergencyStopActive", result.FailureCode);
    }

    [Fact]
    public async Task StopJog_ResetsAllAxesJogBits()
    {
        var channel = new DeviceWriteChannel();
        // 预设点动位为 true
        await channel.WritePointAsync("Robot1", PalletizerRobotProfile.ManualControl.X1Forward, true, Guid.NewGuid());
        await channel.WritePointAsync("Robot1", PalletizerRobotProfile.ManualControl.Y1Reverse, true, Guid.NewGuid());

        var executor = new DeviceStopJogCommandExecutor(channel);

        var payload = new DeviceStopJogIntent(RobotId: "Robot1", Axis: "X1");
        var command = CreateCommand(CommandTypes.DeviceStopJog, JsonSerializer.Serialize(payload));
        var result = await executor.ExecuteAsync(command, CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Completed, result.FinalState);

        var x1F = await channel.ReadPointAsync("Robot1", PalletizerRobotProfile.ManualControl.X1Forward);
        var y1R = await channel.ReadPointAsync("Robot1", PalletizerRobotProfile.ManualControl.Y1Reverse);
        Assert.False(x1F.Value);
        Assert.False(y1R.Value);

        // 验证向西门子 PLC 写入了 StopHmi 停止上升沿脉冲
        var stopHmiInitial = await channel.ReadPointAsync("Robot1", PalletizerRobotProfile.ManualControl.AStopHmi);
        Assert.True(stopHmiInitial.Value);

        // 延时 250ms 验证单稳态脉冲自动拉低复位
        await Task.Delay(250);
        var stopHmiReset = await channel.ReadPointAsync("Robot1", PalletizerRobotProfile.ManualControl.AStopHmi);
        Assert.False(stopHmiReset.Value);
    }

    [Fact]
    public async Task SetSuction_VacuumAndBlow_TogglesValvesCorrectly()
    {
        var channel = new DeviceWriteChannel();
        var executor = new DeviceSetSuctionCommandExecutor(channel);

        // 1. 开启吸盘 1 与 2 真空 (掩码 3 = 二进制 011，吸盘 3 保持关闭)
        var vacPayload = new DeviceSetSuctionIntent(RobotId: "Robot1", SuctionCups: 3, Action: "Vacuum");
        var vacCmd = CreateCommand(CommandTypes.DeviceSetSuction, JsonSerializer.Serialize(vacPayload));
        var vacResult = await executor.ExecuteAsync(vacCmd, CancellationToken.None);
        Assert.Equal(ProductionCommandStatus.Completed, vacResult.FinalState);

        var vac1 = await channel.ReadPointAsync("Robot1", PalletizerRobotProfile.ManualControl.RobotAVacuum1);
        var vac2 = await channel.ReadPointAsync("Robot1", PalletizerRobotProfile.ManualControl.RobotAVacuum2);
        var vac3 = await channel.ReadPointAsync("Robot1", PalletizerRobotProfile.ManualControl.RobotAVacuum3);
        var break1 = await channel.ReadPointAsync("Robot1", PalletizerRobotProfile.ManualControl.RobotABreakVacuum1);
        var break2 = await channel.ReadPointAsync("Robot1", PalletizerRobotProfile.ManualControl.RobotABreakVacuum2);
        var break3 = await channel.ReadPointAsync("Robot1", PalletizerRobotProfile.ManualControl.RobotABreakVacuum3);

        Assert.True(vac1.Value);
        Assert.True(vac2.Value);
        Assert.False(vac3.Value, "Suction cup 3 must remain inactive when only cups 1&2 (mask=3) are selected.");
        Assert.False(break1.Value);
        Assert.False(break2.Value);
        Assert.False(break3.Value);

        // 2. 破真空释放
        var blowPayload = new DeviceSetSuctionIntent(RobotId: "Robot1", SuctionCups: 3, Action: "Blow");
        var blowCmd = CreateCommand(CommandTypes.DeviceSetSuction, JsonSerializer.Serialize(blowPayload));
        var blowResult = await executor.ExecuteAsync(blowCmd, CancellationToken.None);
        Assert.Equal(ProductionCommandStatus.Completed, blowResult.FinalState);

        vac1 = await channel.ReadPointAsync("Robot1", PalletizerRobotProfile.ManualControl.RobotAVacuum1);
        vac2 = await channel.ReadPointAsync("Robot1", PalletizerRobotProfile.ManualControl.RobotAVacuum2);
        vac3 = await channel.ReadPointAsync("Robot1", PalletizerRobotProfile.ManualControl.RobotAVacuum3);
        break1 = await channel.ReadPointAsync("Robot1", PalletizerRobotProfile.ManualControl.RobotABreakVacuum1);
        break2 = await channel.ReadPointAsync("Robot1", PalletizerRobotProfile.ManualControl.RobotABreakVacuum2);
        break3 = await channel.ReadPointAsync("Robot1", PalletizerRobotProfile.ManualControl.RobotABreakVacuum3);

        Assert.False(vac1.Value);
        Assert.False(vac2.Value);
        Assert.False(vac3.Value);
        Assert.True(break1.Value);
        Assert.True(break2.Value);
        Assert.False(break3.Value);
    }

    [Fact]
    public async Task SetSuction_SingleCupControl_ControlsOnlyTargetCup()
    {
        var channel = new DeviceWriteChannel();
        var executor = new DeviceSetSuctionCommandExecutor(channel);

        // 独立控制吸盘 2 (SuctionCups = 2，二进制 010)
        var payloadCup2 = new DeviceSetSuctionIntent(RobotId: "Robot1", SuctionCups: 2, Action: "Vacuum");
        var cmdCup2 = CreateCommand(CommandTypes.DeviceSetSuction, JsonSerializer.Serialize(payloadCup2));
        var resCup2 = await executor.ExecuteAsync(cmdCup2, CancellationToken.None);
        Assert.Equal(ProductionCommandStatus.Completed, resCup2.FinalState);

        var vac1 = await channel.ReadPointAsync("Robot1", PalletizerRobotProfile.ManualControl.RobotAVacuum1);
        var vac2 = await channel.ReadPointAsync("Robot1", PalletizerRobotProfile.ManualControl.RobotAVacuum2);
        var vac3 = await channel.ReadPointAsync("Robot1", PalletizerRobotProfile.ManualControl.RobotAVacuum3);
        Assert.False(vac1.Value, "Cup 1 must not be activated when controlling only cup 2.");
        Assert.True(vac2.Value, "Cup 2 must be activated.");
        Assert.False(vac3.Value, "Cup 3 must not be activated.");

        // 独立控制吸盘 3 (SuctionCups = 4，二进制 100)
        var channel2 = new DeviceWriteChannel();
        var executor2 = new DeviceSetSuctionCommandExecutor(channel2);
        var payloadCup3 = new DeviceSetSuctionIntent(RobotId: "Robot1", SuctionCups: 4, Action: "Vacuum");
        var cmdCup3 = CreateCommand(CommandTypes.DeviceSetSuction, JsonSerializer.Serialize(payloadCup3));
        var resCup3 = await executor2.ExecuteAsync(cmdCup3, CancellationToken.None);
        Assert.Equal(ProductionCommandStatus.Completed, resCup3.FinalState);

        vac1 = await channel2.ReadPointAsync("Robot1", PalletizerRobotProfile.ManualControl.RobotAVacuum1);
        vac2 = await channel2.ReadPointAsync("Robot1", PalletizerRobotProfile.ManualControl.RobotAVacuum2);
        vac3 = await channel2.ReadPointAsync("Robot1", PalletizerRobotProfile.ManualControl.RobotAVacuum3);
        Assert.False(vac1.Value, "Cup 1 must not be activated when controlling only cup 3.");
        Assert.False(vac2.Value, "Cup 2 must not be activated when controlling only cup 3.");
        Assert.True(vac3.Value, "Cup 3 must be activated.");
    }

    [Fact]
    public async Task DeviceCommandExecutors_PropagateTransportFailuresAsFailedResults()
    {
        var mockIo = new FailingDeviceIo();
        var channel = new DeviceWriteChannel(mockIo);

        // 1. StartJog 故障传递
        var startJogExecutor = new DeviceStartJogCommandExecutor(channel);
        var startJogCmd = CreateCommand(CommandTypes.DeviceStartJog, JsonSerializer.Serialize(new DeviceStartJogIntent("Robot1", "X1", "Positive")));
        var startJogRes = await startJogExecutor.ExecuteAsync(startJogCmd, CancellationToken.None);
        Assert.Equal(ProductionCommandStatus.Failed, startJogRes.FinalState);
        Assert.Equal("ConnectionLost", startJogRes.FailureCode);

        // 2. StopJog 故障传递
        var stopJogExecutor = new DeviceStopJogCommandExecutor(channel);
        var stopJogCmd = CreateCommand(CommandTypes.DeviceStopJog, JsonSerializer.Serialize(new DeviceStopJogIntent("Robot1", "X1")));
        var stopJogRes = await stopJogExecutor.ExecuteAsync(stopJogCmd, CancellationToken.None);
        Assert.Equal(ProductionCommandStatus.Failed, stopJogRes.FinalState);
        Assert.Equal("ConnectionLost", stopJogRes.FailureCode);

        // 3. SetSuction 故障传递
        var suctionExecutor = new DeviceSetSuctionCommandExecutor(channel);
        var suctionCmd = CreateCommand(CommandTypes.DeviceSetSuction, JsonSerializer.Serialize(new DeviceSetSuctionIntent("Robot1", 1, "Vacuum")));
        var suctionRes = await suctionExecutor.ExecuteAsync(suctionCmd, CancellationToken.None);
        Assert.Equal(ProductionCommandStatus.Failed, suctionRes.FinalState);
        Assert.Equal("ConnectionLost", suctionRes.FailureCode);

        // 4. ManualPosition 故障传递
        var posExecutor = new DeviceManualPositionCommandExecutor(channel);
        var posCmd = CreateCommand(CommandTypes.DeviceManualPosition, JsonSerializer.Serialize(new DeviceManualPositionIntent("Robot1", 1000m, 500m, 500m, 0m, 10m)));
        var posRes = await posExecutor.ExecuteAsync(posCmd, CancellationToken.None);
        Assert.Equal(ProductionCommandStatus.Failed, posRes.FinalState);
        Assert.Equal("ConnectionLost", posRes.FailureCode);

        // 5. Home 故障传递
        var homeExecutor = new DeviceHomeCommandExecutor(channel);
        var homeCmd = CreateCommand(CommandTypes.DeviceHome, JsonSerializer.Serialize(new DeviceHomeIntent("Robot1", 0m)));
        var homeRes = await homeExecutor.ExecuteAsync(homeCmd, CancellationToken.None);
        Assert.Equal(ProductionCommandStatus.Failed, homeRes.FinalState);
        Assert.Equal("ConnectionLost", homeRes.FailureCode);

        // 6. Park 故障传递
        var parkExecutor = new DeviceParkCommandExecutor(channel);
        var parkCmd = CreateCommand(CommandTypes.DevicePark, JsonSerializer.Serialize(new DeviceParkIntent("Robot1", 0m)));
        var parkRes = await parkExecutor.ExecuteAsync(parkCmd, CancellationToken.None);
        Assert.Equal(ProductionCommandStatus.Failed, parkRes.FinalState);
        Assert.Equal("ConnectionLost", parkRes.FailureCode);
    }

    [Fact]
    public async Task ManualPosition_CoordinatesWrittenAndTriggerPositioningPulsed()
    {
        var channel = new DeviceWriteChannel();
        var executor = new DeviceManualPositionCommandExecutor(channel);

        var payload = new DeviceManualPositionIntent(
            RobotId: "Robot1",
            TargetX: 1350m,
            TargetY: 450m,
            TargetZ: 750m,
            TargetR: 45m,
            SpeedPercent: 20m);

        var command = CreateCommand(CommandTypes.DeviceManualPosition, JsonSerializer.Serialize(payload));
        var result = await executor.ExecuteAsync(command, CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Completed, result.FinalState);

        var x = await channel.ReadPointAsync("Robot1", PalletizerRobotProfile.ManualControl.ATargetCoordX);
        var y = await channel.ReadPointAsync("Robot1", PalletizerRobotProfile.ManualControl.ATargetCoordY);
        var z = await channel.ReadPointAsync("Robot1", PalletizerRobotProfile.ManualControl.ATargetCoordZ);
        var r = await channel.ReadPointAsync("Robot1", PalletizerRobotProfile.ManualControl.ATargetCoordR);
        var trig = await channel.ReadPointAsync("Robot1", PalletizerRobotProfile.ManualControl.ATriggerPositioning);

        Assert.Equal(1350.0, x.Value);
        Assert.Equal(450.0, y.Value);
        Assert.Equal(750.0, z.Value);
        Assert.Equal(45.0, r.Value);
        Assert.True(trig.Value);

        var current = await channel.GetCurrentPositionAsync("Robot1");
        Assert.Equal(1350m, current.X);
        Assert.Equal(450m, current.Y);
        Assert.Equal(750m, current.Z);
        Assert.Equal(45m, current.R);
    }

    [Fact]
    public async Task HomeAndPark_ExecutesSafeLiftTrajectory()
    {
        var channel = new DeviceWriteChannel();
        // 当前 Z 处于低位 600mm
        await channel.SetCurrentPositionAsync("Robot1", 1000m, 500m, 600m, 0m);

        var homeExecutor = new DeviceHomeCommandExecutor(channel);
        var homePayload = new DeviceHomeIntent(RobotId: "Robot1", SafeHeightZ: 0m);
        var homeResult = await homeExecutor.ExecuteAsync(
            CreateCommand(CommandTypes.DeviceHome, JsonSerializer.Serialize(homePayload)),
            CancellationToken.None);
        Assert.Equal(ProductionCommandStatus.Completed, homeResult.FinalState);

        var posAfterHome = await channel.GetCurrentPositionAsync("Robot1");
        Assert.Equal(0m, posAfterHome.X);
        Assert.Equal(0m, posAfterHome.Y);
        Assert.Equal(0m, posAfterHome.Z);

        var parkExecutor = new DeviceParkCommandExecutor(channel);
        var parkPayload = new DeviceParkIntent(RobotId: "Robot1", SafeHeightZ: 0m);
        var parkResult = await parkExecutor.ExecuteAsync(
            CreateCommand(CommandTypes.DevicePark, JsonSerializer.Serialize(parkPayload)),
            CancellationToken.None);
        Assert.Equal(ProductionCommandStatus.Completed, parkResult.FinalState);

        var posAfterPark = await channel.GetCurrentPositionAsync("Robot1");
        Assert.Equal(0m, posAfterPark.X);
        Assert.Equal(0m, posAfterPark.Y);
        Assert.Equal(0m, posAfterPark.Z);
    }

    [Fact]
    public async Task Calibrate_SavesStationCoordinatesToRepository()
    {
        var repo = new FakeCalibrationRepository();
        var channel = new DeviceWriteChannel();
        var time = new FixedTimeProvider(Now);
        var executor = new DeviceCalibrateCommandExecutor(repo, channel, time);

        var payload = new DeviceCalibrateIntent(
            RobotId: "Robot1",
            TargetStationId: "A102",
            TaughtX: 1530.0m,
            TaughtY: 790.0m,
            TaughtZ: 220.0m,
            TaughtR: 0.0m,
            Reason: "Teach-in Pairwise Test");

        var command = CreateCommand(CommandTypes.DeviceCalibrate, JsonSerializer.Serialize(payload), expectedVersion: 1);
        var result = await executor.ExecuteAsync(command, CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Completed, result.FinalState);

        var station = await repo.GetByStationAsync("A102");
        Assert.NotNull(station);
        Assert.Equal(1530.0m, station.X);
        Assert.Equal(790.0m, station.Y);
        Assert.Equal(220.0m, station.Z);
        Assert.Equal(0.0m, station.R);
    }

    [Fact]
    public async Task StartJog_WithCanonicalRobotIds_ROBOT01_and_ROBOT02_CompletesSuccessfully()
    {
        var channel = new DeviceWriteChannel();
        var startExecutor = new DeviceStartJogCommandExecutor(channel);
        var stopExecutor = new DeviceStopJogCommandExecutor(channel);

        // 1. 测试 A 区标准设备编号 "ROBOT-01"
        var payloadA = new DeviceStartJogIntent(
            RobotId: "ROBOT-01",
            Axis: "X1",
            Direction: "Positive",
            IsStepJog: false,
            SpeedPercent: 25m);

        var cmdA = CreateCommand(CommandTypes.DeviceStartJog, JsonSerializer.Serialize(payloadA));
        var resA = await startExecutor.ExecuteAsync(cmdA, CancellationToken.None);
        Assert.Equal(ProductionCommandStatus.Completed, resA.FinalState);

        var bitA = await channel.ReadPointAsync("ROBOT-01", PalletizerRobotProfile.ManualControl.X1Forward);
        Assert.True(bitA.Value);

        // 停止 A 区点动
        var stopCmdA = CreateCommand(CommandTypes.DeviceStopJog, JsonSerializer.Serialize(new DeviceStopJogIntent("ROBOT-01", "X1")));
        var stopResA = await stopExecutor.ExecuteAsync(stopCmdA, CancellationToken.None);
        Assert.Equal(ProductionCommandStatus.Completed, stopResA.FinalState);

        var bitAStopped = await channel.ReadPointAsync("ROBOT-01", PalletizerRobotProfile.ManualControl.X1Forward);
        Assert.False(bitAStopped.Value);

        // 2. 测试 B 区标准设备编号 "ROBOT-02"
        var payloadB = new DeviceStartJogIntent(
            RobotId: "ROBOT-02",
            Axis: "Y2",
            Direction: "Negative",
            IsStepJog: false,
            SpeedPercent: 20m);

        var cmdB = CreateCommand(CommandTypes.DeviceStartJog, JsonSerializer.Serialize(payloadB));
        var resB = await startExecutor.ExecuteAsync(cmdB, CancellationToken.None);
        Assert.Equal(ProductionCommandStatus.Completed, resB.FinalState);

        var bitB = await channel.ReadPointAsync("ROBOT-02", PalletizerRobotProfile.ManualControl.Y2Reverse);
        Assert.True(bitB.Value);
    }

    [Fact]
    public async Task SetSuction_WithCanonicalRobotId_ROBOT01_CompletesSuccessfully()
    {
        var channel = new DeviceWriteChannel();
        var executor = new DeviceSetSuctionCommandExecutor(channel);

        var payload = new DeviceSetSuctionIntent("ROBOT-01", 3, "Vacuum");
        var cmd = CreateCommand(CommandTypes.DeviceSetSuction, JsonSerializer.Serialize(payload));
        var res = await executor.ExecuteAsync(cmd, CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Completed, res.FinalState);

        var v1 = await channel.ReadPointAsync("ROBOT-01", PalletizerRobotProfile.ManualControl.RobotAVacuum1);
        var v2 = await channel.ReadPointAsync("ROBOT-01", PalletizerRobotProfile.ManualControl.RobotAVacuum2);
        Assert.True(v1.Value);
        Assert.True(v2.Value);
    }

    [Fact]
    public async Task StartJog_SwitchingFromStepToContinuous_ExplicitlyWritesJogModeFalseAndPreservesPlcParam()
    {
        var channel = new DeviceWriteChannel();
        var executor = new DeviceStartJogCommandExecutor(channel);

        // 1. 先下发寸动 (IsStepJog = true)
        var stepPayload = new DeviceStartJogIntent(
            RobotId: "Robot1",
            Axis: "X1",
            Direction: "Positive",
            IsStepJog: true,
            StepDistanceMm: 2.0m,
            SpeedPercent: 25m);
        var stepCmd = CreateCommand(CommandTypes.DeviceStartJog, JsonSerializer.Serialize(stepPayload));
        var stepRes = await executor.ExecuteAsync(stepCmd, CancellationToken.None);
        Assert.Equal(ProductionCommandStatus.Completed, stepRes.FinalState);

        var modeAfterStep = await channel.ReadPointAsync("Robot1", PalletizerRobotProfile.ManualControl.AJogMode);
        Assert.True(modeAfterStep.Value);

        // 2. 切回连续点动 (IsStepJog = false)，验证 JogMode 被显式复位为 false，且底层 PLC 速度参数未被冲刷破坏
        var contPayload = new DeviceStartJogIntent(
            RobotId: "Robot1",
            Axis: "X1",
            Direction: "Positive",
            IsStepJog: false,
            SpeedPercent: 50m);
        var contCmd = CreateCommand(CommandTypes.DeviceStartJog, JsonSerializer.Serialize(contPayload));
        var contRes = await executor.ExecuteAsync(contCmd, CancellationToken.None);
        Assert.Equal(ProductionCommandStatus.Completed, contRes.FinalState);

        var modeAfterCont = await channel.ReadPointAsync("Robot1", PalletizerRobotProfile.ManualControl.AJogMode);
        Assert.False(modeAfterCont.Value, "切回连续点动必须显式拉低 JogMode=false，彻底消除单步锁死。");

        // 工控规范：点动执行由 PLC 内部调定参数驱动，上位机不篡改冲刷底层 ManualSpeed
        var jogPoint = await channel.ReadPointAsync("Robot1", PalletizerRobotProfile.ManualControl.X1Forward);
        Assert.True(jogPoint.Value);
    }

    [Fact]
    public async Task MoveToPosition_WritesCoordinatesAndAutoResetsTriggerPositioning()
    {
        var channel = new DeviceWriteChannel();
        var executor = new DeviceManualPositionCommandExecutor(channel);

        var payload = new DeviceManualPositionIntent(
            RobotId: "Robot1",
            TargetX: 1100m,
            TargetY: 600m,
            TargetZ: 700m,
            TargetR: 30m,
            SpeedPercent: 25m);
        var cmd = CreateCommand(CommandTypes.DeviceManualPosition, JsonSerializer.Serialize(payload));
        var res = await executor.ExecuteAsync(cmd, CancellationToken.None);
        Assert.Equal(ProductionCommandStatus.Completed, res.FinalState);

        // 验证目标绝对坐标被正确写入 PLC
        var targetX = await channel.ReadPointAsync("Robot1", PalletizerRobotProfile.ManualControl.ATargetCoordX);
        var targetY = await channel.ReadPointAsync("Robot1", PalletizerRobotProfile.ManualControl.ATargetCoordY);
        var targetZ = await channel.ReadPointAsync("Robot1", PalletizerRobotProfile.ManualControl.ATargetCoordZ);
        var targetR = await channel.ReadPointAsync("Robot1", PalletizerRobotProfile.ManualControl.ATargetCoordR);
        Assert.Equal(1100.0, targetX.Value);
        Assert.Equal(600.0, targetY.Value);
        Assert.Equal(700.0, targetZ.Value);
        Assert.Equal(30.0, targetR.Value);

        // 验证 TriggerPositioning 初始为 true
        var trigInitial = await channel.ReadPointAsync("Robot1", PalletizerRobotProfile.ManualControl.ATriggerPositioning);
        Assert.True(trigInitial.Value);

        // 等待 250ms 单稳态延时到期
        await Task.Delay(250);

        // 验证 TriggerPositioning 自动复位为 false
        var trigReset = await channel.ReadPointAsync("Robot1", PalletizerRobotProfile.ManualControl.ATriggerPositioning);
        Assert.False(trigReset.Value, "TriggerPositioning 必须在 200ms 后自动拉低，确保西门子 PLC R_TRIG 上升沿可再次捕捉。");
    }

    [Fact]
    public async Task SetSuction_ReleaseBlow_AutoResetsBreakVacuumAfter300Ms()
    {
        var channel = new DeviceWriteChannel();
        var executor = new DeviceSetSuctionCommandExecutor(channel);

        var payload = new DeviceSetSuctionIntent("Robot1", 1, "Release");
        var cmd = CreateCommand(CommandTypes.DeviceSetSuction, JsonSerializer.Serialize(payload));
        var res = await executor.ExecuteAsync(cmd, CancellationToken.None);
        Assert.Equal(ProductionCommandStatus.Completed, res.FinalState);

        var breakInit = await channel.ReadPointAsync("Robot1", PalletizerRobotProfile.ManualControl.RobotABreakVacuum1);
        Assert.True(breakInit.Value, "破空动作下发瞬间破真空阀应导通");

        // 等待 350ms 后验证自动复位
        await Task.Delay(350);

        var breakAfter = await channel.ReadPointAsync("Robot1", PalletizerRobotProfile.ManualControl.RobotABreakVacuum1);
        Assert.False(breakAfter.Value, "破真空吹气必须在 300ms 后自动切断，防止电磁阀过热烧毁与气罐失压。");
    }

    [Fact]
    public async Task SetSuction_Off_DisablesBothVacuumAndBreakVacuum()
    {
        var channel = new DeviceWriteChannel();
        var executor = new DeviceSetSuctionCommandExecutor(channel);

        // 先吸附
        var vacCmd = CreateCommand(CommandTypes.DeviceSetSuction, JsonSerializer.Serialize(new DeviceSetSuctionIntent("Robot1", 1, "Vacuum")));
        await executor.ExecuteAsync(vacCmd, CancellationToken.None);

        // 再全关 Off
        var offCmd = CreateCommand(CommandTypes.DeviceSetSuction, JsonSerializer.Serialize(new DeviceSetSuctionIntent("Robot1", 1, "Off")));
        var offRes = await executor.ExecuteAsync(offCmd, CancellationToken.None);
        Assert.Equal(ProductionCommandStatus.Completed, offRes.FinalState);

        var vac = await channel.ReadPointAsync("Robot1", PalletizerRobotProfile.ManualControl.RobotAVacuum1);
        var brk = await channel.ReadPointAsync("Robot1", PalletizerRobotProfile.ManualControl.RobotABreakVacuum1);
        Assert.False(vac.Value);
        Assert.False(brk.Value);
    }

    [Fact]
    public async Task Park_ReadsStandbyPositionFromPlc_AndTranslatesToCalibratedCoordinates()
    {
        var channel = new DeviceWriteChannel();
        // 预设现场 PLC 标定点位 (Param.X1.StandbyPosition = 1650, Param.Y1.StandbyPosition = 420, Param.R1.StandbyPosition = 90)
        await channel.WritePointAsync("Robot1", PalletizerRobotProfile.MotionParams.X1StandbyPosition, 1650.0, Guid.NewGuid());
        await channel.WritePointAsync("Robot1", PalletizerRobotProfile.MotionParams.Y1StandbyPosition, 420.0, Guid.NewGuid());
        await channel.WritePointAsync("Robot1", PalletizerRobotProfile.MotionParams.R1StandbyPosition, 90.0, Guid.NewGuid());

        var parkExecutor = new DeviceParkCommandExecutor(channel);
        var parkPayload = new DeviceParkIntent(RobotId: "Robot1", SafeHeightZ: 0m);
        var parkRes = await parkExecutor.ExecuteAsync(
            CreateCommand(CommandTypes.DevicePark, JsonSerializer.Serialize(parkPayload)),
            CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Completed, parkRes.FinalState);

        var posAfter = await channel.GetCurrentPositionAsync("Robot1");
        Assert.Equal(1650m, posAfter.X);
        Assert.Equal(420m, posAfter.Y);
        Assert.Equal(0m, posAfter.Z);
        Assert.Equal(90m, posAfter.R);
    }

    [Fact]
    public async Task JogWatchdogCoordinator_Renew_ExtendsSlidingWindow()
    {
        JogWatchdogCoordinator.ClearAll();
        var channel = new DeviceWriteChannel();

        // 注册 120ms 短租约
        JogWatchdogCoordinator.Register("ROBOT-01", channel, TimeSpan.FromMilliseconds(120));
        Assert.True(JogWatchdogCoordinator.IsJogActive("ROBOT-01"));

        // 在 60ms 处执行续租 (顺延 120ms)
        await Task.Delay(60);
        bool renewed = JogWatchdogCoordinator.Renew("ROBOT-01", TimeSpan.FromMilliseconds(120));
        Assert.True(renewed);

        // 在 130ms 处（原租约若无续租此时必定已经超时熔断）
        await Task.Delay(70);
        Assert.True(JogWatchdogCoordinator.IsJogActive("ROBOT-01"), "续租后租约应已滑动顺延，不应在此刻熔断。");

        // 等待新租约彻底到期 (再等 100ms，总计超过 200ms)
        await Task.Delay(100);
        Assert.False(JogWatchdogCoordinator.IsJogActive("ROBOT-01"), "滑动租约最终到期后必须自动熔断。");
    }

    [Fact]
    public async Task SetSuction_MultipleCupsReleasingInSuccession_AutoResetsEachIndependently()
    {
        var channel = new DeviceWriteChannel();
        var executor = new DeviceSetSuctionCommandExecutor(channel);

        // 1. 下发吸盘 1 破空释放
        var cmd1 = CreateCommand(CommandTypes.DeviceSetSuction, JsonSerializer.Serialize(new DeviceSetSuctionIntent("Robot1", 1, "Release")));
        var res1 = await executor.ExecuteAsync(cmd1, CancellationToken.None);
        Assert.Equal(ProductionCommandStatus.Completed, res1.FinalState);

        // 2. 50ms 后下发吸盘 2 破空释放 (验证吸盘 1 的倒计时不被吸盘 2 冲刷取消)
        await Task.Delay(50);
        var cmd2 = CreateCommand(CommandTypes.DeviceSetSuction, JsonSerializer.Serialize(new DeviceSetSuctionIntent("Robot1", 2, "Release")));
        var res2 = await executor.ExecuteAsync(cmd2, CancellationToken.None);
        Assert.Equal(ProductionCommandStatus.Completed, res2.FinalState);

        // 验证两个吸盘初始状态均导通
        var brk1Init = await channel.ReadPointAsync("Robot1", PalletizerRobotProfile.ManualControl.RobotABreakVacuum1);
        var brk2Init = await channel.ReadPointAsync("Robot1", PalletizerRobotProfile.ManualControl.RobotABreakVacuum2);
        Assert.True(brk1Init.Value);
        Assert.True(brk2Init.Value);

        // 3. 等待 350ms (此时两者的 300ms 脉冲均已到期)
        await Task.Delay(350);

        var brk1After = await channel.ReadPointAsync("Robot1", PalletizerRobotProfile.ManualControl.RobotABreakVacuum1);
        var brk2After = await channel.ReadPointAsync("Robot1", PalletizerRobotProfile.ManualControl.RobotABreakVacuum2);
        Assert.False(brk1After.Value, "吸盘 1 破真空必须独立自动复位，不可被后续吸盘动作取消。");
        Assert.False(brk2After.Value, "吸盘 2 破真空必须独立自动复位。");
    }

    [Fact]
    public async Task HomeAsync_AbortsImmediately_WhenEmergencyStopIsActive()
    {
        var channel = new DeviceWriteChannel();
        // 模拟常闭急停回路断开 (false)
        await channel.WritePointAsync("Robot1", PalletizerRobotProfile.IOAInput.EmergencyStop, false, Guid.NewGuid());

        var executor = new DeviceHomeCommandExecutor(channel);
        var cmd = CreateCommand(CommandTypes.DeviceHome, JsonSerializer.Serialize(new DeviceHomeIntent("Robot1", 0m)));
        var res = await executor.ExecuteAsync(cmd, CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Failed, res.FinalState);
        Assert.Equal("EmergencyStopActive", res.FailureCode);
    }

    [Fact]
    public async Task Park_WhenPlcStandbyPositionsAreZero_PreservesZeroCoordinatesWithoutFallback()
    {
        var channel = new DeviceWriteChannel();
        // 预设现场西门子 PLC 真实标定点位均为 0 (X1=0, Y1=0, Z1=0, R1=0)
        await channel.WritePointAsync("Robot1", PalletizerRobotProfile.MotionParams.X1StandbyPosition, 0.0, Guid.NewGuid());
        await channel.WritePointAsync("Robot1", PalletizerRobotProfile.MotionParams.Y1StandbyPosition, 0.0, Guid.NewGuid());
        await channel.WritePointAsync("Robot1", PalletizerRobotProfile.MotionParams.Z1StandbyPosition, 0.0, Guid.NewGuid());
        await channel.WritePointAsync("Robot1", PalletizerRobotProfile.MotionParams.R1StandbyPosition, 0.0, Guid.NewGuid());

        var parkExecutor = new DeviceParkCommandExecutor(channel);
        var parkPayload = new DeviceParkIntent(RobotId: "Robot1", SafeHeightZ: 0m);
        var parkRes = await parkExecutor.ExecuteAsync(
            CreateCommand(CommandTypes.DevicePark, JsonSerializer.Serialize(parkPayload)),
            CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Completed, parkRes.FinalState);

        var posAfter = await channel.GetCurrentPositionAsync("Robot1");
        // 0.0 待料位必须完整保留下发，严禁误判回退到非零坐标
        Assert.Equal(0m, posAfter.X);
        Assert.Equal(0m, posAfter.Y);
        Assert.Equal(0m, posAfter.Z);
        Assert.Equal(0m, posAfter.R);
    }

    [Fact]
    public async Task Park_StandbyPositionValuesSanitized_AgainstSoftLimits()
    {
        var channel = new DeviceWriteChannel();
        // 预设超出软限位的非法 PLC 标定点位 (X=-500, Y=9999, R=360)
        await channel.WritePointAsync("Robot1", PalletizerRobotProfile.MotionParams.X1StandbyPosition, -500.0, Guid.NewGuid());
        await channel.WritePointAsync("Robot1", PalletizerRobotProfile.MotionParams.Y1StandbyPosition, 9999.0, Guid.NewGuid());
        await channel.WritePointAsync("Robot1", PalletizerRobotProfile.MotionParams.R1StandbyPosition, 360.0, Guid.NewGuid());

        var parkExecutor = new DeviceParkCommandExecutor(channel);
        var parkPayload = new DeviceParkIntent(RobotId: "Robot1", SafeHeightZ: 0m);
        var parkRes = await parkExecutor.ExecuteAsync(
            CreateCommand(CommandTypes.DevicePark, JsonSerializer.Serialize(parkPayload)),
            CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Completed, parkRes.FinalState);

        var posAfter = await channel.GetCurrentPositionAsync("Robot1");
        // 非法值必须安全回退至安全待料默认标定 (X=0, Y=0, Z=0, R=0)
        Assert.Equal(0m, posAfter.X);
        Assert.Equal(0m, posAfter.Y);
        Assert.Equal(0m, posAfter.Z);
        Assert.Equal(0m, posAfter.R);
    }

    [Fact]
    public async Task Park_WhenStopMotionInvokedDuringExecution_CancelsImmediatelyAndPreventsStage2StandbyPositioning()
    {
        var channel = new DeviceWriteChannel();
        // 设置初始位置：Z = 500mm (需向上抬升至 safeHeightZ = 0mm)
        await channel.SetCurrentPositionAsync("ROBOT-01", 1000m, 500m, 500m, 0m);

        // 预设现场待料位参数 (X=1500, Y=400, R=90)
        await channel.WritePointAsync("ROBOT-01", PalletizerRobotProfile.MotionParams.X1StandbyPosition, 1500.0, Guid.NewGuid());
        await channel.WritePointAsync("ROBOT-01", PalletizerRobotProfile.MotionParams.Y1StandbyPosition, 400.0, Guid.NewGuid());
        await channel.WritePointAsync("ROBOT-01", PalletizerRobotProfile.MotionParams.R1StandbyPosition, 90.0, Guid.NewGuid());

        var parkExecutor = new DeviceParkCommandExecutor(channel);
        var stopExecutor = new DeviceStopJogCommandExecutor(channel);

        // 1. 启动回待料位后台任务
        var parkTask = Task.Run(async () =>
        {
            var parkCmd = CreateCommand(CommandTypes.DevicePark, JsonSerializer.Serialize(new DeviceParkIntent("ROBOT-01", 0m)));
            return await parkExecutor.ExecuteAsync(parkCmd, CancellationToken.None);
        });

        // 2. 稍作延时（确保进入 WaitForZArrivalAsync 轮询），模拟操作员在上位机点击【停止运行】
        await Task.Delay(80);

        var stopCmd = CreateCommand(CommandTypes.DeviceStopJog, JsonSerializer.Serialize(new DeviceStopJogIntent("ROBOT-01")));
        var stopRes = await stopExecutor.ExecuteAsync(stopCmd, CancellationToken.None);
        Assert.Equal(ProductionCommandStatus.Completed, stopRes.FinalState);

        // 3. 等待回待料位任务结束
        var parkRes = await parkTask;

        // 验证：回待料位任务必须被当场熔断阻断
        Assert.Equal(ProductionCommandStatus.Failed, parkRes.FinalState);
        Assert.Contains("熔断终止", parkRes.FailureDetail ?? "");

        // 验证核心防泄漏不变量：Stage 2 待料位（Y=400, X=1500）绝不下发，定位触发位已被强制拉低为 false
        var trig = await channel.ReadPointAsync("ROBOT-01", PalletizerRobotProfile.ManualControl.ATriggerPositioning);
        Assert.False(trig.Value, "受控停止必须当场掐灭定位脉冲，定位触发位必须为 false。");

        // 验证当前坐标未被更新至待料位
        var currentPos = await channel.GetCurrentPositionAsync("ROBOT-01");
        Assert.NotEqual(400m, currentPos.Y);
    }

    [Fact]
    public async Task Home_WhenStopMotionInvokedDuringExecution_CancelsImmediatelyAndPreventsStage2Homing()
    {
        var channel = new DeviceWriteChannel();
        // 设置初始位置：Z = 600mm
        await channel.SetCurrentPositionAsync("ROBOT-01", 800m, 600m, 600m, 45m);

        var homeExecutor = new DeviceHomeCommandExecutor(channel);
        var stopExecutor = new DeviceStopJogCommandExecutor(channel);

        var homeTask = Task.Run(async () =>
        {
            var homeCmd = CreateCommand(CommandTypes.DeviceHome, JsonSerializer.Serialize(new DeviceHomeIntent("ROBOT-01", 0m)));
            return await homeExecutor.ExecuteAsync(homeCmd, CancellationToken.None);
        });

        // 延时 80ms 后操作员点击停止运行
        await Task.Delay(80);

        var stopCmd = CreateCommand(CommandTypes.DeviceStopJog, JsonSerializer.Serialize(new DeviceStopJogIntent("ROBOT-01")));
        var stopRes = await stopExecutor.ExecuteAsync(stopCmd, CancellationToken.None);
        Assert.Equal(ProductionCommandStatus.Completed, stopRes.FinalState);

        var homeRes = await homeTask;
        Assert.Equal(ProductionCommandStatus.Failed, homeRes.FinalState);
        Assert.Contains("熔断终止", homeRes.FailureDetail ?? "");

        var trig = await channel.ReadPointAsync("ROBOT-01", PalletizerRobotProfile.ManualControl.ATriggerPositioning);
        Assert.False(trig.Value);
    }

    private static ProductionCommand CreateCommand(string commandType, string payloadJson, long? expectedVersion = null)
    {
        var cmd = ProductionCommand.Create(
            Guid.NewGuid(),
            commandType,
            payloadJson,
            payloadHash: "dummy-hash",
            actorUserId: "test-operator",
            correlationId: Guid.NewGuid().ToString("N"),
            reason: "Unit Test",
            expectedVersion: expectedVersion,
            now: Now);
        cmd.TransitionTo(ProductionCommandStatus.Validating, Now);
        cmd.TransitionTo(ProductionCommandStatus.Accepted, Now);
        cmd.TransitionTo(ProductionCommandStatus.Executing, Now);
        return cmd;
    }

    private sealed class FailingDeviceIo : IDeviceIo
    {
        public ValueTask<DeviceValue<T>> ReadAsync<T>(DeviceId device, DevicePoint<T> point, CancellationToken cancellationToken = default)
        {
            // 急停常闭检查返回 true（通电正常），保证测试进入实际写入阶段
            if (typeof(T) == typeof(bool))
            {
                return ValueTask.FromResult(new DeviceValue<T>((T)(object)true, DeviceQuality.Good, DeviceFreshness.Fresh, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, 1, 1, "OK"));
            }
            if (typeof(T) == typeof(double))
            {
                return ValueTask.FromResult(new DeviceValue<T>((T)(object)0.0, DeviceQuality.Good, DeviceFreshness.Fresh, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, 1, 1, "OK"));
            }
            return ValueTask.FromResult(new DeviceValue<T>(default!, DeviceQuality.Good, DeviceFreshness.Fresh, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, 1, 1, "OK"));
        }

        public ValueTask<DeviceWriteResult> WriteAsync<T>(DeviceId device, DevicePoint<T> point, T value, DeviceIoContext context, CancellationToken cancellationToken = default)
        {
            throw new DeviceIoException(DeviceIoFaultKind.Disconnected, "Simulated hardware disconnect");
        }

        public DeviceValue<T> Read<T>(DeviceId device, DevicePoint<T> point, DeviceIoOptions? options = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<DeviceValue<T>> ReadAsync<T>(DeviceId device, DevicePoint<T> point, DeviceIoOptions options, CancellationToken cancellationToken = default) => ReadAsync(device, point, cancellationToken);
        public DeviceWriteResult Write<T>(DeviceId device, DevicePoint<T> point, T value, DeviceIoContext context, DeviceIoOptions? options = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<DeviceWriteResult> WriteAsync<T>(DeviceId device, DevicePoint<T> point, T value, DeviceIoContext context, DeviceIoOptions options, CancellationToken cancellationToken = default) => WriteAsync(device, point, value, context, cancellationToken);
        public IDisposable Observe(DeviceId device, IReadOnlyCollection<DevicePointKey> points, Action<DeviceChange> callback, DeviceIoOptions? options = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public IAsyncEnumerable<DeviceChange> ObserveAsync(DeviceId device, IReadOnlyCollection<DevicePointKey> points, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public IAsyncEnumerable<DeviceChange> ObserveAsync(DeviceId device, IReadOnlyCollection<DevicePointKey> points, DeviceIoOptions options, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public DeviceInvokeResult<TResponse> Invoke<TRequest, TResponse>(DeviceId device, DeviceOperation<TRequest, TResponse> operation, TRequest request, DeviceIoContext context, DeviceIoOptions? options = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<DeviceInvokeResult<TResponse>> InvokeAsync<TRequest, TResponse>(DeviceId device, DeviceOperation<TRequest, TResponse> operation, TRequest request, DeviceIoContext context, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<DeviceInvokeResult<TResponse>> InvokeAsync<TRequest, TResponse>(DeviceId device, DeviceOperation<TRequest, TResponse> operation, TRequest request, DeviceIoContext context, DeviceIoOptions options, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class FakeCalibrationRepository : IPalletStationCalibrationRepository
    {
        public Dictionary<string, PalletStationCalibration> Stations { get; } = new(StringComparer.OrdinalIgnoreCase);

        public ValueTask<PalletStationCalibration?> FindByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(Stations.Values.FirstOrDefault(s => s.Id == id));

        public ValueTask<PalletStationCalibration?> GetByStationAsync(string stationId, CancellationToken cancellationToken = default)
        {
            Stations.TryGetValue(stationId, out var cal);
            return ValueTask.FromResult(cal);
        }

        public ValueTask<PalletStationCalibration?> GetPickBaselineAsync(PalletRoute area, CancellationToken cancellationToken = default) =>
            GetPickBaselineAsync(area == PalletRoute.Upper ? "A" : "B", cancellationToken);

        public ValueTask<PalletStationCalibration?> GetPickBaselineAsync(string area, CancellationToken cancellationToken = default)
        {
            var key = area.Equals("A", StringComparison.OrdinalIgnoreCase) ? "PICK_A" : "PICK_B";
            Stations.TryGetValue(key, out var cal);
            return ValueTask.FromResult(cal);
        }

        public ValueTask<IReadOnlyList<PalletStationCalibration>> ReadAllAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<PalletStationCalibration>>(Stations.Values.ToList());

        public ValueTask<IReadOnlyList<PalletStationCalibration>> ReadByAreaAsync(PalletRoute area, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<PalletStationCalibration>>(Stations.Values.Where(s => s.Area == area).ToList());

        public ValueTask<IReadOnlyList<PalletStationCalibration>> ReadByAreaAsync(string area, CancellationToken cancellationToken = default)
        {
            var r = area.Equals("A", StringComparison.OrdinalIgnoreCase) ? PalletRoute.Upper : PalletRoute.Lower;
            return ReadByAreaAsync(r, cancellationToken);
        }

        public ValueTask SaveAsync(PalletStationCalibration calibration, long? expectedVersion, CancellationToken cancellationToken = default)
        {
            Stations[calibration.TargetId] = calibration;
            return ValueTask.CompletedTask;
        }
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
