using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Realtime;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Domain.Commands;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Domec.DPS.Runtime.Commands;

internal sealed class CommandRecoveryService(
    ICommandStore commandStore,
    IRealtimeOutboxStore outbox,
    IRuntimeVersionClock versionClock,
    RuntimeConsistencyGate consistencyGate,
    TimeProvider timeProvider,
    ILogger<CommandRecoveryService> logger) : IHostedService
{
    private const int RecoveryBatchSize = 256;

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var superseded = await outbox.SupersedeOtherEpochsAsync(
            versionClock.ServerEpoch,
            now,
            cancellationToken).ConfigureAwait(false);
        if (superseded > 0)
        {
            RuntimeLog.OutboxEventsSuperseded(logger, superseded, versionClock.ServerEpoch);
        }

        await consistencyGate.EnterAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            while (true)
            {
                var interrupted = await commandStore.GetRecoveryCandidatesAsync(
                    RecoveryBatchSize,
                    cancellationToken).ConfigureAwait(false);
                if (interrupted.Count == 0)
                {
                    break;
                }

                foreach (var command in interrupted)
                {
                    command.TransitionTo(
                        ProductionCommandStatus.Unknown,
                        now,
                        "CommandOutcomeUnknownAfterRestart",
                        "The server restarted before a mechanically authoritative final outcome was recorded; reconciliation is required.");
                    var (snapshotVersion, streamSequence) = versionClock.Advance();
                    await commandStore.UpdateAsync(
                        command,
                        "CommandRecoveryRequired",
                        new RuntimeEventCursor(versionClock.ServerEpoch, snapshotVersion, streamSequence),
                        cancellationToken).ConfigureAwait(false);
                    RuntimeLog.CommandRecoveredAsUnknown(logger, command.Id, command.Status);
                }
            }
        }
        finally
        {
            consistencyGate.Exit();
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
