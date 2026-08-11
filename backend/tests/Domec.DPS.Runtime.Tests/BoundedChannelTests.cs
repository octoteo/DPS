using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Realtime;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Runtime.Commands;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Domec.DPS.Runtime.Tests;

public sealed class BoundedChannelTests
{
    [Fact]
    public void ExecutionQueueRejectsTheWriteWhenCapacityIsReached()
    {
        var options = Microsoft.Extensions.Options.Options.Create(new RuntimeOptions
        {
            ProductionQueueCapacity = 16,
            ExecutionQueueCapacity = 4,
            OutboxBatchSize = 32,
        });
        var queue = new CommandExecutionQueue(options);

        Assert.True(queue.TryWrite(Guid.NewGuid()));
        Assert.True(queue.TryWrite(Guid.NewGuid()));
        Assert.True(queue.TryWrite(Guid.NewGuid()));
        Assert.True(queue.TryWrite(Guid.NewGuid()));
        Assert.False(queue.TryWrite(Guid.NewGuid()));
    }

    [Fact]
    public async Task ProductionQueueReturnsCapacityErrorInsteadOfSilentlyDroppingWork()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Runtime:ProductionQueueCapacity"] = "16",
                ["Runtime:ExecutionQueueCapacity"] = "4",
                ["Runtime:OutboxBatchSize"] = "32",
            })
            .Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<ICommandStore, NonExecutingCommandStore>();
        services.AddSingleton<IRealtimeEventPublisher, NullRealtimePublisher>();
        services.AddDpsRuntime(configuration);
        await using var provider = services.BuildServiceProvider();
        var coordinator = provider.GetRequiredService<IProductionCoordinator>();

        var pending = Enumerable.Range(0, 16)
            .Select(index => coordinator.SubmitAsync(CreateSubmission(index), CancellationToken.None).AsTask())
            .ToArray();
        Assert.All(pending, task => Assert.False(task.IsCompleted));

        await Assert.ThrowsAsync<Domec.DPS.Application.Common.QueueCapacityExceededException>(async () =>
            await coordinator.SubmitAsync(CreateSubmission(17), CancellationToken.None));

        using var timeout = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            await coordinator.RecordOutcomeAsync(
                Guid.NewGuid(),
                CommandExecutionResult.Completed(),
                timeout.Token));
    }

    private static CommandSubmission CreateSubmission(int index) => new(
        Guid.NewGuid(),
        "System.Ping",
        null,
        null,
        DateTimeOffset.UtcNow,
        $"{{\"index\":{index}}}",
        "queue-test-user",
        Guid.NewGuid().ToString("N"));

    private sealed class NonExecutingCommandStore : ICommandStore
    {
        public ValueTask<CommandAcceptance> AcceptAsync(
            Domec.DPS.Domain.Commands.ProductionCommand command,
            RuntimeEventCursor cursor,
            CancellationToken cancellationToken) => throw new NotSupportedException();

        public ValueTask UpdateAsync(
            Domec.DPS.Domain.Commands.ProductionCommand command,
            string eventType,
            RuntimeEventCursor cursor,
            CancellationToken cancellationToken) => throw new NotSupportedException();

        public ValueTask<Domec.DPS.Domain.Commands.ProductionCommand?> FindAsync(
            Guid commandId,
            CancellationToken cancellationToken) => ValueTask.FromResult<Domec.DPS.Domain.Commands.ProductionCommand?>(null);

        public ValueTask<ActiveCommandPage> GetActiveAsync(int limit, CancellationToken cancellationToken) =>
            ValueTask.FromResult(new ActiveCommandPage([], 0));

        public ValueTask<IReadOnlyList<Domec.DPS.Domain.Commands.ProductionCommand>> GetRecoveryCandidatesAsync(
            int batchSize,
            CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlyList<Domec.DPS.Domain.Commands.ProductionCommand>>([]);
    }

    private sealed class NullRealtimePublisher : IRealtimeEventPublisher
    {
        public ValueTask PublishCommandChangedAsync(
            CommandStateNotification notification,
            CancellationToken cancellationToken) => ValueTask.CompletedTask;
    }
}
