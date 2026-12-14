using Domec.DPS.Domain.Common;
using Domec.DPS.Domain.Production;
using Xunit;

namespace Domec.DPS.Domain.Tests;

/// <summary>
/// 生产单据编辑与删除的领域规则测试。
///
/// 覆盖重点（Why）：
///   1. 已码放单据禁止改托盘/成品——这是本次设计最核心的安全边界，
///      否则改配方会让已放箱位与新垛型冲突，造成实物与记录脱节。
///   2. 软删除的幂等性——批量删除里混入已删除单据时不应整批失败。
///   3. 备注长度上限与清空语义。
/// </summary>
public sealed class PalletCycleEditDeleteTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 14, 8, 0, 0, TimeSpan.Zero);

    [Fact]
    public void RebindPallet_OnFreshCycle_Succeeds()
    {
        var cycle = CreateCycle();
        var pallet = new PalletCyclePalletSnapshot(Guid.NewGuid(), "A02", "新托盘", 1400m, 1200m, 2000m, 3000m);

        cycle.RebindPallet(pallet, Now);

        Assert.Equal("A02", cycle.Pallet?.Code);
        Assert.Equal(2, cycle.Version);
    }

    [Fact]
    public void RebindPallet_AfterPlacement_IsRejected()
    {
        var cycle = CreateCycle(placedCount: 1);
        var pallet = new PalletCyclePalletSnapshot(Guid.NewGuid(), "A02", "新托盘", 1400m, 1200m, 2000m, 3000m);

        var exception = Assert.Throws<DomainRuleException>(() => cycle.RebindPallet(pallet, Now));

        Assert.Equal("PalletCycleHasPlacements", exception.Code);
        // 提示必须给出可执行的处置路径，而不是只说“不允许”。
        Assert.Contains("请先删除本单", exception.Message, StringComparison.Ordinal);
        Assert.Equal("A01", cycle.Pallet?.Code);
    }

    [Fact]
    public void ChangeMaterial_AfterPlacement_IsRejected()
    {
        var cycle = CreateCycle(placedCount: 2);
        var material = new PalletCycleMaterial(Guid.NewGuid(), "FG-NEW", "新成品");

        var exception = Assert.Throws<DomainRuleException>(() => cycle.ChangeMaterial(material, BuildRecipe(), Now));

        Assert.Equal("PalletCycleHasPlacements", exception.Code);
        Assert.Equal("FG-OLD", cycle.Material.Code);
    }

    [Fact]
    public void ChangeMaterial_OnFreshCycle_UpdatesRecipeAndMaterial()
    {
        var cycle = CreateCycle();
        var material = new PalletCycleMaterial(Guid.NewGuid(), "FG-NEW", "新成品");
        var newRecipe = BuildRecipe(totalBoxes: 40);

        cycle.ChangeMaterial(material, newRecipe, Now);

        Assert.Equal("FG-NEW", cycle.Material.Code);
        Assert.Equal(40, cycle.Recipe.TotalBoxes);
    }

    [Fact]
    public void UpdateRemark_TrimsAndAllowsClearing()
    {
        var cycle = CreateCycle();

        cycle.UpdateRemark("  改产说明  ", Now);
        Assert.Equal("改产说明", cycle.Remark);

        cycle.UpdateRemark("   ", Now);
        Assert.Null(cycle.Remark);
    }

    [Fact]
    public void UpdateRemark_Over512Characters_IsRejected()
    {
        var cycle = CreateCycle();

        var exception = Assert.Throws<DomainRuleException>(
            () => cycle.UpdateRemark(new string('x', 513), Now));

        Assert.Equal("RemarkTooLong", exception.Code);
    }

    [Fact]
    public void MarkDeleted_SetsStatusAndAuditFields()
    {
        var cycle = CreateCycle();

        cycle.MarkDeleted("operator-1", "误开单清理", Now);

        Assert.Equal(PalletCycleStatus.Deleted, cycle.Status);
        Assert.Equal("operator-1", cycle.DeletedBy);
        Assert.Equal("误开单清理", cycle.DeleteReason);
        Assert.Equal(Now, cycle.DeletedAt);
    }

    [Fact]
    public void MarkDeleted_IsIdempotent()
    {
        var cycle = CreateCycle();
        cycle.MarkDeleted("operator-1", "第一次", Now);
        var versionAfterFirst = cycle.Version;

        // 第二次调用不应报错，也不应自增版本——否则批量删除里混入
        // 已删除单据会导致整批回滚。
        cycle.MarkDeleted("operator-2", "第二次", Now);

        Assert.Equal(versionAfterFirst, cycle.Version);
        Assert.Equal("operator-1", cycle.DeletedBy);
    }

    [Fact]
    public void EditOperations_OnDeletedCycle_AreRejected()
    {
        var cycle = CreateCycle();
        cycle.MarkDeleted("operator-1", "清理", Now);

        var rebind = Assert.Throws<DomainRuleException>(
            () => cycle.RebindPallet(null, Now));
        var remark = Assert.Throws<DomainRuleException>(
            () => cycle.UpdateRemark("x", Now));

        Assert.Equal("PalletCycleDeleted", rebind.Code);
        Assert.Equal("PalletCycleDeleted", remark.Code);
    }

    [Fact]
    public void DescribeStatus_ReturnsChineseLabels()
    {
        // 面向操作员的提示必须是中文，不能泄漏枚举英文名。
        Assert.Equal("码放中", PalletCycle.DescribeStatus(PalletCycleStatus.Active));
        Assert.Equal("已删除", PalletCycle.DescribeStatus(PalletCycleStatus.Deleted));
    }

    // ---------- 构造辅助 ----------

    private static PalletCycle CreateCycle(int placedCount = 0)
    {
        // 为何用 Rehydrate 而不是反复调用 RecordPlacement：
        // RecordPlacement 是 internal（仅供 Runtime 层推进业务状态），
        // 测试不应为了造数据而获取额外访问权。Rehydrate 是公开的持久化重建入口，
        // 直接注入已码放记录更贴合真实加载路径。
        var recipe = BuildRecipe();
        var placements = Enumerable.Range(1, placedCount)
            .Select(sequence => new PalletPlacement(
                sequence, 1, recipe.Positions[sequence - 1].PlacementId, Now))
            .ToArray();

        return PalletCycle.Rehydrate(
            Guid.NewGuid(),
            "A101",
            new PalletCycleMaterial(Guid.NewGuid(), "FG-OLD", "旧成品"),
            recipe,
            PalletCycleStatus.Active,
            placements,
            "operator-1",
            null,
            null,
            null,
            1,
            Now,
            Now,
            null,
            null,
            "PO202612140001",
            "2026-12-14",
            new PalletCyclePalletSnapshot(Guid.NewGuid(), "A01", "原托盘", 1400m, 1200m, 2000m, 3000m));
    }

    private static RecipeProductionSnapshot BuildRecipe(int totalBoxes = 30) => new(
        Guid.NewGuid(),
        Guid.NewGuid(),
        1,
        1,
        "RCP-TEST",
        "测试配方",
        Guid.NewGuid(),
        1,
        "FG-OLD",
        Guid.NewGuid(),
        1,
        "PKG-TEST",
        4,
        totalBoxes,
        20m,
        "hash-test",
        "recipe-rules/2.0.0",
        Enumerable.Range(1, totalBoxes)
            .Select(sequence => new PalletPositionSnapshot(
                sequence,
                (sequence - 1) / 8 + 1,
                Guid.NewGuid(),
                sequence,
                100m,
                100m,
                0m,
                Recipes.BoxRotation.Deg0,
                "Front"))
            .ToArray(),
        540m,
        360m,
        465m,
        "旧成品");
}
