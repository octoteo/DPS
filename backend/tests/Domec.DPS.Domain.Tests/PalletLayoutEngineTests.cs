using Domec.DPS.Domain.Recipes;
using Domec.DPS.Domain.Recipes.Layout;

namespace Domec.DPS.Domain.Tests;

public sealed class PalletLayoutEngineTests
{
    [Fact]
    public void Heavy_box_550x410_resolves_diagonal_pinwheel_interlock_and_max_fill_6()
    {
        // 针对用户截图中的物料规格 XMSU7BZ (550×410×380)，托盘 1400×1200
        var request = new AutoLayoutRequest(1400m, 1200m, 550m, 410m, 0m, "Right", null);
        var candidates = PalletLayoutEngine.Shared.Resolve(request, allowFallback: true, enforceOutwardLabels: true);

        Assert.NotEmpty(candidates);
        // 理论最大装载量为 6 箱
        var best = candidates[0];
        Assert.Equal(6, best.Pattern.Placements.Count);

        // 包含对角风车互锁候选
        var pinwheel = Assert.Single(candidates, c => c.Metadata.StrategyKey == "PINWHEEL-DIAGONAL");
        Assert.Equal(6, pinwheel.Pattern.Placements.Count);
        Assert.Equal("对角风车互锁", pinwheel.Metadata.DisplayName);
        Assert.Equal(LayoutTopologyFamily.PinwheelInterlock, pinwheel.Metadata.Family);
        Assert.True(pinwheel.Metadata.AreaUtilizationRatio > 0.80m); // 面积利用率 > 80%

        // 验证全部 6 箱物理无干涉且无越界
        Assert.True(LayoutHelper.ValidatePhysics(pinwheel.Pattern, request));
    }

    [Fact]
    public void Fallback_guarantee_gracefully_degrades_when_target_boxes_exceed_physics()
    {
        // 当用户指定了不可能达到的超标箱数（如 550×410 试图放 7 箱或 100 箱）
        var request = new AutoLayoutRequest(1400m, 1200m, 550m, 410m, 0m, "Right", TargetBoxesPerLayer: 7);
        var candidates = PalletLayoutEngine.Shared.Resolve(request, allowFallback: true, enforceOutwardLabels: true);

        // 核心高可用断言：绝不返回空集合，绝不崩溃
        Assert.NotEmpty(candidates);
        var fallback = candidates[0];
        Assert.Equal(6, fallback.Pattern.Placements.Count); // 自动降级为物理极限 6 箱
        Assert.NotEmpty(fallback.Metadata.Diagnostics); // 附带清晰的诊断提示
        Assert.Contains("超出托盘物理承载极限", fallback.Metadata.Diagnostics[0]);
    }

    [Fact]
    public void Self_describing_metadata_and_chinese_names_are_populated()
    {
        var request = new AutoLayoutRequest(1400m, 1200m, 500m, 240m, 0m, "Right");
        var candidates = PalletLayoutEngine.Shared.Resolve(request, allowFallback: true, enforceOutwardLabels: false);

        Assert.NotEmpty(candidates);
        Assert.All(candidates, c =>
        {
            Assert.False(string.IsNullOrWhiteSpace(c.Metadata.DisplayName));
            Assert.True(c.Metadata.AreaUtilizationRatio > 0);
            Assert.True(c.Metadata.CenterOfMassOffsetMm >= 0);
        });
    }
}
