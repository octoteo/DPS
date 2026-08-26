using Domec.DPS.Application.Commands;
using Domec.DPS.Domain.Commands;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Domec.DPS.Runtime.Commands;

internal sealed class CommandExecutionWorker(
    CommandExecutionQueue queue,
    ICommandStore store,
    ICommandExecutorCatalog executors,
    IProductionCoordinator coordinator,
    ILogger<CommandExecutionWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var commandId in queue.Reader.ReadAllAsync(stoppingToken).ConfigureAwait(false))
        {
            var command = await LoadCommandWithRetryAsync(commandId, stoppingToken).ConfigureAwait(false);
            if (command is null)
            {
                RuntimeLog.CommandExecutorMissing(logger, commandId);
                continue;
            }

            CommandExecutionResult result;
            if (!executors.TryGet(command.CommandType, out var executor))
            {
                RuntimeLog.CommandExecutorMissing(logger, commandId);
                result = CommandExecutionResult.Unknown(
                    $"No executor is registered for command type '{command.CommandType}'; reconciliation is required.");
            }
            else
            {
                try
                {
                    result = executor is ISingleWriterCommandExecutor
                        ? await coordinator.ExecuteCommandAsync(command.Id, stoppingToken).ConfigureAwait(false)
                        : await executor.ExecuteAsync(command, stoppingToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (TimeoutException exception)
                {
                    result = CommandExecutionResult.TimedOut(exception.Message);
                }
                catch (Exception exception)
                {
                    RuntimeLog.CommandExecutorFailed(logger, commandId, exception);
                    result = CommandExecutionResult.Unknown(
                        "The executor terminated without a provable physical outcome; reconciliation is required.");
                }
            }

            await RecordOutcomeWithRetryAsync(commandId, result, stoppingToken).ConfigureAwait(false);
        }
    }

    private async Task<ProductionCommand?> LoadCommandWithRetryAsync(
        Guid commandId,
        CancellationToken cancellationToken)
    {
        var attempt = 0;
        while (true)
        {
            try
            {
                return await store.FindAsync(commandId, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                attempt++;
                RuntimeLog.CommandInfrastructureRetry(logger, commandId, "Load", attempt, exception);
                await RetryDelayAsync(attempt, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private async Task RecordOutcomeWithRetryAsync(
        Guid commandId,
        CommandExecutionResult result,
        CancellationToken cancellationToken)
    {
        var attempt = 0;
        while (true)
        {
            try
            {
                await coordinator.RecordOutcomeAsync(commandId, result, cancellationToken).ConfigureAwait(false);
                return;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                attempt++;
                RuntimeLog.CommandInfrastructureRetry(logger, commandId, "PersistOutcome", attempt, exception);
                await RetryDelayAsync(attempt, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private static Task RetryDelayAsync(int attempt, CancellationToken cancellationToken)
    {
        var exponent = Math.Min(Math.Max(attempt - 1, 0), 6);
        var delay = TimeSpan.FromMilliseconds(Math.Min(100 * Math.Pow(2, exponent), 5_000));
        return Task.Delay(delay, cancellationToken);
    }
}
