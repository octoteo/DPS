using System.Collections.Concurrent;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Common;
using Domec.DPS.Application.Realtime;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Domain.Commands;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Domec.DPS.Runtime.Tests;

public sealed class ProductionCoordinatorTests
{
    [Fact]
    public async Task SubmitPing_PersistsFullLifecycle_AndDeduplicatesCommandId()
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Configuration["Runtime:ProductionQueueCapacity"] = "32";
        builder.Configuration["Runtime:ExecutionQueueCapacity"] = "8";
        builder.Configuration["Runtime:OutboxBatchSize"] = "64";
        builder.Configuration["Runtime:OutboxPollIntervalMilliseconds"] = "10";
        var outbox = new InMemoryRealtimeOutboxStore();
        var store = new InMemoryCommandStore(outbox);
        var realtime = new RecordingRealtimePublisher();
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddSingleton<ICommandStore>(store);
        builder.Services.AddSingleton<IRealtimeOutboxStore>(outbox);
        builder.Services.AddSingleton<IRealtimeEventPublisher>(realtime);
        builder.Services.AddDpsRuntime(builder.Configuration);

        using var host = builder.Build();
        await host.StartAsync();
        try
        {
            var coordinator = host.Services.GetRequiredService<IProductionCoordinator>();
            var commandId = Guid.NewGuid();
            var submission = CreateSubmission(commandId, "{\"value\":1}");

            var receipt = await coordinator.SubmitAsync(submission, CancellationToken.None);
            Assert.Equal(ProductionCommandStatus.Accepted, receipt.State);
            Assert.False(receipt.Duplicate);

            var completed = await WaitForStatusAsync(
                coordinator,
                commandId,
                ProductionCommandStatus.Completed,
                CancellationToken.None);
            Assert.Equal(ProductionCommandStatus.Completed, completed.Status);
            await WaitForRealtimeCountAsync(realtime, 3, CancellationToken.None);
            Assert.Equal(
                [ProductionCommandStatus.Accepted, ProductionCommandStatus.Executing, ProductionCommandStatus.Completed],
                realtime.Statuses.ToArray());
            Assert.Equal([1L, 2L, 3L], realtime.StreamSequences.ToArray());

            var duplicate = await coordinator.SubmitAsync(submission, CancellationToken.None);
            Assert.True(duplicate.Duplicate);
            Assert.Equal(ProductionCommandStatus.Completed, duplicate.State);

            await Assert.ThrowsAsync<CommandConflictException>(async () =>
                await coordinator.SubmitAsync(
                    CreateSubmission(commandId, "{\"value\":2}"),
                    CancellationToken.None));
        }
        finally
        {
            await host.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task CancelBeforeAcceptance_SkipsQueuedCommandAndAllowsNextSubmission()
    {
        var builder = Host.CreateApplicationBuilder();
        var outbox = new InMemoryRealtimeOutboxStore();
        var store = new InMemoryCommandStore(outbox);
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddSingleton<ICommandStore>(store);
        builder.Services.AddSingleton<IRealtimeOutboxStore>(outbox);
        builder.Services.AddSingleton<IRealtimeEventPublisher, RecordingRealtimePublisher>();
        builder.Services.AddDpsRuntime(builder.Configuration);

        using var host = builder.Build();
        await host.StartAsync();
        try
        {
            var coordinator = host.Services.GetRequiredService<IProductionCoordinator>();
            var gate = host.Services.GetRequiredService<RuntimeConsistencyGate>();
            var withdrawn = CreateSubmission(Guid.NewGuid(), "{}") with { CancelBeforeAcceptance = true };
            using var request = new CancellationTokenSource();
            await gate.EnterAsync(CancellationToken.None);
            try
            {
                var queued = coordinator.SubmitAsync(withdrawn, request.Token).AsTask();
                Assert.False(queued.IsCompleted);
                await request.CancelAsync();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => queued);
            }
            finally
            {
                gate.Exit();
            }

            var next = CreateSubmission(Guid.NewGuid(), "{}");
            var receipt = await coordinator.SubmitAsync(next, CancellationToken.None).AsTask().WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(ProductionCommandStatus.Accepted, receipt.State);
            Assert.Null(await coordinator.FindAsync(withdrawn.CommandId, CancellationToken.None));
        }
        finally
        {
            await host.StopAsync(CancellationToken.None);
        }
    }

    private static CommandSubmission CreateSubmission(Guid commandId, string payload) => new(
        commandId,
        "System.Ping",
        null,
        null,
        DateTimeOffset.UtcNow,
        payload,
        "user-1",
        Guid.NewGuid().ToString("N"));

    private static async Task<ProductionCommand> WaitForStatusAsync(
        IProductionCoordinator coordinator,
        Guid commandId,
        ProductionCommandStatus expected,
        CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        while (!timeout.IsCancellationRequested)
        {
            var command = await coordinator.FindAsync(commandId, timeout.Token);
            if (command?.Status == expected)
            {
                return command;
            }

            await Task.Delay(10, timeout.Token);
        }

        throw new TimeoutException($"Command {commandId} did not reach {expected}.");
    }

    private sealed class InMemoryCommandStore(InMemoryRealtimeOutboxStore outbox) : ICommandStore
    {
        private readonly ConcurrentDictionary<Guid, ProductionCommand> _commands = new();

        public ValueTask<CommandAcceptance> AcceptAsync(
            ProductionCommand command,
            RuntimeEventCursor cursor,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (_commands.TryGetValue(command.Id, out var existing))
            {
                var kind = existing.MatchesRequest(
                    command.CommandType,
                    command.PayloadHash,
                    command.ActorUserId,
                    command.ExpectedVersion,
                    command.Reason)
                    ? CommandAcceptanceKind.Duplicate
                    : CommandAcceptanceKind.Conflict;
                return ValueTask.FromResult(new CommandAcceptance(kind, existing));
            }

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
            IReadOnlyList<ProductionCommand> result = _commands.Values
                .Where(command => command.Status is ProductionCommandStatus.Accepted or ProductionCommandStatus.Executing)
                .Take(batchSize)
                .ToArray();
            return ValueTask.FromResult(result);
        }
    }

    private sealed class RecordingRealtimePublisher : IRealtimeEventPublisher
    {
        public ConcurrentQueue<ProductionCommandStatus> Statuses { get; } = new();

        public ConcurrentQueue<long> StreamSequences { get; } = new();

        public ValueTask PublishCommandChangedAsync(
            CommandStateNotification notification,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Statuses.Enqueue(notification.State);
            StreamSequences.Enqueue(notification.StreamSequence);
            return ValueTask.CompletedTask;
        }
    }

    private static async Task WaitForRealtimeCountAsync(
        RecordingRealtimePublisher publisher,
        int expected,
        CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        while (publisher.Statuses.Count < expected)
        {
            await Task.Delay(10, timeout.Token);
        }
    }
}
