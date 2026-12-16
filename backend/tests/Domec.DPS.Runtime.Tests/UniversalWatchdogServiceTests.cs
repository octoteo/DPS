using System.Collections.Concurrent;
using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Communication.Abstractions.Io;
using Domec.DPS.Runtime.Commands;
using Domec.DPS.Runtime.Devices;
using Domec.DPS.Runtime.Watchdog;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Domec.DPS.Runtime.Tests;

/// <summary>
/// 通用设备心跳脉冲看门狗服务 (Universal Watchdog Pulse Service) 单元测试套件。
/// 验证：
/// 1. ConstantPulseGenerator（码垛固定置位 1）与 BooleanToggleGenerator（输送线方波翻转）；
/// 2. 多设备独立并发调度与故障隔离（输送线网络故障不阻断机器人心跳）；
/// 3. 自愈恢复与连续失败退避；
/// 4. IWatchdogPulseManager 门面查询与 PalletizerWatchdogService 兼容适配。
/// </summary>
public sealed class UniversalWatchdogServiceTests
{
    private sealed class MockDeviceWriteChannel : IDeviceWriteChannel
    {
        public ConcurrentBag<(string DeviceId, DevicePointKey Key, object? Value)> WriteLog { get; } = [];
        public Func<string, DevicePointKey, bool>? FailureFilter { get; set; }

        public ValueTask<DeviceWriteResult> WritePointAsync<T>(
            string deviceId,
            DevicePoint<T> point,
            T value,
            Guid commandId,
            CancellationToken cancellationToken = default)
        {
            WriteLog.Add((deviceId, point.Key, value));

            if (FailureFilter != null && FailureFilter(deviceId, point.Key))
            {
                return ValueTask.FromResult(new DeviceWriteResult(DeviceTransportStatus.TimedOut, "MOCK_NETWORK_TIMEOUT", DateTimeOffset.UtcNow, DeviceIoFaultKind.Timeout));
            }

            return ValueTask.FromResult(new DeviceWriteResult(DeviceTransportStatus.ProtocolSucceeded, null, DateTimeOffset.UtcNow));
        }

        public ValueTask<DeviceValue<T>> ReadPointAsync<T>(string deviceId, DevicePoint<T> point, CancellationToken cancellationToken = default) =>
            throw new NotImplementedException();
        public ValueTask<DeviceWriteResult> ResetAllJogBitsAsync(string robotId, Guid commandId, CancellationToken cancellationToken = default) =>
            throw new NotImplementedException();
        public ValueTask<bool> IsEmergencyStopActiveAsync(string robotId, CancellationToken cancellationToken = default) =>
            throw new NotImplementedException();
        public ValueTask<(decimal X, decimal Y, decimal Z, decimal R)> GetCurrentPositionAsync(string robotId, CancellationToken cancellationToken = default) =>
            throw new NotImplementedException();
        public ValueTask SetCurrentPositionAsync(string robotId, decimal x, decimal y, decimal z, decimal r, CancellationToken cancellationToken = default) =>
            throw new NotImplementedException();
        public ValueTask<DeviceWriteResult> SetSuctionAsync(string robotId, int suctionCups, string action, Guid commandId, CancellationToken cancellationToken = default) =>
            throw new NotImplementedException();
        public ValueTask<DeviceWriteResult> MoveToPositionAsync(string robotId, decimal x, decimal y, decimal z, decimal r, decimal speed, Guid commandId, CancellationToken cancellationToken = default) =>
            throw new NotImplementedException();
        public ValueTask<DeviceWriteResult> HomeAsync(string robotId, decimal safeHeightZ, Guid commandId, CancellationToken cancellationToken = default) =>
            throw new NotImplementedException();
        public ValueTask<DeviceWriteResult> ParkAsync(string robotId, decimal safeHeightZ, Guid commandId, CancellationToken cancellationToken = default) =>
            throw new NotImplementedException();
    }

    [Fact]
    public void ConstantPulseGenerator_AlwaysProducesConfiguredValue()
    {
        var generator = new ConstantPulseGenerator<int>(1);

        for (var i = 0; i < 10; i++)
        {
            Assert.Equal(1, generator.NextValue());
        }

        generator.Reset();
        Assert.Equal(1, generator.NextValue());
    }

    [Fact]
    public void BooleanToggleGenerator_TogglesStateEveryTick()
    {
        var generator = new BooleanToggleGenerator(initial: false);

        Assert.True(generator.NextValue());
        Assert.False(generator.NextValue());
        Assert.True(generator.NextValue());
        Assert.False(generator.NextValue());

        generator.Reset();
        Assert.True(generator.NextValue());
    }

    [Fact]
    public async Task UniversalWatchdog_DualTargets_ConcurrentExecution_WritesExpectedValues()
    {
        var channel = new MockDeviceWriteChannel();
        var robotTarget = new PulseTarget<short>(
            "ROBOT-01",
            PalletizerRobotProfile.Host.Heartbeat,
            new ConstantPulseGenerator<short>(1),
            TimeSpan.FromMilliseconds(50));

        var conveyorTarget = new PulseTarget<bool>(
            "CONVEYOR-01",
            ConveyorProfile.Watchdog.RemoteHeartbeat,
            new BooleanToggleGenerator(),
            TimeSpan.FromMilliseconds(50));

        using var service = new UniversalWatchdogService(
            channel,
            [robotTarget, conveyorTarget],
            NullLogger<UniversalWatchdogService>.Instance);

        using var cts = new CancellationTokenSource();
        var runTask = service.StartAsync(cts.Token);

        // 动态等待写入完成（至少各写入 3 次，超时 3000ms 防御高并发调度抖动）
        var sw = global::System.Diagnostics.Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < 3000)
        {
            var rCount = channel.WriteLog.Count(w => w.DeviceId == "ROBOT-01" && w.Key == PalletizerRobotProfile.Host.Heartbeat.Key);
            var cCount = channel.WriteLog.Count(w => w.DeviceId == "CONVEYOR-01" && w.Key == ConveyorProfile.Watchdog.RemoteHeartbeat.Key);
            if (rCount >= 3 && cCount >= 3) break;
            await Task.Delay(25);
        }
        cts.Cancel();
        await runTask;

        var robotWrites = channel.WriteLog
            .Where(w => w.DeviceId == "ROBOT-01" && w.Key == PalletizerRobotProfile.Host.Heartbeat.Key)
            .Select(w => (short)w.Value!)
            .ToList();

        var conveyorWrites = channel.WriteLog
            .Where(w => w.DeviceId == "CONVEYOR-01" && w.Key == ConveyorProfile.Watchdog.RemoteHeartbeat.Key)
            .Select(w => (bool)w.Value!)
            .ToList();

        Assert.True(robotWrites.Count >= 3, $"ROBOT-01 写入次数不足: {robotWrites.Count}");
        Assert.All(robotWrites, val => Assert.Equal(1, val)); // 码垛必须全部写入常数 1

        Assert.True(conveyorWrites.Count >= 3, $"CONVEYOR-01 写入次数不足: {conveyorWrites.Count}");
        // 输送线必须存在高低电平跳变
        Assert.Contains(true, conveyorWrites);
        Assert.Contains(false, conveyorWrites);

        Assert.True(service.IsHealthy("ROBOT-01"));
        Assert.True(service.IsHealthy("CONVEYOR-01"));
    }

    [Fact]
    public async Task UniversalWatchdog_FaultIsolation_ConveyorFailureDoesNotBlockRobotHeartbeat()
    {
        var channel = new MockDeviceWriteChannel
        {
            // 设定输送线故障失败，而机器人正常
            FailureFilter = (deviceId, _) => deviceId == "CONVEYOR-01"
        };

        var robotTarget = new PulseTarget<short>(
            "ROBOT-01",
            PalletizerRobotProfile.Host.Heartbeat,
            new ConstantPulseGenerator<short>(1),
            TimeSpan.FromMilliseconds(40));

        var conveyorTarget = new PulseTarget<bool>(
            "CONVEYOR-01",
            ConveyorProfile.Watchdog.RemoteHeartbeat,
            new BooleanToggleGenerator(),
            TimeSpan.FromMilliseconds(40),
            failureThreshold: 2);

        using var service = new UniversalWatchdogService(
            channel,
            [robotTarget, conveyorTarget],
            NullLogger<UniversalWatchdogService>.Instance);

        using var cts = new CancellationTokenSource();
        var runTask = service.StartAsync(cts.Token);

        var sw = System.Diagnostics.Stopwatch.StartNew();
        // 并行测试负载下线程池调度可能远超 40ms 周期；放宽等待上限，断言本身不变。
        while (service.GetConsecutiveFailures("CONVEYOR-01") < 2 && sw.ElapsedMilliseconds < 10_000)
        {
            await Task.Delay(20);
        }
        cts.Cancel();
        await runTask;

        // 验证物理隔离：输送线判定非健康，但机器人完全不受影响且保持健康！
        Assert.True(service.IsHealthy("ROBOT-01"));
        Assert.Equal(0, service.GetConsecutiveFailures("ROBOT-01"));

        Assert.False(service.IsHealthy("CONVEYOR-01"));
        Assert.True(service.GetConsecutiveFailures("CONVEYOR-01") >= 2);

        var telemetries = service.GetAllTelemetries();
        Assert.True(telemetries["ROBOT-01"].IsHealthy);
        Assert.False(telemetries["CONVEYOR-01"].IsHealthy);
        Assert.Equal("MOCK_NETWORK_TIMEOUT", telemetries["CONVEYOR-01"].LastError);
    }

    [Fact]
    public async Task PalletizerWatchdogService_DelegatesToUniversalWatchdogManager()
    {
        var channel = new MockDeviceWriteChannel();
        var robotTarget = new PulseTarget<short>(
            "ROBOT-01",
            PalletizerRobotProfile.Host.Heartbeat,
            new ConstantPulseGenerator<short>(1),
            TimeSpan.FromMilliseconds(50));

        using var universalService = new UniversalWatchdogService(
            channel,
            [robotTarget],
            NullLogger<UniversalWatchdogService>.Instance);

        var options = Options.Create(new InspectionRuntimeOptions { RobotDeviceId = "ROBOT-01" });

        // 注入 universalService 作为 pulseManager
        using var facade = new PalletizerWatchdogService(
            channel,
            options,
            NullLogger<PalletizerWatchdogService>.Instance,
            pulseManager: universalService);

        using var cts = new CancellationTokenSource();
        var universalTask = universalService.StartAsync(cts.Token);
        var facadeTask = facade.StartAsync(cts.Token);

        // 为何不用固定 Task.Delay(200)：脉冲周期 50ms，原写法依赖「200ms 内至少完成 1 次写入」这一
        // 时序假设。Full 验证以 MaxCpuCount=4 并行跑多个测试套件，机器负载升高时首轮调度
        // 可能被推迟，导致 CurrentHeartbeat 仍为 0（实测已发生偶发失败）。
        // 改为条件等待，断言强度不变，仅剔除对固定等待时长的依赖。
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (facade.CurrentHeartbeat < 1 && DateTime.UtcNow < deadline)
        {
            await Task.Delay(20);
        }

        Assert.True(facade.IsHealthy);
        Assert.Equal(0, facade.ConsecutiveFailures);
        Assert.Equal(1, facade.CurrentHeartbeat);

        cts.Cancel();
        await Task.WhenAll(universalTask, facadeTask);
    }
}
