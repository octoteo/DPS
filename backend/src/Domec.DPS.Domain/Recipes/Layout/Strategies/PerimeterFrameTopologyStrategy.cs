namespace Domec.DPS.Domain.Recipes.Layout.Strategies;

/// <summary>
/// 工字型与外周边框环绕拓扑策略（Perimeter Frame）。
/// </summary>
public sealed class PerimeterFrameTopologyStrategy : ILayoutTopologyStrategy
{
    public string StrategyKey => "PERIMETER";
    public string DisplayName => "外周环绕切分";
    public LayoutTopologyFamily Family => LayoutTopologyFamily.PerimeterFrame;

    public bool IsApplicable(AutoLayoutRequest context) =>
        context.PalletLengthMm > 0 && context.PalletWidthMm > 0 &&
        context.BoxLengthMm > 0 && context.BoxWidthMm > 0;

    public IEnumerable<GeneratedLayoutPattern> Generate(AutoLayoutRequest context)
    {
        var rowsPattern = GeneratePerimeterRows(context);
        var colsPattern = GeneratePerimeterColumns(context);

        if (context.LayerRuleKind == LayerRuleKind.Alternating)
        {
            var canPairDual = rowsPattern is not null && colsPattern is not null &&
                              rowsPattern.Pattern.Placements.Count == colsPattern.Pattern.Placements.Count;

            decimal ratioRows = 0m, ratioCols = 0m;
            if (canPairDual)
            {
                ratioRows = RecipeGeometry.CalculateInterlockingRatio(rowsPattern!.Pattern.Placements, colsPattern!.Pattern.Placements, context.BoxLengthMm, context.BoxWidthMm);
                ratioCols = RecipeGeometry.CalculateInterlockingRatio(colsPattern!.Pattern.Placements, rowsPattern!.Pattern.Placements, context.BoxLengthMm, context.BoxWidthMm);
            }

            if (canPairDual && ratioRows > 0m && ratioCols > 0m)
            {
                rowsPattern = rowsPattern! with
                {
                    AlternatePattern = colsPattern!.Pattern,
                    InterlockingRatio = ratioRows,
                    InterlockingDescription = ratioRows >= 0.30m ? "外周环绕对偶互锁" : "外周环绕对偶弱咬合",
                };

                colsPattern = colsPattern! with
                {
                    AlternatePattern = rowsPattern!.Pattern,
                    InterlockingRatio = ratioCols,
                    InterlockingDescription = ratioCols >= 0.30m ? "外周环绕对偶互锁" : "外周环绕对偶弱咬合",
                };
            }
            else
            {
                if (rowsPattern is not null)
                {
                    var alt = GenerateMirroredAlternate(rowsPattern.Pattern, context, "工字环绕镜像互锁");
                    if (alt.AltPattern is not null)
                    {
                        rowsPattern = rowsPattern with
                        {
                            AlternatePattern = alt.AltPattern,
                            InterlockingRatio = alt.Ratio,
                            InterlockingDescription = alt.Desc,
                        };
                    }
                }

                if (colsPattern is not null)
                {
                    var alt = GenerateMirroredAlternate(colsPattern.Pattern, context, "双侧环绕镜像互锁");
                    if (alt.AltPattern is not null)
                    {
                        colsPattern = colsPattern with
                        {
                            AlternatePattern = alt.AltPattern,
                            InterlockingRatio = alt.Ratio,
                            InterlockingDescription = alt.Desc,
                        };
                    }
                }
            }
        }

        if (rowsPattern is not null) yield return rowsPattern;
        if (colsPattern is not null) yield return colsPattern;
    }

    private static (LayerPattern? AltPattern, decimal? Ratio, string? Desc) GenerateMirroredAlternate(
        LayerPattern primary,
        AutoLayoutRequest context,
        string description)
    {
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

    private static GeneratedLayoutPattern? GeneratePerimeterRows(AutoLayoutRequest context)
    {
        const string key = "PERIMETER-ROWS";
        var boxes = new List<BoxPlacement>();
        var rowWidth = LayoutHelper.Count(context.PalletLengthMm, context.BoxWidthMm, context.GapMm) * (context.BoxWidthMm + context.GapMm) - context.GapMm;
        var middleRows = LayoutHelper.Count(context.PalletWidthMm - 2 * context.BoxLengthMm - 2 * context.GapMm, context.BoxWidthMm, context.GapMm);
        var middleHeight = middleRows * (context.BoxWidthMm + context.GapMm) - (middleRows > 0 ? context.GapMm : 0);
        var totalHeight = 2 * context.BoxLengthMm + middleHeight + (middleRows > 0 ? 2 * context.GapMm : context.GapMm);

        // 当 middleRows <= 0 时，该方案退化为上下两行普通网格，居中后与 GRID-90 100% 坐标重复，直接剔除无效冗余
        if (middleRows <= 0 || totalHeight > context.PalletWidthMm || rowWidth <= 0) return null;

        AddRegion(boxes, key, (context.PalletLengthMm - rowWidth) / 2, 0, rowWidth, context.BoxLengthMm, context.BoxWidthMm, context.BoxLengthMm, context.GapMm, BoxRotation.Deg90, context.LabelFace);
        if (middleRows > 0)
        {
            var middleWidth = LayoutHelper.Count(context.PalletLengthMm, context.BoxLengthMm, context.GapMm) * (context.BoxLengthMm + context.GapMm) - context.GapMm;
            AddRegion(boxes, key, (context.PalletLengthMm - middleWidth) / 2, context.BoxLengthMm + context.GapMm, middleWidth, middleHeight, context.BoxLengthMm, context.BoxWidthMm, context.GapMm, BoxRotation.Deg0, context.LabelFace);
        }
        AddRegion(boxes, key, (context.PalletLengthMm - rowWidth) / 2, totalHeight - context.BoxLengthMm, rowWidth, context.BoxLengthMm, context.BoxWidthMm, context.BoxLengthMm, context.GapMm, BoxRotation.Deg90, context.LabelFace);

        if (boxes.Count == 0) return null;

        var centered = LayoutHelper.Center(new LayerPattern(key, boxes), context);
        if (!LayoutHelper.ValidatePhysics(centered, context)) return null;

        var (utilization, offset) = LayoutHelper.CalculateMetrics(centered, context);

        return new GeneratedLayoutPattern(
            centered,
            new LayoutCandidateMetadata(
                key,
                "工字外周环绕",
                LayoutTopologyFamily.PerimeterFrame,
                utilization,
                offset,
                Array.Empty<string>()));
    }

    private static GeneratedLayoutPattern? GeneratePerimeterColumns(AutoLayoutRequest context)
    {
        var transposedContext = context with { PalletLengthMm = context.PalletWidthMm, PalletWidthMm = context.PalletLengthMm };
        var transposed = GeneratePerimeterRows(transposedContext);
        if (transposed is null) return null;

        const string key = "PERIMETER-COLUMNS";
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

        return new GeneratedLayoutPattern(
            pattern,
            new LayoutCandidateMetadata(
                key,
                "双侧外周环绕",
                LayoutTopologyFamily.PerimeterFrame,
                utilization,
                offset,
                Array.Empty<string>()));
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
