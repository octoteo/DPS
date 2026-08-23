using System.Collections.Concurrent;
using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Communication.Abstractions.Io;
using Domec.DPS.Communication.Runtime.Protocols;
using Domec.DPS.Communication.Runtime.Runtime;
using Domec.DPS.Communication.Runtime.Tests.Fakes;

namespace Domec.DPS.Communication.Runtime.Tests.Runtime;

public sealed class ConnectionOperationSchedulerTests
{
    [Fact]
    public async Task ProductionCommandIsNotStarvedByObservationBacklog()
    {
        using var scheduler = new ConnectionOperationScheduler(capacityPerClass: 32);
        var connection = new FakeProtocolConnection(TestKit.ConveyorId, epoch: 1);
        var order = new ConcurrentQueue<string>();
        var tasks = new List<Task<ProtocolOperationResult>>();

        for (var index = 0; index < 8; index++)
        {
            tasks.Add(scheduler.ScheduleAsync(
                TestKit.ConveyorId,
                DeviceIoRequestClass.Observation,
                (_, _) => Complete("observation", order),
                CancellationToken.None).AsTask());
        }

        tasks.Add(scheduler.ScheduleAsync(
            TestKit.SecondConveyorId,
            DeviceIoRequestClass.ProductionCommand,
            (_, _) => Complete("production", order),
            CancellationToken.None).AsTask());

        using var runSource = new CancellationTokenSource();
        var runner = scheduler.RunAsync(connection, runSource.Token);
        await Task.WhenAll(tasks);
        runSource.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => runner);

        Assert.Equal("production", order.First());
    }

    [Fact]
    public async Task LogicalDevicesRoundRobinWithinTheSameRequestClass()
    {
        using var scheduler = new ConnectionOperationScheduler(capacityPerClass: 16);
        var connection = new FakeProtocolConnection(TestKit.ConveyorId, epoch: 1);
        var order = new ConcurrentQueue<string>();

        var firstA = scheduler.ScheduleAsync(
            TestKit.ConveyorId,
            DeviceIoRequestClass.ProductionCommand,
            (_, _) => Complete("A1", order),
            CancellationToken.None).AsTask();
        var secondA = scheduler.ScheduleAsync(
            TestKit.ConveyorId,
            DeviceIoRequestClass.ProductionCommand,
            (_, _) => Complete("A2", order),
            CancellationToken.None).AsTask();
        var firstB = scheduler.ScheduleAsync(
            TestKit.SecondConveyorId,
            DeviceIoRequestClass.ProductionCommand,
            (_, _) => Complete("B1", order),
            CancellationToken.None).AsTask();

        using var runSource = new CancellationTokenSource();
        var runner = scheduler.RunAsync(connection, runSource.Token);
        await Task.WhenAll(firstA, secondA, firstB);
        runSource.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => runner);

        Assert.Equal(["A1", "B1", "A2"], order.ToArray());
    }

    private static ValueTask<ProtocolOperationResult> Complete(
        string marker,
        ConcurrentQueue<string> order)
    {
        order.Enqueue(marker);
        return ValueTask.FromResult(new ProtocolOperationResult(DeviceTransportStatus.ProtocolSucceeded));
    }
}

