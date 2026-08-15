using System.Collections.Concurrent;
using System.Diagnostics;
using System.Threading.Channels;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Common;
using Domec.DPS.Application.Realtime;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Domain.Commands;
using Domec.DPS.Runtime.Commands;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Xunit.Abstractions;

namespace Domec.DPS.Runtime.Tests;

public sealed class BackpressureBenchmarkTests
{
    private readonly ITestOutputHelper _output;

    public BackpressureBenchmarkTests(ITestOutputHelper output) => _output = output;

    [Fact]
    public async Task ProductionQueue_SaturatesAtConfiguredCapacity_AndReturnsExplicitCapacityError()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Runtime:ProductionQueueCapacity"] = "256",
                ["Runtime:ExecutionQueueCapacity"] = "64",
                ["Runtime:OutboxBatchSize"] = "128",
                ["Runtime:OutboxPollIntervalMilliseconds"] = "50",
            })
            .Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<ICommandStore, NonConsumingCommandStore>();
        services.AddSingleton<IRealtimeEventPublisher, NullRealtimePublisher>();
        services.AddDpsRuntime(configuration);
        await using var provider = services.BuildServiceProvider();
        var coordinator = provider.GetRequiredService<IProductionCoordinator>();

        var pending = Enumerable.Range(0, 256)
            .Select(index => coordinator.SubmitAsync(CreateSubmission(index), CancellationToken.None).AsTask())
            .ToArray();
        Assert.All(pending, task => Assert.False(task.IsCompleted));

        var exception = await Assert.ThrowsAsync<QueueCapacityExceededException>(async () =>
            await coordinator.SubmitAsync(CreateSubmission(256), CancellationToken.None));

        Assert.Equal("QueueCapacityExceeded", exception.Code);
        _output.WriteLine(
            "ProductionQueue saturated: capacity=256, submitted=256 pending, 257th Submit returned Code={0}.",
            exception.Code);
    }

    [Fact]
    public async Task ExecutionQueue_BackpressuresNewWriteAsyncWhenSaturated_NoDomainFailure()
    {
        var options = Options.Create(new RuntimeOptions
        {
            ProductionQueueCapacity = 256,
            ExecutionQueueCapacity = 64,
            OutboxBatchSize = 128,
        });
        var queue = new CommandExecutionQueue(options);

        for (var index = 0; index < 64; index++)
        {
            await queue.WriteAsync(Guid.NewGuid(), CancellationToken.None);
        }

        var blocked = queue.WriteAsync(Guid.NewGuid(), CancellationToken.None).AsTask();
        Assert.False(blocked.IsCompleted);

        Assert.True(queue.Reader.TryRead(out _));
        await blocked.WaitAsync(TimeSpan.FromSeconds(1));

        _output.WriteLine(
            "ExecutionQueue saturated: capacity=64, enqueued=64, 65th WriteAsync backpressured until 1 slot freed.");
    }

    [Fact]
    public async Task Backpressure_NeverCausesSilentOutcomeDrop()
    {
        var outbox = new InMemoryRealtimeOutboxStore();
        var store = new InMemoryCommandStore(outbox);
        var executor = new BlockingExecutor();
        using var host = BuildHost(store, outbox, new SingleExecutorCatalog(executor), executionQueueCapacity: 4);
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
            await WaitForStatusAsync(coordinator, submissions[5].CommandId, ProductionCommandStatus.Executing);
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

            _output.WriteLine(
                "Backpressure under saturation: capacity=4, 6 Commands, all reached Completed, no Outcome lost.");
        }
        finally
        {
            await host.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public void CapacityError_IsExplicitDomainOutcome_NotSilentDrop()
    {
        var exception = new QueueCapacityExceededException();

        Assert.IsAssignableFrom<DpsApplicationException>(exception);
        Assert.Equal("QueueCapacityExceeded", exception.Code);
        Assert.NotEmpty(exception.Message);

        _output.WriteLine(
            "CapacityError is explicit Domain outcome: Type={0}, Code={1}, Message={2}",
            exception.GetType().Name,
            exception.Code,
            exception.Message);
    }

    [Fact]
    public async Task LatencyBenchmarks_RecordsP50P95P99()
    {
        var outbox = new InMemoryRealtimeOutboxStore();
        var store = new InMemoryCommandStore(outbox);
        using var host = BuildHost(store, outbox, catalog: null, executionQueueCapacity: 64);
        await host.StartAsync();
        try
        {
            var coordinator = host.Services.GetRequiredService<IProductionCoordinator>();
            const int commandCount = 100;
            var latencies = new List<double>(commandCount);

            for (var index = 0; index < commandCount; index++)
            {
                var submission = CreateSubmission();
                var stopwatch = Stopwatch.StartNew();
                await coordinator.SubmitAsync(submission, CancellationToken.None);
                await WaitForStatusAsync(coordinator, submission.CommandId, ProductionCommandStatus.Completed);
                stopwatch.Stop();
                latencies.Add(stopwatch.Elapsed.TotalMilliseconds);
            }

            var p50 = Percentile(latencies, 50);
            var p95 = Percentile(latencies, 95);
            var p99 = Percentile(latencies, 99);
            _output.WriteLine(
                "Latency (ms) over {0} Commands: P50={1:F3}, P95={2:F3}, P99={3:F3}, Min={4:F3}, Max={5:F3}, Avg={6:F3}",
                commandCount,
                p50,
                p95,
                p99,
                latencies.Min(),
                latencies.Max(),
                latencies.Average());
        }
        finally
        {
            await host.StopAsync(CancellationToken.None);
        }
    }

    private static IHost BuildHost(
        ICommandStore store,
        InMemoryRealtimeOutboxStore outbox,
        ICommandExecutorCatalog? catalog = null,
        int executionQueueCapacity = 64,
        int productionQueueCapacity = 256)
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Configuration["Runtime:ProductionQueueCapacity"] = productionQueueCapacity.ToString(
            System.Globalization.CultureInfo.InvariantCulture);
        builder.Configuration["Runtime:ExecutionQueueCapacity"] = executionQueueCapacity.ToString(
            System.Globalization.CultureInfo.InvariantCulture);
        builder.Configuration["Runtime:OutboxBatchSize"] = "128";
        builder.Configuration["Runtime:OutboxPollIntervalMilliseconds"] = "50";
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

    private static CommandSubmission CreateSubmission(int index) => new(
        Guid.NewGuid(),
        "System.Ping",
        null,
        null,
        DateTimeOffset.UtcNow,
        $"{{\"index\":{index}}}",
        "benchmark-user",
        Guid.NewGuid().ToString("N"));

    private static CommandSubmission CreateSubmission() => new(
        Guid.NewGuid(),
        "System.Ping",
        null,
        null,
        DateTimeOffset.UtcNow,
        "{}",
        "benchmark-user",
        Guid.NewGuid().ToString("N"));

    private static async Task<ProductionCommand> WaitForStatusAsync(
        IProductionCoordinator coordinator,
        Guid commandId,
        ProductionCommandStatus expected)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (true)
        {
            var command = await coordinator.FindAsync(commandId, timeout.Token);
            if (command?.Status == expected)
            {
                return command;
            }

            await Task.Delay(10, timeout.Token);
        }
    }

    private static double Percentile(List<double> values, int percentile)
    {
        var sorted = values.OrderBy(v => v).ToArray();
        var index = (int)Math.Ceiling(percentile / 100.0 * sorted.Length) - 1;
        return sorted[Math.Max(0, index)];
    }

    private sealed class NonConsumingCommandStore : ICommandStore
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

        public ValueTask<ProductionCommand?> FindAsync(
            Guid commandId,
            CancellationToken cancellationToken) =>
            ValueTask.FromResult<ProductionCommand?>(null);

        public ValueTask<ActiveCommandPage> GetActiveAsync(int limit, CancellationToken cancellationToken) =>
            ValueTask.FromResult(new ActiveCommandPage([], 0));

        public ValueTask<IReadOnlyList<ProductionCommand>> GetRecoveryCandidatesAsync(
            int batchSize,
            CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlyList<ProductionCommand>>([]);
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
