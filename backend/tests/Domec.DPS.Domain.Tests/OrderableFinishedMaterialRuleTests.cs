using Xunit;

namespace Domec.DPS.Domain.Tests;

/// <summary>
/// 验证「可开单成品」判定口径的语义不变量。
///
/// 背景（Why）：生产开单的真实链路是「成品 → 生效 BOM → 包装物料 → 已发布配方」，
/// 配方自身的 <c>finished_material_id</c> 从不参与判定。若误按配方声明成品筛选，
/// 会把大量能正常开单的成品挡在下拉之外，直接重现「无法开单」缺陷。
///
/// 本测试以纯函数固化三条规则，防止后续重构退回错误口径：
/// 1. BOM 头与明细任一停用 → 不可开单；
/// 2. BOM 包装物料无已发布配方 → 不可开单；
/// 3. 同一成品可开单路径重复（多个包装物料）→ 只出现一次。
/// </summary>
public sealed class OrderableFinishedMaterialRuleTests
{
    /// <summary>BOM 明细侧事实：所属成品编码、明细是否启用、所属包装物料编码。</summary>
    private sealed record BomItem(string FinishedCode, bool ItemEnabled, string PackagingCode);

    /// <summary>BOM 头侧事实：头是否启用、该包装物料下是否存在已发布配方。</summary>
    private sealed record BomHeader(bool HeaderEnabled, bool HasPublishedRecipe);

    /// <summary>
    /// 模拟可开单判定：成品在且仅在「明细启用 + 头启用 + 该包装物料存在已发布配方」时可开单。
    /// 结果去重并升序，与仓储实现的 GROUP BY + ORDER BY 语义一致。
    /// </summary>
    private static string[] Resolve(
        IReadOnlyList<BomItem> items,
        IReadOnlyDictionary<string, BomHeader> headersByPackaging)
    {
        return items
            .Where(item => item.ItemEnabled)
            .Where(item =>
                headersByPackaging.TryGetValue(item.PackagingCode, out var header) &&
                header.HeaderEnabled &&
                header.HasPublishedRecipe)
            .Select(item => item.FinishedCode)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    [Fact]
    public void EnabledBomWithPublishedRecipeIsOrderable()
    {
        var items = new List<BomItem> { new("1100010302", true, "5100000538") };
        var headers = new Dictionary<string, BomHeader>
        {
            ["5100000538"] = new(HeaderEnabled: true, HasPublishedRecipe: true),
        };

        Assert.Equal(["1100010302"], Resolve(items, headers));
    }

    [Fact]
    public void DisabledBomItemIsNotOrderable()
    {
        var items = new List<BomItem> { new("1100010302", false, "5100000538") };
        var headers = new Dictionary<string, BomHeader>
        {
            ["5100000538"] = new(HeaderEnabled: true, HasPublishedRecipe: true),
        };

        Assert.Empty(Resolve(items, headers));
    }

    [Fact]
    public void DisabledBomHeaderIsNotOrderable()
    {
        var items = new List<BomItem> { new("1100010302", true, "5100000538") };
        var headers = new Dictionary<string, BomHeader>
        {
            ["5100000538"] = new(HeaderEnabled: false, HasPublishedRecipe: true),
        };

        Assert.Empty(Resolve(items, headers));
    }

    [Fact]
    public void PackagingWithoutPublishedRecipeIsNotOrderable()
    {
        var items = new List<BomItem> { new("1100010302", true, "5100000538") };
        // 包装物料存在但仅有草稿配方
        var headers = new Dictionary<string, BomHeader>
        {
            ["5100000538"] = new(HeaderEnabled: true, HasPublishedRecipe: false),
        };

        Assert.Empty(Resolve(items, headers));
    }

    [Fact]
    public void MissingPackagingHeaderIsNotOrderable()
    {
        var items = new List<BomItem> { new("1100010302", true, "5100000538") };

        Assert.Empty(Resolve(items, new Dictionary<string, BomHeader>()));
    }

    [Fact]
    public void SameFinishedMaterialViaTwoCartonSpecsAppearsOnce()
    {
        // 同一成品通过两个不同包装物料各有一条生效 BOM，两者都有已发布配方。
        var items = new List<BomItem>
        {
            new("1100011373", true, "5100000550"),
            new("1100011373", true, "5100000551"),
        };
        var headers = new Dictionary<string, BomHeader>
        {
            ["5100000550"] = new(HeaderEnabled: true, HasPublishedRecipe: true),
            ["5100000551"] = new(HeaderEnabled: true, HasPublishedRecipe: true),
        };

        Assert.Equal(["1100011373"], Resolve(items, headers));
    }

    [Fact]
    public void MultipleFinishedMaterialsUnderOneCartonSpecAreAllOrderable()
    {
        // 关键业务事实：配方的粒度是包装规格而非成品。
        // 同一纸箱规格 + 同一套码垛配方可承载多个不同成品，全部可开单。
        var items = new List<BomItem>
        {
            new("1100011013", true, "5100000548"),
            new("1100011014", true, "5100000548"),
            new("1100011015", true, "5100000548"),
        };
        var headers = new Dictionary<string, BomHeader>
        {
            ["5100000548"] = new(HeaderEnabled: true, HasPublishedRecipe: true),
        };

        Assert.Equal(["1100011013", "1100011014", "1100011015"], Resolve(items, headers));
    }

    [Fact]
    public void OneDisabledItemDoesNotSuppressSiblingOrderableItems()
    {
        // 同一包装物料下，一条明细停用不得影响其他明细的可开单判定。
        var items = new List<BomItem>
        {
            new("1100011013", true, "5100000548"),
            new("1100011014", false, "5100000548"),
        };
        var headers = new Dictionary<string, BomHeader>
        {
            ["5100000548"] = new(HeaderEnabled: true, HasPublishedRecipe: true),
        };

        Assert.Equal(["1100011013"], Resolve(items, headers));
    }
}
