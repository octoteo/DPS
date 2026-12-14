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
    IPalletRepository? palletRepository = null) : PalletStationCommandExecutorBase(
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

            // 1. 托盘改绑：必须是启用状态的托盘，与开单同源校验。
            if (payload.PalletId is { } palletId && palletId != (cycle.Pallet?.PalletId ?? Guid.Empty))
            {
                if (palletRepository is null)
                {
                    throw new DomainRuleException("PalletRepositoryUnavailable",
                        "托盘资料服务暂不可用，请稍后重试。");
                }

                var snapshot = await PalletBindingHelper
                    .RequireActivePalletSnapshotAsync(palletRepository, palletId, cancellationToken)
                    .ConfigureAwait(false);
                cycle.RebindPallet(snapshot, now);
            }

            // 2. 成品变更：重新走 ProductionRecipeGate，与开单使用完全相同的准入闸。
            //    这样「能改成什么」与「能开什么单」永远一致，不会出现改完却开不了工的单据。
            if (!string.IsNullOrWhiteSpace(payload.FinishedMaterialCode))
            {
                var code = payload.FinishedMaterialCode.Trim();
                if (!string.Equals(code, cycle.Material.Code, StringComparison.OrdinalIgnoreCase))
                {
                    var (material, recipe) = await ResolveMaterialAndRecipeAsync(code, cancellationToken)
                        .ConfigureAwait(false);
                    cycle.ChangeMaterial(
                        new PalletCycleMaterial(material.Id, material.Code, material.Name), recipe, now);
                }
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
    TimeProvider timeProvider) : PalletStationCommandExecutorBase(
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
                NextCursor(),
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
    TimeProvider timeProvider) : PalletStationCommandExecutorBase(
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
                NextCursor(),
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
        RuntimeEventCursor cursor,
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
                physical.Add((cycle, expectedVersion));
                continue;
            }

            // 已软删除的单据直接跳过，不当作错误：
            // 否则操作员重复点删除、或批量里混入一张已删单据，会导致整批失败。
            if (cycle.Status == PalletCycleStatus.Deleted)
            {
                continue;
            }

            cycle.MarkDeleted(actorUserId, normalizedReason, now);
            soft.Add((cycle, expectedVersion));
        }

        if (soft.Count == 0 && physical.Count == 0)
        {
            throw new DomainRuleException("NoDeletablePalletCycle",
                "所选单据均已处于「已删除」状态，无需重复操作。");
        }

        await repository.BatchDeletePalletCyclesAsync(
            soft, physical, actorUserId, normalizedReason, cursor, cancellationToken).ConfigureAwait(false);
    }
}
