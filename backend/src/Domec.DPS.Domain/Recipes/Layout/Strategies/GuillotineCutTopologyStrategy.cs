namespace Domec.DPS.Domain.Recipes.Layout.Strategies;

/// <summary>
/// 二分正交切分拓扑策略（Guillotine Cut，横向或纵向割线，两区正交混排）。
/// </summary>
public sealed class GuillotineCutTopologyStrategy : ILayoutTopologyStrategy
{
    public string StrategyKey => "GUILLOTINE-CUT";
    public string DisplayName => "二分正交切分";
    public LayoutTopologyFamily Family => LayoutTopologyFamily.GuillotineCut;

    public bool IsApplicable(AutoLayoutRequest context) =>
        context.PalletLengthMm > 0 && context.PalletWidthMm > 0 &&
        context.BoxLengthMm > 0 && context.BoxWidthMm > 0;

    public IEnumerable<GeneratedLayoutPattern> Generate(AutoLayoutRequest context)
    {
        var rowsPattern = GenerateOrthogonalRows(context);
        if (rowsPattern is not null) yield return rowsPattern;

        var colsPattern = GenerateOrthogonalColumns(context);
        if (colsPattern is not null) yield return colsPattern;
    }

    private static GeneratedLayoutPattern? GenerateOrthogonalRows(AutoLayoutRequest context)
    {
        const string key = "ORTHO-ROWS-0-90";
        var primaryRows = LayoutHelper.Count(context.PalletWidthMm, context.BoxWidthMm, context.GapMm);
        List<BoxPlacement> best = [];
        var bestSplit = 0;
        decimal bestRotatedStartY = 0m;

        for (var split = 1; split <= primaryRows; split++)
        {
            var placements = new List<BoxPlacement>();
            AddRegion(
                placements,
                key,
                0,
                0,
                context.PalletLengthMm,
                split * context.BoxWidthMm + (split - 1) * context.GapMm,
                context.BoxLengthMm,
                context.BoxWidthMm,
                context.GapMm,
                BoxRotation.Deg0,
                context.LabelFace);

            var rotatedStartY = split * (context.BoxWidthMm + context.GapMm);
            AddRegion(
                placements,
                key,
                0,
                rotatedStartY,
                context.PalletLengthMm,
                context.PalletWidthMm - rotatedStartY,
                context.BoxWidthMm,
                context.BoxLengthMm,
                context.GapMm,
                BoxRotation.Deg90,
                context.LabelFace);

            if (placements.Any(item => item.Rotation == BoxRotation.Deg0) &&
                placements.Any(item => item.Rotation == BoxRotation.Deg90) &&
                placements.Count > best.Count)
            {
                best = placements;
                bestSplit = split;
                bestRotatedStartY = rotatedStartY;
            }
        }

        if (best.Count == 0) return null;

        var centered = LayoutHelper.Center(new LayerPattern(key, best), context);
        var (utilization, offset) = LayoutHelper.CalculateMetrics(centered, context);

        LayerPattern? altPattern = null;
        decimal? interlockingRatio = null;
        string? interlockingDesc = null;

        if (context.LayerRuleKind == LayerRuleKind.Alternating && bestSplit > 0)
        {
            var altPlacements = new List<BoxPlacement>();
            var rotatedHeight = context.PalletWidthMm - bestRotatedStartY;
            // 底部放置 Deg90 区域
            AddRegion(
                altPlacements,
                key + "-ALT",
                0,
                0,
                context.PalletLengthMm,
                rotatedHeight,
                context.BoxWidthMm,
                context.BoxLengthMm,
                context.GapMm,
                BoxRotation.Deg90,
                context.LabelFace);

            var topStartY = rotatedHeight + context.GapMm;
            // 顶部放置 Deg0 区域
            AddRegion(
                altPlacements,
                key + "-ALT",
                0,
                topStartY,
                context.PalletLengthMm,
                context.PalletWidthMm - topStartY,
                context.BoxLengthMm,
                context.BoxWidthMm,
                context.GapMm,
                BoxRotation.Deg0,
                context.LabelFace);

            if (altPlacements.Count == best.Count)
            {
                var centeredAlt = LayoutHelper.Center(new LayerPattern(key + "-ALT", altPlacements), context);
                if (LayoutHelper.ValidatePhysics(centeredAlt, context))
                {
                    var ratio = RecipeGeometry.CalculateInterlockingRatio(centered.Placements, centeredAlt.Placements, context.BoxLengthMm, context.BoxWidthMm);
                    if (ratio > 0.0m)
                    {
                        altPattern = centeredAlt;
                        interlockingRatio = ratio;
                        interlockingDesc = ratio >= 0.30m ? "横向二分对偶置换互锁" : "横向二分置换弱咬合";
                    }
                }
            }
        }

        return new GeneratedLayoutPattern(
            centered,
            new LayoutCandidateMetadata(
                key,
                "横向二分正交",
                LayoutTopologyFamily.GuillotineCut,
                utilization,
                offset,
                Array.Empty<string>()),
            altPattern,
            interlockingRatio,
            interlockingDesc);
    }

    private static GeneratedLayoutPattern? GenerateOrthogonalColumns(AutoLayoutRequest context)
    {
        const string key = "ORTHO-COLUMNS-0-90";
        var primaryColumns = LayoutHelper.Count(context.PalletLengthMm, context.BoxLengthMm, context.GapMm);
        List<BoxPlacement> best = [];
        var bestSplit = 0;
        decimal bestRotatedStartX = 0m;

        for (var split = 1; split <= primaryColumns; split++)
        {
            var placements = new List<BoxPlacement>();
            AddRegion(
                placements,
                key,
                0,
                0,
                split * context.BoxLengthMm + (split - 1) * context.GapMm,
                context.PalletWidthMm,
                context.BoxLengthMm,
                context.BoxWidthMm,
                context.GapMm,
                BoxRotation.Deg0,
                context.LabelFace);

            var rotatedStartX = split * (context.BoxLengthMm + context.GapMm);
            AddRegion(
                placements,
                key,
                rotatedStartX,
                0,
                context.PalletLengthMm - rotatedStartX,
                context.PalletWidthMm,
                context.BoxWidthMm,
                context.BoxLengthMm,
                context.GapMm,
                BoxRotation.Deg90,
                context.LabelFace);

            if (placements.Any(item => item.Rotation == BoxRotation.Deg0) &&
                placements.Any(item => item.Rotation == BoxRotation.Deg90) &&
                placements.Count > best.Count)
            {
                best = placements;
                bestSplit = split;
                bestRotatedStartX = rotatedStartX;
            }
        }

        if (best.Count == 0) return null;

        var centered = LayoutHelper.Center(new LayerPattern(key, best), context);
        var (utilization, offset) = LayoutHelper.CalculateMetrics(centered, context);

        LayerPattern? altPattern = null;
        decimal? interlockingRatio = null;
        string? interlockingDesc = null;

        if (context.LayerRuleKind == LayerRuleKind.Alternating && bestSplit > 0)
        {
            var altPlacements = new List<BoxPlacement>();
            var rotatedWidth = context.PalletLengthMm - bestRotatedStartX;
            // 左侧放置 Deg90 区域
            AddRegion(
                altPlacements,
                key + "-ALT",
                0,
                0,
                rotatedWidth,
                context.PalletWidthMm,
                context.BoxWidthMm,
                context.BoxLengthMm,
                context.GapMm,
                BoxRotation.Deg90,
                context.LabelFace);

            var rightStartX = rotatedWidth + context.GapMm;
            // 右侧放置 Deg0 区域
            AddRegion(
                altPlacements,
                key + "-ALT",
                rightStartX,
                0,
                context.PalletLengthMm - rightStartX,
                context.PalletWidthMm,
                context.BoxLengthMm,
                context.BoxWidthMm,
                context.GapMm,
                BoxRotation.Deg0,
                context.LabelFace);

            if (altPlacements.Count == best.Count)
            {
                var centeredAlt = LayoutHelper.Center(new LayerPattern(key + "-ALT", altPlacements), context);
                if (LayoutHelper.ValidatePhysics(centeredAlt, context))
                {
                    var ratio = RecipeGeometry.CalculateInterlockingRatio(centered.Placements, centeredAlt.Placements, context.BoxLengthMm, context.BoxWidthMm);
                    if (ratio > 0.0m)
                    {
                        altPattern = centeredAlt;
                        interlockingRatio = ratio;
                        interlockingDesc = ratio >= 0.30m ? "纵向二分对偶置换互锁" : "纵向二分置换弱咬合";
                    }
                }
            }
        }

        return new GeneratedLayoutPattern(
            centered,
            new LayoutCandidateMetadata(
                key,
                "纵向二分正交",
                LayoutTopologyFamily.GuillotineCut,
                utilization,
                offset,
                Array.Empty<string>()),
            altPattern,
            interlockingRatio,
            interlockingDesc);
    }

    private static void AddRegion(
        List<BoxPlacement> placements,
        string key,
        decimal originX,
        decimal originY,
        decimal regionLength,
        decimal regionWidth,
        decimal footprintLength,
        decimal footprintWidth,
        decimal gap,
        BoxRotation rotation,
        string labelFace)
    {
        var columns = LayoutHelper.Count(regionLength, footprintLength, gap);
        var rows = LayoutHelper.Count(regionWidth, footprintWidth, gap);
        for (var row = 0; row < rows; row++)
        {
            for (var column = 0; column < columns; column++)
            {
                var sequence = placements.Count + 1;
                placements.Add(new BoxPlacement(
                    LayoutHelper.DeterministicId(key, sequence),
                    sequence,
                    originX + footprintLength / 2 + column * (footprintLength + gap),
                    originY + footprintWidth / 2 + row * (footprintWidth + gap),
                    rotation,
                    labelFace));
            }
        }
    }
}
