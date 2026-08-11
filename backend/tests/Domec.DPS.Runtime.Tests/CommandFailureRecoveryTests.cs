using System.Collections.Concurrent;
using System.Threading.Channels;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Realtime;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Domain.Commands;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Domec.DPS.Runtime.Tests;

public sealed class CommandFailureRecoveryTests
{
    [Fact]
    public async Task DuplicateRetryResumesACommandWhoseAdmissionFailedAfterDurableAccept()
    {
        var outbox = new InMemoryRealtimeOutboxStore();
        var store = new FaultInjectingCommandStore(outbox) { ExecutingFailuresRemaining = 1 };
        using var host = BuildHost(store, outbox);
        await host.StartAsync();
        try
        {
            var coordinator = host.Services.GetRequiredService<IProductionCoordinator>();
            var submission = CreateSubmission();

            await Assert.ThrowsAsync<InvalidOperationException>(async () =>
                await coordinator.SubmitAsync(submission, CancellationToken.None));
            var accepted = await coordinator.FindAsync(submission.CommandId, CancellationToken.None);
            Assert.NotNull(accepted);
            Assert.Equal(ProductionCommandStatus.Accepted, accepted.Status);

            var retry = await coordinator.SubmitAsync(submission, CancellationToken.None);
            Assert.True(retry.Duplicate);
            Assert.Equal(ProductionCommandStatus.Accepted, retry.State);

            var completed = await WaitForStatusAsync(coordinator, submission.CommandId, ProductionCommandStatus.Completed);
            Assert.Equal(ProductionCommandStatus.Completed, completed.Status);
        }
        finally
        {
            await host.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task OutcomePersistenceRetryDoesNotExecuteTheMechanicalCommandTwice()
    {
        var outbox = new InMemoryRealtimeOutboxStore();
        var store = new FaultInjectingCommandStore(outbox) { CompletedFailuresRemaining = 1 };
        var executor = new CountingExecutor();
        using var host = BuildHost(store, outbox, new SingleExecutorCatalog(executor));
        await host.StartAsync();
        try
        {
            var coordinator = host.Services.GetRequiredService<IProductionCoordinator>();
            var submission = CreateSubmission();
            await coordinator.SubmitAsync(submission, CancellationToken.None);

            await WaitForStatusAsync(coordinator, submission.CommandId, ProductionCommandStatus.Completed);

            Assert.Equal(1, executor.ExecutionCount);
            Assert.Equal(1, store.CompletedFailuresInjected);
        }
        finally
        {
            await host.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task SaturatedExecutionQueueBackpressuresSubmissionsWithoutBlockingOutcomes()
    {
        var outbox = new InMemoryRealtimeOutboxStore();
        var store = new FaultInjectingCommandStore(outbox);
        var executor = new BlockingExecutor();
        using var host = BuildHost(
            store,
            outbox,
            new SingleExecutorCatalog(executor),
            executionQueueCapacity: 4);
        await host.StartAsync();
        try
        {
            var coordinator = host.Services.GetRequiredService<IProductionCoordinator>();
            var submissions = Enumerable.Range(0, 6).Select(_ => CreateSubmission()).ToArray();

            await coordinator.SubmitAsync(submissions[0], CancellationToken.None);
            Assert.Equal(submissions[0].CommandId, await executor.WaitForStartAsync());
            for (var index = 1; index <= 4; index++)
            {
                await coordinator.SubmitAsync(submissions[index], CancellationToken.None);
            }

            var saturatedReceipt = coordinator.SubmitAsync(submissions[5], CancellationToken.None).AsTask();
            await WaitForStatusAsync(
                coordinator,
                submissions[5].CommandId,
                ProductionCommandStatus.Executing);
            Assert.False(saturatedReceipt.IsCompleted);

            for (var index = 1; index < submissions.Length; index++)
            {
                executor.ReleaseOne();
                Assert.Equal(submissions[index].CommandId, await executor.WaitForStartAsync());
                if (index == 1)
                {
                    Assert.Equal(
                        submissions[5].CommandId,
                        (await saturatedReceipt.WaitAsync(TimeSpan.FromSeconds(5))).CommandId);
                }
            }

            executor.ReleaseOne();

            foreach (var submission in submissions)
            {
                var completed = await WaitForStatusAsync(
                    coordinator,
                    submission.CommandId,
                    ProductionCommandStatus.Completed);
                Assert.Null(completed.FailureCode);
            }
        }
        finally
        {
            await host.StopAsync(CancellationToken.None);
        }
    }

    private static IHost BuildHost(
        FaultInjectingCommandStore store,
        InMemoryRealtimeOutboxStore outbox,
        ICommandExecutorCatalog? catalog = null,
        int executionQueueCapacity = 4)
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Configuration["Runtime:ProductionQueueCapacity"] = "16";
        builder.Configuration["Runtime:ExecutionQueueCapacity"] = executionQueueCapacity.ToString(
            System.Globalization.CultureInfo.InvariantCulture);
        builder.Configuration["Runtime:OutboxBatchSize"] = "32";
        builder.Configuration["Runtime:OutboxPollIntervalMilliseconds"] = "10";
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddSingleton<ICommandStore>(store);
        builder.Services.AddSingleton<IRealtimeOutboxStore>(outbox);
        builder.Services.AddSingleton<IRealtimeEventPublisher, NullRealtimePublisher>();
        builder.Services.AddDpsRuntime(builder.Configuration);
        if (catalog is not null)
        {
            builder.Services.AddSingleton(catalog);
        }

        return builder.Build();
    }

    private static CommandSubmission CreateSubmission() => new(
        Guid.NewGuid(),
        "System.Ping",
        null,
        null,
        DateTimeOffset.UtcNow,
        "{}",
        "failure-recovery-user",
        Guid.NewGuid().ToString("N"));

    private static async Task<ProductionCommand> WaitForStatusAsync(
        IProductionCoordinator coordinator,
        Guid commandId,
        ProductionCommandStatus status)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (true)
        {
            var command = await coordinator.FindAsync(commandId, timeout.Token);
            if (command?.Status == status)
            {
                return command;
            }

            await Task.Delay(10, timeout.Token);
        }
    }

    private sealed class FaultInjectingCommandStore(InMemoryRealtimeOutboxStore outbox) : ICommandStore
    {
        private readonly ConcurrentDictionary<Guid, ProductionCommand> _commands = new();
        private int _completedFailuresInjected;

        public int ExecutingFailuresRemaining { get; set; }

        public int CompletedFailuresRemaining { get; set; }

        public int CompletedFailuresInjected => Volatile.Read(ref _completedFailuresInjected);

        public ValueTask<CommandAcceptance> AcceptAsync(
            ProductionCommand command,
            RuntimeEventCursor cursor,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (_commands.TryGetValue(command.Id, out var existing))
            {
                return ValueTask.FromResult(new CommandAcceptance(CommandAcceptanceKind.Duplicate, Clone(existing)));
            }

            _commands[command.Id] = Clone(command);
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
            if (command.Status == ProductionCommandStatus.Executing && ExecutingFailuresRemaining > 0)
            {
                ExecutingFailuresRemaining--;
                throw new InvalidOperationException("Injected Executing persistence failure.");
            }

            if (command.Status == ProductionCommandStatus.Completed && CompletedFailuresRemaining > 0)
            {
                CompletedFailuresRemaining--;
                Interlocked.Increment(ref _completedFailuresInjected);
                throw new InvalidOperationException("Injected Completed persistence failure.");
            }

            _commands[command.Id] = Clone(command);
            outbox.Add(command, cursor);
            return ValueTask.CompletedTask;
        }

        public ValueTask<ProductionCommand?> FindAsync(Guid commandId, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.FromResult(
                _commands.TryGetValue(commandId, out var command) ? Clone(command) : null);
        }

        public ValueTask<ActiveCommandPage> GetActiveAsync(int limit, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var all = _commands.Values.Select(Clone).ToArray();
            return ValueTask.FromResult(new ActiveCommandPage(all.Take(limit).ToArray(), all.Length));
        }

        public ValueTask<IReadOnlyList<ProductionCommand>> GetRecoveryCandidatesAsync(
            int batchSize,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            IReadOnlyList<ProductionCommand> commands = _commands.Values
                .Where(command => command.Status is ProductionCommandStatus.Accepted or ProductionCommandStatus.Executing)
                .Take(batchSize)
                .Select(Clone)
                .ToArray();
            return ValueTask.FromResult(commands);
        }

        private static ProductionCommand Clone(ProductionCommand command) => ProductionCommand.Rehydrate(
            command.Id,
            command.CommandType,
            command.PayloadJson,
            command.PayloadHash,
            command.ActorUserId,
            command.CorrelationId,
            command.Reason,
            command.ExpectedVersion,
            command.Status,
            command.Version,
            command.CreatedAt,
            command.UpdatedAt,
            command.FailureCode,
            command.FailureDetail);
    }

    private sealed class CountingExecutor : ICommandExecutor
    {
        private int _executionCount;

        public string CommandType => "System.Ping";

        public int ExecutionCount => Volatile.Read(ref _executionCount);

        public ValueTask<CommandExecutionResult> ExecuteAsync(
            ProductionCommand command,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Interlocked.Increment(ref _executionCount);
            return ValueTask.FromResult(CommandExecutionResult.Completed());
        }
    }

    private sealed class BlockingExecutor : ICommandExecutor
    {
        private readonly Channel<Guid> _started = Channel.CreateUnbounded<Guid>();
        private readonly Channel<bool> _releases = Channel.CreateUnbounded<bool>();

        public string CommandType => "System.Ping";

        public async ValueTask<CommandExecutionResult> ExecuteAsync(
            ProductionCommand command,
            CancellationToken cancellationToken)
        {
            await _started.Writer.WriteAsync(command.Id, cancellationToken);
            await _releases.Reader.ReadAsync(cancellationToken);
            return CommandExecutionResult.Completed();
        }

        public async Task<Guid> WaitForStartAsync() =>
            await _started.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));

        public void ReleaseOne() => Assert.True(_releases.Writer.TryWrite(true));
    }

    private sealed class SingleExecutorCatalog(ICommandExecutor executor) : ICommandExecutorCatalog
    {
        public IReadOnlyCollection<string> RegisteredCommandTypes => [executor.CommandType];

        public bool TryGet(string commandType, out ICommandExecutor commandExecutor)
        {
            commandExecutor = executor;
            return string.Equals(commandType, executor.CommandType, StringComparison.Ordinal);
        }
    }

    private sealed class NullRealtimePublisher : IRealtimeEventPublisher
    {
        public ValueTask PublishCommandChangedAsync(
            CommandStateNotification notification,
            CancellationToken cancellationToken) => ValueTask.CompletedTask;
    }
}
