using Domec.DPS.Application.Production;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Runtime.Commands;
using Domec.DPS.Domain.Production;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Domec.DPS.Runtime.Inspection;

/// <summary>
/// 启动对账扫描（R8）：数据库初始化后运行一次，扫描 Unknown 任务、HeldByRobot/Placing 停滞
/// 流程与 Blocked 流程，幂等创建 Open RecoveryCase（同一目标同因不重复建案）。
/// 对账结论禁止自动产生——结案必须由操作员经 Recovery.ResolveTask 给出。
/// </summary>
internal sealed class StartupReconcileWorker(
    IServiceProvider provider,
    ILogger<StartupReconcileWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // 等待数据库初始化完成后执行一次；失败重试但不推进任何事实。
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RunSweepAsync(stoppingToken).ConfigureAwait(false);
                return;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (KeyNotFoundException)
            {
                // 仓储尚未注册（最小容器）或数据库未就绪：等待后重试。
                await DelayAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                RuntimeLog.InspectionOrchestrationRetry(logger, "startup-reconcile", exception);
                await DelayAsync(stoppingToken).ConfigureAwait(false);
            }
        }
    }

    private async Task RunSweepAsync(CancellationToken cancellationToken)
    {
        var recoveryRepository = provider.GetService<IRecoveryRepository>();
        var inspectionRepository = provider.GetService<IInspectionRepository>();
        if (recoveryRepository is null || inspectionRepository is null)
        {
            throw new KeyNotFoundException("Recovery repositories are not registered yet.");
        }

        foreach (var pickTask in await recoveryRepository.ReadUnknownPickTasksAsync(cancellationToken).ConfigureAwait(false))
        {
            await EnsureCaseAsync(
                recoveryRepository,
                RecoveryTargetKind.PickTask,
                pickTask.Id.ToString("D"),
                pickTask.Barcode,
                RecoveryReason.RobotTaskUnknown,
                $"Pick task '{pickTask.Id}' is Unknown; the physical outcome cannot be proven.",
                cancellationToken).ConfigureAwait(false);
        }

        foreach (var placeTask in await recoveryRepository.ReadUnknownPlaceTasksAsync(cancellationToken).ConfigureAwait(false))
        {
            await EnsureCaseAsync(
                recoveryRepository,
                RecoveryTargetKind.PlaceTask,
                placeTask.Id.ToString("D"),
                placeTask.Barcode,
                RecoveryReason.RobotTaskUnknown,
                $"Place task '{placeTask.Id}' is Unknown; the physical outcome cannot be proven.",
                cancellationToken).ConfigureAwait(false);
        }

        foreach (var flow in await recoveryRepository.ReadStalledBoxFlowsAsync(cancellationToken).ConfigureAwait(false))
        {
            var (reason, detail) = flow.Stage switch
            {
                BoxFlowStage.HeldByRobot => (RecoveryReason.HeldByRobotStalled,
                    $"BoxFlow '{flow.Id}' is HeldByRobot without an active place task; operator reconciliation is required."),
                BoxFlowStage.Placing => (RecoveryReason.HeldByRobotStalled,
                    $"BoxFlow '{flow.Id}' is Placing without a provable place outcome; operator reconciliation is required."),
                _ => (RecoveryReason.BoxFlowBlocked,
                    $"BoxFlow '{flow.Id}' is Blocked: {flow.BlockedReason}."),
            };
            await EnsureCaseAsync(
                recoveryRepository,
                RecoveryTargetKind.BoxFlow,
                flow.Id,
                flow.Id,
                reason,
                detail,
                cancellationToken).ConfigureAwait(false);
        }
    }

    private static async ValueTask EnsureCaseAsync(
        IRecoveryRepository recoveryRepository,
        RecoveryTargetKind targetKind,
        string targetId,
        string? barcode,
        RecoveryReason reason,
        string detail,
        CancellationToken cancellationToken)
    {
        var existing = await recoveryRepository.FindOpenCaseForTargetAsync(targetKind, targetId, reason, cancellationToken).ConfigureAwait(false);
        if (existing is not null)
        {
            return;
        }
        var recoveryCase = RecoveryCase.Open(
            Guid.NewGuid(), targetKind, targetId, barcode, reason, detail, DateTimeOffset.UtcNow);
        await recoveryRepository.CreateCaseAsync(
            recoveryCase,
            new RuntimeEventCursor("startup-reconcile", 0, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()),
            cancellationToken).ConfigureAwait(false);
    }

    private static Task DelayAsync(CancellationToken cancellationToken) =>
        Task.Delay(TimeSpan.FromSeconds(5), cancellationToken);
}
