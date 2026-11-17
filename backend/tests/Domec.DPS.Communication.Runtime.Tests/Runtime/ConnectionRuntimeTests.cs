using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Communication.Abstractions.Io;
using Domec.DPS.Communication.Runtime.Protocols;
using Domec.DPS.Communication.Runtime.Runtime;
using Domec.DPS.Communication.Runtime.Tests.Fakes;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace Domec.DPS.Communication.Runtime.Tests.Runtime;

public sealed class ConnectionRuntimeTests
{
    [Fact]
    public async Task LogicalDevicesWithTheSameConnectionRuntimeShareOnePhysicalConnection()
    {
        var driver = new FakeProtocolDriver();
        await using var runtime = new ConnectionRuntime(
            "PLC-01.OPCUA",
            driver,
            new ProtocolConnectionOptions(TestKit.ConveyorId, TestKit.ConnectionProfile(), new(null, null, null, 500, 1, 4)),
            new DeviceRuntimeOptions { ReconnectMinMs = 1, ReconnectMaxMs = 4 },
            TimeProvider.System,
            NullLogger.Instance);

        await using var first = await runtime.AcquireAsync(TestKit.ConveyorId, CancellationToken.None);
        await using var second = await runtime.AcquireAsync(TestKit.SecondConveyorId, CancellationToken.None);

        Assert.Equal("PLC-01.OPCUA", runtime.ConnectionId);
        Assert.Equal(first.CurrentEpoch, second.CurrentEpoch);
        Assert.Single(driver.Connections);
    }

    [Fact]
    public async Task PhysicalReconnectInvalidatesOldLeasesAndAdvancesEpoch()
    {
        var driver = new FakeProtocolDriver();
        await using var runtime = new ConnectionRuntime(
            "PLC-01.OPCUA",
            driver,
            new ProtocolConnectionOptions(TestKit.ConveyorId, TestKit.ConnectionProfile(), new(null, null, null, 500, 1, 4)),
            new DeviceRuntimeOptions { ReconnectMinMs = 1, ReconnectMaxMs = 4 },
            TimeProvider.System,
            NullLogger.Instance);

        await using var oldLease = await runtime.AcquireAsync(TestKit.ConveyorId, CancellationToken.None);
        var oldEpoch = oldLease.CurrentEpoch;
        driver.Connections.Single().SimulateConnectionLost("test");

        var connectionEvent = await oldLease.ConnectionEvents.ReadAsync(CancellationToken.None);
        Assert.Contains("test", connectionEvent.Reason, StringComparison.OrdinalIgnoreCase);

        await using var newLease = await runtime.AcquireAsync(TestKit.SecondConveyorId, CancellationToken.None);
        Assert.True(newLease.CurrentEpoch > oldEpoch);
        Assert.Equal(2, driver.Connections.Count);
    }

    [Fact]
    public async Task FailedConnectionAttemptIsNotReplayedToANewAcquireDuringBackoff()
    {
        var connectGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var driver = new FakeProtocolDriver { ConnectGate = connectGate.Task };
        var clock = new BackoffTimeProvider();
        driver.QueueConnectFailures(1);
        await using var runtime = new ConnectionRuntime(
            "PLC-01.OPCUA",
            driver,
            new ProtocolConnectionOptions(TestKit.ConveyorId, TestKit.ConnectionProfile(), new(null, null, null, 500, 200, 200)),
            new DeviceRuntimeOptions
            {
                ReconnectMinMs = 200,
                ReconnectMaxMs = 200,
                MaxConsecutiveReconnects = 3,
            },
            clock,
            NullLogger.Instance);

        // 先订阅首次连接结果，再释放驱动，避免故障通知早于首个 Acquire。
        var firstAcquire = runtime.AcquireAsync(TestKit.ConveyorId, CancellationToken.None).AsTask();
        connectGate.SetResult();
        var firstFailure = await Assert.ThrowsAsync<DeviceIoException>(
            () => firstAcquire.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal(DeviceIoFaultKind.ConnectionFailed, firstFailure.FaultKind);

        Assert.Equal(TimeSpan.FromMilliseconds(200), await clock.TimerCreated.WaitAsync(TimeSpan.FromSeconds(5)));
        var secondAcquire = runtime.AcquireAsync(TestKit.ConveyorId, CancellationToken.None).AsTask();
        Assert.False(secondAcquire.IsCompleted);
        Assert.Equal(1, driver.ConnectAttempts);
        Assert.Equal(ConnectionRuntimeState.Reconnecting, runtime.State);

        // 精确推进退避边界，不依赖调用线程何时获得调度。
        clock.Advance(TimeSpan.FromMilliseconds(199));
        Assert.False(secondAcquire.IsCompleted);
        Assert.Equal(1, driver.ConnectAttempts);
        clock.Advance(TimeSpan.FromMilliseconds(1));
        await using var lease = await secondAcquire.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(2, driver.ConnectAttempts);
        Assert.Equal(ConnectionRuntimeState.Operational, runtime.State);
    }

    [Fact]
    public async Task CompatibleObservationsAreDeduplicatedAndFannedOut()
    {
        var driver = new FakeProtocolDriver();
        var compiled = driver.Compile(TestKit.ConveyorFakeBinding(), ConveyorProfile.Descriptor);
        var bindings = compiled.Points.Values.ToArray();
        await using var runtime = new ConnectionRuntime(
            "PLC-01.OPCUA",
            driver,
            new ProtocolConnectionOptions(TestKit.ConveyorId, TestKit.ConnectionProfile(), new(null, null, null, 500, 1, 4)),
            new DeviceRuntimeOptions { ReconnectMinMs = 1, ReconnectMaxMs = 4 },
            TimeProvider.System,
            NullLogger.Instance);

        await using var first = await runtime.AcquireAsync(TestKit.ConveyorId, CancellationToken.None);
        await using var second = await runtime.AcquireAsync(TestKit.SecondConveyorId, CancellationToken.None);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));

        var firstRead = ReadOneAsync(first.StartObservationAsync(bindings, timeout.Token), timeout.Token);
        var secondRead = ReadOneAsync(second.StartObservationAsync(bindings, timeout.Token), timeout.Token);
        await TestKit.WaitForAsync(
            () => runtime.ObservationSubscriptionCount == 2,
            context: "两个 Logical Device 均已订阅共享观察流");

        var connection = Assert.Single(driver.Connections);
        await TestKit.WaitForAsync(
            () => connection.ObservationStarts == 1,
            context: "共享协议观察泵已启动");
        Assert.Equal(1, connection.ObservationStarts);
        connection.PublishNotification("Station3028.BoxLength", 12.5d);

        var notifications = await Task.WhenAll(firstRead, secondRead);
        Assert.All(notifications, notification =>
        {
            Assert.Equal("Station3028.BoxLength", notification.PointKey);
            Assert.Equal(12.5d, notification.Value);
            Assert.Equal(first.CurrentEpoch, notification.ConnectionEpoch);
        });
    }

    [Fact]
    public async Task PendingOperationsFromOldEpochAreFailedAndNeverReplayed()
    {
        var driver = new FakeProtocolDriver();
        var binding = driver.Compile(TestKit.ConveyorFakeBinding(), ConveyorProfile.Descriptor).Points["Recipe.BoxLength"];
        await using var runtime = new ConnectionRuntime(
            "PLC-01.OPCUA",
            driver,
            new ProtocolConnectionOptions(TestKit.ConveyorId, TestKit.ConnectionProfile(), new(null, null, null, 500, 1, 4)),
            new DeviceRuntimeOptions { ReconnectMinMs = 1, ReconnectMaxMs = 4 },
            TimeProvider.System,
            NullLogger.Instance);

        await using var lease = await runtime.AcquireAsync(TestKit.ConveyorId, CancellationToken.None);
        var oldConnection = Assert.Single(driver.Connections);
        oldConnection.BlockWrites = true;
        var dispatched = lease.WritePointAsync(binding, 1.0, CancellationToken.None).AsTask();
        await TestKit.WaitForAsync(() => oldConnection.Writes.Count == 1, context: "首条写已派发");
        var pending = lease.WritePointAsync(binding, 2.0, CancellationToken.None).AsTask();

        oldConnection.SimulateConnectionLost("epoch-test");

        var failure = await Assert.ThrowsAsync<DeviceIoException>(() => pending);
        Assert.Equal(DeviceIoFaultKind.Disconnected, failure.FaultKind);
        Assert.Same(dispatched, await Task.WhenAny(dispatched, Task.Delay(TimeSpan.FromSeconds(5))));
        _ = dispatched.Exception;
        await using var nextLease = await runtime.AcquireAsync(TestKit.SecondConveyorId, CancellationToken.None);
        var nextConnection = driver.Connections.Last();
        Assert.True(nextLease.CurrentEpoch > lease.CurrentEpoch);
        Assert.Empty(nextConnection.Writes);
    }

    private sealed class BackoffTimeProvider : FakeTimeProvider
    {
        private readonly TaskCompletionSource<TimeSpan> _timerCreated =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<TimeSpan> TimerCreated => _timerCreated.Task;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = base.CreateTimer(callback, state, dueTime, period);
            _timerCreated.TrySetResult(dueTime);
            return timer;
        }
    }

    private static async Task<ProtocolNotification> ReadOneAsync(
        IAsyncEnumerable<ProtocolNotification> notifications,
        CancellationToken cancellationToken)
    {
        await foreach (var notification in notifications.WithCancellation(cancellationToken))
        {
            return notification;
        }

        throw new InvalidOperationException("观察流在首条通知前结束");
    }
}
