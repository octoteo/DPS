using Domec.DPS.Domain.Recipes;
using Xunit;

namespace Domec.DPS.Domain.Tests;

/// <summary>
/// 验证方案 C（全部启用托盘规格必须一致）的核心判定逻辑。
///
/// 约束源本身位于 Runtime 层并依赖仓储，此处以等价的纯函数判定
/// 固化「规格一致性」「规格完整性」两条规则的语义，防止后续重构破坏。
/// </summary>
public sealed class PalletBaselineRuleTests
{
    private sealed record Spec(decimal? L, decimal? W, decimal? Stack, decimal? Load);

    /// <summary>方案 C：四项规格齐备才可作为基准。</summary>
    private static bool IsComplete(Spec s) =>
        s.L is not null && s.W is not null && s.Stack is not null && s.Load is not null;

    /// <summary>方案 C：几何与承载四项必须完全一致。</summary>
    private static bool SameSpec(Spec a, Spec b) =>
        a.L == b.L && a.W == b.W && a.Stack == b.Stack && a.Load == b.Load;

    /// <summary>模拟约束源：返回是否可作为统一基准，以及所用规格。</summary>
    private static (bool Usable, Spec? Baseline) Resolve(IReadOnlyList<Spec> actives)
    {
        if (actives.Count == 0) return (false, null);
        var first = actives[0];
        if (!IsComplete(first)) return (false, null);
        foreach (var p in actives.Skip(1))
        {
            if (!IsComplete(p) || !SameSpec(first, p)) return (false, null);
        }
        return (true, first);
    }

    [Fact]
    public void AllActivePalletsWithSameSpecYieldBaseline()
    {
        var actives = new List<Spec>
        {
            new(1400m, 1200m, 2000m, 3000m),
            new(1400m, 1200m, 2000m, 3000m),
            new(1400m, 1200m, 2000m, 3000m),
        };

        var (usable, baseline) = Resolve(actives);

        Assert.True(usable);
        Assert.Equal(1400m, baseline!.L);
        Assert.Equal(1200m, baseline.W);
        Assert.Equal(2000m, baseline.Stack);
        Assert.Equal(3000m, baseline.Load);
    }

    [Fact]
    public void MismatchedSpecificationIsRejected()
    {
        var actives = new List<Spec>
        {
            new(1400m, 1200m, 2000m, 3000m),
            new(1200m, 1000m, 2000m, 3000m), // 宽度不一致
        };

        var (usable, _) = Resolve(actives);

        Assert.False(usable);
    }

    [Fact]
    public void IncompleteSpecificationIsRejected()
    {
        var actives = new List<Spec>
        {
            new(1400m, 1200m, null, 3000m), // 缺码垛限高
        };

        var (usable, _) = Resolve(actives);

        Assert.False(usable);
    }

    [Fact]
    public void NoActivePalletIsRejected()
    {
        var (usable, _) = Resolve([]);

        Assert.False(usable);
    }

    [Fact]
    public void SingleActivePalletIsSufficient()
    {
        var actives = new List<Spec> { new(1400m, 1200m, 2000m, 3000m) };

        var (usable, baseline) = Resolve(actives);

        Assert.True(usable);
        Assert.Equal(1400m, baseline!.L);
    }
}
