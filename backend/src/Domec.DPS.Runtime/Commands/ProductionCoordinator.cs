using System.Threading.Channels;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Common;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Domain.Commands;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Domec.DPS.Runtime.Commands;

internal sealed class ProductionCoordinator : BackgroundService, IProductionCoordinator
{
    private readonly Channel<CoordinatorWorkItem> _channel;
    private readonly CommandExecutionQueue _executionQueue;
    private readonly ICommandExecutorCatalog _executors;
    private readonly ICommandStore _store;
    private readonly RuntimeConsistencyGate _consistencyGate;
    private readonly IRuntimeVersionClock _versionClock;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<ProductionCoordinator> _logger;

    public ProductionCoordinator(
        IOptions<RuntimeOptions> options,
        CommandExecutionQueue executionQueue,
        ICommandExecutorCatalog executors,
        ICommandStore store,
        RuntimeConsistencyGate consistencyGate,
        IRuntimeVersionClock versionClock,
        TimeProvider timeProvider,
        ILogger<ProductionCoordinator> logger)
    {
        _executionQueue = executionQueue;
        _executors = executors;
        _store = store;
        _consistencyGate = consistencyGate;
        _versionClock = versionClock;
        _timeProvider = timeProvider;
        _logger = logger;
        _channel = Channel.CreateBounded<CoordinatorWorkItem>(new BoundedChannelOptions(options.Value.ProductionQueueCapacity)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = true,
            SingleWriter = false,
            AllowSynchronousContinuations = false,
        });
    }

    public async ValueTask<CommandReceipt> SubmitAsync(
        CommandSubmission submission,
        CancellationToken cancellationToken)
    {
        var completion = NewCompletion<CommandReceipt>();
        if (!_channel.Writer.TryWrite(new SubmitWorkItem(submission, completion)))
        {
            throw new QueueCapacityExceededException();
        }

        return await completion.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    public ValueTask<ProductionCommand?> FindAsync(Guid commandId, CancellationToken cancellationToken) =>
        _store.FindAsync(commandId, cancellationToken);

    public async ValueTask RecordOutcomeAsync(
        Guid commandId,
        CommandExecutionResult result,
        CancellationToken cancellationToken)
    {
        var completion = NewCompletion<bool>();
        await _channel.Writer.WriteAsync(
            new OutcomeWorkItem(commandId, result, completion),
            cancellationToken).ConfigureAwait(false);

        await completion.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var workItem in _channel.Reader.ReadAllAsync(stoppingToken).ConfigureAwait(false))
        {
            try
            {
                switch (workItem)
                {
                    case SubmitWorkItem submit:
                        await ProcessSubmissionAsync(submit, stoppingToken).ConfigureAwait(false);
                        break;
                    case OutcomeWorkItem outcome:
                        await ProcessOutcomeAsync(outcome, stoppingToken).ConfigureAwait(false);
                        break;
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                workItem.Cancel(stoppingToken);
            }
            catch (DpsApplicationException exception)
            {
                workItem.Fail(exception);
            }
            catch (Exception exception)
            {
                RuntimeLog.CoordinatorWorkFailed(_logger, workItem.GetType().Name, exception);
                workItem.Fail(exception);
            }
        }
    }

    private async Task ProcessSubmissionAsync(SubmitWorkItem workItem, CancellationToken cancellationToken)
    {
        var submission = workItem.Submission;
        if (!_executors.TryGet(submission.CommandType, out _))
        {
            throw new UnsupportedCommandException(submission.CommandType);
        }

        var now = _timeProvider.GetUtcNow();
        var payloadHash = CommandPayloadHasher.Hash(submission.PayloadJson);
        var command = ProductionCommand.Create(
            submission.CommandId,
            submission.CommandType,
            submission.PayloadJson,
            payloadHash,
            submission.ActorUserId,
            submission.CorrelationId,
            submission.Reason,
            submission.ExpectedVersion,
            now);

        command.TransitionTo(ProductionCommandStatus.Validating, now);
        command.TransitionTo(ProductionCommandStatus.Accepted, now);

        CommandAcceptance acceptance;
        await _consistencyGate.EnterAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var existing = await _store.FindAsync(command.Id, cancellationToken).ConfigureAwait(false);
            if (existing is not null)
            {
                var kind = existing.MatchesRequest(
                    command.CommandType,
                    command.PayloadHash,
                    command.ActorUserId,
                    command.ExpectedVersion,
                    command.Reason)
                    ? CommandAcceptanceKind.Duplicate
                    : CommandAcceptanceKind.Conflict;
                acceptance = new CommandAcceptance(kind, existing);
            }
            else
            {
                acceptance = await _store.AcceptAsync(
                    command,
                    NextCursor(),
                    cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            _consistencyGate.Exit();
        }
        if (acceptance.Kind == CommandAcceptanceKind.Conflict)
        {
            throw new CommandConflictException(
                $"CommandId '{submission.CommandId}' has already been used by a different request or actor.");
        }

        var accepted = acceptance.Command;
        var duplicate = acceptance.Kind == CommandAcceptanceKind.Duplicate;
        var receipt = new CommandReceipt(
            accepted.Id,
            accepted.CorrelationId,
            accepted.Status,
            accepted.CreatedAt,
            accepted.Version,
            duplicate);

        if (accepted.Status != ProductionCommandStatus.Accepted)
        {
            workItem.Completion.TrySetResult(receipt);
            return;
        }

        accepted.TransitionTo(ProductionCommandStatus.Executing, _timeProvider.GetUtcNow());
        await PersistTransitionAsync(
            accepted,
            "CommandExecuting",
            cancellationToken).ConfigureAwait(false);

        if (!_executionQueue.TryWrite(accepted.Id))
        {
            accepted.TransitionTo(
                ProductionCommandStatus.Failed,
                _timeProvider.GetUtcNow(),
                "ExecutionQueueCapacityExceeded",
                "The command was durably accepted but could not enter the execution queue.");
            await PersistTransitionAsync(
                accepted,
                "CommandFailed",
                cancellationToken).ConfigureAwait(false);
        }

        workItem.Completion.TrySetResult(receipt);
    }

    private async Task ProcessOutcomeAsync(OutcomeWorkItem workItem, CancellationToken cancellationToken)
    {
        var command = await _store.FindAsync(workItem.CommandId, cancellationToken).ConfigureAwait(false)
            ?? throw new CommandNotFoundException(workItem.CommandId);

        if (command.Status != workItem.Result.FinalState && !IsTerminal(command.Status))
        {
            command.TransitionTo(
                workItem.Result.FinalState,
                _timeProvider.GetUtcNow(),
                workItem.Result.FailureCode,
                workItem.Result.FailureDetail);
            await PersistTransitionAsync(
                command,
                $"Command{command.Status}",
                cancellationToken).ConfigureAwait(false);
        }

        workItem.Completion.TrySetResult(true);
    }

    private async ValueTask PersistTransitionAsync(
        ProductionCommand command,
        string eventType,
        CancellationToken cancellationToken)
    {
        await _consistencyGate.EnterAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await _store.UpdateAsync(
                command,
                eventType,
                NextCursor(),
                cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _consistencyGate.Exit();
        }
    }

    private RuntimeEventCursor NextCursor()
    {
        var (snapshotVersion, streamSequence) = _versionClock.Advance();
        return new RuntimeEventCursor(_versionClock.ServerEpoch, snapshotVersion, streamSequence);
    }

    private static bool IsTerminal(ProductionCommandStatus status) => status is
        ProductionCommandStatus.Completed or
        ProductionCommandStatus.Rejected or
        ProductionCommandStatus.Failed or
        ProductionCommandStatus.TimedOut or
        ProductionCommandStatus.Cancelled;

    private static TaskCompletionSource<T> NewCompletion<T>() =>
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    private abstract record CoordinatorWorkItem
    {
        public abstract void Fail(Exception exception);

        public abstract void Cancel(CancellationToken cancellationToken);
    }

    private sealed record SubmitWorkItem(
        CommandSubmission Submission,
        TaskCompletionSource<CommandReceipt> Completion) : CoordinatorWorkItem
    {
        public override void Fail(Exception exception) => Completion.TrySetException(exception);

        public override void Cancel(CancellationToken cancellationToken) => Completion.TrySetCanceled(cancellationToken);
    }

    private sealed record OutcomeWorkItem(
        Guid CommandId,
        CommandExecutionResult Result,
        TaskCompletionSource<bool> Completion) : CoordinatorWorkItem
    {
        public override void Fail(Exception exception) => Completion.TrySetException(exception);

        public override void Cancel(CancellationToken cancellationToken) => Completion.TrySetCanceled(cancellationToken);
    }
}
