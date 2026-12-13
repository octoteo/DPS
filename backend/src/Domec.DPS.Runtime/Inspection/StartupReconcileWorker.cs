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

    internal async Task RunSweepAsync(CancellationToken cancellationToken)
    {
        var recoveryRepository = provider.GetService<IRecoveryRepository>();
        var inspectionRepository = provider.GetService<IInspectionRepository>();
        if (recoveryRepository is null || inspectionRepository is null)
        {
            throw new KeyNotFoundException("Recovery repositories are not registered yet.");
        }

        var cursor = new RuntimeEventCursor("startup-reconcile", 0, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());

        // 1. 开机自愈对账第一步：扫描断电前处于活动状态（Submitted/Executing）的残留任务，原子置为 Unknown
        var activePickTasks = await recoveryRepository.ReadActivePickTasksAsync(cancellationToken).ConfigureAwait(false);
        foreach (var pickTask in activePickTasks)
        {
            await inspectionRepository.MarkRobotTaskUnknownAsync(
                pickTask.Id,
                isPickTask: true,
                "PowerLossOrphanTask: Task was active (Submitted/Executing) during system restart; reset to Unknown for reconciliation.",
                cursor,
                cancellationToken).ConfigureAwait(false);
        }

        var activePlaceTasks = await recoveryRepository.ReadActivePlaceTasksAsync(cancellationToken).ConfigureAwait(false);
        foreach (var placeTask in activePlaceTasks)
        {
            await inspectionRepository.MarkRobotTaskUnknownAsync(
                placeTask.Id,
                isPickTask: false,
                "PowerLossOrphanTask: Task was active (Submitted/Executing) during system restart; reset to Unknown for reconciliation.",
                cursor,
                cancellationToken).ConfigureAwait(false);
        }

        // 2. 开机自愈对账第二步：对所有 Unknown 任务（含历史 Unknown 与刚才重置的任务）幂等建案
        var unknownPickTasks = await recoveryRepository.ReadUnknownPickTasksAsync(cancellationToken).ConfigureAwait(false);
        foreach (var pickTask in unknownPickTasks)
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

        var unknownPlaces = await recoveryRepository.ReadUnknownPlaceTasksAsync(cancellationToken).ConfigureAwait(false);
        foreach (var placeTask in unknownPlaces)
        {
            await EnsureCaseAsync(
                recoveryRepository,
                RecoveryTargetKind.PlaceTask,
                placeTask.Id.ToString("D"),
                placeTask.Barcode,
                RecoveryReason.RobotTaskUnknown,
                $"放料结果尚未确认，请核对纸箱「{placeTask.Barcode}」是否已放下或仍由机械手持有。",
                cancellationToken).ConfigureAwait(false);
            // 先确保任务案例存在，再清理旧版本留下的同箱重复入口。取消不代表确认已放下。
            var duplicate = await recoveryRepository.FindOpenCaseForTargetAsync(
                RecoveryTargetKind.BarcodeLabel, placeTask.Barcode, cancellationToken).ConfigureAwait(false);
            if (duplicate is not null && duplicate.Reason == RecoveryReason.HeldByRobotStalled)
            {
                var expected = duplicate.Version;
                duplicate.Cancel(DateTimeOffset.UtcNow);
                await recoveryRepository.UpdateCaseAsync(duplicate, expected,
                    NextCaseCursor(),
                    cancellationToken).ConfigureAwait(false);
            }
        }

        // 3. 开机自愈对账第三步：对所有停滞流转中的 BarcodeLabel 幂等建案
        foreach (var flow in await recoveryRepository.ReadStalledBarcodeLabelsAsync(cancellationToken).ConfigureAwait(false))
        {
            if (unknownPlaces.Any(task => string.Equals(task.Barcode, flow.Id, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }
            if (flow.LineStage == LinePassStage.Picking)
            {
                // 若存在已建案处于 Unknown 的对应 PickTask（按条码匹配），跳过重复为 BarcodeLabel 建案，交由 PickTask 统一处置
                if (unknownPickTasks.Any(p => string.Equals(p.Barcode, flow.Id, StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }
            }

            var (reason, detail) = flow.LineStage switch
            {
                LinePassStage.Picking => (RecoveryReason.HeldByRobotStalled,
                    $"BarcodeLabel '{flow.Id}' is Picking without an active pick task outcome; operator reconciliation is required."),
                LinePassStage.HeldByRobot => (RecoveryReason.HeldByRobotStalled,
                    $"BarcodeLabel '{flow.Id}' is HeldByRobot without an active place task; operator reconciliation is required."),
                LinePassStage.Placing => (RecoveryReason.HeldByRobotStalled,
                    $"BarcodeLabel '{flow.Id}' is Placing without a provable place outcome; operator reconciliation is required."),
                _ => (RecoveryReason.BarcodeLabelBlocked,
                    $"BarcodeLabel '{flow.Id}' is Blocked: {flow.BlockedReason}."),
            };
            await EnsureCaseAsync(
                recoveryRepository,
                RecoveryTargetKind.BarcodeLabel,
                flow.Id,
                flow.Id,
                reason,
                detail,
                cancellationToken).ConfigureAwait(false);
        }
    }

    private RuntimeEventCursor NextCaseCursor()
    {
        var clock = provider.GetService<IRuntimeVersionClock>();
        if (clock is null)
        {
            return new RuntimeEventCursor("startup-reconcile", 0, DateTimeOffset.UtcNow.Ticks);
        }
        var (snapshot, sequence) = clock.Advance();
        return new RuntimeEventCursor(clock.ServerEpoch, snapshot, sequence);
    }

    private async ValueTask EnsureCaseAsync(
        IRecoveryRepository recoveryRepository,
        RecoveryTargetKind targetKind,
        string targetId,
        string? barcode,
        RecoveryReason reason,
        string detail,
        CancellationToken cancellationToken)
    {
        var existing = await recoveryRepository.FindOpenCaseForTargetAsync(targetKind, targetId, cancellationToken).ConfigureAwait(false);
        if (existing is not null)
        {
            return;
        }
        var recoveryCase = RecoveryCase.Open(
            Guid.NewGuid(), targetKind, targetId, barcode, reason, detail, DateTimeOffset.UtcNow);
        await recoveryRepository.CreateCaseAsync(
            recoveryCase,
            NextCaseCursor(), cancellationToken).ConfigureAwait(false);
    }

    private static Task DelayAsync(CancellationToken cancellationToken) =>
        Task.Delay(TimeSpan.FromSeconds(5), cancellationToken);
}
