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
        // 模拟触发 A 区急停
        await channel.WritePointAsync("Robot1", PalletizerRobotProfile.IOAInput.EmergencyStop, true, Guid.NewGuid());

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
        var homeCmd = CreateCommand(CommandTypes.DeviceHome, JsonSerializer.Serialize(new DeviceHomeIntent("Robot1", 850m)));
        var homeRes = await homeExecutor.ExecuteAsync(homeCmd, CancellationToken.None);
        Assert.Equal(ProductionCommandStatus.Failed, homeRes.FinalState);
        Assert.Equal("ConnectionLost", homeRes.FailureCode);

        // 6. Park 故障传递
        var parkExecutor = new DeviceParkCommandExecutor(channel);
        var parkCmd = CreateCommand(CommandTypes.DevicePark, JsonSerializer.Serialize(new DeviceParkIntent("Robot1", 850m)));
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
        // 当前 Z 处于低位 200mm
        await channel.SetCurrentPositionAsync("Robot1", 1000m, 500m, 200m, 0m);

        var homeExecutor = new DeviceHomeCommandExecutor(channel);
        var homePayload = new DeviceHomeIntent(RobotId: "Robot1", SafeHeightZ: 850m);
        var homeResult = await homeExecutor.ExecuteAsync(
            CreateCommand(CommandTypes.DeviceHome, JsonSerializer.Serialize(homePayload)),
            CancellationToken.None);
        Assert.Equal(ProductionCommandStatus.Completed, homeResult.FinalState);

        var posAfterHome = await channel.GetCurrentPositionAsync("Robot1");
        Assert.Equal(0m, posAfterHome.X);
        Assert.Equal(0m, posAfterHome.Y);
        Assert.Equal(850m, posAfterHome.Z);

        var parkExecutor = new DeviceParkCommandExecutor(channel);
        var parkPayload = new DeviceParkIntent(RobotId: "Robot1", SafeHeightZ: 900m);
        var parkResult = await parkExecutor.ExecuteAsync(
            CreateCommand(CommandTypes.DevicePark, JsonSerializer.Serialize(parkPayload)),
            CancellationToken.None);
        Assert.Equal(ProductionCommandStatus.Completed, parkResult.FinalState);

        var posAfterPark = await channel.GetCurrentPositionAsync("Robot1");
        Assert.Equal(1200m, posAfterPark.X);
        Assert.Equal(300m, posAfterPark.Y);
        Assert.Equal(900m, posAfterPark.Z);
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
            // 急停检查返回 false，保证测试进入实际写入阶段
            if (typeof(T) == typeof(bool))
            {
                return ValueTask.FromResult(new DeviceValue<T>((T)(object)false, DeviceQuality.Good, DeviceFreshness.Fresh, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, 1, 1, "OK"));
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
