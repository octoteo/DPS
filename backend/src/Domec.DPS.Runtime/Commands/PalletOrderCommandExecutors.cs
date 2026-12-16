using System.Text.Json;
using System.Text.Json.Serialization;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Materials;
using Domec.DPS.Application.Pallets;
using Domec.DPS.Application.Production;
using Domec.DPS.Application.Recipes;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Domain.Commands;
using Domec.DPS.Domain.Common;
using Domec.DPS.Domain.Materials;
using Domec.DPS.Domain.Production;
using Domec.DPS.Domain.Recipes;
using Domec.DPS.Runtime.Devices;
using Domec.DPS.Runtime.Production;

namespace Domec.DPS.Runtime.Commands;

/// <summary>
/// 生产单据编辑执行器。
///
/// 为何托盘改绑与成品变更合并为一个命令：操作员在同一弹窗里可能同时改这两项。
/// 拆成两个命令会让「改一半失败」成为可能（托盘改了但成品没改，单据半新半旧）。
/// 合并后由领域方法逐个校验，任一不满足都会在写库前抛出，不会留下中间状态。
/// </summary>
internal sealed class PalletUpdateOrderCommandExecutor(
    IProductionRepository productionRepository,
    IRecipeRepository recipeRepository,
    IRuntimeVersionClock versionClock,
    TimeProvider timeProvider,
    IMaterialRepository materialRepository,
    IMaterialBomRepository bomRepository,
    IPalletRepository palletRepository,
    IInspectionRepository inspectionRepository,
    IPalletStationMatrixSynchronizer matrix) : PalletStationCommandExecutorBase(
        productionRepository, recipeRepository, versionClock, timeProvider), ISingleWriterCommandExecutor
{
    public string CommandType => CommandTypes.PalletUpdateOrder;

    public async ValueTask<CommandExecutionResult> ExecuteAsync(
        ProductionCommand command, CancellationToken cancellationToken)
    {
        try
        {
            var payload = JsonSerializer.Deserialize<PalletUpdateOrderIntent>(command.PayloadJson, JsonOptions)
                ?? throw new DomainRuleException("InvalidProductionPayload", "请选择要编辑的单据。");
            var expected = command.ExpectedVersion
                ?? throw new DomainRuleException("ExpectedVersionRequired", "单据已变化，请刷新台账后重试。");

            var cycle = await ProductionRepository.FindPalletCycleAsync(payload.PalletCycleId, cancellationToken)
                .ConfigureAwait(false)
                ?? throw new DomainRuleException("PalletCycleNotFound",
                    "单据不存在，可能已被其他操作员删除，请刷新台账后重选。");

            if (cycle.Version != expected)
            {
                throw new DomainRuleException("PalletCycleVersionConflict",
                    "该单据已被其他操作员修改，请刷新台账后重试。");
            }

            var now = TimeProvider.GetUtcNow();

            // 先做与门禁证据提供器完全同口径的预检，避免执行器层出现不同的错误码/错误顺序。
            if (cycle.Status == PalletCycleStatus.Deleted)
            {
                throw new DomainRuleException("PalletCycleDeleted",
                    "该单据已被删除，不可编辑。请刷新台账后重选。");
            }

            var wantsPalletChange = payload.PalletId is { } requestedPalletId &&
                requestedPalletId != (cycle.Pallet?.PalletId ?? Guid.Empty);
            var requestedMaterialCode = payload.FinishedMaterialCode?.Trim();
            var wantsMaterialChange = !string.IsNullOrWhiteSpace(requestedMaterialCode) &&
                !string.Equals(requestedMaterialCode, cycle.Material.Code, StringComparison.OrdinalIgnoreCase);

            if (cycle.TotalPlacedCount > 0 && (wantsPalletChange || wantsMaterialChange))
            {
                throw new DomainRuleException("PalletCycleHasPlacements",
                    $"该单据已码放 {cycle.TotalPlacedCount} 箱，仅可修改备注。如需变更托盘或成品，请先删除本单并重新开单。");
            }

            if ((wantsPalletChange || wantsMaterialChange) &&
                cycle.Status is not (PalletCycleStatus.Active or PalletCycleStatus.Clearing))
            {
                throw new DomainRuleException("PalletCycleNotEditable",
                    $"单据当前状态为「{PalletCycle.DescribeStatus(cycle.Status)}」，不可变更托盘或成品。仅码放中或清线中的单据可编辑。");
            }

            if (wantsMaterialChange || wantsPalletChange)
            {
                await PalletOrderDeletion.EnsureEditableAsync(ProductionRepository, cycle, inspectionRepository,
                    wantsMaterialChange ? requestedMaterialCode : null, cancellationToken).ConfigureAwait(false);
            }

            // 1. 托盘改绑：必须与工位绑定保持同源（路线 A 工位即托盘），
            //    仅在未码放且单据仍归属该工位当前周期时允许改绑，且只能绑定该工位当前启用的托盘。
            if (wantsPalletChange && payload.PalletId is { } palletId)
            {
                var station = await ProductionRepository.FindPalletStationAsync(cycle.PalletStationId, cancellationToken)
                    .ConfigureAwait(false)
                    ?? throw new DomainRuleException("PalletStationNotFound",
                        $"未找到单据所属工位「{cycle.PalletStationId}」，请刷新台账后重试。");
                if (station.CurrentCycle?.Id != cycle.Id)
                {
                    throw new DomainRuleException("PalletCycleNotEditable",
                        "该单据已不是工位当前承载的托盘周期，不可变更托盘。请刷新台账后重试。");
                }

                var boundPalletId = station.Configuration.PalletId;
                if (boundPalletId is null || boundPalletId == Guid.Empty)
                {
                    throw new DomainRuleException("PalletStationPalletBindingRequired",
                        $"工位「{station.Id}」尚未绑定托盘，无法变更单据托盘。请在托盘管理中为工位绑定启用状态的托盘。");
                }
                if (palletId != boundPalletId.Value)
                {
                    throw new DomainRuleException("PalletStationPalletBindingMismatch",
                        $"工位「{station.Id}」已绑定托盘，单据只能使用工位当前绑定的托盘，不能改用其他托盘。请刷新工位后重试。");
                }

                var snapshot = await PalletBindingHelper
                    .RequireActivePalletSnapshotAsync(palletRepository, palletId, cancellationToken, "改绑托盘")
                    .ConfigureAwait(false);
                cycle.RebindPallet(snapshot, now);
            }

            // 2. 成品变更：重新走 ProductionRecipeGate，与开单使用完全相同的准入闸。
            //    这样「能改成什么」与「能开什么单」永远一致，不会出现改完却开不了工的单据。
            if (wantsMaterialChange && requestedMaterialCode is not null)
            {
                var (material, recipe) = await ResolveMaterialAndRecipeAsync(requestedMaterialCode, cancellationToken)
                    .ConfigureAwait(false);
                cycle.ChangeMaterial(
                    new PalletCycleMaterial(material.Id, material.Code, material.Name), recipe, now);
            }

            // 3. 备注：ClearRemark 与 Remark 分离，才能区分「不修改」与「显式清空」。
            if (payload.ClearRemark)
            {
                cycle.UpdateRemark(null, now);
            }
            else if (payload.Remark is not null)
            {
                cycle.UpdateRemark(payload.Remark, now);
            }

            await ProductionRepository.UpdatePalletCycleAsync(cycle, expected, NextCursor(), cancellationToken)
                .ConfigureAwait(false);
            if (wantsMaterialChange)
            {
                await matrix.SyncStationDeltaAsync(cycle.PalletStationId, cancellationToken).ConfigureAwait(false);
            }
            return CommandExecutionResult.Completed();
        }
        catch (Exception exception) when (exception is JsonException or DomainRuleException)
        {
            return Failed(exception);
        }
    }

    private async ValueTask<(Material Material, RecipeProductionSnapshot Recipe)> ResolveMaterialAndRecipeAsync(
        string code, CancellationToken cancellationToken)
    {
        var material = await materialRepository.FindByCodeAsync(code, cancellationToken).ConfigureAwait(false)
            ?? throw new DomainRuleException("FinishedMaterialNotFound",
                $"未找到成品「{code}」，请选择有效物料。");
        if (material.Status == MaterialStatus.Inactive)
        {
            throw new DomainRuleException("FinishedMaterialInactive",
                $"成品「{code}」已停用，无法用于生产单据。请选择状态正常的成品。");
        }
        var bom = await bomRepository.FindActiveByFinishedMaterialCodeAsync(code, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new DomainRuleException("ActiveBomRequired",
                $"成品「{code}」缺少生效包装清单，请先在物料清单中配置。");
        var published = await RecipeRepository
            .ReadPublishedByPackagingMaterialAsync(bom.PackagingMaterialId, cancellationToken).ConfigureAwait(false);

        var recipe = ProductionRecipeGate.TryResolve(
            published,
            bom.PackagingMaterialId,
            bom.PackagingLengthMm,
            bom.PackagingWidthMm,
            bom.PackagingHeightMm,
            out var failureCode,
            out var failureReason);
        if (recipe is null)
        {
            throw new DomainRuleException(failureCode, $"成品「{code}」无法开工：{failureReason}");
        }

        return (material, recipe);
    }
}

/// <summary>
/// 单条删除生产单据执行器。与批量版共用 <see cref="PalletOrderDeletion"/>，
/// 避免两条路径在软删除/物理删除判定上出现行为分叉。
/// </summary>
internal sealed class PalletDeleteOrderCommandExecutor(
    IProductionRepository productionRepository,
    IRecipeRepository recipeRepository,
    IRuntimeVersionClock versionClock,
    TimeProvider timeProvider,
    IInspectionRepository inspectionRepository,
    IPalletStationMatrixSynchronizer stationMatrixSynchronizer,
    ForkliftOfflineSafetyService forkliftSafetyService) : PalletStationCommandExecutorBase(
        productionRepository, recipeRepository, versionClock, timeProvider), ISingleWriterCommandExecutor
{
    public string CommandType => CommandTypes.PalletDeleteOrder;

    public async ValueTask<CommandExecutionResult> ExecuteAsync(
        ProductionCommand command, CancellationToken cancellationToken)
    {
        try
        {
            var payload = JsonSerializer.Deserialize<PalletDeleteOrderIntent>(command.PayloadJson, JsonOptions)
                ?? throw new DomainRuleException("InvalidProductionPayload", "请选择要删除的单据。");
            var expected = command.ExpectedVersion
                ?? throw new DomainRuleException("ExpectedVersionRequired", "单据已变化，请刷新台账后重试。");

            var cycle = await ProductionRepository.FindPalletCycleAsync(payload.PalletCycleId, cancellationToken)
                .ConfigureAwait(false)
                ?? throw new DomainRuleException("PalletCycleNotFound",
                    "单据不存在，可能已被其他操作员删除，请刷新台账后重选。");

            await PalletOrderDeletion.DeleteAsync(
                ProductionRepository,
                [(cycle, expected)],
                payload.PhysicalDelete,
                command.ActorUserId,
                payload.Reason,
                false,
                NextCursor,
                inspectionRepository,
                stationMatrixSynchronizer,
                forkliftSafetyService,
                cancellationToken).ConfigureAwait(false);

            return CommandExecutionResult.Completed();
        }
        catch (Exception exception) when (exception is JsonException or DomainRuleException)
        {
            return Failed(exception);
        }
    }
}

/// <summary>
/// 批量删除生产单据执行器。
///
/// 原子性保证：先全量预取与校验（存在性 + 版本），全部通过后才进入写库阶段。
/// 若边校验边提交，第 3 条失败时前 2 条已落库，操作员会看到「部分删除」的脏结果，
/// 且无法判断哪些删了哪些没删。
/// </summary>
internal sealed class PalletBatchDeleteOrdersCommandExecutor(
    IProductionRepository productionRepository,
    IRecipeRepository recipeRepository,
    IRuntimeVersionClock versionClock,
    TimeProvider timeProvider,
    IInspectionRepository inspectionRepository,
    IPalletStationMatrixSynchronizer stationMatrixSynchronizer,
    ForkliftOfflineSafetyService forkliftSafetyService) : PalletStationCommandExecutorBase(
        productionRepository, recipeRepository, versionClock, timeProvider), ISingleWriterCommandExecutor
{
    public string CommandType => CommandTypes.PalletBatchDeleteOrders;

    public async ValueTask<CommandExecutionResult> ExecuteAsync(
        ProductionCommand command, CancellationToken cancellationToken)
    {
        try
        {
            var payload = JsonSerializer.Deserialize<PalletBatchDeleteOrdersIntent>(command.PayloadJson, JsonOptions)
                ?? throw new DomainRuleException("InvalidProductionPayload", "批量删除请求载荷不能为空。");

            // 去重：同一单据被勾选两次不应导致版本校验自相矛盾。
            var entries = (payload.Orders ?? [])
                .Where(entry => entry.PalletCycleId != Guid.Empty)
                .GroupBy(entry => entry.PalletCycleId)
                .Select(group => group.First())
                .ToArray();
            if (entries.Length == 0)
            {
                throw new DomainRuleException("EmptyPalletCycleSelection", "请至少选择一条有效的生产单据。");
            }

            var targets = new List<(PalletCycle Cycle, long ExpectedVersion)>(entries.Length);
            foreach (var entry in entries)
            {
                var cycle = await ProductionRepository
                    .FindPalletCycleAsync(entry.PalletCycleId, cancellationToken).ConfigureAwait(false)
                    ?? throw new DomainRuleException("PalletCycleNotFound",
                        "所选部分单据已不存在，已取消整批删除，请刷新台账后重试。");
                if (cycle.Version != entry.ExpectedVersion)
                {
                    throw new DomainRuleException("PalletCycleVersionConflict",
                        $"单据「{cycle.DocumentNo}」已被其他操作员修改，已取消整批删除，请刷新台账后重试。");
                }

                targets.Add((cycle, entry.ExpectedVersion));
            }

            await PalletOrderDeletion.DeleteAsync(
                ProductionRepository,
                targets,
                payload.PhysicalDelete,
                command.ActorUserId,
                payload.Reason,
                true,
                NextCursor,
                inspectionRepository,
                stationMatrixSynchronizer,
                forkliftSafetyService,
                cancellationToken).ConfigureAwait(false);

            return CommandExecutionResult.Completed();
        }
        catch (Exception exception) when (exception is JsonException or DomainRuleException)
        {
            return Failed(exception);
        }
    }
}

/// <summary>
/// 单据删除的共享实现（软删除 / 物理删除分流 + 原因校验）。
///
/// 存在理由（Why）：单条与批量两个执行器都需要这套判定。若各写一份，
/// 将来调整「已删除单据如何处理」时极易只改一处，造成两条路径行为不一致。
/// </summary>
internal static class PalletOrderDeletion
{
    public static async ValueTask DeleteAsync(
        IProductionRepository repository,
        IReadOnlyList<(PalletCycle Cycle, long ExpectedVersion)> targets,
        bool physicalDelete,
        string actorUserId,
        string? reason,
        bool isBatch,
        Func<RuntimeEventCursor> nextCursor,
        IInspectionRepository inspectionRepository,
        IPalletStationMatrixSynchronizer stationMatrixSynchronizer,
        ForkliftOfflineSafetyService forkliftSafetyService,
        CancellationToken cancellationToken)
    {
        if (targets.Count == 0)
        {
            return;
        }

        // 删除原因强制必填：审计记录里没有原因的删除无法用于事后追责。
        var normalizedReason = string.IsNullOrWhiteSpace(reason)
            ? throw new DomainRuleException("DeleteReasonRequired",
                "请填写删除原因，该原因会随审计记录长期保留。")
            : reason.Trim();

        var soft = new List<(PalletCycle Cycle, long ExpectedVersion)>();
        var physical = new List<(PalletCycle Cycle, long ExpectedVersion)>();
        var now = DateTimeOffset.UtcNow;

        foreach (var (cycle, expectedVersion) in targets)
        {
            if (physicalDelete)
            {
                await EnsureDeletableAsync(repository, cycle, inspectionRepository, cancellationToken).ConfigureAwait(false);
                physical.Add((cycle, expectedVersion));
                continue;
            }

            // 批量软删除要求整批原子：混入已删除单据直接报告并整批取消，
            // 避免操作员以为删除成功而实际被静默跳过。
            if (cycle.Status == PalletCycleStatus.Deleted)
            {
                throw new DomainRuleException("PalletCycleAlreadyDeleted",
                    AlreadyDeletedMessage(cycle, isBatch));
            }

            await EnsureDeletableAsync(repository, cycle, inspectionRepository, cancellationToken).ConfigureAwait(false);
            cycle.MarkDeleted(actorUserId, normalizedReason, now);
            soft.Add((cycle, expectedVersion));
        }

        if (soft.Count == 0 && physical.Count == 0)
        {
            throw new DomainRuleException("NoDeletablePalletCycle",
                "所选单据均已处于「已删除」状态，无需重复操作。");
        }

        // 只有全部校验通过、即将落库时才推进实时游标：
        // 若在预检前推进，被拒绝的删除会凭空消耗 streamSequence，导致前端事件流跳号触发重同步。
        var cursor = nextCursor();
        var affectedStations = await repository.BatchDeletePalletCyclesAsync(
            soft, physical, actorUserId, normalizedReason, cursor, cancellationToken).ConfigureAwait(false);

        // 删除在产单据会复位工位，必须同步推送矩阵投影与叉车生命周期，
        // 否则 PLC 侧仍按旧配方/旧计数运行，造成与台账/现场不一致。
        // 仅联动仓储事务实际复位的工位：历史单据的站号可能已被新周期复用，
        // 对未复位的工位做同步/生命周期复位会打断当前正在运行的周期。
        foreach (var stationId in affectedStations)
        {
            if (string.IsNullOrWhiteSpace(stationId))
            {
                continue;
            }
            await stationMatrixSynchronizer.SyncStationDeltaAsync(stationId, cancellationToken).ConfigureAwait(false);
            // ResetStationLifecycle 仅接受 A101~A110 / B101~B110；
            // 逻辑扩展工位（如 C101）没有叉车离线状态机，跳过而不是在事务提交后抛异常。
            if (PalletStationIndexMap.TryGetIndex(stationId, out _))
            {
                forkliftSafetyService.ResetStationLifecycle(stationId, ForkliftStationLifecycleState.InService);
            }
        }
    }

    internal static string AlreadyDeletedMessage(PalletCycle cycle, bool isBatch) => isBatch
        ? $"单据「{cycle.DocumentNo}」已处于「已删除」状态，已取消整批删除，请刷新台账后重试。"
        : $"单据「{cycle.DocumentNo}」已处于「已删除」状态，无需重复删除，请刷新台账后重试。";

    /// <summary>
    /// 在产/在途保护：凡仍有在途预占或未完成放料任务的工位，
    /// 禁止删除其承载单据，防止工位复位后机械手任务丢失目标或与在途纸箱冲突。
    ///
    /// 预占判定与开工/工位配置保护同口径：只要在途标签仍携带该工位预占即视为占用。
    /// 预占从分流提交（RouteCommitted）起即挂在工位上，贯穿 Routed/Picking/HeldByRobot/Placing，
    /// 以及 Blocked 等异常拦截阶段；仅判断 Placing/Blocked 会漏掉前序在途纸箱。
    ///
    /// 为何只在「工位当前仍承载该单据」或「单据为在产状态（码放中/清线中）」时检查：
    /// 历史已完成单据可能与工位当前的新单据共用站号，若不区分归属会把历史单据清理误阻断。
    /// </summary>
    internal static async ValueTask EnsureDeletableAsync(
        IProductionRepository repository,
        PalletCycle cycle,
        IInspectionRepository inspectionRepository,
        CancellationToken cancellationToken)
    {
        var station = await repository.FindPalletStationAsync(cycle.PalletStationId, cancellationToken)
            .ConfigureAwait(false);
        var stationHoldsCycle = station?.CurrentCycle?.Id == cycle.Id;
        if (!stationHoldsCycle && cycle.Status is not (PalletCycleStatus.Active or PalletCycleStatus.Clearing))
        {
            return;
        }

        await EnsureIdleAsync(cycle, inspectionRepository, cancellationToken).ConfigureAwait(false);
    }

    internal static async ValueTask EnsureEditableAsync(
        IProductionRepository repository, PalletCycle cycle, IInspectionRepository inspectionRepository,
        string? materialCode, CancellationToken cancellationToken)
    {
        var station = await repository.FindPalletStationAsync(cycle.PalletStationId, cancellationToken)
            .ConfigureAwait(false);
        if (station?.CurrentCycle?.Id != cycle.Id)
            throw new DomainRuleException("PalletCycleNotEditable", "该单据已不是工位当前作业，请刷新台账后重试。");
        if (materialCode is not null && !station.AcceptsMaterial(materialCode))
            throw new DomainRuleException("LockedMaterialMismatch", "工位已锁定其他成品，请核对工位调度设置。");
        await EnsureIdleAsync(cycle, inspectionRepository, cancellationToken).ConfigureAwait(false);
    }

    private static async ValueTask EnsureIdleAsync(
        PalletCycle cycle, IInspectionRepository inspectionRepository, CancellationToken cancellationToken)
    {
        var stationId = cycle.PalletStationId?.Trim();
        if (string.IsNullOrWhiteSpace(stationId))
        {
            return;
        }
        var inFlight = await inspectionRepository.ReadInFlightBarcodeLabelsAsync(cancellationToken)
            .ConfigureAwait(false);
        if (inFlight.Any(label =>
                string.Equals(label.ReservedPalletStationId?.Trim(), stationId, StringComparison.OrdinalIgnoreCase)))
        {
            throw new DomainRuleException("PalletCycleHasActiveTasks",
                $"工位「{stationId}」仍有未核对的在途放料纸箱（已预占该工位），禁止变更托盘、成品或删除单据「{cycle.DocumentNo}」。请先确认放料任务结果或完成清线后再重试。");
        }

        if (await inspectionRepository.HasUnfinishedPlaceTaskForStationAsync(stationId, cancellationToken)
            .ConfigureAwait(false))
        {
            throw new DomainRuleException("PalletCycleHasActiveTasks",
                $"工位「{stationId}」仍存在未完成的机械手放料任务，禁止变更托盘、成品或删除单据「{cycle.DocumentNo}」。请待任务结束后重试。");
        }
    }
}
