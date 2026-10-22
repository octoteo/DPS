namespace Domec.DPS.Domain.Recipes.Layout.Strategies;

/// <summary>
/// 工业级风车互锁拓扑策略（Pinwheel & Diagonal Interlock）。
/// 包含：
/// 1. 对角错位风车互锁（PINWHEEL-DIAGONAL）：针对长宽比 1.1~2.0 的重载/中载箱，两对角横纵对调互锁；
/// 2. 四方旋转风车（PINWHEEL-4QUADRANT）：四象限顺时针/逆时针咬合风车。
/// </summary>
public sealed class PinwheelTopologyStrategy : ILayoutTopologyStrategy
{
    public string StrategyKey => "PINWHEEL";
    public string DisplayName => "风车互锁";
    public LayoutTopologyFamily Family => LayoutTopologyFamily.PinwheelInterlock;

    public bool IsApplicable(AutoLayoutRequest context) =>
        context.PalletLengthMm > 0 && context.PalletWidthMm > 0 &&
        context.BoxLengthMm > 0 && context.BoxWidthMm > 0;

    public IEnumerable<GeneratedLayoutPattern> Generate(AutoLayoutRequest context)
    {
        // 1. 对角错位互锁 (Diagonal Pinwheel)
        var diag = GenerateDiagonalPinwheel(context);
        if (diag is not null) yield return diag;

        // 2. 四方旋转风车 (Four-Quadrant Pinwheel, 如 5 箱风车)
        var fourQuad = GenerateFourQuadrantPinwheel(context);
        if (fourQuad is not null) yield return fourQuad;
    }

    /// <summary>
    /// 求解对角错位横纵互锁排布。
    /// 数学模型：
    /// 下层：左侧 v 竖 + 右侧 1 横（底部对齐）
    /// 上层：左侧 1 横（顶部对齐） + 右侧 v 竖
    /// 上下两层在 Y 轴完全分界（下层 Y <= L，上层 Y >= L + gap），几何上绝对零干涉零碰撞。
    /// </summary>
    private static GeneratedLayoutPattern? GenerateDiagonalPinwheel(AutoLayoutRequest context, bool isTransposed = false)
    {
        const string key = "PINWHEEL-DIAGONAL";
        var l = context.BoxLengthMm;
        var w = context.BoxWidthMm;
        var gap = context.GapMm;
        var palletL = context.PalletLengthMm;
        var palletW = context.PalletWidthMm;

        // 条件：纵向高度 2L + gap <= palletW
        // 横向长度 L + v * (W + gap) <= palletL
        if (2 * l + gap <= palletW)
        {
            var maxV = (int)Math.Floor((palletL - l) / (w + gap));
            if (maxV >= 1)
            {
                var placements = new List<BoxPlacement>(2 * (maxV + 1));
                var seq = 1;

                // 1. 下层左侧：maxV 竖
                for (var i = 0; i < maxV; i++)
                {
                    placements.Add(new BoxPlacement(
                        LayoutHelper.DeterministicId(key, seq),
                        seq++,
                        w / 2 + i * (w + gap),
                        l / 2,
                        BoxRotation.Deg90,
                        context.LabelFace));
                }

                // 2. 下层右侧：1 横（底部对齐）
                var bottomX = maxV * (w + gap) + l / 2;
                placements.Add(new BoxPlacement(
                    LayoutHelper.DeterministicId(key, seq),
                    seq++,
                    bottomX,
                    w / 2,
                    BoxRotation.Deg0,
                    context.LabelFace));

                // 3. 上层左侧：1 横（顶部对齐）
                var topY = (l + gap) + l - w / 2;
                placements.Add(new BoxPlacement(
                    LayoutHelper.DeterministicId(key, seq),
                    seq++,
                    l / 2,
                    topY,
                    BoxRotation.Deg0,
                    context.LabelFace));

                // 4. 上层右侧：maxV 竖
                var topXStart = l + gap;
                var topVertY = (l + gap) + l / 2;
                for (var i = 0; i < maxV; i++)
                {
                    placements.Add(new BoxPlacement(
                        LayoutHelper.DeterministicId(key, seq),
                        seq++,
                        topXStart + w / 2 + i * (w + gap),
                        topVertY,
                        BoxRotation.Deg90,
                        context.LabelFace));
                }

                var rawPattern = new LayerPattern(key, placements);
                if (LayoutHelper.ValidatePhysics(rawPattern, context))
                {
                    var centered = LayoutHelper.Center(rawPattern, context);
                    var (utilization, offset) = LayoutHelper.CalculateMetrics(centered, context);
                    var (altPattern, ratio, desc) = GenerateMirroredAlternate(centered, context, "对角风车镜像反演互锁");
                    return new GeneratedLayoutPattern(
                        centered,
                        new LayoutCandidateMetadata(
                            key,
                            "对角风车互锁",
                            LayoutTopologyFamily.PinwheelInterlock,
                            utilization,
                            offset,
                            Array.Empty<string>()),
                        altPattern,
                        ratio,
                        desc);
                }
            }
        }

        // 仅在初始非转置状态下允许尝试一次转置形态，严防双向无终止尾递归引发 StackOverflowException
        if (!isTransposed)
        {
            return GenerateTransposedDiagonalPinwheel(context);
        }

        return null;
    }

    private static GeneratedLayoutPattern? GenerateTransposedDiagonalPinwheel(AutoLayoutRequest context)
    {
        const string key = "PINWHEEL-DIAGONAL";
        // 通过对调托盘长宽生成转置风车候选，再通过坐标轴旋转映射 (X <-> Y, Deg0 <-> Deg90)
        var transposedContext = context with { PalletLengthMm = context.PalletWidthMm, PalletWidthMm = context.PalletLengthMm };
        var transposed = GenerateDiagonalPinwheel(transposedContext, isTransposed: true);
        if (transposed is null) return null;

        var rotatedPlacements = transposed.Pattern.Placements.Select(p => p with
        {
            PlacementId = LayoutHelper.DeterministicId(key, p.Sequence),
            XMm = p.YMm,
            YMm = p.XMm,
            Rotation = p.Rotation == BoxRotation.Deg0 ? BoxRotation.Deg90 : BoxRotation.Deg0,
        }).ToArray();

        var pattern = LayoutHelper.Center(new LayerPattern(key, rotatedPlacements), context);
        if (!LayoutHelper.ValidatePhysics(pattern, context)) return null;
        var (utilization, offset) = LayoutHelper.CalculateMetrics(pattern, context);

        var (altPattern, ratio, desc) = GenerateMirroredAlternate(pattern, context, "对角风车镜像反演互锁");
        return new GeneratedLayoutPattern(
            pattern,
            new LayoutCandidateMetadata(
                key,
                "对角风车互锁",
                LayoutTopologyFamily.PinwheelInterlock,
                utilization,
                offset,
                Array.Empty<string>()),
            altPattern,
            ratio,
            desc);
    }

    /// <summary>
    /// 求解四象限旋转风车（如经典 5 箱风车：外围 4 箱环绕 + 中心 1 箱）。
    /// </summary>
    private static GeneratedLayoutPattern? GenerateFourQuadrantPinwheel(AutoLayoutRequest context)
    {
        const string key = "PINWHEEL-4QUADRANT";
        var l = context.BoxLengthMm;
        var w = context.BoxWidthMm;
        var gap = context.GapMm;
        var palletL = context.PalletLengthMm;
        var palletW = context.PalletWidthMm;

        // 验证外围 4 箱环绕的几何空间：
        // 环绕所需长度与宽度均需满足 l + w + gap <= palletL 且 l + w + gap <= palletW
        if (l + w + gap > palletL || l + w + gap > palletW) return null;

        var placements = new List<BoxPlacement>(5);
        var seq = 1;

        // 1. 下侧箱（横放，靠左）
        placements.Add(new BoxPlacement(
            LayoutHelper.DeterministicId(key, seq),
            seq++,
            l / 2,
            w / 2,
            BoxRotation.Deg0,
            context.LabelFace));

        // 2. 右侧箱（竖放，靠下）
        placements.Add(new BoxPlacement(
            LayoutHelper.DeterministicId(key, seq),
            seq++,
            l + gap + w / 2,
            l / 2,
            BoxRotation.Deg90,
            context.LabelFace));

        // 3. 上侧箱（横放，靠右）
        placements.Add(new BoxPlacement(
            LayoutHelper.DeterministicId(key, seq),
            seq++,
            w + gap + l / 2,
            l + gap + w / 2,
            BoxRotation.Deg0,
            context.LabelFace));

        // 4. 左侧箱（竖放，靠上）
        placements.Add(new BoxPlacement(
            LayoutHelper.DeterministicId(key, seq),
            seq++,
            w / 2,
            w + gap + l / 2,
            BoxRotation.Deg90,
            context.LabelFace));

        var rawPattern = new LayerPattern(key, placements);
        if (!LayoutHelper.ValidatePhysics(rawPattern, context)) return null;

        var centered = LayoutHelper.Center(rawPattern, context);
        var (utilization, offset) = LayoutHelper.CalculateMetrics(centered, context);

        var (altPattern, ratio, desc) = GenerateMirroredAlternate(centered, context, "四方风车镜像反演互锁");
        return new GeneratedLayoutPattern(
            centered,
            new LayoutCandidateMetadata(
                key,
                "四方旋转风车",
                LayoutTopologyFamily.PinwheelInterlock,
                utilization,
                offset,
                Array.Empty<string>()),
            altPattern,
            ratio,
            desc);
    }

    private static (LayerPattern? AltPattern, decimal? Ratio, string? Desc) GenerateMirroredAlternate(
        LayerPattern primary,
        AutoLayoutRequest context,
        string description)
    {
        if (context.LayerRuleKind != LayerRuleKind.Alternating) return (null, null, null);

        var altKey = primary.Key + "-ALT";
        var mirroredPlacements = primary.Placements.Select(p => p with
        {
            PlacementId = LayoutHelper.DeterministicId(altKey, p.Sequence),
            XMm = context.PalletLengthMm - p.XMm,
            YMm = p.YMm,
        }).ToArray();

        var altPattern = LayoutHelper.Center(new LayerPattern(altKey, mirroredPlacements), context);
        if (!LayoutHelper.ValidatePhysics(altPattern, context)) return (null, null, null);

        var ratio = RecipeGeometry.CalculateInterlockingRatio(primary.Placements, altPattern.Placements, context.BoxLengthMm, context.BoxWidthMm);
        if (ratio <= 0.0m) return (null, null, null);
        var desc = ratio >= 0.30m ? description : description.Replace("互锁", "弱咬合");
        return (altPattern, ratio, desc);
    }
}
