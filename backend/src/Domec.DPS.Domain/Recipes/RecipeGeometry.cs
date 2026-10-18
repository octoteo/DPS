namespace Domec.DPS.Domain.Recipes;

public static class RecipeGeometry
{
    public const string RuleSetVersion = "recipe-rules/2.0.0";

    public readonly record struct Footprint(decimal Left, decimal Right, decimal Bottom, decimal Top)
    {
        public decimal Area => (Right - Left) * (Top - Bottom);
    }

    public static Footprint Bounds(BoxPlacement box, decimal length, decimal width)
    {
        if (box.Rotation is BoxRotation.Deg90 or BoxRotation.Deg270) (length, width) = (width, length);
        return new(box.XMm - length / 2, box.XMm + length / 2, box.YMm - width / 2, box.YMm + width / 2);
    }

    public static bool Interferes(Footprint a, Footprint b, decimal gap = 0) =>
        a.Left < b.Right + gap && a.Right + gap > b.Left &&
        a.Bottom < b.Top + gap && a.Top + gap > b.Bottom;

    // 四个方向分别对应 +Y、+X、-Y、-X；远处箱体同样可以遮挡外周标签。
    public static IReadOnlyList<int> ExposedDirections(Footprint box, IReadOnlyList<Footprint> boxes, int index)
    {
        var result = new List<int>();
        for (var direction = 0; direction < 4; direction++)
        {
            var blocked = boxes.Where((_, i) => i != index).Any(other => direction switch
            {
                0 => other.Bottom >= box.Top && other.Right > box.Left && other.Left < box.Right,
                1 => other.Left >= box.Right && other.Top > box.Bottom && other.Bottom < box.Top,
                2 => other.Top <= box.Bottom && other.Right > box.Left && other.Left < box.Right,
                _ => other.Right <= box.Left && other.Top > box.Bottom && other.Bottom < box.Top,
            });
            if (!blocked) result.Add(direction);
        }
        return result;
    }

    public static int LabelDirection(BoxPlacement box)
    {
        if (box is null) return -1;
        var baseDir = box.LabelFace?.Trim().ToLowerInvariant() switch
        {
            "back" => 0,
            "right" => 1,
            "front" => 2,
            "left" => 3,
            _ => -1,
        };
        if (baseDir < 0) return -1;
        return ((baseDir + (int)box.Rotation / 90) % 4 + 4) % 4;
    }

    public static decimal SupportedArea(Footprint box, IReadOnlyList<Footprint> below)
    {
        var clips = below.Select(b => new Footprint(Math.Max(box.Left, b.Left), Math.Min(box.Right, b.Right),
                Math.Max(box.Bottom, b.Bottom), Math.Min(box.Top, b.Top)))
            .Where(b => b.Right > b.Left && b.Top > b.Bottom).ToArray();
        var xs = clips.SelectMany(b => new[] { b.Left, b.Right }).Distinct().Order().ToArray();
        decimal area = 0;
        for (var i = 1; i < xs.Length; i++)
        {
            var intervals = clips.Where(b => b.Left < xs[i] && b.Right > xs[i - 1]).OrderBy(b => b.Bottom).ToArray();
            decimal covered = 0, end = decimal.MinValue;
            foreach (var interval in intervals)
            {
                covered += Math.Max(0, interval.Top - Math.Max(end, interval.Bottom));
                end = Math.Max(end, interval.Top);
            }
            area += (xs[i] - xs[i - 1]) * covered;
        }
        return area;
    }

    public static decimal OverlapArea(Footprint a, Footprint b)
    {
        var left = Math.Max(a.Left, b.Left);
        var right = Math.Min(a.Right, b.Right);
        var bottom = Math.Max(a.Bottom, b.Bottom);
        var top = Math.Min(a.Top, b.Top);
        if (right <= left || top <= bottom) return 0m;
        return (right - left) * (top - bottom);
    }

    /// <summary>
    /// 计算层间错缝搭接率（ASTM D4169 / ISO 2234 标准）。
    /// 公式：InterlockingRatio = 1.0 - (1/N) * sum_{i=1}^N S(A_i)，其中 S(A_i) = max_j Overlap(A_i, B_j) / Area(A_i)。
    /// 若两层箱位投影完全重叠，则返回 0.0m（直立通缝无咬合）；有效错缝咬合率在 0.0 ~ 1.0 之间。
    /// </summary>
    public static decimal CalculateInterlockingRatio(
        IReadOnlyList<Footprint> aBoxes,
        IReadOnlyList<Footprint> bBoxes)
    {
        if (aBoxes.Count == 0 || bBoxes.Count == 0) return 0m;

        decimal totalMaxOverlapRatio = 0m;
        foreach (var a in aBoxes)
        {
            var aArea = a.Area;
            if (aArea <= 0m) continue;

            decimal maxOverlap = 0m;
            foreach (var b in bBoxes)
            {
                var overlap = OverlapArea(a, b);
                if (overlap > maxOverlap) maxOverlap = overlap;
            }

            var s = maxOverlap / aArea;
            totalMaxOverlapRatio += s;
        }

        var avgMaxOverlapRatio = totalMaxOverlapRatio / aBoxes.Count;
        var ratio = 1.0m - avgMaxOverlapRatio;
        return Math.Clamp(Math.Round(ratio, 4), 0m, 1m);
    }

    public static decimal CalculateInterlockingRatio(
        IReadOnlyList<BoxPlacement> primaryPlacements,
        IReadOnlyList<BoxPlacement> alternatePlacements,
        decimal length,
        decimal width)
    {
        if (primaryPlacements.Count == 0 || alternatePlacements.Count == 0) return 0m;
        var aBoxes = primaryPlacements.Select(p => Bounds(p, length, width)).ToArray();
        var bBoxes = alternatePlacements.Select(p => Bounds(p, length, width)).ToArray();
        return CalculateInterlockingRatio(aBoxes, bBoxes);
    }
}
