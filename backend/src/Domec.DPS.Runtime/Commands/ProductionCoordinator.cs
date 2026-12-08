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
    private readonly IProductionSideEffectStore _sideEffects;
    private readonly RuntimeConsistencyGate _consistencyGate;
    private readonly IRuntimeVersionClock _versionClock;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<ProductionCoordinator> _logger;

    public ProductionCoordinator(
        IOptions<RuntimeOptions> options,
        CommandExecutionQueue executionQueue,
        ICommandExecutorCatalog executors,
        ICommandStore store,
        IProductionSideEffectStore sideEffects,
        RuntimeConsistencyGate consistencyGate,
        IRuntimeVersionClock versionClock,
        TimeProvider timeProvider,
        ILogger<ProductionCoordinator> logger)
    {
        _executionQueue = executionQueue;
        _executors = executors;
        _store = store;
        _sideEffects = sideEffects;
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
        var acceptanceCancellation = submission.CancelBeforeAcceptance ? cancellationToken : CancellationToken.None;
        acceptanceCancellation.ThrowIfCancellationRequested();
        if (!_channel.Writer.TryWrite(new SubmitWorkItem(submission, completion, acceptanceCancellation)))
        {
            throw new QueueCapacityExceededException();
        }

        return await completion.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    public ValueTask<ProductionCommand?> FindAsync(Guid commandId, CancellationToken cancellationToken) =>
        _store.FindAsync(commandId, cancellationToken);

    public async ValueTask<CommandExecutionResult> ExecuteCommandAsync(
        Guid commandId,
        CancellationToken cancellationToken)
    {
        var completion = NewCompletion<CommandExecutionResult>();
        await _channel.Writer.WriteAsync(
            new ExecuteCommandWorkItem(commandId, completion),
            cancellationToken).ConfigureAwait(false);
        return await completion.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    public ValueTask RecordOutcomeAsync(
        Guid commandId,
        CommandExecutionResult result,
        CancellationToken cancellationToken) =>
        ProcessOutcomeAsync(commandId, result, cancellationToken);

    public ValueTask RecordSideEffectResultAsync(
        SideEffectDispatchResult result,
        CancellationToken cancellationToken) =>
        ProcessSideEffectResultAsync(result, cancellationToken);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var workItem in _channel.Reader.ReadAllAsync(stoppingToken).ConfigureAwait(false))
        {
            try
            {
                switch (workItem)
                {
                    case SubmitWorkItem submission:
                        await ProcessSubmissionAsync(submission, stoppingToken).ConfigureAwait(false);
                        break;
                    case ExecuteCommandWorkItem execution:
                        await ProcessExecutionAsync(execution, stoppingToken).ConfigureAwait(false);
                        break;
                    default:
                        throw new InvalidOperationException(
                            $"Unsupported production coordinator work item '{workItem.GetType().Name}'.");
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                workItem.Cancel(stoppingToken);
            }
            catch (OperationCanceledException) when (workItem is SubmitWorkItem canceled && canceled.AcceptanceCancellation.IsCancellationRequested)
            {
                workItem.Cancel(canceled.AcceptanceCancellation);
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

    private async Task ProcessExecutionAsync(
        ExecuteCommandWorkItem workItem,
        CancellationToken cancellationToken)
    {
        await _consistencyGate.EnterAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var command = await _store.FindAsync(workItem.CommandId, cancellationToken).ConfigureAwait(false)
                ?? throw new CommandNotFoundException(workItem.CommandId);
            if (command.Status != ProductionCommandStatus.Executing)
            {
                throw new InvalidOperationException(
                    $"Command '{command.Id}' cannot execute from persisted state '{command.Status}'.");
            }

            if (!_executors.TryGet(command.CommandType, out var executor) ||
                executor is not ISingleWriterCommandExecutor)
            {
                throw new InvalidOperationException(
                    $"Command executor '{command.CommandType}' is not registered as a Single Writer executor.");
            }

            var result = await executor.ExecuteAsync(command, cancellationToken).ConfigureAwait(false);
            workItem.Completion.TrySetResult(result);
        }
        finally
        {
            _consistencyGate.Exit();
        }
    }

    private async Task ProcessSubmissionAsync(SubmitWorkItem workItem, CancellationToken cancellationToken)
    {
        using var acceptanceScope = workItem.AcceptanceCancellation.CanBeCanceled
            ? CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, workItem.AcceptanceCancellation)
            : null;
        var acceptanceCancellation = acceptanceScope?.Token ?? cancellationToken;
        acceptanceCancellation.ThrowIfCancellationRequested();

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
            now,
            submission.TerminalId);

        command.TransitionTo(ProductionCommandStatus.Validating, now);
        command.TransitionTo(ProductionCommandStatus.Accepted, now);

        CommandAcceptance acceptance;
        await _consistencyGate.EnterAsync(acceptanceCancellation).ConfigureAwait(false);
        try
        {
            var existing = await _store.FindAsync(command.Id, acceptanceCancellation).ConfigureAwait(false);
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
                    acceptanceCancellation).ConfigureAwait(false);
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

            if (result.SideEffectPlan is not null)
            {
                if (result.FinalState != ProductionCommandStatus.Executing ||
                    command.Status != ProductionCommandStatus.Executing)
                {
                    throw new InvalidOperationException(
                        "A device side-effect plan can only be staged while its command is Executing.");
                }

                var staged = await _sideEffects.StageAsync(
                    command,
                    result.SideEffectPlan,
                    NextCursor(),
                    cancellationToken).ConfigureAwait(false);
                if (staged.Kind == SideEffectStageKind.Conflict)
                {
                    command.TransitionTo(
                        ProductionCommandStatus.Failed,
                        _timeProvider.GetUtcNow(),
                        "SideEffectIdempotencyConflict",
                        $"The side-effect identity '{staged.EffectId}' conflicts with another durable intent.");
                    await _store.UpdateAsync(
                        command,
                        "CommandFailed",
                        NextCursor(),
                        cancellationToken).ConfigureAwait(false);
                }

                return;
            }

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

    private async ValueTask ProcessSideEffectResultAsync(
        SideEffectDispatchResult result,
        CancellationToken cancellationToken)
    {
        await _consistencyGate.EnterAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var command = await _store.FindAsync(result.CommandId, cancellationToken).ConfigureAwait(false)
                ?? throw new CommandNotFoundException(result.CommandId);
            if (result.Outcome == SideEffectOutcome.DispatchedButUnknown &&
                command.Status is ProductionCommandStatus.TimedOut or ProductionCommandStatus.Cancelled)
            {
                command.TransitionTo(
                    ProductionCommandStatus.Unknown,
                    result.CompletedAt,
                    FailureCode(result.Outcome),
                    result.Detail);
            }
            else if (SideEffectOutcomeExtensions.IsDeterministicPreDispatchRejection(result) &&
                !IsTerminal(command.Status))
            {
                // 确定性预派发拒绝重试无意义：转 Failed 终态（COM-ADR-040）。
                command.TransitionTo(
                    ProductionCommandStatus.Failed,
                    result.CompletedAt,
                    result.ProtocolCode ?? "NotDispatched",
                    result.Detail);
            }
            else if (result.Outcome != SideEffectOutcome.NotDispatched && !IsTerminal(command.Status))
            {
                var status = result.Outcome.ToCommandStatus();
                command.TransitionTo(
                    status,
                    result.CompletedAt,
                    FailureCode(result.Outcome),
                    result.Detail);
            }

            await _sideEffects.CompleteAsync(
                command,
                result,
                NextCursor(),
                cancellationToken).ConfigureAwait(false);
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

    private static string? FailureCode(SideEffectOutcome outcome) => outcome switch
    {
        SideEffectOutcome.DispatchedButUnknown => "SideEffectDispatchedButUnknown",
        SideEffectOutcome.ProtocolRejected => "SideEffectProtocolRejected",
        SideEffectOutcome.RemoteRejected => "SideEffectRemoteRejected",
        SideEffectOutcome.RemoteFailed => "SideEffectRemoteFailed",
        SideEffectOutcome.Succeeded => null,
        SideEffectOutcome.NotDispatched => null,
        _ => throw new ArgumentOutOfRangeException(nameof(outcome), outcome, null),
    };

    private static TaskCompletionSource<T> NewCompletion<T>() =>
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    private abstract record CoordinatorWorkItem
    {
        public abstract void Fail(Exception exception);

        public abstract void Cancel(CancellationToken cancellationToken);
    }

    private sealed record SubmitWorkItem(
        CommandSubmission Submission,
        TaskCompletionSource<CommandReceipt> Completion,
        CancellationToken AcceptanceCancellation) : CoordinatorWorkItem
    {
        public override void Fail(Exception exception) => Completion.TrySetException(exception);

        public override void Cancel(CancellationToken cancellationToken) => Completion.TrySetCanceled(cancellationToken);
    }

    private sealed record ExecuteCommandWorkItem(
        Guid CommandId,
        TaskCompletionSource<CommandExecutionResult> Completion) : CoordinatorWorkItem
    {
        public override void Fail(Exception exception) => Completion.TrySetException(exception);

        public override void Cancel(CancellationToken cancellationToken) => Completion.TrySetCanceled(cancellationToken);
    }
}
