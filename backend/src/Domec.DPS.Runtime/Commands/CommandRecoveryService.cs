using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Realtime;
using Domec.DPS.Application.Runtime;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Domec.DPS.Runtime.Commands;

internal sealed class CommandRecoveryService(
    ICommandStore commandStore,
    IProductionSideEffectStore sideEffects,
    IProductionCoordinator coordinator,
    IRealtimeOutboxStore outbox,
    IRuntimeVersionClock versionClock,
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

        while (true)
        {
            var incomplete = await sideEffects.GetIncompleteDispatchesAsync(
                RecoveryBatchSize,
                cancellationToken).ConfigureAwait(false);
            if (incomplete.Count == 0)
            {
                break;
            }

            foreach (var dispatch in incomplete)
            {
                await coordinator.RecordSideEffectResultAsync(
                    new SideEffectDispatchResult(
                        dispatch.DispatchId,
                        dispatch.DispatchId,
                        dispatch.EffectId,
                        dispatch.CommandId,
                        SideEffectOutcome.DispatchedButUnknown,
                        now,
                        "ProcessRestartAfterDispatch",
                        "The process restarted with an incomplete Dispatch Journal; the physical result cannot be proven."),
                    cancellationToken).ConfigureAwait(false);
                RuntimeLog.CommandRecoveredAsUnknown(
                    logger,
                    dispatch.CommandId,
                    Domec.DPS.Domain.Commands.ProductionCommandStatus.Unknown);
            }
        }

        // 派发 Worker 启动前收尾旧计划。已领取但未完成的指令仍按上面的结果未知处理。
        while (await sideEffects.TryClaimStalePalletizerAsync(
            versionClock.ServerEpoch, now, cancellationToken).ConfigureAwait(false) is { } stale)
        {
            await coordinator.RecordSideEffectResultAsync(new SideEffectDispatchResult(
                stale.DispatchId, stale.DispatchId, stale.EffectId, stale.CommandId,
                SideEffectOutcome.NotDispatched, now, "RestartRequiresReadmission",
                "重启前的码垛指令尚未派发，已停止执行。请核对实物、工位和机械手状态后重新准入。"),
                cancellationToken).ConfigureAwait(false);
        }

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
                await coordinator.RecordOutcomeAsync(
                    command.Id,
                    new CommandExecutionResult(
                        Domec.DPS.Domain.Commands.ProductionCommandStatus.Unknown,
                        "CommandOutcomeUnknownAfterRestart",
                        "The server restarted before a mechanically authoritative final outcome was recorded; reconciliation is required."),
                    cancellationToken).ConfigureAwait(false);
                RuntimeLog.CommandRecoveredAsUnknown(
                    logger,
                    command.Id,
                    Domec.DPS.Domain.Commands.ProductionCommandStatus.Unknown);
            }
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
