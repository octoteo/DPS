using Domec.DPS.Application.Devices;
using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Communication.Runtime.Ledger;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Domec.DPS.Runtime.Commands;

/// <summary>
/// 设备激活崩溃恢复服务（spec §2.2 / §2.3）：
/// 在进程重启后检查挂起的激活状态机（activation_phase != 'None'）：
/// 1. 决策前崩溃（Prepared）：恢复旧配置，清理暂存候选与标识并恢复业务；
/// 2. 决策后崩溃（CommitDecided）：恢复新配置，现场重新编译/就绪探测后发布新图，并确认完成；
/// 3. 恢复完成前严禁受影响设备执行新业务（通过 SuspendOperationsAsync 门禁拦截）。
/// </summary>
internal sealed class DeviceActivationRecoveryService(
    IDeviceLedgerRepository repository,
    IDeviceCatalogReloader catalogReloader,
    ILogger<DeviceActivationRecoveryService> logger) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        var pendingActivations = await repository.GetPendingActivationsAsync(cancellationToken).ConfigureAwait(false);
        if (pendingActivations.Count == 0)
        {
            return;
        }

        RuntimeLog.DeviceActivationRecoveryDetected(logger, pendingActivations.Count);

        foreach (var item in pendingActivations)
        {
            // 建立切换门禁拦截
            await catalogReloader.SuspendOperationsAsync(item.DeviceId, cancellationToken).ConfigureAwait(false);

            var identity = new CandidateActivationIdentity(
                item.DeviceId,
                item.StagedActivationId ?? string.Empty,
                item.StagedRevision ?? (item.ActiveRevision ?? item.Revision),
                item.StagedSha256 ?? (item.ConfigurationSha256 ?? string.Empty));

            if (string.Equals(item.ActivationPhase, "Prepared", StringComparison.OrdinalIgnoreCase))
            {
                RuntimeLog.DeviceActivationRecoveredPrevious(logger, item.DeviceId, item.ActiveRevision);

                await catalogReloader.AbortCandidateAsync(identity, cancellationToken).ConfigureAwait(false);
                await repository.AbortPreparedAsync(item.DeviceId, identity.ActivationId, cancellationToken).ConfigureAwait(false);
                await catalogReloader.ResumeOperationsAsync(item.DeviceId, cancellationToken).ConfigureAwait(false);
            }
            else if (string.Equals(item.ActivationPhase, "CommitDecided", StringComparison.OrdinalIgnoreCase))
            {
                RuntimeLog.DeviceActivationRecoveringCandidate(logger, item.DeviceId, identity.CandidateRevision);

                var prepResult = await catalogReloader.PrepareCandidateAsync(identity, cancellationToken).ConfigureAwait(false);
                if (prepResult.Succeeded)
                {
                    var publishResult = await catalogReloader.ApplyAndPublishAsync(identity, cancellationToken).ConfigureAwait(false);
                    if (publishResult.Succeeded)
                    {
                        await repository.ConfirmCommitAsync(identity, cancellationToken).ConfigureAwait(false);
                        await catalogReloader.ResumeOperationsAsync(item.DeviceId, cancellationToken).ConfigureAwait(false);
                        RuntimeLog.DeviceActivationRecoveredCandidate(logger, item.DeviceId);
                        continue;
                    }
                }

                RuntimeLog.DeviceActivationRecoveryCandidateFailed(logger, item.DeviceId, prepResult.FailureReason);
            }
            else
            {
                await catalogReloader.ResumeOperationsAsync(item.DeviceId, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
