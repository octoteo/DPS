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
        if (grid0 is not null) yield return grid0;

        // 2. 纵向矩阵 GRID-90 (Rotation: Deg90, 短边沿托盘长度方向)
        var grid90 = GenerateGrid("GRID-90", "标准纵向矩阵", context.BoxWidthMm, context.BoxLengthMm, BoxRotation.Deg90, context);
        if (grid90 is not null) yield return grid90;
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
