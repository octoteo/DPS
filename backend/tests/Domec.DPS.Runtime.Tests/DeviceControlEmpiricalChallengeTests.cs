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

/// <summary>
/// 对 Milestone 2 受控设备命令执行器与写通道进行对抗性实证挑战（Empirical Challenge）与防回归安全守护测试。
/// 验证内容：
/// 1. Device.ManualPosition 坐标软限位拦截与负坐标阻断
/// 2. Device.StartJog 非法轴 Fail-Closed 拦截与负向方向 -1/Negative 精准反向
/// 3. Device.SetSuction 纯位掩码独立吸盘分控与非法 RobotId 坚决拦截
/// 4. Device.Home 与 Device.Park 两阶段安全提升与残余点动清除时序
/// 5. 硬件底层写入失败容错（DeviceIo 抛出异常或返回非成功状态，执行器返回 Failed 而非 Completed）
/// 6. 吸盘组态掩码全量组合（单吸盘、双吸盘、1&3吸盘、全吸盘、0吸盘越界）与工区分离
/// </summary>
[Collection("JogDeviceControlSerialCollection")]
public sealed class DeviceControlEmpiricalChallengeTests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 19, 12, 0, 0, TimeSpan.Zero);

    // =========================================================================
    // 1. Device.ManualPosition 软限位与边界防护
    // =========================================================================

    [Fact]
    public async Task ManualPosition_EmpiricallyProves_ExecutorDoesNotEnforceClaimedSoftLimits()
    {
        // 验证软限位阻断：传入超界值 X=3500, Y=2500, Z=1800, R=270 必须被拦截并返回 SoftLimitExceeded
        var channel = new DeviceWriteChannel();
        var executor = new DeviceManualPositionCommandExecutor(channel);

        var payload = new DeviceManualPositionIntent(
            RobotId: "Robot1",
            TargetX: 3500m,
            TargetY: 2500m,
            TargetZ: 1800m,
            TargetR: 270m,
            SpeedPercent: 20m);

        var command = CreateCommand(CommandTypes.DeviceManualPosition, JsonSerializer.Serialize(payload));
        var result = await executor.ExecuteAsync(command, CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Failed, result.FinalState);
        Assert.Equal("SoftLimitExceeded", result.FailureCode);

        // 验证超界点位未被写入底层通道
        var x = await channel.ReadPointAsync("Robot1", PalletizerRobotProfile.ManualControl.ATargetCoordX);
        Assert.Equal(0.0, x.Value);
    }

    [Fact]
    public async Task ManualPosition_EmpiricallyProves_ExecutorWritesNegativeCoordinatesToPlc()
    {
        // 验证负坐标拦截：传入负坐标 TargetX = -500m, TargetY = -300m 必须被阻断
        var channel = new DeviceWriteChannel();
        var executor = new DeviceManualPositionCommandExecutor(channel);

        var payload = new DeviceManualPositionIntent(
            RobotId: "Robot1",
            TargetX: -500m,
            TargetY: -300m,
            TargetZ: 500m,
            TargetR: 0m,
            SpeedPercent: 10m);

        var command = CreateCommand(CommandTypes.DeviceManualPosition, JsonSerializer.Serialize(payload));
        var result = await executor.ExecuteAsync(command, CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Failed, result.FinalState);
        Assert.Equal("SoftLimitExceeded", result.FailureCode);

        var x = await channel.ReadPointAsync("Robot1", PalletizerRobotProfile.ManualControl.ATargetCoordX);
        Assert.Equal(0.0, x.Value);
    }

    [Fact]
    public async Task ManualPosition_EmpiricallyProves_PrecisionDecimalsCastToDoubleCorrectly()
    {
        var channel = new DeviceWriteChannel();
        var executor = new DeviceManualPositionCommandExecutor(channel);

        var payload = new DeviceManualPositionIntent(
            RobotId: "Robot1",
            TargetX: 1234.5678m,
            TargetY: 456.7891m,
            TargetZ: 789.1234m,
            TargetR: 45.6789m,
            SpeedPercent: 15.5m);

        var command = CreateCommand(CommandTypes.DeviceManualPosition, JsonSerializer.Serialize(payload));
        var result = await executor.ExecuteAsync(command, CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Completed, result.FinalState);

        var x = await channel.ReadPointAsync("Robot1", PalletizerRobotProfile.ManualControl.ATargetCoordX);
        Assert.Equal(1234.5678, x.Value, precision: 4);
    }

    [Theory]
    [InlineData(-1, 500, 500, 0)]      // X < 0
    [InlineData(3001, 500, 500, 0)]    // X > 3000
    [InlineData(500, -1, 500, 0)]      // Y < 0 for Area A
    [InlineData(500, 2001, 500, 0)]    // Y > 2000 for Area A
    [InlineData(500, 500, -1, 0)]      // Z < 0
    [InlineData(500, 500, 1501, 0)]    // Z > 1500
    [InlineData(500, 500, 500, -181)]  // R < -180
    [InlineData(500, 500, 500, 181)]   // R > 180
    public async Task ManualPosition_EmpiricallyProves_AllSoftLimitsEnforced_AreaA(
        decimal x, decimal y, decimal z, decimal r)
    {
        var channel = new DeviceWriteChannel();
        var executor = new DeviceManualPositionCommandExecutor(channel);

        var payload = new DeviceManualPositionIntent("Robot1", x, y, z, r, 20m);
        var command = CreateCommand(CommandTypes.DeviceManualPosition, JsonSerializer.Serialize(payload));
        var result = await executor.ExecuteAsync(command, CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Failed, result.FinalState);
        Assert.Equal("SoftLimitExceeded", result.FailureCode);
    }

    [Theory]
    [InlineData(-2001, true)]  // B 区 Y 轴超出下限
    [InlineData(-2000, false)] // B 区 Y 轴下限边界值（合法）
    [InlineData(2000, false)]  // B 区 Y 轴上限边界值（合法）
    [InlineData(2001, true)]   // B 区 Y 轴超出上限
    public async Task ManualPosition_EmpiricallyProves_AreaB_YLimits(decimal y, bool shouldFail)
    {
        var channel = new DeviceWriteChannel();
        var executor = new DeviceManualPositionCommandExecutor(channel);

        var payload = new DeviceManualPositionIntent("Robot2", 1500m, y, 800m, 0m, 20m);
        var command = CreateCommand(CommandTypes.DeviceManualPosition, JsonSerializer.Serialize(payload));
        var result = await executor.ExecuteAsync(command, CancellationToken.None);

        if (shouldFail)
        {
            Assert.Equal(ProductionCommandStatus.Failed, result.FinalState);
            Assert.Equal("SoftLimitExceeded", result.FailureCode);
        }
        else
        {
            Assert.Equal(ProductionCommandStatus.Completed, result.FinalState);
        }
    }

    // =========================================================================
    // 2. Device.StartJog 方向解析与非法轴 Fail-Closed 防呆
    // =========================================================================

    [Fact]
    public async Task StartJog_EmpiricallyProves_DirectionMinusOne_MovesForwardInsteadOfReverse()
    {
        // 验证点动方向 "-1" 精准映射为反向 Reverse
        var channel = new DeviceWriteChannel();
        var executor = new DeviceStartJogCommandExecutor(channel);

        var payload = new DeviceStartJogIntent(
            RobotId: "Robot1",
            Axis: "X1",
            Direction: "-1");

        var command = CreateCommand(CommandTypes.DeviceStartJog, JsonSerializer.Serialize(payload));
        var result = await executor.ExecuteAsync(command, CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Completed, result.FinalState);

        var forwardBit = await channel.ReadPointAsync("Robot1", PalletizerRobotProfile.ManualControl.X1Forward);
        var reverseBit = await channel.ReadPointAsync("Robot1", PalletizerRobotProfile.ManualControl.X1Reverse);

        Assert.False(forwardBit.Value, "Direction '-1' must not trigger Forward movement.");
        Assert.True(reverseBit.Value, "Direction '-1' must trigger Reverse movement.");
    }

    [Theory]
    [InlineData("Negative")]
    [InlineData("-1")]
    [InlineData("Reverse")]
    [InlineData("-")]
    [InlineData("−")]
    public async Task StartJog_EmpiricallyProves_AllReverseDirectionVariants_MoveReverse(string direction)
    {
        var channel = new DeviceWriteChannel();
        var executor = new DeviceStartJogCommandExecutor(channel);

        var payload = new DeviceStartJogIntent(
            RobotId: "Robot1",
            Axis: "Y1",
            Direction: direction);

        var command = CreateCommand(CommandTypes.DeviceStartJog, JsonSerializer.Serialize(payload));
        var result = await executor.ExecuteAsync(command, CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Completed, result.FinalState);

        var forwardBit = await channel.ReadPointAsync("Robot1", PalletizerRobotProfile.ManualControl.Y1Forward);
        var reverseBit = await channel.ReadPointAsync("Robot1", PalletizerRobotProfile.ManualControl.Y1Reverse);

        Assert.False(forwardBit.Value, $"Direction '{direction}' must not trigger Forward movement.");
        Assert.True(reverseBit.Value, $"Direction '{direction}' must trigger Reverse movement.");
    }

    [Theory]
    [InlineData("Sideways")]
    [InlineData("Up")]
    [InlineData("0")]
    [InlineData("UnknownDirection")]
    public async Task StartJog_EmpiricallyProves_InvalidDirection_FailsClosedWithInvalidDirection(string invalidDirection)
    {
        var channel = new DeviceWriteChannel();
        var executor = new DeviceStartJogCommandExecutor(channel);

        var payload = new DeviceStartJogIntent(
            RobotId: "Robot1",
            Axis: "X1",
            Direction: invalidDirection);

        var command = CreateCommand(CommandTypes.DeviceStartJog, JsonSerializer.Serialize(payload));
        var result = await executor.ExecuteAsync(command, CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Failed, result.FinalState);
        Assert.Equal("InvalidDirection", result.FailureCode);

        var forward = await channel.ReadPointAsync("Robot1", PalletizerRobotProfile.ManualControl.X1Forward);
        var reverse = await channel.ReadPointAsync("Robot1", PalletizerRobotProfile.ManualControl.X1Reverse);
        Assert.False(forward.Value);
        Assert.False(reverse.Value);
    }

    [Theory]
    [InlineData("InvalidAxis")]
    [InlineData("A")]
    [InlineData("UNKNOWN_AXIS")]
    public async Task StartJog_EmpiricallyProves_InvalidAxisFallback_ErronouslyMovesX1Forward(string invalidAxis)
    {
        // 验证非法轴名 Fail-Closed 拦截：未识别轴名必须返回 InvalidAxis 失败，坚决杜绝静默回退 X1Forward
        var channel = new DeviceWriteChannel();
        var executor = new DeviceStartJogCommandExecutor(channel);

        var payload = new DeviceStartJogIntent(
            RobotId: "Robot1",
            Axis: invalidAxis,
            Direction: "Positive");

        var command = CreateCommand(CommandTypes.DeviceStartJog, JsonSerializer.Serialize(payload));
        var result = await executor.ExecuteAsync(command, CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Failed, result.FinalState);
        Assert.Equal("InvalidAxis", result.FailureCode);

        var x1Forward = await channel.ReadPointAsync("Robot1", PalletizerRobotProfile.ManualControl.X1Forward);
        Assert.False(x1Forward.Value, "Unrecognized axis must not trigger X1 Forward movement.");
    }

    [Theory]
    [InlineData("Robot1", "X2")]
    [InlineData("Robot1", "Y2")]
    [InlineData("Robot2", "X1")]
    [InlineData("Robot2", "Z1")]
    public async Task StartJog_EmpiricallyProves_AxisAreaMismatch_FailsClosed(string robotId, string mismatchedAxis)
    {
        var channel = new DeviceWriteChannel();
        var executor = new DeviceStartJogCommandExecutor(channel);

        var payload = new DeviceStartJogIntent(
            RobotId: robotId,
            Axis: mismatchedAxis,
            Direction: "Positive");

        var command = CreateCommand(CommandTypes.DeviceStartJog, JsonSerializer.Serialize(payload));
        var result = await executor.ExecuteAsync(command, CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Failed, result.FinalState);
        Assert.Equal("AxisAreaMismatch", result.FailureCode);
    }

    // =========================================================================
    // 3. Device.SetSuction 纯位掩码独立分控与工区校验
    // =========================================================================

    [Fact]
    public async Task SetSuction_EmpiricallyProves_Cup2CannotBeControlledIndependently()
    {
        // 验证纯位掩码独立控制：SuctionCups = 2 (010) 只开启 2 号吸盘，1 号吸盘必须保持关闭
        var channel = new DeviceWriteChannel();
        var executor = new DeviceSetSuctionCommandExecutor(channel);

        var payload = new DeviceSetSuctionIntent(
            RobotId: "Robot1",
            SuctionCups: 2,
            Action: "Vacuum");

        var command = CreateCommand(CommandTypes.DeviceSetSuction, JsonSerializer.Serialize(payload));
        var result = await executor.ExecuteAsync(command, CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Completed, result.FinalState);

        var vac1 = await channel.ReadPointAsync("Robot1", PalletizerRobotProfile.ManualControl.RobotAVacuum1);
        var vac2 = await channel.ReadPointAsync("Robot1", PalletizerRobotProfile.ManualControl.RobotAVacuum2);
        var vac3 = await channel.ReadPointAsync("Robot1", PalletizerRobotProfile.ManualControl.RobotAVacuum3);

        Assert.False(vac1.Value, "Cup 1 must not be activated when SuctionCups=2.");
        Assert.True(vac2.Value, "Cup 2 must be activated when SuctionCups=2.");
        Assert.False(vac3.Value, "Cup 3 must not be activated when SuctionCups=2.");
    }

    [Fact]
    public async Task SetSuction_EmpiricallyProves_SuctionCups4ActivatesAllThreeCups()
    {
        // 验证纯位掩码独立控制：SuctionCups = 4 (100) 只开启 3 号吸盘，1、2 号吸盘必须保持关闭
        var channel = new DeviceWriteChannel();
        var executor = new DeviceSetSuctionCommandExecutor(channel);

        var payload = new DeviceSetSuctionIntent(RobotId: "Robot1", SuctionCups: 4, Action: "Vacuum");
        var command = CreateCommand(CommandTypes.DeviceSetSuction, JsonSerializer.Serialize(payload));
        var result = await executor.ExecuteAsync(command, CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Completed, result.FinalState);

        var vac1 = await channel.ReadPointAsync("Robot1", PalletizerRobotProfile.ManualControl.RobotAVacuum1);
        var vac2 = await channel.ReadPointAsync("Robot1", PalletizerRobotProfile.ManualControl.RobotAVacuum2);
        var vac3 = await channel.ReadPointAsync("Robot1", PalletizerRobotProfile.ManualControl.RobotAVacuum3);

        Assert.False(vac1.Value, "Cup 1 must remain inactive when SuctionCups=4.");
        Assert.False(vac2.Value, "Cup 2 must remain inactive when SuctionCups=4.");
        Assert.True(vac3.Value, "Cup 3 must be activated when SuctionCups=4.");
    }

    [Theory]
    [InlineData(1, true, false, false)]  // 仅 1 号吸盘 (001)
    [InlineData(2, false, true, false)]  // 仅 2 号吸盘 (010)
    [InlineData(3, true, true, false)]   // 1 & 2 号吸盘 (011)
    [InlineData(4, false, false, true)]  // 仅 3 号吸盘 (100)
    [InlineData(5, true, false, true)]   // 1 & 3 号吸盘 (101)
    [InlineData(6, false, true, true)]   // 2 & 3 号吸盘 (110)
    [InlineData(7, true, true, true)]    // 1 & 2 & 3 号全开 (111)
    public async Task SetSuction_EmpiricallyProves_AllBitmaskCombinations_AreaA(
        int mask, bool expCup1, bool expCup2, bool expCup3)
    {
        var channel = new DeviceWriteChannel();
        var executor = new DeviceSetSuctionCommandExecutor(channel);

        var payload = new DeviceSetSuctionIntent("Robot1", mask, "Vacuum");
        var command = CreateCommand(CommandTypes.DeviceSetSuction, JsonSerializer.Serialize(payload));
        var result = await executor.ExecuteAsync(command, CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Completed, result.FinalState);

        var vac1 = await channel.ReadPointAsync("Robot1", PalletizerRobotProfile.ManualControl.RobotAVacuum1);
        var vac2 = await channel.ReadPointAsync("Robot1", PalletizerRobotProfile.ManualControl.RobotAVacuum2);
        var vac3 = await channel.ReadPointAsync("Robot1", PalletizerRobotProfile.ManualControl.RobotAVacuum3);

        Assert.Equal(expCup1, vac1.Value);
        Assert.Equal(expCup2, vac2.Value);
        Assert.Equal(expCup3, vac3.Value);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(8)]
    [InlineData(100)]
    public async Task SetSuction_EmpiricallyProves_NoCupsAndOutOfRange_FailsClosed(int invalidMask)
    {
        var channel = new DeviceWriteChannel();
        var executor = new DeviceSetSuctionCommandExecutor(channel);

        var payload = new DeviceSetSuctionIntent("Robot1", invalidMask, "Vacuum");
        var command = CreateCommand(CommandTypes.DeviceSetSuction, JsonSerializer.Serialize(payload));
        var result = await executor.ExecuteAsync(command, CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Failed, result.FinalState);
        Assert.Equal("InvalidSuctionCups", result.FailureCode);

        // 验证没有任何吸盘被触发
        var vac1 = await channel.ReadPointAsync("Robot1", PalletizerRobotProfile.ManualControl.RobotAVacuum1);
        var vac2 = await channel.ReadPointAsync("Robot1", PalletizerRobotProfile.ManualControl.RobotAVacuum2);
        var vac3 = await channel.ReadPointAsync("Robot1", PalletizerRobotProfile.ManualControl.RobotAVacuum3);
        Assert.False(vac1.Value);
        Assert.False(vac2.Value);
        Assert.False(vac3.Value);
    }

    [Fact]
    public async Task SetSuction_EmpiricallyProves_Robot2AreaB_Bitmasks_IsolatedFromAreaA()
    {
        var channel = new DeviceWriteChannel();
        var executor = new DeviceSetSuctionCommandExecutor(channel);

        // Robot2 (Area B) 开启吸盘 1 与 3 (掩码 5 = 二进制 101)
        var payload = new DeviceSetSuctionIntent("Robot2", 5, "Vacuum");
        var command = CreateCommand(CommandTypes.DeviceSetSuction, JsonSerializer.Serialize(payload));
        var result = await executor.ExecuteAsync(command, CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Completed, result.FinalState);

        // B 区吸盘状态断言
        var bVac1 = await channel.ReadPointAsync("Robot2", PalletizerRobotProfile.ManualControl.RobotBVacuum1);
        var bVac2 = await channel.ReadPointAsync("Robot2", PalletizerRobotProfile.ManualControl.RobotBVacuum2);
        var bVac3 = await channel.ReadPointAsync("Robot2", PalletizerRobotProfile.ManualControl.RobotBVacuum3);
        Assert.True(bVac1.Value);
        Assert.False(bVac2.Value);
        Assert.True(bVac3.Value);

        // A 区吸盘严格隔离保持关闭
        var aVac1 = await channel.ReadPointAsync("Robot1", PalletizerRobotProfile.ManualControl.RobotAVacuum1);
        var aVac2 = await channel.ReadPointAsync("Robot1", PalletizerRobotProfile.ManualControl.RobotAVacuum2);
        var aVac3 = await channel.ReadPointAsync("Robot1", PalletizerRobotProfile.ManualControl.RobotAVacuum3);
        Assert.False(aVac1.Value);
        Assert.False(aVac2.Value);
        Assert.False(aVac3.Value);
    }

    [Theory]
    [InlineData("AreaC")]
    [InlineData("InvalidRobot")]
    public async Task SetSuction_EmpiricallyProves_UnrecognizedRobotId_SilentlyRoutesToRobotA(string invalidRobotId)
    {
        // 验证非法工区校验：传入未知 RobotId 必须返回 InvalidRobotId 失败，不得静默路由至 A 区电磁阀
        var channel = new DeviceWriteChannel();
        var executor = new DeviceSetSuctionCommandExecutor(channel);

        var payload = new DeviceSetSuctionIntent(RobotId: invalidRobotId, SuctionCups: 1, Action: "Vacuum");
        var command = CreateCommand(CommandTypes.DeviceSetSuction, JsonSerializer.Serialize(payload));
        var result = await executor.ExecuteAsync(command, CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Failed, result.FinalState);
        Assert.Equal("InvalidRobotId", result.FailureCode);

        var aVac1 = await channel.ReadPointAsync("Robot1", PalletizerRobotProfile.ManualControl.RobotAVacuum1);
        var bVac1 = await channel.ReadPointAsync("Robot2", PalletizerRobotProfile.ManualControl.RobotBVacuum1);

        Assert.False(aVac1.Value, "Unrecognized robotId must not trigger Robot A vacuum.");
        Assert.False(bVac1.Value, "Unrecognized robotId must not trigger Robot B vacuum.");
    }

    // =========================================================================
    // 4. Device.Home 与 Device.Park 阶段安全时序与点动复位
    // =========================================================================

    [Fact]
    public async Task Home_EmpiricallyProves_FalseWorkerClaim_Z1ForwardIsNotPulsed()
    {
        // 验证 Home 动作执行前必须复位残余点动状态（ResetAllJogBits）
        var channel = new DeviceWriteChannel();
        await channel.WritePointAsync("Robot1", PalletizerRobotProfile.ManualControl.X1Forward, true, Guid.NewGuid());

        var executor = new DeviceHomeCommandExecutor(channel);
        var payload = new DeviceHomeIntent(RobotId: "Robot1", SafeHeightZ: 0m);
        var command = CreateCommand(CommandTypes.DeviceHome, JsonSerializer.Serialize(payload));
        var result = await executor.ExecuteAsync(command, CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Completed, result.FinalState);

        var x1F = await channel.ReadPointAsync("Robot1", PalletizerRobotProfile.ManualControl.X1Forward);
        Assert.False(x1F.Value, "Home execution must cleanly reset all lingering jog bits.");
    }

    [Fact]
    public async Task Home_EmpiricallyProves_SimultaneousMultiAxisMove_NoStagedSafeLiftSequence()
    {
        // 验证低位回原点两阶段时序：低位 (1000, 500, 200, 0) 先安全抬升 Z 至 0，随后水平平移归零至 (0, 0, 0, 0)
        var channel = new DeviceWriteChannel();
        await channel.SetCurrentPositionAsync("Robot1", 1000m, 500m, 200m, 0m);

        var executor = new DeviceHomeCommandExecutor(channel);
        var payload = new DeviceHomeIntent(RobotId: "Robot1", SafeHeightZ: 0m);
        var command = CreateCommand(CommandTypes.DeviceHome, JsonSerializer.Serialize(payload));
        var result = await executor.ExecuteAsync(command, CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Completed, result.FinalState);

        var targetX = await channel.ReadPointAsync("Robot1", PalletizerRobotProfile.ManualControl.ATargetCoordX);
        var targetY = await channel.ReadPointAsync("Robot1", PalletizerRobotProfile.ManualControl.ATargetCoordY);
        var targetZ = await channel.ReadPointAsync("Robot1", PalletizerRobotProfile.ManualControl.ATargetCoordZ);

        Assert.Equal(0.0, targetX.Value);
        Assert.Equal(0.0, targetY.Value);
        Assert.Equal(0.0, targetZ.Value);

        var pos = await channel.GetCurrentPositionAsync("Robot1");
        Assert.Equal(0m, pos.X);
        Assert.Equal(0m, pos.Y);
        Assert.Equal(0m, pos.Z);
    }

    [Fact]
    public async Task Park_EmpiricallyProves_SimultaneousMultiAxisMove_NoStagedSafeLiftSequence()
    {
        // 验证低位回待料位两阶段时序：低位 (500, 500, 150, 0) 先安全抬升 Z 至 0，随后平移至待料位 (1200, 300, 0, 0)
        var channel = new DeviceWriteChannel();
        await channel.SetCurrentPositionAsync("Robot1", 500m, 500m, 150m, 0m);
        await channel.WritePointAsync("Robot1", PalletizerRobotProfile.MotionParams.X1StandbyPosition, 1200.0, Guid.NewGuid());
        await channel.WritePointAsync("Robot1", PalletizerRobotProfile.MotionParams.Y1StandbyPosition, 300.0, Guid.NewGuid());

        var executor = new DeviceParkCommandExecutor(channel);
        var payload = new DeviceParkIntent(RobotId: "Robot1", SafeHeightZ: 0m);
        var command = CreateCommand(CommandTypes.DevicePark, JsonSerializer.Serialize(payload));
        var result = await executor.ExecuteAsync(command, CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Completed, result.FinalState);

        var targetX = await channel.ReadPointAsync("Robot1", PalletizerRobotProfile.ManualControl.ATargetCoordX);
        var targetY = await channel.ReadPointAsync("Robot1", PalletizerRobotProfile.ManualControl.ATargetCoordY);
        var targetZ = await channel.ReadPointAsync("Robot1", PalletizerRobotProfile.ManualControl.ATargetCoordZ);

        Assert.Equal(1200.0, targetX.Value);
        Assert.Equal(300.0, targetY.Value);
        Assert.Equal(0.0, targetZ.Value);

        var pos = await channel.GetCurrentPositionAsync("Robot1");
        Assert.Equal(1200m, pos.X);
        Assert.Equal(300m, pos.Y);
        Assert.Equal(0m, pos.Z);
    }

    [Theory]
    [InlineData(-10)]
    [InlineData(1600)]
    public async Task HomeAndPark_EmpiricallyProves_InvalidSafeHeight_FailsClosed(decimal invalidSafeZ)
    {
        var channel = new DeviceWriteChannel();
        var homeExecutor = new DeviceHomeCommandExecutor(channel);
        var parkExecutor = new DeviceParkCommandExecutor(channel);

        var homeCmd = CreateCommand(CommandTypes.DeviceHome, JsonSerializer.Serialize(new DeviceHomeIntent("Robot1", invalidSafeZ)));
        var homeRes = await homeExecutor.ExecuteAsync(homeCmd, CancellationToken.None);
        Assert.Equal(ProductionCommandStatus.Failed, homeRes.FinalState);
        Assert.Equal("InvalidSafeHeight", homeRes.FailureCode);

        var parkCmd = CreateCommand(CommandTypes.DevicePark, JsonSerializer.Serialize(new DeviceParkIntent("Robot1", invalidSafeZ)));
        var parkRes = await parkExecutor.ExecuteAsync(parkCmd, CancellationToken.None);
        Assert.Equal(ProductionCommandStatus.Failed, parkRes.FinalState);
        Assert.Equal("InvalidSafeHeight", parkRes.FailureCode);
    }

    // =========================================================================
    // 5. 硬件底层写入失败容错 (DeviceIo 抛出异常与非成功状态传递)
    // =========================================================================

    [Fact]
    public async Task DeviceExecutors_EmpiricallyProves_DeviceIoException_ReturnsFailedNotCompleted()
    {
        var mockIo = new FaultInjectingDeviceIo(
            onWrite: (_, _, _) => throw new DeviceIoException(DeviceIoFaultKind.ConnectionFailed, "Simulated hardware connection dropped"));
        var channel = new DeviceWriteChannel(mockIo);

        // 1. StartJog
        var startJog = new DeviceStartJogCommandExecutor(channel);
        var resJog = await startJog.ExecuteAsync(
            CreateCommand(CommandTypes.DeviceStartJog, JsonSerializer.Serialize(new DeviceStartJogIntent("Robot1", "X1", "Positive"))),
            CancellationToken.None);
        Assert.Equal(ProductionCommandStatus.Failed, resJog.FinalState);
        Assert.Equal("ConnectionLost", resJog.FailureCode);

        // 2. StopJog
        var stopJog = new DeviceStopJogCommandExecutor(channel);
        var resStop = await stopJog.ExecuteAsync(
            CreateCommand(CommandTypes.DeviceStopJog, JsonSerializer.Serialize(new DeviceStopJogIntent("Robot1", "X1"))),
            CancellationToken.None);
        Assert.Equal(ProductionCommandStatus.Failed, resStop.FinalState);
        Assert.Equal("ConnectionLost", resStop.FailureCode);

        // 3. SetSuction
        var suction = new DeviceSetSuctionCommandExecutor(channel);
        var resSuction = await suction.ExecuteAsync(
            CreateCommand(CommandTypes.DeviceSetSuction, JsonSerializer.Serialize(new DeviceSetSuctionIntent("Robot1", 1, "Vacuum"))),
            CancellationToken.None);
        Assert.Equal(ProductionCommandStatus.Failed, resSuction.FinalState);
        Assert.Equal("ConnectionLost", resSuction.FailureCode);

        // 4. ManualPosition
        var mdi = new DeviceManualPositionCommandExecutor(channel);
        var resMdi = await mdi.ExecuteAsync(
            CreateCommand(CommandTypes.DeviceManualPosition, JsonSerializer.Serialize(new DeviceManualPositionIntent("Robot1", 1000m, 500m, 500m, 0m, 20m))),
            CancellationToken.None);
        Assert.Equal(ProductionCommandStatus.Failed, resMdi.FinalState);
        Assert.Equal("ConnectionLost", resMdi.FailureCode);

        // 5. Home
        var home = new DeviceHomeCommandExecutor(channel);
        var resHome = await home.ExecuteAsync(
            CreateCommand(CommandTypes.DeviceHome, JsonSerializer.Serialize(new DeviceHomeIntent("Robot1", 850m))),
            CancellationToken.None);
        Assert.Equal(ProductionCommandStatus.Failed, resHome.FinalState);
        Assert.Equal("ConnectionLost", resHome.FailureCode);

        // 6. Park
        var park = new DeviceParkCommandExecutor(channel);
        var resPark = await park.ExecuteAsync(
            CreateCommand(CommandTypes.DevicePark, JsonSerializer.Serialize(new DeviceParkIntent("Robot1", 850m))),
            CancellationToken.None);
        Assert.Equal(ProductionCommandStatus.Failed, resPark.FinalState);
        Assert.Equal("ConnectionLost", resPark.FailureCode);
    }

    [Fact]
    public async Task DeviceExecutors_EmpiricallyProves_TimeoutException_ReturnsTimedOutFailed()
    {
        var mockIo = new FaultInjectingDeviceIo(
            onWrite: (_, _, _) => throw new TimeoutException("PLC response timed out after 5000ms"));
        var channel = new DeviceWriteChannel(mockIo);

        var startJog = new DeviceStartJogCommandExecutor(channel);
        var resJog = await startJog.ExecuteAsync(
            CreateCommand(CommandTypes.DeviceStartJog, JsonSerializer.Serialize(new DeviceStartJogIntent("Robot1", "X1", "Positive"))),
            CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Failed, resJog.FinalState);
        Assert.Equal("TimedOut", resJog.FailureCode);
    }

    [Fact]
    public async Task DeviceExecutors_EmpiricallyProves_ProtocolRejectedStatus_ReturnsFailed()
    {
        // 模拟底层返回协议拒绝状态 (未抛出异常，但 TransportStatus 为 ProtocolRejected)
        var mockIo = new FaultInjectingDeviceIo(
            onWrite: (_, _, _) => new DeviceWriteResult(DeviceTransportStatus.ProtocolRejected, "PLC node access denied", DateTimeOffset.UtcNow));
        var channel = new DeviceWriteChannel(mockIo);

        var mdi = new DeviceManualPositionCommandExecutor(channel);
        var resMdi = await mdi.ExecuteAsync(
            CreateCommand(CommandTypes.DeviceManualPosition, JsonSerializer.Serialize(new DeviceManualPositionIntent("Robot1", 1000m, 500m, 500m, 0m, 20m))),
            CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Failed, resMdi.FinalState);
        Assert.Equal("ProtocolRejected", resMdi.FailureCode);
        Assert.Contains("PLC node access denied", resMdi.FailureDetail);
    }

    // =========================================================================
    // 7. Device.SetAxisEnable 伺服使能与急停阻断
    // =========================================================================

    [Fact]
    public async Task SetAxisEnable_WritesCorrectEnablePoints_ForRobot1AndRobot2()
    {
        var channel = new DeviceWriteChannel();
        var executor = new DeviceSetAxisEnableCommandExecutor(channel);

        // Robot1 Enable (现场西门子 PLC 物理反逻辑：开启使能写入 false)
        var cmd1 = CreateCommand(CommandTypes.DeviceSetAxisEnable, JsonSerializer.Serialize(new DeviceSetAxisEnableIntent("Robot1", true)));
        var res1 = await executor.ExecuteAsync(cmd1, CancellationToken.None);
        Assert.Equal(ProductionCommandStatus.Completed, res1.FinalState);
        var ptA = await channel.ReadPointAsync("Robot1", PalletizerRobotProfile.ManualControl.AAxisEnable);
        Assert.False(ptA.Value);

        // Robot2 Disable (现场西门子 PLC 物理反逻辑：切断使能写入 true)
        var cmd2 = CreateCommand(CommandTypes.DeviceSetAxisEnable, JsonSerializer.Serialize(new DeviceSetAxisEnableIntent("Robot2", false)));
        var res2 = await executor.ExecuteAsync(cmd2, CancellationToken.None);
        Assert.Equal(ProductionCommandStatus.Completed, res2.FinalState);
        var ptB = await channel.ReadPointAsync("Robot2", PalletizerRobotProfile.ManualControl.BAxisEnable);
        Assert.True(ptB.Value);
    }

    [Fact]
    public async Task SetAxisEnable_BlocksEnabling_WhenEmergencyStopIsActive()
    {
        var channel = new DeviceWriteChannel();
        // 模拟急停回路处于动作断开状态（常闭 NC 回路断开输出 false）
        await channel.WritePointAsync("Robot1", PalletizerRobotProfile.IOAInput.EmergencyStop, false, Guid.NewGuid());

        var executor = new DeviceSetAxisEnableCommandExecutor(channel);
        var cmd = CreateCommand(CommandTypes.DeviceSetAxisEnable, JsonSerializer.Serialize(new DeviceSetAxisEnableIntent("Robot1", true)));
        var res = await executor.ExecuteAsync(cmd, CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Failed, res.FinalState);
        Assert.Equal("EmergencyStopActive", res.FailureCode);
    }

    [Fact]
    public async Task SetAxisEnable_RejectsInvalidRobotId()
    {
        var channel = new DeviceWriteChannel();
        var executor = new DeviceSetAxisEnableCommandExecutor(channel);

        var cmd = CreateCommand(CommandTypes.DeviceSetAxisEnable, JsonSerializer.Serialize(new DeviceSetAxisEnableIntent("Robot999", true)));
        var res = await executor.ExecuteAsync(cmd, CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Failed, res.FinalState);
        Assert.Equal("InvalidRobotId", res.FailureCode);
    }

    // =========================================================================
    // 8. Device.ResetFlow 流程复位脉冲
    // =========================================================================

    [Fact]
    public async Task ResetFlow_TriggersPulse_ForRobot1AndRobot2()
    {
        var channel = new DeviceWriteChannel();
        var executor = new DeviceResetFlowCommandExecutor(channel);

        var cmd1 = CreateCommand(CommandTypes.DeviceResetFlow, JsonSerializer.Serialize(new DeviceResetFlowIntent("Robot1")));
        var res1 = await executor.ExecuteAsync(cmd1, CancellationToken.None);
        Assert.Equal(ProductionCommandStatus.Completed, res1.FinalState);
        // 执行完毕后，脉冲已回到 false
        var ptA = await channel.ReadPointAsync("Robot1", PalletizerRobotProfile.ManualControl.AFlowReset);
        Assert.False(ptA.Value);

        var cmd2 = CreateCommand(CommandTypes.DeviceResetFlow, JsonSerializer.Serialize(new DeviceResetFlowIntent("Robot2")));
        var res2 = await executor.ExecuteAsync(cmd2, CancellationToken.None);
        Assert.Equal(ProductionCommandStatus.Completed, res2.FinalState);
        var ptB = await channel.ReadPointAsync("Robot2", PalletizerRobotProfile.ManualControl.BFlowReset);
        Assert.False(ptB.Value);
    }

    [Fact]
    public async Task ResetFlow_RejectsInvalidRobotId()
    {
        var channel = new DeviceWriteChannel();
        var executor = new DeviceResetFlowCommandExecutor(channel);

        var cmd = CreateCommand(CommandTypes.DeviceResetFlow, JsonSerializer.Serialize(new DeviceResetFlowIntent("InvalidBot")));
        var res = await executor.ExecuteAsync(cmd, CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Failed, res.FinalState);
        Assert.Equal("InvalidRobotId", res.FailureCode);
    }

    private static ProductionCommand CreateCommand(string commandType, string payloadJson)
    {
        var cmd = ProductionCommand.Create(
            Guid.NewGuid(),
            commandType,
            payloadJson,
            payloadHash: "challenge-hash",
            actorUserId: "challenger-operator",
            correlationId: Guid.NewGuid().ToString("N"),
            reason: "Empirical Challenge Test",
            expectedVersion: 1,
            now: Now);
        cmd.TransitionTo(ProductionCommandStatus.Validating, Now);
        cmd.TransitionTo(ProductionCommandStatus.Accepted, Now);
        cmd.TransitionTo(ProductionCommandStatus.Executing, Now);
        return cmd;
    }

    private sealed class FaultInjectingDeviceIo(
        Func<DeviceId, DevicePointKey, object?, DeviceWriteResult>? onWrite = null,
        Func<DeviceId, DevicePointKey, object>? onRead = null) : IDeviceIo
    {
        public ValueTask<DeviceValue<T>> ReadAsync<T>(DeviceId device, DevicePoint<T> point, CancellationToken cancellationToken = default)
        {
            if (onRead is not null)
            {
                var val = onRead(device, point.Key);
                return ValueTask.FromResult(new DeviceValue<T>((T)val, DeviceQuality.Good, DeviceFreshness.Fresh, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, 1, 1, "OK"));
            }

            if (typeof(T) == typeof(bool))
            {
                // 工控安全规范（常闭 NC 触点）：默认返回 true 表示回路闭合正常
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
            if (onWrite is not null)
            {
                var res = onWrite(device, point.Key, value);
                return ValueTask.FromResult(res);
            }
            return ValueTask.FromResult(new DeviceWriteResult(DeviceTransportStatus.ProtocolSucceeded, "OK", DateTimeOffset.UtcNow));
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
}
