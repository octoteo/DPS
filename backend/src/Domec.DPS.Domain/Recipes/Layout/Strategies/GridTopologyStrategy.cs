namespace Domec.DPS.Domain.Recipes.Layout.Strategies;

/// <summary>
/// 全向正交网格拓扑策略（全横或全竖排布）。
/// </summary>
public sealed class GridTopologyStrategy : ILayoutTopologyStrategy
{
    public string StrategyKey => "GRID";
    public string DisplayName => "标准正交矩阵";
    public LayoutTopologyFamily Family => LayoutTopologyFamily.OrthogonalGrid;

    public bool IsApplicable(AutoLayoutRequest context) =>
        context.PalletLengthMm > 0 && context.PalletWidthMm > 0 &&
        context.BoxLengthMm > 0 && context.BoxWidthMm > 0;

    public IEnumerable<GeneratedLayoutPattern> Generate(AutoLayoutRequest context)
    {
        // 1. 横向矩阵 GRID-0 (Rotation: Deg0, 长边沿托盘长度方向)
        var grid0 = GenerateGrid("GRID-0", "标准横向矩阵", context.BoxLengthMm, context.BoxWidthMm, BoxRotation.Deg0, context);

        // 2. 纵向矩阵 GRID-90 (Rotation: Deg90, 短边沿托盘长度方向)
        var grid90 = GenerateGrid("GRID-90", "标准纵向矩阵", context.BoxWidthMm, context.BoxLengthMm, BoxRotation.Deg90, context);

        if (context.LayerRuleKind == LayerRuleKind.Alternating)
        {
            if (grid0 is not null)
            {
                grid0 = ResolveAlternateForGrid("GRID-0", grid0, grid90, context.BoxLengthMm, context.BoxWidthMm, BoxRotation.Deg0, context);
            }

            if (grid90 is not null)
            {
                grid90 = ResolveAlternateForGrid("GRID-90", grid90, grid0, context.BoxWidthMm, context.BoxLengthMm, BoxRotation.Deg90, context);
            }
        }

        if (grid0 is not null) yield return grid0;
        if (grid90 is not null) yield return grid90;
    }

    private static GeneratedLayoutPattern ResolveAlternateForGrid(
        string key,
        GeneratedLayoutPattern primary,
        GeneratedLayoutPattern? peer,
        decimal footprintLength,
        decimal footprintWidth,
        BoxRotation rotation,
        AutoLayoutRequest context)
    {
        // 单箱物理极限：单层仅能放置 1 箱时，物理上无纵横缝隙可供搭接，优雅降级为直立柱通缝
        if (primary.Pattern.Placements.Count <= 1)
        {
            return primary with
            {
                AlternatePattern = primary.Pattern,
                InterlockingRatio = 0.0m,
                InterlockingDescription = "直立柱通缝（无错缝咬合）",
            };
        }

        LayerPattern? bestAlt = null;
        decimal bestRatio = -1m;
        string bestDesc = "直立柱通缝（无错缝咬合）";

        // 算子 1: 正交 90° 旋转对偶 (Orthogonal 90° Swap)
        // 仅当非正方形纸箱（尺寸不同）且箱数相同时评估
        if (peer is not null && peer.Pattern.Placements.Count == primary.Pattern.Placements.Count &&
            context.BoxLengthMm != context.BoxWidthMm)
        {
            var ratioPeer = RecipeGeometry.CalculateInterlockingRatio(
                primary.Pattern.Placements,
                peer.Pattern.Placements,
                context.BoxLengthMm,
                context.BoxWidthMm);

            if (ratioPeer > bestRatio)
            {
                bestRatio = ratioPeer;
                bestAlt = peer.Pattern;
                bestDesc = ratioPeer >= 0.30m ? "正交90°旋转对偶互锁" : (ratioPeer > 0m ? "正交对偶弱咬合" : "直立柱通缝（无错缝咬合）");
            }
        }

        // 算子 4: 砌砖错位平移 (Brick Staggering)
        var gap = context.GapMm;
        var cols = (int)Math.Floor((context.PalletLengthMm + gap) / (footprintLength + gap));
        var rows = (int)Math.Floor((context.PalletWidthMm + gap) / (footprintWidth + gap));
        var altStagger = GenerateBrickStagger(key, primary.Pattern.Placements, footprintLength, footprintWidth, rotation, context, cols, rows);
        if (altStagger is not null)
        {
            var ratioStagger = RecipeGeometry.CalculateInterlockingRatio(
                primary.Pattern.Placements,
                altStagger.Placements,
                context.BoxLengthMm,
                context.BoxWidthMm);

            // 若平移搭接率更优，或者旋转对偶搭接率不足 30% 且平移能提供有效搭接
            if (ratioStagger > bestRatio)
            {
                bestRatio = ratioStagger;
                bestAlt = altStagger;
                bestDesc = ratioStagger >= 0.30m ? "砌砖错位平移互锁" : (ratioStagger > 0m ? "砌砖平移弱咬合" : "直立柱通缝（无错缝咬合）");
            }
        }

        if (bestAlt is null)
        {
            bestAlt = primary.Pattern;
            bestRatio = 0.0m;
            bestDesc = "直立柱通缝（无错缝咬合）";
        }

        return primary with
        {
            AlternatePattern = bestAlt,
            InterlockingRatio = Math.Max(0m, bestRatio),
            InterlockingDescription = bestDesc,
        };
    }

    private static LayerPattern? GenerateBrickStagger(
        string key,
        IReadOnlyList<BoxPlacement> primaryPlacements,
        decimal footprintLength,
        decimal footprintWidth,
        BoxRotation rotation,
        AutoLayoutRequest context,
        int columns,
        int rows)
    {
        if (columns <= 0 || rows <= 0 || columns * rows <= 1) return null;
        var gap = context.GapMm;
        var usedL = columns * footprintLength + (columns - 1) * gap;
        var slackX = Math.Max(0m, context.PalletLengthMm - usedL);
        var usedW = rows * footprintWidth + (rows - 1) * gap;
        var slackY = Math.Max(0m, context.PalletWidthMm - usedW);

        // 如果在 X 和 Y 两个方向上都没有可移动的余量（小于 1mm），物理上无法在同等箱数下错位
        if (slackX < 1.0m && slackY < 1.0m) return null;

        var altKey = key + "-ALT";
        LayerPattern? bestPattern = null;
        decimal bestRatio = -1m;

        // 候选 1：X 轴奇偶行交替平移（标准砌砖错位）
        if (slackX >= 1.0m)
        {
            var placementsX = new List<BoxPlacement>(rows * columns);
            var sequence = 1;
            for (var row = 0; row < rows; row++)
            {
                var rowStartX = (rows > 1 ? (row % 2 == 1 ? slackX : 0m) : slackX);
                var rowStartY = slackY / 2;

                for (var column = 0; column < columns; column++)
                {
                    placementsX.Add(new BoxPlacement(
                        LayoutHelper.DeterministicId(altKey, sequence),
                        sequence++,
                        rowStartX + footprintLength / 2 + column * (footprintLength + gap),
                        rowStartY + footprintWidth / 2 + row * (footprintWidth + gap),
                        rotation,
                        context.LabelFace));
                }
            }
            var patX = new LayerPattern(altKey, placementsX);
            if (LayoutHelper.ValidatePhysics(patX, context))
            {
                var ratioX = RecipeGeometry.CalculateInterlockingRatio(
                    primaryPlacements,
                    patX.Placements,
                    context.BoxLengthMm,
                    context.BoxWidthMm);
                if (ratioX > bestRatio)
                {
                    bestRatio = ratioX;
                    bestPattern = patX;
                }
            }
        }

        // 候选 2：Y 轴奇偶列错位平移
        if (slackY >= 1.0m)
        {
            var placementsY = new List<BoxPlacement>(rows * columns);
            var sequence = 1;
            for (var row = 0; row < rows; row++)
            {
                var rowStartX = slackX / 2;

                for (var column = 0; column < columns; column++)
                {
                    var colStartY = (columns > 1 ? (column % 2 == 1 ? slackY : 0m) : slackY);
                    placementsY.Add(new BoxPlacement(
                        LayoutHelper.DeterministicId(altKey, sequence),
                        sequence++,
                        rowStartX + footprintLength / 2 + column * (footprintLength + gap),
                        colStartY + footprintWidth / 2 + row * (footprintWidth + gap),
                        rotation,
                        context.LabelFace));
                }
            }
            var patY = new LayerPattern(altKey, placementsY);
            if (LayoutHelper.ValidatePhysics(patY, context))
            {
                var ratioY = RecipeGeometry.CalculateInterlockingRatio(
                    primaryPlacements,
                    patY.Placements,
                    context.BoxLengthMm,
                    context.BoxWidthMm);
                if (ratioY > bestRatio)
                {
                    bestRatio = ratioY;
                    bestPattern = patY;
                }
            }
        }

        return bestPattern;
    }

    private static GeneratedLayoutPattern? GenerateGrid(
        string key,
        string displayName,
        decimal footprintLength,
        decimal footprintWidth,
        BoxRotation rotation,
        AutoLayoutRequest context)
    {
        var gap = context.GapMm;
        var columns = (int)Math.Floor((context.PalletLengthMm + gap) / (footprintLength + gap));
        var rows = (int)Math.Floor((context.PalletWidthMm + gap) / (footprintWidth + gap));
        if (columns <= 0 || rows <= 0) return null;

        var placements = new List<BoxPlacement>(rows * columns);
        var sequence = 1;
        for (var row = 0; row < rows; row++)
        {
            for (var column = 0; column < columns; column++)
            {
                placements.Add(new BoxPlacement(
                    LayoutHelper.DeterministicId(key, sequence),
                    sequence,
                    footprintLength / 2 + column * (footprintLength + gap),
                    footprintWidth / 2 + row * (footprintWidth + gap),
                    rotation,
                    context.LabelFace));
                sequence++;
            }
        }

        var centered = LayoutHelper.Center(new LayerPattern(key, placements), context);
        var (utilization, offset) = LayoutHelper.CalculateMetrics(centered, context);

        return new GeneratedLayoutPattern(
            centered,
            new LayoutCandidateMetadata(
                key,
                displayName,
                LayoutTopologyFamily.OrthogonalGrid,
                utilization,
                offset,
                Array.Empty<string>()));
    }
}
