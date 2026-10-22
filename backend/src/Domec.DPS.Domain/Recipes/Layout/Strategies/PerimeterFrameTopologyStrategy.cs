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
        var hPattern = GeneratePerimeterHorizontal(context);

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

            if (hPattern is not null && hPattern.AlternatePattern is null)
            {
                var alt = GenerateMirroredAlternate(hPattern.Pattern, context, "工字横向环绕互锁");
                if (alt.AltPattern is not null)
                {
                    hPattern = hPattern with
                    {
                        AlternatePattern = alt.AltPattern,
                        InterlockingRatio = alt.Ratio,
                        InterlockingDescription = alt.Desc,
                    };
                }
            }
        }

        if (rowsPattern is not null) yield return rowsPattern;
        if (colsPattern is not null) yield return colsPattern;
        if (hPattern is not null) yield return hPattern;
    }

    private static (LayerPattern? AltPattern, decimal? Ratio, string? Desc) GenerateMirroredAlternate(
        LayerPattern primary,
        AutoLayoutRequest context,
        string description)
    {
        var candidates = new List<(LayerPattern Pattern, decimal Ratio, string Desc)>();

        // 候选 1: X 轴镜像反转
        var altKeyX = primary.Key + "-ALT-X";
        var placementsX = primary.Placements.Select(p => p with
        {
            PlacementId = LayoutHelper.DeterministicId(altKeyX, p.Sequence),
            XMm = context.PalletLengthMm - p.XMm,
            YMm = p.YMm,
        }).ToArray();
        var patX = LayoutHelper.Center(new LayerPattern(altKeyX, placementsX), context);
        if (LayoutHelper.ValidatePhysics(patX, context))
        {
            var r = RecipeGeometry.CalculateInterlockingRatio(primary.Placements, patX.Placements, context.BoxLengthMm, context.BoxWidthMm);
            if (r > 0.0m) candidates.Add((patX, r, r >= 0.30m ? description : description.Replace("互锁", "弱咬合")));
        }

        // 候选 2: Y 轴镜像反转
        var altKeyY = primary.Key + "-ALT-Y";
        var placementsY = primary.Placements.Select(p => p with
        {
            PlacementId = LayoutHelper.DeterministicId(altKeyY, p.Sequence),
            XMm = p.XMm,
            YMm = context.PalletWidthMm - p.YMm,
            Rotation = (p.Rotation == BoxRotation.Deg0 ? BoxRotation.Deg180 : (p.Rotation == BoxRotation.Deg180 ? BoxRotation.Deg0 : p.Rotation)),
        }).ToArray();
        var patY = LayoutHelper.Center(new LayerPattern(altKeyY, placementsY), context);
        if (LayoutHelper.ValidatePhysics(patY, context))
        {
            var r = RecipeGeometry.CalculateInterlockingRatio(primary.Placements, patY.Placements, context.BoxLengthMm, context.BoxWidthMm);
            if (r > 0.0m) candidates.Add((patY, r, r >= 0.30m ? description : description.Replace("互锁", "弱咬合")));
        }

        // 候选 3: 中心旋转 180° 反演
        var altKey180 = primary.Key + "-ALT-180";
        var placements180 = primary.Placements.Select(p => p with
        {
            PlacementId = LayoutHelper.DeterministicId(altKey180, p.Sequence),
            XMm = context.PalletLengthMm - p.XMm,
            YMm = context.PalletWidthMm - p.YMm,
            Rotation = (BoxRotation)(((int)p.Rotation + 180) % 360),
        }).ToArray();
        var pat180 = LayoutHelper.Center(new LayerPattern(altKey180, placements180), context);
        if (LayoutHelper.ValidatePhysics(pat180, context))
        {
            var r = RecipeGeometry.CalculateInterlockingRatio(primary.Placements, pat180.Placements, context.BoxLengthMm, context.BoxWidthMm);
            if (r > 0.0m) candidates.Add((pat180, r, r >= 0.30m ? description : description.Replace("互锁", "弱咬合")));
        }

        if (candidates.Count == 0) return (null, null, null);
        var best = candidates.OrderByDescending(c => c.Ratio).First();
        return (best.Pattern, best.Ratio, best.Desc);
    }

    private static GeneratedLayoutPattern? GeneratePerimeterRows(AutoLayoutRequest context)
    {
        const string key = "PERIMETER-ROWS";
        var boxes = new List<BoxPlacement>();
        var rowWidth = LayoutHelper.Count(context.PalletLengthMm, context.BoxWidthMm, context.GapMm) * (context.BoxWidthMm + context.GapMm) - context.GapMm;
        var middleRows = LayoutHelper.Count(context.PalletWidthMm - 2 * context.BoxLengthMm - 2 * context.GapMm, context.BoxWidthMm, context.GapMm);
        var middleHeight = middleRows * (context.BoxWidthMm + context.GapMm) - (middleRows > 0 ? context.GapMm : 0);
        var totalHeight = 2 * context.BoxLengthMm + middleHeight + (middleRows > 0 ? 2 * context.GapMm : context.GapMm);

        // F-12: 当 middleRows <= 0 时，该方案退化为上下两行普通网格，与常规网格重复，直接剔除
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

    private static GeneratedLayoutPattern? GeneratePerimeterHorizontal(AutoLayoutRequest context)
    {
        if (context.BoxLengthMm == context.BoxWidthMm) return null;
        const string key = "PERIMETER-FRAME-H";

        var edgeLength = context.BoxLengthMm;
        var edgeWidth = context.BoxWidthMm;
        var edgeRotation = BoxRotation.Deg0;

        var midLength = context.BoxWidthMm;
        var midWidth = context.BoxLengthMm;
        var midRotation = BoxRotation.Deg90;

        var rowWidth = LayoutHelper.Count(context.PalletLengthMm, edgeLength, context.GapMm) * (edgeLength + context.GapMm) - context.GapMm;
        var middleRows = LayoutHelper.Count(context.PalletWidthMm - 2 * edgeWidth - 2 * context.GapMm, midWidth, context.GapMm);
        var middleHeight = middleRows * (midWidth + context.GapMm) - (middleRows > 0 ? context.GapMm : 0);
        var totalHeight = 2 * edgeWidth + middleHeight + (middleRows > 0 ? 2 * context.GapMm : context.GapMm);

        if (middleRows <= 0 || totalHeight > context.PalletWidthMm || rowWidth <= 0) return null;

        var middleWidth = LayoutHelper.Count(context.PalletLengthMm, midLength, context.GapMm) * (midLength + context.GapMm) - context.GapMm;
        var slackY = context.PalletWidthMm - totalHeight;
        var rowSlackX = context.PalletLengthMm - rowWidth;
        var midSlackX = context.PalletLengthMm - middleWidth;

        // 1. 构建主层 (Primary Pattern)
        var primaryBoxes = new List<BoxPlacement>();
        var topRotation = edgeRotation;

        var pRow1X = (context.PalletLengthMm - rowWidth) / 2;
        var pMidX = (context.PalletLengthMm - middleWidth) / 2;
        var pRow2X = (context.PalletLengthMm - rowWidth) / 2;
        var pMidY = edgeWidth + context.GapMm;
        var pTopY = totalHeight - edgeWidth;

        // 在交替层模式下，若存在单向富余空间，采用正交错动锚定主层基底
        if (context.LayerRuleKind == LayerRuleKind.Alternating && (slackY >= 5.0m || midSlackX >= 5.0m || rowSlackX >= 5.0m))
        {
            pRow1X = 0m;
            pMidX = 0m;
            pRow2X = rowSlackX;
            pMidY = edgeWidth + context.GapMm;
            pTopY = context.PalletWidthMm - edgeWidth;
        }

        AddRegion(primaryBoxes, key, pRow1X, 0, rowWidth, edgeWidth, edgeLength, edgeWidth, context.GapMm, edgeRotation, context.LabelFace);
        AddRegion(primaryBoxes, key, pMidX, pMidY, middleWidth, middleHeight, midLength, midWidth, context.GapMm, midRotation, context.LabelFace);
        AddRegion(primaryBoxes, key, pRow2X, pTopY, rowWidth, edgeWidth, edgeLength, edgeWidth, context.GapMm, topRotation, context.LabelFace);

        if (primaryBoxes.Count == 0) return null;

        var primaryPattern = LayoutHelper.Center(new LayerPattern(key, primaryBoxes), context);
        if (!LayoutHelper.ValidatePhysics(primaryPattern, context)) return null;

        // 2. 若为交替层规则，构建成对交替层 (Alternate Pattern)
        LayerPattern? altPattern = null;
        decimal? interlockingRatio = null;
        string? interlockingDesc = null;

        if (context.LayerRuleKind == LayerRuleKind.Alternating)
        {
            var altKey = key + "-ALT";
            var altBoxes = new List<BoxPlacement>();

            var aRow1X = rowSlackX;
            var aMidX = midSlackX;
            var aRow2X = 0m;
            var aMidY = edgeWidth + context.GapMm + slackY;
            var aTopY = context.PalletWidthMm - edgeWidth;

            AddRegion(altBoxes, altKey, aRow1X, 0, rowWidth, edgeWidth, edgeLength, edgeWidth, context.GapMm, edgeRotation, context.LabelFace);
            AddRegion(altBoxes, altKey, aMidX, aMidY, middleWidth, middleHeight, midLength, midWidth, context.GapMm, midRotation, context.LabelFace);
            AddRegion(altBoxes, altKey, aRow2X, aTopY, rowWidth, edgeWidth, edgeLength, edgeWidth, context.GapMm, topRotation, context.LabelFace);

            var centeredAlt = LayoutHelper.Center(new LayerPattern(altKey, altBoxes), context);
            if (LayoutHelper.ValidatePhysics(centeredAlt, context))
            {
                var r = RecipeGeometry.CalculateInterlockingRatio(primaryPattern.Placements, centeredAlt.Placements, context.BoxLengthMm, context.BoxWidthMm);
                if (r > 0.0m)
                {
                    altPattern = centeredAlt;
                    interlockingRatio = r;
                    interlockingDesc = r >= 0.30m ? "工字正交错动互锁" : "工字正交微错位弱咬合";
                }
            }
        }

        var (utilization, offset) = LayoutHelper.CalculateMetrics(primaryPattern, context);

        return new GeneratedLayoutPattern(
            primaryPattern,
            new LayoutCandidateMetadata(
                key,
                "工字横向环绕",
                LayoutTopologyFamily.PerimeterFrame,
                utilization,
                offset,
                Array.Empty<string>()),
            altPattern,
            interlockingRatio,
            interlockingDesc);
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
