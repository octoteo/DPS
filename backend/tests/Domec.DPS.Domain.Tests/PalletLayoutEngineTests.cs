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

    [Fact]
    public void Large_box_750x400_does_not_overflow_stack_and_terminates_gracefully()
    {
        // F-00: 2L + gap > palletW 且 2L + gap > palletL，必须杜绝相互尾递归死循环引发 StackOverflowException
        var request = new AutoLayoutRequest(1400m, 1200m, 750m, 400m, 0m, "Front");
        var candidates = PalletLayoutEngine.Shared.Resolve(request, allowFallback: true, enforceOutwardLabels: true);

        // 验证执行安全终止，未发生进程崩溃或栈溢出
        Assert.NotNull(candidates);
    }

    [Fact]
    public void Center_preserves_decimal_precision_and_eliminates_0_04mm_overlap()
    {
        // F-01: 验证 decimal 高精度平移消除 Math.Round(1) 造成的 0.04mm 相邻箱重叠
        var boxL = 300.04m;
        var boxW = 200m;
        var request = new AutoLayoutRequest(1400m, 1200m, boxL, boxW, 0m, "Front");

        // 构造相邻两个紧密相贴的箱位
        var p1 = new BoxPlacement(Guid.NewGuid(), 1, 450.06m, 100m, BoxRotation.Deg0, "Front");
        var p2 = new BoxPlacement(Guid.NewGuid(), 2, 750.10m, 100m, BoxRotation.Deg0, "Front");
        var rawPattern = new LayerPattern("TEST-CENTER", [p1, p2]);

        var centered = LayoutHelper.Center(rawPattern, request);

        // 相对间距必须精确等于箱长 300.04mm，不得被粗糙舍入为 300.00mm
        var dist = centered.Placements[1].XMm - centered.Placements[0].XMm;
        Assert.Equal(boxL, dist);

        // 零容差物理几何检验必须通过
        Assert.True(LayoutHelper.ValidatePhysics(centered, request));

        var b1 = RecipeGeometry.Bounds(centered.Placements[0], boxL, boxW);
        var b2 = RecipeGeometry.Bounds(centered.Placements[1], boxL, boxW);
        Assert.False(RecipeGeometry.Interferes(b1, b2, 0m));
    }

    [Fact]
    public void Computation_guard_fuses_on_sub_50mm_boxes_or_excessive_capacity()
    {
        // F-03: 细长条或微小尺寸纸箱在自由最大化求解时熔断保护，防止 O(N^2) 算力死锁
        var sub50Request = new AutoLayoutRequest(1400m, 1200m, 40m, 200m, 0m, "Front");
        var sub50Candidates = PalletLayoutEngine.Shared.Resolve(sub50Request, allowFallback: true, enforceOutwardLabels: true);
        Assert.Empty(sub50Candidates);

        var excessiveCapacityRequest = new AutoLayoutRequest(1400m, 1200m, 100m, 50m, 0m, "Front"); // 14 * 24 = 336 箱 > 150
        var excessiveCandidates = PalletLayoutEngine.Shared.Resolve(excessiveCapacityRequest, allowFallback: true, enforceOutwardLabels: true);
        Assert.Empty(excessiveCandidates);
    }

    [Fact]
    public void Capacity_tiering_prioritizes_high_capacity_over_low_capacity_pinwheel_when_enforce_outward_labels()
    {
        // F-04: 验证容量分层（近满载方案优先排在第 0 梯队），消除 4 箱低利用率风车反客为主的帕累托倒错
        var request = new AutoLayoutRequest(1400m, 1200m, 300m, 200m, 0m, "Front");
        var candidates = PalletLayoutEngine.Shared.Resolve(request, allowFallback: true, enforceOutwardLabels: true);

        Assert.NotEmpty(candidates);
        var top = candidates[0];
        // 首选方案必须具备近满载高装载容量（>= 20 箱，利用率 > 80%），绝不可能是 4 箱低利用率风车
        Assert.True(top.Pattern.Placements.Count >= 20);
        Assert.True(top.Metadata.AreaUtilizationRatio > 0.80m);
        // 验证 4 箱风车被降级排在后面，绝不位于首选
        var fourQIndex = Array.FindIndex(candidates.ToArray(), c => c.Metadata.StrategyKey == "PINWHEEL-4QUADRANT");
        if (fourQIndex >= 0)
        {
            Assert.True(fourQIndex > 0);
        }
    }

    [Fact]
    public void LabelDirection_returns_negative_one_for_unknown_or_null_label_face()
    {
        // F-06: 未知贴标面或 null 在 0° 状态下绝不得返回 Direction 0
        var boxUnknown = new BoxPlacement(Guid.NewGuid(), 1, 100m, 100m, BoxRotation.Deg0, "Top");
        Assert.Equal(-1, RecipeGeometry.LabelDirection(boxUnknown));

        var boxNull = new BoxPlacement(Guid.NewGuid(), 2, 100m, 100m, BoxRotation.Deg0, null!);
        Assert.Equal(-1, RecipeGeometry.LabelDirection(boxNull));

        var boxEmpty = new BoxPlacement(Guid.NewGuid(), 3, 100m, 100m, BoxRotation.Deg0, "");
        Assert.Equal(-1, RecipeGeometry.LabelDirection(boxEmpty));

        // 空指针防御验证
        Assert.Equal(-1, RecipeGeometry.LabelDirection(null!));

        // 首尾空格清洗鲁棒性验证
        var boxSpaced = new BoxPlacement(Guid.NewGuid(), 5, 100m, 100m, BoxRotation.Deg0, "  Front  ");
        Assert.Equal(2, RecipeGeometry.LabelDirection(boxSpaced));

        // 旋转角度取模正数守卫验证
        var boxRot = new BoxPlacement(Guid.NewGuid(), 4, 100m, 100m, (BoxRotation)(-90), "Back");
        var dir = RecipeGeometry.LabelDirection(boxRot);
        Assert.True(dir is >= 0 and < 4);
    }

    [Fact]
    public void Perimeter_strategy_returns_null_when_middle_rows_is_zero()
    {
        // F-12: middleRows <= 0 时剔除与 GRID-90 完全重叠的无效冗余候选
        var strategy = new Domec.DPS.Domain.Recipes.Layout.Strategies.PerimeterFrameTopologyStrategy();
        // 托盘长 1400，宽 1000，箱长 500，宽 200。此时中间可用宽度 1000 - 2*500 = 0，middleRows = 0
        var request = new AutoLayoutRequest(1400m, 1000m, 500m, 200m, 0m, "Front");
        var patterns = strategy.Generate(request).ToArray();

        // 证实不会生成任何工字外周环绕候选
        Assert.DoesNotContain(patterns, p => p.Metadata.StrategyKey == "PERIMETER-ROWS");
    }

    [Fact]
    public void Capacity_guard_respects_150_box_boundary_and_fuses_at_151_boxes()
    {
        // 边界探测：刚好 150 箱理论容量不应被误熔断，超过 150 箱立即熔断
        // 托盘 1500x1000，纸箱 100x100 -> theoreticalMax = 15 * 10 = 150 箱（正好临界，应允许求解）
        var boundary150Request = new AutoLayoutRequest(1500m, 1000m, 100m, 100m, 0m, "Front");
        var boundaryCandidates = PalletLayoutEngine.Shared.Resolve(boundary150Request, allowFallback: true);
        Assert.NotEmpty(boundaryCandidates);

        // 托盘 1510x1000，纸箱 100x100 -> theoreticalMax = 15.1 * 10 = 151 箱 > 150，熔断为空
        var fused151Request = new AutoLayoutRequest(1510m, 1000m, 100m, 100m, 0m, "Front");
        var fusedCandidates = PalletLayoutEngine.Shared.Resolve(fused151Request, allowFallback: true);
        Assert.Empty(fusedCandidates);
    }

    [Fact]
    public void Pinwheel_strategy_directly_handles_large_and_square_boxes_without_recursion_issue()
    {
        var strategy = new Domec.DPS.Domain.Recipes.Layout.Strategies.PinwheelTopologyStrategy();
        // 750x400 大箱直接调用策略
        var req1 = new AutoLayoutRequest(1400m, 1200m, 750m, 400m, 0m, "Front");
        var patterns1 = strategy.Generate(req1).ToList();
        Assert.NotNull(patterns1);

        // 400x400 正方形箱直接调用策略
        var req2 = new AutoLayoutRequest(1200m, 1200m, 400m, 400m, 0m, "Front");
        var patterns2 = strategy.Generate(req2).ToList();
        Assert.NotNull(patterns2);
    }

    [Fact]
    public void Multi_pallet_standards_1100x1100_and_1200x800_satisfy_capacity_gradient_and_physics()
    {
        // 验证亚洲标准托盘 1100x1100 与欧洲标准托盘 1200x800 的多规格装载率梯度表现与零干涉
        // 1. 1100x1100 托盘，纸箱 350x250
        var req1100 = new AutoLayoutRequest(1100m, 1100m, 350m, 250m, 0m, "Front");
        var cand1100 = PalletLayoutEngine.Shared.Resolve(req1100, allowFallback: true, enforceOutwardLabels: true);
        Assert.NotEmpty(cand1100);
        Assert.All(cand1100, c => Assert.True(LayoutHelper.ValidatePhysics(c.Pattern, req1100)));
        var top1100 = cand1100[0];
        Assert.True(top1100.Pattern.Placements.Count >= 10);
        Assert.True(top1100.Metadata.AreaUtilizationRatio > 0.70m);

        // 2. 1200x800 欧标托盘，纸箱 400x300
        var req1200x800 = new AutoLayoutRequest(1200m, 800m, 400m, 300m, 0m, "Front");
        // 当开启 enforceOutwardLabels 时，近满载梯队 (>= 7 箱) 优先挑选外周朝内缺陷最少的方案 (7 箱，仅 2 箱朝内；优于 8 箱网格的 4 箱朝内)
        var cand1200Outward = PalletLayoutEngine.Shared.Resolve(req1200x800, allowFallback: true, enforceOutwardLabels: true);
        Assert.NotEmpty(cand1200Outward);
        Assert.All(cand1200Outward, c => Assert.True(LayoutHelper.ValidatePhysics(c.Pattern, req1200x800)));
        var top1200Outward = cand1200Outward[0];
        Assert.True(top1200Outward.Pattern.Placements.Count >= 7);
        Assert.True(PalletLayoutEngine.CountInwardPerimeterBoxes(top1200Outward.Pattern, 400m, 300m) <= 2);

        // 当未开启 enforceOutwardLabels 时，首选方案必须是 8 箱 100% 满载方案 (GRID-90)
        var cand1200PureMax = PalletLayoutEngine.Shared.Resolve(req1200x800, allowFallback: true, enforceOutwardLabels: false);
        Assert.NotEmpty(cand1200PureMax);
        var top1200PureMax = cand1200PureMax[0];
        Assert.Equal(8, top1200PureMax.Pattern.Placements.Count);
        Assert.Equal(1.0m, top1200PureMax.Metadata.AreaUtilizationRatio);
    }

    [Fact]
    public void TargetBoxesPerLayer_fallback_policy_behavior()
    {
        // 边界探测与闭环：苛刻目标箱数下 allowFallback 的断言覆盖
        // 1. 在 1200x800 托盘上放 400x300 纸箱，物理候选箱数最多只有 8 箱
        // 请求目标为 10 箱（超出托盘最大物理容量 8 箱）
        var reqExcessive = new AutoLayoutRequest(1200m, 800m, 400m, 300m, 0m, "Front", TargetBoxesPerLayer: 10);

        // 当 allowFallback: false 时，严格契约禁止降级，必须返回空候选集
        var strictEmpty = PalletLayoutEngine.Shared.Resolve(reqExcessive, allowFallback: false);
        Assert.Empty(strictEmpty);

        // 当 allowFallback: true 时，允许保底降级，返回物理可行的最大方案（8 箱），并附带降级诊断文案
        var fallbackAllowed = PalletLayoutEngine.Shared.Resolve(reqExcessive, allowFallback: true);
        Assert.NotEmpty(fallbackAllowed);
        Assert.All(fallbackAllowed, c => Assert.True(LayoutHelper.ValidatePhysics(c.Pattern, reqExcessive)));
        var topFallback = fallbackAllowed[0];
        Assert.Equal(8, topFallback.Pattern.Placements.Count);
        Assert.Contains(topFallback.Metadata.Diagnostics, d => d.Contains("超出托盘物理承载极限，已自动降级"));

        // 2. 请求目标为 8 箱（存在精确 8 箱网格方案）
        var reqExact8 = new AutoLayoutRequest(1200m, 800m, 400m, 300m, 0m, "Front", TargetBoxesPerLayer: 8);
        var exactCandidates = PalletLayoutEngine.Shared.Resolve(reqExact8, allowFallback: false);
        Assert.NotEmpty(exactCandidates);
        Assert.All(exactCandidates, c => Assert.Equal(8, c.Pattern.Placements.Count));
    }
}
