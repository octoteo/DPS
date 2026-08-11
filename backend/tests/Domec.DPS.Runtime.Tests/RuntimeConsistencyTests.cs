using System.Collections.Concurrent;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Realtime;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Domain.Commands;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Domec.DPS.Runtime.Tests;

public sealed class RuntimeConsistencyTests
{
    [Fact]
    public async Task SnapshotBlocksCommandCommitUntilDataAndSequenceHaveBeenCapturedTogether()
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Configuration["Runtime:ProductionQueueCapacity"] = "16";
        builder.Configuration["Runtime:ExecutionQueueCapacity"] = "4";
        builder.Configuration["Runtime:OutboxBatchSize"] = "32";
        builder.Configuration["Runtime:OutboxPollIntervalMilliseconds"] = "10";

        var outbox = new InMemoryRealtimeOutboxStore();
        var store = new BlockingSnapshotCommandStore(outbox);
        var catalog = new SignallingExecutorCatalog();
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddSingleton<ICommandStore>(store);
        builder.Services.AddSingleton<IRealtimeOutboxStore>(outbox);
        builder.Services.AddSingleton<IRealtimeEventPublisher, NullRealtimePublisher>();
        builder.Services.AddDpsRuntime(builder.Configuration);
        builder.Services.AddSingleton<ICommandExecutorCatalog>(catalog);

        using var host = builder.Build();
        await host.StartAsync();
        try
        {
            var projectionReader = host.Services.GetRequiredService<IRuntimeProjectionReader>();
            var coordinator = host.Services.GetRequiredService<IProductionCoordinator>();
            var versionClock = host.Services.GetRequiredService<IRuntimeVersionClock>();

            store.BlockNextSnapshot();
            var snapshotTask = projectionReader.GetSnapshotAsync(CancellationToken.None).AsTask();
            await store.SnapshotReadStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

            var submitTask = coordinator.SubmitAsync(CreateSubmission(), CancellationToken.None).AsTask();
            await catalog.CommandValidated.Task.WaitAsync(TimeSpan.FromSeconds(5));

            var prematureCompletion = await Task.WhenAny(submitTask, Task.Delay(TimeSpan.FromMilliseconds(200)));
            Assert.NotSame(submitTask, prematureCompletion);
            Assert.False(store.AcceptStarted.Task.IsCompleted);

            store.ReleaseSnapshotRead.TrySetResult();

            var snapshot = await snapshotTask.WaitAsync(TimeSpan.FromSeconds(5));
            var receipt = await submitTask.WaitAsync(TimeSpan.FromSeconds(5));

            Assert.Empty(snapshot.ActiveCommands);
            Assert.Equal(0, snapshot.LastStreamSequence);
            Assert.Equal(ProductionCommandStatus.Accepted, receipt.State);
            Assert.True(versionClock.LastStreamSequence >= 1);
        }
        finally
        {
            store.ReleaseSnapshotRead.TrySetResult();
            await host.StopAsync(CancellationToken.None);
        }
    }

    private static CommandSubmission CreateSubmission() => new(
        Guid.NewGuid(),
        "System.Ping",
        null,
        null,
        DateTimeOffset.UtcNow,
        "{}",
        "consistency-test-user",
        Guid.NewGuid().ToString("N"));

    private sealed class BlockingSnapshotCommandStore(InMemoryRealtimeOutboxStore outbox) : ICommandStore
    {
        private readonly ConcurrentDictionary<Guid, ProductionCommand> _commands = new();
        private int _blockNextSnapshot;

        public TaskCompletionSource SnapshotReadStarted { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource ReleaseSnapshotRead { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource AcceptStarted { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void BlockNextSnapshot() => Interlocked.Exchange(ref _blockNextSnapshot, 1);

        public ValueTask<CommandAcceptance> AcceptAsync(
            ProductionCommand command,
            RuntimeEventCursor cursor,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            AcceptStarted.TrySetResult();
            _commands[command.Id] = command;
            outbox.Add(command, cursor);
            return ValueTask.FromResult(new CommandAcceptance(CommandAcceptanceKind.Created, command));
        }

        public ValueTask UpdateAsync(
            ProductionCommand command,
            string eventType,
            RuntimeEventCursor cursor,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            _commands[command.Id] = command;
            outbox.Add(command, cursor);
            return ValueTask.CompletedTask;
        }

        public ValueTask<ProductionCommand?> FindAsync(Guid commandId, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            _commands.TryGetValue(commandId, out var command);
            return ValueTask.FromResult(command);
        }

        public async ValueTask<ActiveCommandPage> GetActiveAsync(
            int limit,
            CancellationToken cancellationToken)
        {
            var captured = _commands.Values.ToArray();
            if (Interlocked.Exchange(ref _blockNextSnapshot, 0) == 0)
            {
                return new ActiveCommandPage(captured.Take(limit).ToArray(), captured.Length);
            }

            SnapshotReadStarted.TrySetResult();
            await ReleaseSnapshotRead.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            return new ActiveCommandPage(captured.Take(limit).ToArray(), captured.Length);
        }

        public ValueTask<IReadOnlyList<ProductionCommand>> GetRecoveryCandidatesAsync(
            int batchSize,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            IReadOnlyList<ProductionCommand> result = _commands.Values
                .Where(command => command.Status is ProductionCommandStatus.Accepted or ProductionCommandStatus.Executing)
                .Take(batchSize)
                .ToArray();
            return ValueTask.FromResult(result);
        }
    }

    private sealed class SignallingExecutorCatalog : ICommandExecutorCatalog
    {
        private readonly NoOpExecutor _executor = new();

        public TaskCompletionSource CommandValidated { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public IReadOnlyCollection<string> RegisteredCommandTypes => ["System.Ping"];

        public bool TryGet(string commandType, out ICommandExecutor executor)
        {
            CommandValidated.TrySetResult();
            executor = _executor;
            return string.Equals(commandType, _executor.CommandType, StringComparison.Ordinal);
        }
    }

    private sealed class NoOpExecutor : ICommandExecutor
    {
        public string CommandType => "System.Ping";

        public ValueTask<CommandExecutionResult> ExecuteAsync(
            ProductionCommand command,
            CancellationToken cancellationToken) =>
            ValueTask.FromResult(CommandExecutionResult.Completed());
    }

    private sealed class NullRealtimePublisher : IRealtimeEventPublisher
    {
        public ValueTask PublishCommandChangedAsync(
            CommandStateNotification notification,
            CancellationToken cancellationToken) => ValueTask.CompletedTask;
    }
}
