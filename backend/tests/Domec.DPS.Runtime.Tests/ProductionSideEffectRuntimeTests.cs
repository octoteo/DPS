using System.Collections.Concurrent;
using System.Threading.Channels;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Realtime;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Domain.Commands;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Domec.DPS.Runtime.Tests;

public sealed class ProductionSideEffectRuntimeTests
{
    [Fact]
    public async Task BlockingDeviceIoDoesNotBlockTheProductionCoordinatorOrUnrelatedCommands()
    {
        var commandStore = new MemoryCommandStore();
        var sideEffects = new MemorySideEffectStore(commandStore);
        var dispatcher = new BlockingDispatcher();
        using var host = BuildHost(commandStore, sideEffects, dispatcher, new SideEffectPlanningExecutor());
        await host.StartAsync();
        try
        {
            var coordinator = host.Services.GetRequiredService<IProductionCoordinator>();
            var sideEffectCommand = Submission(SideEffectPlanningExecutor.Type);
            await coordinator.SubmitAsync(sideEffectCommand, CancellationToken.None);
            var dispatch = await dispatcher.WaitForStartAsync();

            var ping = Submission("System.Ping");
            await coordinator.SubmitAsync(ping, CancellationToken.None);
            var completedPing = await WaitForStatusAsync(
                coordinator,
                ping.CommandId,
                ProductionCommandStatus.Completed);

            Assert.Equal(ProductionCommandStatus.Completed, completedPing.Status);
            Assert.Equal(ProductionCommandStatus.Executing,
                (await coordinator.FindAsync(sideEffectCommand.CommandId, CancellationToken.None))!.Status);
            Assert.Equal(sideEffectCommand.CommandId, dispatch.CommandId);

            dispatcher.Release();
            var completedSideEffect = await WaitForStatusAsync(
                coordinator,
                sideEffectCommand.CommandId,
                ProductionCommandStatus.Completed);
            Assert.Equal(ProductionCommandStatus.Completed, completedSideEffect.Status);
            Assert.Equal(1, dispatcher.DispatchCount);
        }
        finally
        {
            dispatcher.Release();
            await host.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task ExceptionAfterDispatchJournalBecomesUnknownWithoutAutomaticRedispatch()
    {
        var commandStore = new MemoryCommandStore();
        var sideEffects = new MemorySideEffectStore(commandStore);
        var dispatcher = new ThrowingDispatcher();
        using var host = BuildHost(commandStore, sideEffects, dispatcher, new SideEffectPlanningExecutor());
        await host.StartAsync();
        try
        {
            var coordinator = host.Services.GetRequiredService<IProductionCoordinator>();
            var submission = Submission(SideEffectPlanningExecutor.Type);
            await coordinator.SubmitAsync(submission, CancellationToken.None);

            var unknown = await WaitForStatusAsync(
                coordinator,
                submission.CommandId,
                ProductionCommandStatus.Unknown);

            Assert.Equal("SideEffectDispatchedButUnknown", unknown.FailureCode);
            Assert.Equal(1, dispatcher.DispatchCount);
            Assert.Equal(SideEffectOutcome.DispatchedButUnknown, Assert.Single(sideEffects.Results).Outcome);
            await Task.Delay(100);
            Assert.Equal(1, dispatcher.DispatchCount);
        }
        finally
        {
            await host.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task StartupRecoveryMarksIncompleteDispatchUnknownBeforeTheWorkerCanRedispatch()
    {
        var commandStore = new MemoryCommandStore();
        var outbox = new InMemoryRealtimeOutboxStore();
        commandStore.Outbox = outbox;
        var now = DateTimeOffset.UtcNow;
        var command = ExecutingCommand(now);
        await commandStore.SeedAsync(command);
        var sideEffects = new MemorySideEffectStore(commandStore);
        await sideEffects.StageAsync(command, Plan(command.Id, now), Cursor(1), CancellationToken.None);
        var claimed = Assert.IsType<DeviceSideEffectDispatch>(await sideEffects.TryClaimPendingAsync(
            "epoch-before-restart", now.AddSeconds(1), CancellationToken.None));
        var dispatcher = new CountingDispatcher();
        using var host = BuildHost(commandStore, sideEffects, dispatcher, new SideEffectPlanningExecutor(), outbox);

        await host.StartAsync();
        try
        {
            var coordinator = host.Services.GetRequiredService<IProductionCoordinator>();
            var recovered = await WaitForStatusAsync(
                coordinator,
                command.Id,
                ProductionCommandStatus.Unknown);

            Assert.Equal("SideEffectDispatchedButUnknown", recovered.FailureCode);
            var result = Assert.Single(sideEffects.Results);
            Assert.Equal(claimed.DispatchId, result.ResultId);
            Assert.Equal("ProcessRestartAfterDispatch", result.ProtocolCode);
            Assert.Equal(0, dispatcher.DispatchCount);
        }
        finally
        {
            await host.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task CancellationAfterDispatchCannotHideAnUnprovablePhysicalOutcome()
    {
        var commandStore = new MemoryCommandStore();
        var sideEffects = new MemorySideEffectStore(commandStore);
        var dispatcher = new ControlledTimeoutDispatcher();
        using var host = BuildHost(commandStore, sideEffects, dispatcher, new SideEffectPlanningExecutor());
        await host.StartAsync();
        try
        {
            var coordinator = host.Services.GetRequiredService<IProductionCoordinator>();
            var submission = Submission(SideEffectPlanningExecutor.Type);
            await coordinator.SubmitAsync(submission, CancellationToken.None);
            await dispatcher.WaitForStartAsync();
            await coordinator.RecordOutcomeAsync(
                submission.CommandId,
                new CommandExecutionResult(ProductionCommandStatus.Cancelled),
                CancellationToken.None);

            dispatcher.FailAsTimedOut();
            var unknown = await WaitForStatusAsync(
                coordinator,
                submission.CommandId,
                ProductionCommandStatus.Unknown);

            Assert.Equal("SideEffectDispatchedButUnknown", unknown.FailureCode);
            Assert.Equal(1, dispatcher.DispatchCount);
            Assert.Equal(SideEffectOutcome.DispatchedButUnknown, Assert.Single(sideEffects.Results).Outcome);
        }
        finally
        {
            dispatcher.FailAsTimedOut();
            await host.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public void SingleWriterExecutorsDoNotDependOnTheDeviceDispatchPort()
    {
        var runtimeAssembly = typeof(Domec.DPS.Runtime.DependencyInjection).Assembly;
        var executorTypes = runtimeAssembly.GetTypes()
            .Where(type => !type.IsAbstract && typeof(ISingleWriterCommandExecutor).IsAssignableFrom(type))
            .ToArray();

        Assert.NotEmpty(executorTypes);
        Assert.All(executorTypes, type =>
        {
            var dependencies = type.GetConstructors()
                .SelectMany(constructor => constructor.GetParameters())
                .Select(parameter => parameter.ParameterType)
                .ToArray();
            Assert.DoesNotContain(typeof(IDeviceSideEffectDispatcher), dependencies);
            Assert.DoesNotContain(dependencies, dependency =>
                string.Equals(
                    dependency.FullName,
                    "Domec.DPS.Communication.Abstractions.Io.IDeviceIo",
                    StringComparison.Ordinal));
        });
    }

    private static IHost BuildHost(
        MemoryCommandStore commandStore,
        MemorySideEffectStore sideEffects,
        IDeviceSideEffectDispatcher dispatcher,
        ICommandExecutor executor,
        InMemoryRealtimeOutboxStore? outbox = null)
    {
        outbox ??= new InMemoryRealtimeOutboxStore();
        commandStore.Outbox = outbox;
        var builder = Host.CreateApplicationBuilder();
        builder.Configuration["Runtime:ProductionQueueCapacity"] = "32";
        builder.Configuration["Runtime:ExecutionQueueCapacity"] = "8";
        builder.Configuration["Runtime:OutboxBatchSize"] = "32";
        builder.Configuration["Runtime:OutboxPollIntervalMilliseconds"] = "10";
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddSingleton<ICommandStore>(commandStore);
        builder.Services.AddSingleton<IProductionSideEffectStore>(sideEffects);
        builder.Services.AddSingleton(dispatcher);
        builder.Services.AddSingleton<IRealtimeOutboxStore>(outbox);
        builder.Services.AddSingleton<IRealtimeEventPublisher, NullRealtimePublisher>();
        builder.Services.AddDpsRuntime(builder.Configuration);
        builder.Services.AddSingleton(executor);
        return builder.Build();
    }

    private static CommandSubmission Submission(string commandType) => new(
        Guid.NewGuid(),
        commandType,
        null,
        null,
        DateTimeOffset.UtcNow,
        "{}",
        "runtime-side-effect-test",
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

    private static ProductionCommand ExecutingCommand(DateTimeOffset now)
    {
        var command = ProductionCommand.Create(
            Guid.NewGuid(), SideEffectPlanningExecutor.Type, "{}", "HASH", "recovery-user",
            Guid.NewGuid().ToString("N"), null, null, now);
        command.TransitionTo(ProductionCommandStatus.Validating, now);
        command.TransitionTo(ProductionCommandStatus.Accepted, now);
        command.TransitionTo(ProductionCommandStatus.Executing, now);
        return command;
    }

    private static ProductionSideEffectPlan Plan(Guid commandId, DateTimeOffset now) => new(
        new ProductionIntent(Guid.NewGuid(), commandId, "Test.Intent", "{}", now),
        new DeviceSideEffectIntent(
            Guid.NewGuid(), commandId, "PLC-01", "Test.Invoke", "{}",
            $"{commandId:D}:Test.Invoke", now));

    private static RuntimeEventCursor Cursor(long sequence) => new("runtime-test", sequence, sequence);

    private sealed class SideEffectPlanningExecutor : ICommandExecutor
    {
        public const string Type = "Test.SideEffect";

        public string CommandType => Type;

        public ValueTask<CommandExecutionResult> ExecuteAsync(
            ProductionCommand command,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.FromResult(CommandExecutionResult.RequiresDispatch(
                Plan(command.Id, DateTimeOffset.UtcNow)));
        }
    }

    private sealed class BlockingDispatcher : IDeviceSideEffectDispatcher
    {
        private readonly Channel<DeviceSideEffectDispatch> _started = Channel.CreateUnbounded<DeviceSideEffectDispatch>();
        private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _dispatchCount;

        public int DispatchCount => Volatile.Read(ref _dispatchCount);

        public async ValueTask<SideEffectDispatchResult> DispatchAsync(
            DeviceSideEffectDispatch dispatch,
            CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _dispatchCount);
            await _started.Writer.WriteAsync(dispatch, cancellationToken);
            await _release.Task.WaitAsync(cancellationToken);
            return new SideEffectDispatchResult(
                Guid.NewGuid(), dispatch.DispatchId, dispatch.EffectId, dispatch.CommandId,
                SideEffectOutcome.Succeeded, DateTimeOffset.UtcNow, "DONE");
        }

        public async Task<DeviceSideEffectDispatch> WaitForStartAsync() =>
            await _started.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));

        public void Release() => _release.TrySetResult();
    }

    private sealed class ThrowingDispatcher : IDeviceSideEffectDispatcher
    {
        private int _dispatchCount;

        public int DispatchCount => Volatile.Read(ref _dispatchCount);

        public ValueTask<SideEffectDispatchResult> DispatchAsync(
            DeviceSideEffectDispatch dispatch,
            CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _dispatchCount);
            throw new IOException("Injected connection loss after dispatch.");
        }
    }

    private sealed class CountingDispatcher : IDeviceSideEffectDispatcher
    {
        private int _dispatchCount;

        public int DispatchCount => Volatile.Read(ref _dispatchCount);

        public ValueTask<SideEffectDispatchResult> DispatchAsync(
            DeviceSideEffectDispatch dispatch,
            CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _dispatchCount);
            return ValueTask.FromResult(new SideEffectDispatchResult(
                Guid.NewGuid(), dispatch.DispatchId, dispatch.EffectId, dispatch.CommandId,
                SideEffectOutcome.Succeeded, DateTimeOffset.UtcNow));
        }
    }

    private sealed class ControlledTimeoutDispatcher : IDeviceSideEffectDispatcher
    {
        private readonly TaskCompletionSource _started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _fail = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _dispatchCount;

        public int DispatchCount => Volatile.Read(ref _dispatchCount);

        public async ValueTask<SideEffectDispatchResult> DispatchAsync(
            DeviceSideEffectDispatch dispatch,
            CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _dispatchCount);
            _started.TrySetResult();
            await _fail.Task.WaitAsync(cancellationToken);
            throw new TimeoutException("Injected timeout after Dispatch Journal commit.");
        }

        public Task WaitForStartAsync() => _started.Task.WaitAsync(TimeSpan.FromSeconds(5));

        public void FailAsTimedOut() => _fail.TrySetResult();
    }

    private sealed class MemorySideEffectStore(MemoryCommandStore commands) : IProductionSideEffectStore
    {
        private readonly object _sync = new();
        private ProductionSideEffectPlan? _plan;
        private DeviceSideEffectDispatch? _dispatch;
        private bool _pending;
        private int _attempt;
        private readonly HashSet<Guid> _resultIds = [];

        public ConcurrentQueue<SideEffectDispatchResult> Results { get; } = new();

        public ValueTask<SideEffectStageResult> StageAsync(
            ProductionCommand command,
            ProductionSideEffectPlan plan,
            RuntimeEventCursor cursor,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            lock (_sync)
            {
                if (_plan is not null)
                {
                    var duplicate = _plan.SideEffect.IdempotencyKey == plan.SideEffect.IdempotencyKey &&
                        _plan.SideEffect.EffectId == plan.SideEffect.EffectId;
                    return ValueTask.FromResult(new SideEffectStageResult(
                        duplicate ? SideEffectStageKind.Duplicate : SideEffectStageKind.Conflict,
                        _plan.SideEffect.EffectId));
                }

                _plan = plan;
                _pending = true;
                return ValueTask.FromResult(new SideEffectStageResult(
                    SideEffectStageKind.Created,
                    plan.SideEffect.EffectId));
            }
        }

        public ValueTask<DeviceSideEffectDispatch?> TryClaimPendingAsync(
            string serverEpoch,
            DateTimeOffset now,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            lock (_sync)
            {
                if (!_pending || _plan is null)
                {
                    return ValueTask.FromResult<DeviceSideEffectDispatch?>(null);
                }

                _pending = false;
                _attempt++;
                _dispatch = new DeviceSideEffectDispatch(
                    Guid.NewGuid(),
                    _plan.SideEffect.EffectId,
                    _plan.SideEffect.CommandId,
                    _plan.SideEffect.DeviceId,
                    _plan.SideEffect.OperationKey,
                    _plan.SideEffect.PayloadJson,
                    _plan.SideEffect.IdempotencyKey,
                    _attempt,
                    serverEpoch,
                    now);
                return ValueTask.FromResult<DeviceSideEffectDispatch?>(_dispatch);
            }
        }

        public async ValueTask<SideEffectCompletion> CompleteAsync(
            ProductionCommand command,
            SideEffectDispatchResult result,
            RuntimeEventCursor cursor,
            CancellationToken cancellationToken)
        {
            lock (_sync)
            {
                if (!_resultIds.Add(result.ResultId))
                {
                    return new SideEffectCompletion(true, commands.Find(command.Id)!);
                }

                if (_dispatch?.DispatchId != result.DispatchId)
                {
                    throw new InvalidOperationException("Dispatch identity mismatch.");
                }

                Results.Enqueue(result);
                _dispatch = null;
                _pending = result.Outcome == SideEffectOutcome.NotDispatched;
            }

            if (result.Outcome != SideEffectOutcome.NotDispatched)
            {
                await commands.UpdateAsync(command, $"Command{command.Status}", cursor, cancellationToken);
            }

            return new SideEffectCompletion(false, command);
        }

        public ValueTask<IReadOnlyList<DeviceSideEffectDispatch>> GetIncompleteDispatchesAsync(
            int batchSize,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            lock (_sync)
            {
                IReadOnlyList<DeviceSideEffectDispatch> result = _dispatch is null ? [] : [_dispatch];
                return ValueTask.FromResult(result);
            }
        }
    }

    private sealed class MemoryCommandStore : ICommandStore
    {
        private readonly ConcurrentDictionary<Guid, ProductionCommand> _commands = new();

        public InMemoryRealtimeOutboxStore? Outbox { get; set; }

        public ValueTask SeedAsync(ProductionCommand command)
        {
            _commands[command.Id] = Clone(command);
            return ValueTask.CompletedTask;
        }

        public ProductionCommand? Find(Guid commandId) =>
            _commands.TryGetValue(commandId, out var command) ? Clone(command) : null;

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
            Outbox?.Add(command, cursor);
            return ValueTask.FromResult(new CommandAcceptance(CommandAcceptanceKind.Created, command));
        }

        public ValueTask UpdateAsync(
            ProductionCommand command,
            string eventType,
            RuntimeEventCursor cursor,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            _commands[command.Id] = Clone(command);
            Outbox?.Add(command, cursor);
            return ValueTask.CompletedTask;
        }

        public ValueTask<ProductionCommand?> FindAsync(Guid commandId, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.FromResult(Find(commandId));
        }

        public ValueTask<ActiveCommandPage> GetActiveAsync(int limit, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var active = _commands.Values.Where(command => !Terminal(command.Status)).Select(Clone).ToArray();
            return ValueTask.FromResult(new ActiveCommandPage(active.Take(limit).ToArray(), active.Length));
        }

        public ValueTask<IReadOnlyList<ProductionCommand>> GetRecoveryCandidatesAsync(
            int batchSize,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            IReadOnlyList<ProductionCommand> result = _commands.Values
                .Where(command => command.Status is ProductionCommandStatus.Accepted or ProductionCommandStatus.Executing)
                .Take(batchSize)
                .Select(Clone)
                .ToArray();
            return ValueTask.FromResult(result);
        }

        private static bool Terminal(ProductionCommandStatus status) => status is
            ProductionCommandStatus.Completed or ProductionCommandStatus.Rejected or
            ProductionCommandStatus.Failed or ProductionCommandStatus.TimedOut or
            ProductionCommandStatus.Cancelled;

        private static ProductionCommand Clone(ProductionCommand command) => ProductionCommand.Rehydrate(
            command.Id, command.CommandType, command.PayloadJson, command.PayloadHash,
            command.ActorUserId, command.CorrelationId, command.Reason, command.ExpectedVersion,
            command.Status, command.Version, command.CreatedAt, command.UpdatedAt,
            command.FailureCode, command.FailureDetail);
    }

    private sealed class NullRealtimePublisher : IRealtimeEventPublisher
    {
        public ValueTask PublishCommandChangedAsync(
            CommandStateNotification notification,
            CancellationToken cancellationToken) => ValueTask.CompletedTask;
    }
}
