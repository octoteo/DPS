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

    [Fact]
    public void ASTM_D4169_interlocking_ratio_identifies_100_percent_vertical_seam_as_zero()
    {
        // 规则 1 验收场景：完全重叠正交网格反例，错缝咬合率计算输出严格为 0.0m
        var p1 = new BoxPlacement(Guid.NewGuid(), 1, 300m, 200m, BoxRotation.Deg0, "Front");
        var p2 = new BoxPlacement(Guid.NewGuid(), 2, 700m, 200m, BoxRotation.Deg0, "Front");
        var primary = new[] { p1, p2 };
        var identicalAlternate = new[] { p1 with { PlacementId = Guid.NewGuid() }, p2 with { PlacementId = Guid.NewGuid() } };

        var zeroRatio = RecipeGeometry.CalculateInterlockingRatio(primary, identicalAlternate, 400m, 300m);
        Assert.Equal(0.0m, zeroRatio);

        // 砌砖错位半箱平移测试：单箱重叠面积为 50%，错缝搭接率应为 1.0 - 0.5 = 0.5m (50%)
        var shiftedAlternate = new[]
        {
            new BoxPlacement(Guid.NewGuid(), 1, 500m, 200m, BoxRotation.Deg0, "Front"),
            new BoxPlacement(Guid.NewGuid(), 2, 900m, 200m, BoxRotation.Deg0, "Front"),
        };
        var staggeredRatio = RecipeGeometry.CalculateInterlockingRatio(primary, shiftedAlternate, 400m, 300m);
        Assert.Equal(0.5m, staggeredRatio);
    }

    [Fact]
    public void Alternating_layer_rule_solves_paired_interlocking_patterns_with_valid_ratio()
    {
        // 针对重箱 550x410 在 1400x1200 托盘，以 Alternating 模式求解
        var request = new AutoLayoutRequest(1400m, 1200m, 550m, 410m, 0m, "Right", null, LayerRuleKind.Alternating);
        var candidates = PalletLayoutEngine.Shared.Resolve(request, allowFallback: true, enforceOutwardLabels: true);

        Assert.NotEmpty(candidates);
        var top = candidates[0];

        // 必须成功生成成对互锁图样
        Assert.NotNull(top.AlternatePattern);
        Assert.Equal(top.Pattern.Placements.Count, top.AlternatePattern.Placements.Count);

        // 错缝搭接率必须大于等于 30% 且小于等于 100%
        Assert.NotNull(top.InterlockingRatio);
        Assert.True(top.InterlockingRatio.Value >= 0.30m, $"实际错缝搭接率 {top.InterlockingRatio.Value} 低于 30% 阈值！");
        Assert.True(top.InterlockingRatio.Value <= 1.0m);

        // 互锁描述信息非空
        Assert.False(string.IsNullOrWhiteSpace(top.InterlockingDescription));

        // 主层与交替层几何物理无干涉无越界
        Assert.True(LayoutHelper.ValidatePhysics(top.Pattern, request));
        Assert.True(LayoutHelper.ValidatePhysics(top.AlternatePattern, request));
    }

    [Fact]
    public void Collision_free_sequence_ensures_far_inner_boxes_placed_before_near_outer_boxes()
    {
        // 验证拓扑免干涉放料时序：深角箱位 Sequence 严格小于托盘前沿外侧箱位
        var request = new AutoLayoutRequest(1400m, 1200m, 450m, 320m, 0m, "Front", null, LayerRuleKind.Alternating);
        var candidates = PalletLayoutEngine.Shared.Resolve(request, allowFallback: true, enforceOutwardLabels: false);

        Assert.NotEmpty(candidates);
        var pattern = candidates[0].Pattern;

        // 提取离原点最远（远端深角）的箱位与最近（靠近原点）的箱位
        var placements = pattern.Placements;
        Assert.True(placements.Count >= 4);

        // 验证序列号 1..N 连续无重复
        var sequences = placements.Select(p => p.Sequence).OrderBy(s => s).ToArray();
        Assert.Equal(Enumerable.Range(1, placements.Count).ToArray(), sequences);

        var bounds = placements.Select(p => RecipeGeometry.Bounds(p, request.BoxLengthMm, request.BoxWidthMm)).ToArray();

        for (var i = 0; i < placements.Count; i++)
        {
            for (var j = 0; j < placements.Count; j++)
            {
                if (i == j) continue;
                var a = placements[i];
                var b = placements[j];
                var bA = bounds[i];
                var bB = bounds[j];

                // 规则 1：由远及近 —— A 严格处于 B 的远端深处，A 必须先于 B 放置
                if (bA.Bottom >= bB.Top - 1.0m)
                {
                    Assert.True(a.Sequence < b.Sequence, $"远端箱位 Y={a.YMm} 序号 {a.Sequence} 应小于近端箱位 Y={b.YMm} 序号 {b.Sequence}");
                }

                // 规则 2：由内向外 —— 在同一深度带（Y 投影重叠），A 位于内侧中心，B 位于外围边缘，A 先于 B 放置
                var yOverlaps = bA.Bottom < bB.Top - 1.0m && bA.Top > bB.Bottom + 1.0m;
                if (yOverlaps)
                {
                    var distCenterA = Math.Abs(a.XMm - request.PalletLengthMm / 2);
                    var distCenterB = Math.Abs(b.XMm - request.PalletLengthMm / 2);
                    if (distCenterB - distCenterA > 50.0m)
                    {
                        Assert.True(a.Sequence < b.Sequence, $"中心箱位 (X={a.XMm}) 序号 {a.Sequence} 应小于边缘箱位 (X={b.XMm}) 序号 {b.Sequence}");
                    }
                }
            }
        }
    }

    [Fact]
    public void Alternating_paired_patterns_both_have_outward_labels_optimized()
    {
        // 双层标签朝外尽力优化：主层与交替层均执行外周标签朝外优化
        var request = new AutoLayoutRequest(1400m, 1200m, 450m, 320m, 0m, "Right", null, LayerRuleKind.Alternating);
        var candidates = PalletLayoutEngine.Shared.Resolve(request, allowFallback: true, enforceOutwardLabels: true);

        Assert.NotEmpty(candidates);
        var top = candidates[0];

        Assert.NotNull(top.AlternatePattern);

        var primaryInward = PalletLayoutEngine.CountInwardPerimeterBoxes(top.Pattern, request.BoxLengthMm, request.BoxWidthMm);
        var alternateInward = PalletLayoutEngine.CountInwardPerimeterBoxes(top.AlternatePattern, request.BoxLengthMm, request.BoxWidthMm);

        // 优质方案的主层与交替层内朝外缺陷箱位均应尽可能收敛到 0
        Assert.True(primaryInward <= 1, $"主层未朝外箱数 {primaryInward}");
        Assert.True(alternateInward <= 1, $"交替层未朝外箱数 {alternateInward}");
    }

    [Fact]
    public void Square_box_300x300_in_alternating_mode_must_not_produce_zero_interlocking_ratio_or_identical_pattern()
    {
        // 对抗性测试：正方形纸箱（300x300），托盘 1400x1200，在交替层模式下求解
        var request = new AutoLayoutRequest(1400m, 1200m, 300m, 300m, 0m, "Front", null, LayerRuleKind.Alternating);
        var candidates = PalletLayoutEngine.Shared.Resolve(request, allowFallback: true, enforceOutwardLabels: false);

        Assert.NotEmpty(candidates);
        var top = candidates[0];
        Assert.NotNull(top.AlternatePattern);
        Assert.NotNull(top.InterlockingRatio);

        var details = string.Join("; ", candidates.Select(c => $"{c.Metadata.StrategyKey}({c.Pattern.Placements.Count}箱, ratio={c.InterlockingRatio}, desc={c.InterlockingDescription})"));
        Assert.True(top.InterlockingRatio.Value > 0.0m, $"正方形纸箱在 1400x1200 下交替层与主层 100% 重叠，错缝咬合率归零！所有候选: {details}");
    }

    [Fact]
    public void Single_box_on_small_pallet_in_alternating_mode_behaves_safely()
    {
        // 极端场景：托盘 500x500，纸箱 400x400（只能放 1 箱）
        var request = new AutoLayoutRequest(500m, 500m, 400m, 400m, 0m, "Front", null, LayerRuleKind.Alternating);
        var candidates = PalletLayoutEngine.Shared.Resolve(request, allowFallback: true, enforceOutwardLabels: false);

        Assert.NotEmpty(candidates);
        var top = candidates[0];
        Assert.Single(top.Pattern.Placements);
        // 单箱虽有微量平移，但因单箱无法形成多柱刚性网格，搭接率未达 30% 工业合格门限，描述应为弱咬合而非互锁
        Assert.True(top.InterlockingRatio.HasValue && top.InterlockingRatio.Value < 0.30m);
        Assert.False(top.InterlockingDescription?.Contains("互锁") == true, $"单箱未达互锁门限，不应宣传为互锁: {top.InterlockingDescription}");
    }

    [Fact]
    public void Square_box_exact_fit_1200x1200_honestly_reports_chimney_seam_without_false_interlock()
    {
        // 托盘 1200x1200，纸箱 300x300（slack=0 完全密铺，物理上 16 箱无法错位）
        var request = new AutoLayoutRequest(1200m, 1200m, 300m, 300m, 0m, "Front", null, LayerRuleKind.Alternating);
        var candidates = PalletLayoutEngine.Shared.Resolve(request, allowFallback: true, enforceOutwardLabels: false);

        Assert.NotEmpty(candidates);
        var top = candidates[0];

        // 验证系统如实报告 0.0m，且描述严格为直立通缝，绝不出现虚假“互锁”宣传
        Assert.NotNull(top.AlternatePattern);
        Assert.NotNull(top.InterlockingRatio);
        Assert.Equal(0.0m, top.InterlockingRatio.Value);
        Assert.Equal("直立柱通缝（无错缝咬合）", top.InterlockingDescription);
    }

    [Fact]
    public void Standard_300x200_on_1200x1000_in_alternating_mode_must_not_produce_zero_interlocking_ratio()
    {
        // 标准 1200x1000 托盘，300x200 纸箱，交替层模式
        var request = new AutoLayoutRequest(1200m, 1000m, 300m, 200m, 0m, "Front", null, LayerRuleKind.Alternating);
        var candidates = PalletLayoutEngine.Shared.Resolve(request, allowFallback: true, enforceOutwardLabels: false);

        Assert.NotEmpty(candidates);
        var top = candidates[0];

        Assert.NotNull(top.AlternatePattern);
        Assert.NotNull(top.InterlockingRatio);
        Assert.True(top.InterlockingRatio.Value >= 0.30m, $"300x200 在 1200x1000 下错缝咬合率只有 {top.InterlockingRatio.Value}！描述: {top.InterlockingDescription}，策略: {top.Metadata.StrategyKey}");
    }

    [Theory]
    [InlineData(1200, 1000, 1000, 150)] // 长宽比 6.67:1
    [InlineData(1200, 1000, 600, 100)]   // 长宽比 6:1
    [InlineData(1400, 1200, 1000, 100)]  // 长宽比 10:1
    public void Slender_boxes_with_aspect_ratio_exceeding_5_converge_safely_without_collision_or_cycles(
        decimal palletL, decimal palletW, decimal boxL, decimal boxW)
    {
        var request = new AutoLayoutRequest(palletL, palletW, boxL, boxW, 0m, "Front", null, LayerRuleKind.Alternating);
        var candidates = PalletLayoutEngine.Shared.Resolve(request, allowFallback: true, enforceOutwardLabels: true);

        Assert.NotEmpty(candidates);
        foreach (var c in candidates)
        {
            Assert.True(LayoutHelper.ValidatePhysics(c.Pattern, request), $"细长箱方案 {c.Metadata.StrategyKey} 主层发生物理干涉或越界！");
            if (c.AlternatePattern is not null)
            {
                Assert.True(LayoutHelper.ValidatePhysics(c.AlternatePattern, request), $"细长箱方案 {c.Metadata.StrategyKey} 交替层发生物理干涉或越界！");
                Assert.Equal(c.Pattern.Placements.Count, c.AlternatePattern.Placements.Count);
            }

            // 验证时序单调递增无死循环
            for (var i = 0; i < c.Pattern.Placements.Count; i++)
            {
                Assert.Equal(i + 1, c.Pattern.Placements[i].Sequence);
            }
        }
    }

    [Fact]
    public void Near_square_box_with_tight_slack_under_15mm_utilizes_available_axis_and_reports_weak_interlocking()
    {
        // 场景 1：X 轴零余量 (4*300=1200)，Y 轴仅 5mm 余量 (4*295=1180, 托盘 1185)
        var req1 = new AutoLayoutRequest(1200m, 1185m, 300m, 295m, 0m, "Front", null, LayerRuleKind.Alternating);
        var cand1 = PalletLayoutEngine.Shared.Resolve(req1, allowFallback: true, enforceOutwardLabels: false);
        Assert.NotEmpty(cand1);
        var top1 = cand1[0];
        Assert.NotNull(top1.AlternatePattern);
        Assert.NotNull(top1.InterlockingRatio);
        // 双轴求解器成功利用 Y 轴 5mm 余量平移，产出 > 0% 弱咬合，绝不误判为 0.0% 直立通缝
        Assert.True(top1.InterlockingRatio.Value > 0.0m && top1.InterlockingRatio.Value < 0.30m,
            $"期望利用 5mm 余量产出弱咬合，实际比率: {top1.InterlockingRatio.Value}");
        Assert.Contains("弱咬合", top1.InterlockingDescription);

        // 场景 2：双轴均有 < 15mm 的紧凑余量 (托盘 1210x1190, 纸箱 300x295 -> slackX=10mm, slackY=10mm)
        var req2 = new AutoLayoutRequest(1210m, 1190m, 300m, 295m, 0m, "Front", null, LayerRuleKind.Alternating);
        var cand2 = PalletLayoutEngine.Shared.Resolve(req2, allowFallback: true, enforceOutwardLabels: false);
        Assert.NotEmpty(cand2);
        var top2 = cand2[0];
        Assert.NotNull(top2.AlternatePattern);
        Assert.NotNull(top2.InterlockingRatio);
        Assert.True(top2.InterlockingRatio.Value > 0.0m && top2.InterlockingRatio.Value < 0.30m,
            $"期望利用双轴紧凑余量产出弱咬合，实际比率: {top2.InterlockingRatio.Value}");
        Assert.Contains("弱咬合", top2.InterlockingDescription);
    }

    [Fact]
    public void Oversized_single_box_per_layer_under_alternating_rule_gracefully_degrades_to_vertical_through_seam()
    {
        // 场景 1：超大纸箱 1100x900 在 1200x1000 托盘，单层物理容量仅 1 箱
        var req1 = new AutoLayoutRequest(1200m, 1000m, 1100m, 900m, 0m, "Front", null, LayerRuleKind.Alternating);
        var cand1 = PalletLayoutEngine.Shared.Resolve(req1, allowFallback: true, enforceOutwardLabels: false);
        Assert.NotEmpty(cand1);
        foreach (var c in cand1)
        {
            Assert.Single(c.Pattern.Placements);
            Assert.NotNull(c.AlternatePattern);
            Assert.Single(c.AlternatePattern.Placements);
            Assert.Equal(0.0m, c.InterlockingRatio);
            Assert.Equal("直立柱通缝（无错缝咬合）", c.InterlockingDescription);
            Assert.True(LayoutHelper.ValidatePhysics(c.Pattern, req1));
            Assert.True(LayoutHelper.ValidatePhysics(c.AlternatePattern, req1));
        }

        // 场景 2：纸箱尺寸与托盘完全相等 (1200x1000)，零余量单箱极限
        var req2 = new AutoLayoutRequest(1200m, 1000m, 1200m, 1000m, 0m, "Front", null, LayerRuleKind.Alternating);
        var cand2 = PalletLayoutEngine.Shared.Resolve(req2, allowFallback: true, enforceOutwardLabels: false);
        Assert.NotEmpty(cand2);
        var top2 = cand2[0];
        Assert.Single(top2.Pattern.Placements);
        Assert.NotNull(top2.AlternatePattern);
        Assert.Equal(0.0m, top2.InterlockingRatio);
        Assert.Equal("直立柱通缝（无错缝咬合）", top2.InterlockingDescription);

        // 场景 3：常规小箱 (400x300)，但用户显式指定 TargetBoxesPerLayer = 1
        var req3 = new AutoLayoutRequest(1200m, 1000m, 400m, 300m, 0m, "Front", 1, LayerRuleKind.Alternating);
        var cand3 = PalletLayoutEngine.Shared.Resolve(req3, allowFallback: true, enforceOutwardLabels: false);
        Assert.NotEmpty(cand3);
        var top3 = cand3[0];
        Assert.Single(top3.Pattern.Placements);
        Assert.NotNull(top3.AlternatePattern);
        Assert.Single(top3.AlternatePattern.Placements);
        Assert.Equal(0.0m, top3.InterlockingRatio);
        Assert.Equal("直立柱通缝（无错缝咬合）", top3.InterlockingDescription);
    }

    [Fact]
    public void Sim_pkg_001_450x320_alternating_enforce_outward_prioritizes_high_stability_and_zero_inward()
    {
        // 物料 SIM-PKG-001 (450x320x260)，贴标面 Front，托盘 1400x1200，交替层排布规则
        var request = new AutoLayoutRequest(1400m, 1200m, 450m, 320m, 0m, "Front", null, LayerRuleKind.Alternating);
        var candidates = PalletLayoutEngine.Shared.Resolve(request, allowFallback: true, enforceOutwardLabels: true);

        Assert.NotEmpty(candidates);
        var top = candidates[0];

        // 核心一等公民验证 1：首选方案必须具备层间有效错缝咬合 (搭接率 > 20%，杜绝直立通缝)
        Assert.NotNull(top.AlternatePattern);
        Assert.NotNull(top.InterlockingRatio);
        Assert.True(top.InterlockingRatio.Value > 0.20m, $"错缝搭接率过低: {top.InterlockingRatio.Value}，策略: {top.Metadata.StrategyKey}");

        // 核心一等公民验证 2：当开启 enforceOutwardLabels 时，首选方案的双层外周未朝外箱数必须严格为 0 (100% 全朝外)
        var primaryInward = PalletLayoutEngine.CountInwardPerimeterBoxes(top.Pattern, request.BoxLengthMm, request.BoxWidthMm);
        var altInward = PalletLayoutEngine.CountInwardPerimeterBoxes(top.AlternatePattern, request.BoxLengthMm, request.BoxWidthMm);
        Assert.Equal(0, primaryInward);
        Assert.Equal(0, altInward);

        // 核心容积验证 3：10 箱高满载 (85.7% 面积利用率)
        Assert.Equal(10, top.Pattern.Placements.Count);
        Assert.Equal(10, top.AlternatePattern.Placements.Count);

        // 验证物理无干涉
        Assert.True(LayoutHelper.ValidatePhysics(top.Pattern, request));
        Assert.True(LayoutHelper.ValidatePhysics(top.AlternatePattern, request));
    }
}
