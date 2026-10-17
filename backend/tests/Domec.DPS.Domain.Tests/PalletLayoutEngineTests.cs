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
    public void Box_450x320_resolves_clean_candidates()
    {
        var request = new AutoLayoutRequest(1400m, 1200m, 450m, 320m, 0m, "Front", null);
        var candidates = PalletLayoutEngine.Shared.Resolve(request, allowFallback: true, enforceOutwardLabels: false);

        Assert.NotEmpty(candidates);
        // 验证候选集合的所有方案都严格无碰撞无越界
        foreach (var c in candidates)
        {
            Assert.True(LayoutHelper.ValidatePhysics(c.Pattern, request), $"方案 {c.Metadata.StrategyKey} 发生物理干涉或越界！");
        }
    }

    [Fact]
    public void Box_450x320_when_enforce_outward_labels_prioritizes_zero_inward_candidate()
    {
        // 纸箱 450x320，贴标面在短边 Right
        var request = new AutoLayoutRequest(1400m, 1200m, 450m, 320m, 0m, "Right", null);
        var candidates = PalletLayoutEngine.Shared.Resolve(request, allowFallback: true, enforceOutwardLabels: true);

        Assert.NotEmpty(candidates);
        var top = candidates[0];

        // 核心验证：当开启 enforceOutwardLabels 时，首选方案必须是 0 缺陷 100% 标签全朝外方案 (8 箱纵向矩阵)
        var topInward = PalletLayoutEngine.CountInwardPerimeterBoxes(top.Pattern, request.BoxLengthMm, request.BoxWidthMm);
        Assert.Equal(0, topInward);
        Assert.Equal(8, top.Pattern.Placements.Count);

        // 备选方案中保留了 9 箱高容积利用率方案 (77.1%)，但排在全朝外方案之后
        var second = candidates.FirstOrDefault(c => c.Pattern.Placements.Count == 9);
        Assert.NotNull(second);
        var secondInward = PalletLayoutEngine.CountInwardPerimeterBoxes(second.Pattern, request.BoxLengthMm, request.BoxWidthMm);
        Assert.Equal(2, secondInward); // 证实由于长宽比硬约束，9 箱方案有 2 箱在夹缝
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

    [Fact]
    public void Pinwheel_4Q_with_3to1_aspect_ratio_does_not_collide_and_passes_physics()
    {
        // 针对长宽比 3:1 的纸箱 (600×200)，托盘 1400×1200
        var request = new AutoLayoutRequest(1400m, 1200m, 600m, 200m, 0m, "Front");
        var candidates = PalletLayoutEngine.Shared.Resolve(request, allowFallback: true, enforceOutwardLabels: false);

        var fourQ = Assert.Single(candidates, c => c.Metadata.StrategyKey == "PINWHEEL-4QUADRANT");
        Assert.Equal(4, fourQ.Pattern.Placements.Count);
        Assert.True(LayoutHelper.ValidatePhysics(fourQ.Pattern, request));
    }

    [Fact]
    public void Target_boxes_zero_or_negative_treated_as_maximize_fill()
    {
        // 边界保护：TargetBoxes <= 0 不应抛出异常，而应被视为自动最大化求解
        var request = new AutoLayoutRequest(1400m, 1200m, 550m, 410m, 0m, "Right", TargetBoxesPerLayer: 0);
        var candidates = PalletLayoutEngine.Shared.Resolve(request, allowFallback: true, enforceOutwardLabels: true);

        Assert.NotEmpty(candidates);
        Assert.Equal(6, candidates[0].Pattern.Placements.Count);
    }

    [Fact]
    public void Label_face_front_best_effort_retains_diagonal_pinwheel_candidate()
    {
        // 标签面为默认 Front 时，对角风车内侧长边无法完全朝外，尽力而为容灾优化仍应保留该旗舰方案
        var request = new AutoLayoutRequest(1400m, 1200m, 550m, 410m, 0m, "Front");
        var candidates = PalletLayoutEngine.Shared.Resolve(request, allowFallback: true, enforceOutwardLabels: true);

        var pinwheel = Assert.Single(candidates, c => c.Metadata.StrategyKey == "PINWHEEL-DIAGONAL");
        Assert.Equal(6, pinwheel.Pattern.Placements.Count);
        Assert.True(LayoutHelper.ValidatePhysics(pinwheel.Pattern, request));
    }
}
