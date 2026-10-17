using System.Security.Cryptography;
using System.Text;

namespace Domec.DPS.Domain.Recipes.Layout;

/// <summary>
/// 布局引擎通用几何与物理辅助工具。
/// </summary>
public static class LayoutHelper
{
    public static Guid DeterministicId(string key, int sequence)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes($"{key}:{sequence}"));
        return new Guid(bytes.AsSpan(0, 16));
    }

    public static int Count(decimal available, decimal footprint, decimal gap) =>
        available <= 0 ? 0 : Math.Max(0, (int)Math.Floor((available + gap) / (footprint + gap)));

    /// <summary>
    /// 将图层所有箱位整体平移至托盘几何中心，使外边缘留白完全对称。
    /// </summary>
    public static LayerPattern Center(LayerPattern pattern, AutoLayoutRequest request)
    {
        if (pattern.Placements.Count == 0) return pattern;
        var boxes = pattern.Placements.Select(p => RecipeGeometry.Bounds(p, request.BoxLengthMm, request.BoxWidthMm)).ToArray();
        var dx = (request.PalletLengthMm - boxes.Max(b => b.Right) - boxes.Min(b => b.Left)) / 2;
        var dy = (request.PalletWidthMm - boxes.Max(b => b.Top) - boxes.Min(b => b.Bottom)) / 2;
        return pattern with
        {
            // 保持 decimal 高精度直接平移，严禁粗糙四舍五入造成相邻箱位间距缩水与物理相交
            Placements = pattern.Placements.Select(p => p with { XMm = p.XMm + dx, YMm = p.YMm + dy }).ToArray(),
        };
    }

    /// <summary>
    /// 严格物理几何校验：判断模式内是否存在相互干涉或超出托盘边界。
    /// </summary>
    public static bool ValidatePhysics(LayerPattern pattern, AutoLayoutRequest request)
    {
        var placements = pattern.Placements;
        if (placements.Count == 0) return false;
        var footprints = placements.Select(p => RecipeGeometry.Bounds(p, request.BoxLengthMm, request.BoxWidthMm)).ToArray();

        // 边界校验（允许在 0.1mm 浮点精度内）
        for (var i = 0; i < footprints.Length; i++)
        {
            var fp = footprints[i];
            if (fp.Left < -0.1m || fp.Right > request.PalletLengthMm + 0.1m ||
                fp.Bottom < -0.1m || fp.Top > request.PalletWidthMm + 0.1m)
            {
                return false;
            }
        }

        // 干涉碰撞校验
        for (var i = 0; i < footprints.Length; i++)
        {
            for (var j = i + 1; j < footprints.Length; j++)
            {
                // 统一零容差判定标准，杜绝排布引擎放行而发布编译器阻断的分裂现象
                if (RecipeGeometry.Interferes(footprints[i], footprints[j], request.GapMm))
                {
                    return false;
                }
            }
        }

        return true;
    }

    public static decimal BlankArea(LayerPattern pattern, AutoLayoutRequest request)
    {
        var boxes = pattern.Placements.Select(p => RecipeGeometry.Bounds(p, request.BoxLengthMm, request.BoxWidthMm)).ToArray();
        return (boxes.Max(b => b.Right) - boxes.Min(b => b.Left)) * (boxes.Max(b => b.Top) - boxes.Min(b => b.Bottom)) - boxes.Sum(b => b.Area);
    }

    public static decimal CenterOffset(LayerPattern pattern, AutoLayoutRequest request)
    {
        var dx = pattern.Placements.Average(p => p.XMm) - request.PalletLengthMm / 2;
        var dy = pattern.Placements.Average(p => p.YMm) - request.PalletWidthMm / 2;
        return dx * dx + dy * dy;
    }

    /// <summary>
    /// 计算面积利用率与重心偏心距。
    /// </summary>
    public static (decimal UtilizationRatio, decimal CenterOffsetMm) CalculateMetrics(
        LayerPattern pattern,
        AutoLayoutRequest request)
    {
        var count = pattern.Placements.Count;
        var palletArea = request.PalletLengthMm * request.PalletWidthMm;
        var boxArea = request.BoxLengthMm * request.BoxWidthMm;
        var utilization = palletArea > 0 ? Math.Round((count * boxArea) / palletArea, 4) : 0m;

        if (count == 0) return (utilization, 0m);

        var offset = (decimal)Math.Sqrt((double)CenterOffset(pattern, request));
        return (utilization, Math.Round(offset, 1));
    }
}
