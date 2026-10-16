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
            }
        }

        if (best.Count == 0) return null;

        var centered = LayoutHelper.Center(new LayerPattern(key, best), context);
        var (utilization, offset) = LayoutHelper.CalculateMetrics(centered, context);

        return new GeneratedLayoutPattern(
            centered,
            new LayoutCandidateMetadata(
                key,
                "横向二分正交",
                LayoutTopologyFamily.GuillotineCut,
                utilization,
                offset,
                Array.Empty<string>()));
    }

    private static GeneratedLayoutPattern? GenerateOrthogonalColumns(AutoLayoutRequest context)
    {
        const string key = "ORTHO-COLUMNS-0-90";
        var primaryColumns = LayoutHelper.Count(context.PalletLengthMm, context.BoxLengthMm, context.GapMm);
        List<BoxPlacement> best = [];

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
            }
        }

        if (best.Count == 0) return null;

        var centered = LayoutHelper.Center(new LayerPattern(key, best), context);
        var (utilization, offset) = LayoutHelper.CalculateMetrics(centered, context);

        return new GeneratedLayoutPattern(
            centered,
            new LayoutCandidateMetadata(
                key,
                "纵向二分正交",
                LayoutTopologyFamily.GuillotineCut,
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
