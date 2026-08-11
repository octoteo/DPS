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
    private readonly Channel<SubmitWorkItem> _channel;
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
        _channel = Channel.CreateBounded<SubmitWorkItem>(new BoundedChannelOptions(options.Value.ProductionQueueCapacity)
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

    public ValueTask RecordOutcomeAsync(
        Guid commandId,
        CommandExecutionResult result,
        CancellationToken cancellationToken) =>
        ProcessOutcomeAsync(commandId, result, cancellationToken);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var workItem in _channel.Reader.ReadAllAsync(stoppingToken).ConfigureAwait(false))
        {
            try
            {
                await ProcessSubmissionAsync(workItem, stoppingToken).ConfigureAwait(false);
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

        await _executionQueue.WriteAsync(accepted.Id, cancellationToken).ConfigureAwait(false);

        workItem.Completion.TrySetResult(receipt);
    }

    private async ValueTask ProcessOutcomeAsync(
        Guid commandId,
        CommandExecutionResult result,
        CancellationToken cancellationToken)
    {
        await _consistencyGate.EnterAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var command = await _store.FindAsync(commandId, cancellationToken).ConfigureAwait(false)
                ?? throw new CommandNotFoundException(commandId);

            if (command.Status != result.FinalState && !IsTerminal(command.Status))
            {
                command.TransitionTo(
                    result.FinalState,
                    _timeProvider.GetUtcNow(),
                    result.FailureCode,
                    result.FailureDetail);
                await _store.UpdateAsync(
                    command,
                    $"Command{command.Status}",
                    NextCursor(),
                    cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            _consistencyGate.Exit();
        }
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

    private sealed record SubmitWorkItem(
        CommandSubmission Submission,
        TaskCompletionSource<CommandReceipt> Completion)
    {
        public void Fail(Exception exception) => Completion.TrySetException(exception);

        public void Cancel(CancellationToken cancellationToken) => Completion.TrySetCanceled(cancellationToken);
    }
}
