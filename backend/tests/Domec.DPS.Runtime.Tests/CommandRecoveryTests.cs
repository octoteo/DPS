using System.Collections.Concurrent;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Realtime;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Domain.Commands;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Domec.DPS.Runtime.Tests;

public sealed class CommandRecoveryTests
{
    [Fact]
    public async Task CorruptOutboxStopsHostSoConnectedClientsCannotRemainLive()
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Configuration["Runtime:ProductionQueueCapacity"] = "16";
        builder.Configuration["Runtime:ExecutionQueueCapacity"] = "4";
        builder.Configuration["Runtime:OutboxBatchSize"] = "32";
        builder.Configuration["Runtime:OutboxPollIntervalMilliseconds"] = "10";
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddSingleton<ICommandStore, EmptyCommandStore>();
        builder.Services.AddSingleton<IRealtimeOutboxStore, CorruptOutboxStore>();
        builder.Services.AddSingleton<IRealtimeEventPublisher, NullRealtimePublisher>();
        builder.Services.AddDpsRuntime(builder.Configuration);

        using var host = builder.Build();
        var lifetime = host.Services.GetRequiredService<IHostApplicationLifetime>();
        var stopping = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var registration = lifetime.ApplicationStopping.Register(stopping.SetResult);

        await host.StartAsync();
        await stopping.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(lifetime.ApplicationStopping.IsCancellationRequested);
        var deliveryHealth = host.Services.GetRequiredService<IRealtimeDeliveryHealthReader>().GetStatus();
        Assert.False(deliveryHealth.Ready);
        Assert.Equal("RealtimeDeliveryInvariantViolated", deliveryHealth.DisabledReason);
        await host.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task StartupMarksInterruptedExecutionUnknown_AndRetriesDurableNotification()
    {
        var now = DateTimeOffset.UtcNow;
        var command = CreateExecutingCommand(now);
        var outbox = new InMemoryRealtimeOutboxStore();
        var store = new RecoveryCommandStore(command, outbox);
        var publisher = new FailOnceRealtimePublisher();
        var builder = Host.CreateApplicationBuilder();
        builder.Configuration["Runtime:ProductionQueueCapacity"] = "16";
        builder.Configuration["Runtime:ExecutionQueueCapacity"] = "4";
        builder.Configuration["Runtime:OutboxBatchSize"] = "32";
        builder.Configuration["Runtime:OutboxPollIntervalMilliseconds"] = "10";
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddSingleton<ICommandStore>(store);
        builder.Services.AddSingleton<IRealtimeOutboxStore>(outbox);
        builder.Services.AddSingleton<IRealtimeEventPublisher>(publisher);
        builder.Services.AddDpsRuntime(builder.Configuration);

        using var host = builder.Build();
        await host.StartAsync();
        try
        {
            var recovered = await store.FindAsync(command.Id, CancellationToken.None);
            Assert.NotNull(recovered);
            Assert.Equal(ProductionCommandStatus.Unknown, recovered.Status);
            Assert.Equal("CommandOutcomeUnknownAfterRestart", recovered.FailureCode);

            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            while (publisher.Delivered.IsEmpty)
            {
                await Task.Delay(10, timeout.Token);
            }

            Assert.Equal(1, outbox.FailureMarks);
            Assert.True(publisher.Attempts >= 2);
            Assert.True(publisher.Delivered.TryDequeue(out var notification));
            Assert.Equal(command.Id, notification.CommandId);
            Assert.Equal(ProductionCommandStatus.Unknown, notification.State);
            using var healthTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            while (!host.Services.GetRequiredService<IRealtimeDeliveryHealthReader>().GetStatus().Ready)
            {
                await Task.Delay(10, healthTimeout.Token);
            }
        }
        finally
        {
            await host.StopAsync(CancellationToken.None);
        }
    }

    private static ProductionCommand CreateExecutingCommand(DateTimeOffset now)
    {
        var command = ProductionCommand.Create(
            Guid.NewGuid(),
            "System.Ping",
            "{}",
            "PAYLOAD-HASH",
            "recovery-test-user",
            Guid.NewGuid().ToString("N"),
            null,
            null,
            now);
        command.TransitionTo(ProductionCommandStatus.Validating, now);
        command.TransitionTo(ProductionCommandStatus.Accepted, now);
        command.TransitionTo(ProductionCommandStatus.Executing, now);
        return command;
    }

    private sealed class RecoveryCommandStore(
        ProductionCommand initialCommand,
        InMemoryRealtimeOutboxStore outbox) : ICommandStore
    {
        private readonly ConcurrentDictionary<Guid, ProductionCommand> _commands =
            new([new KeyValuePair<Guid, ProductionCommand>(initialCommand.Id, initialCommand)]);

        public ValueTask<CommandAcceptance> AcceptAsync(
            ProductionCommand command,
            RuntimeEventCursor cursor,
            CancellationToken cancellationToken) => throw new NotSupportedException();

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

        public ValueTask<ActiveCommandPage> GetActiveAsync(int limit, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var all = _commands.Values.ToArray();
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
                .ToArray();
            return ValueTask.FromResult(commands);
        }
    }

    private sealed class FailOnceRealtimePublisher : IRealtimeEventPublisher
    {
        private int _attempts;

        public int Attempts => Volatile.Read(ref _attempts);

        public ConcurrentQueue<CommandStateNotification> Delivered { get; } = new();

        public ValueTask PublishCommandChangedAsync(
            CommandStateNotification notification,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (Interlocked.Increment(ref _attempts) == 1)
            {
                throw new InvalidOperationException("Injected first-delivery failure.");
            }

            Delivered.Enqueue(notification);
            return ValueTask.CompletedTask;
        }
    }

    private sealed class CorruptOutboxStore : IRealtimeOutboxStore
    {
        public ValueTask<int> SupersedeOtherEpochsAsync(
            string currentServerEpoch,
            DateTimeOffset supersededAt,
            CancellationToken cancellationToken) => ValueTask.FromResult(0);

        public ValueTask<IReadOnlyList<PendingRealtimeNotification>> GetPendingAsync(
            string serverEpoch,
            int batchSize,
            CancellationToken cancellationToken) =>
            throw new InvalidDataException("Injected corrupt Outbox payload.");

        public ValueTask MarkPublishedAsync(
            Guid eventId,
            DateTimeOffset publishedAt,
            CancellationToken cancellationToken) => throw new NotSupportedException();

        public ValueTask MarkFailedAsync(
            Guid eventId,
            string failureDetail,
            CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class EmptyCommandStore : ICommandStore
    {
        public ValueTask<CommandAcceptance> AcceptAsync(
            ProductionCommand command,
            RuntimeEventCursor cursor,
            CancellationToken cancellationToken) => throw new NotSupportedException();

        public ValueTask UpdateAsync(
            ProductionCommand command,
            string eventType,
            RuntimeEventCursor cursor,
            CancellationToken cancellationToken) => throw new NotSupportedException();

        public ValueTask<ProductionCommand?> FindAsync(Guid commandId, CancellationToken cancellationToken) =>
            ValueTask.FromResult<ProductionCommand?>(null);

        public ValueTask<ActiveCommandPage> GetActiveAsync(int limit, CancellationToken cancellationToken) =>
            ValueTask.FromResult(new ActiveCommandPage([], 0));

        public ValueTask<IReadOnlyList<ProductionCommand>> GetRecoveryCandidatesAsync(
            int batchSize,
            CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlyList<ProductionCommand>>([]);
    }

    private sealed class NullRealtimePublisher : IRealtimeEventPublisher
    {
        public ValueTask PublishCommandChangedAsync(
            CommandStateNotification notification,
            CancellationToken cancellationToken) => ValueTask.CompletedTask;
    }
}
