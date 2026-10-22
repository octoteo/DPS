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

    /// <summary>
    /// 免干涉放料拓扑时序算法（Collision-Free Sequence Rule，基于 DAG 拓扑排序）。
    /// 原则：
    /// 1. 由远及近（Far to Near）：深度优先原点投射，远离机器人基座（托盘远端深角）的箱位优先放置；
    /// 2. 由内向外（Inside to Outside）：中心包裹箱位优先于外围边缘包围箱位放置，确保夹爪退刀通道通畅；
    /// 3. 输出保证：重构箱位物理 Sequence（1, 2, ..., N），杜绝机械臂与已有垛体碰撞。
    /// </summary>
    public static LayerPattern SortCollisionFreeSequence(
        LayerPattern pattern,
        decimal palletLengthMm,
        decimal palletWidthMm,
        decimal boxLengthMm,
        decimal boxWidthMm)
    {
        var placements = pattern.Placements;
        if (placements.Count <= 1) return pattern;

        var footprints = placements.Select(p => RecipeGeometry.Bounds(p, boxLengthMm, boxWidthMm)).ToArray();
        var n = placements.Count;
        var inDegree = new int[n];
        var adjacency = new List<int>[n];
        for (var i = 0; i < n; i++) adjacency[i] = [];

        // 构建拓扑依赖 DAG
        // 如果箱位 i 在箱位 j 的深处/后方（即 Y 坐标更靠近托盘后部），放置 j 之前必须先放置 i
        for (var i = 0; i < n; i++)
        {
            for (var j = 0; j < n; j++)
            {
                if (i == j) continue;

                // 判定 1：由远及近（i 位于 j 的远端后部，先放 i 后放 j）
                var iIsBehindJ = footprints[i].Bottom >= footprints[j].Top - 1.0m;
                if (iIsBehindJ)
                {
                    adjacency[i].Add(j);
                    inDegree[j]++;
                    continue;
                }

                // 判定 2：在同一 Y 深度带内（Y 投影重叠），执行“由内向外”原则
                var yOverlaps = footprints[i].Bottom < footprints[j].Top - 1.0m &&
                                footprints[i].Top > footprints[j].Bottom + 1.0m;
                if (yOverlaps)
                {
                    var distCenterI = Math.Abs(placements[i].XMm - palletLengthMm / 2);
                    var distCenterJ = Math.Abs(placements[j].XMm - palletLengthMm / 2);
                    // i 距离中心更近（内），j 距离中心更远（外）-> 先放 i 再放 j
                    if (distCenterJ - distCenterI > 5.0m)
                    {
                        adjacency[i].Add(j);
                        inDegree[j]++;
                    }
                }
            }
        }

        // Kahn 算法拓扑排序，当存在多个无依赖入度为 0 的箱位时，以“Y 坐标最大（最深）、X 距离中心最小”优先
        var comparer = Comparer<int>.Create((a, b) =>
        {
            // 优先级 1：Y 坐标深者优先（由远及近）
            var cmpY = placements[b].YMm.CompareTo(placements[a].YMm);
            if (cmpY != 0) return cmpY;

            // 优先级 2：X 靠近中心者优先（由内向外）
            var distA = Math.Abs(placements[a].XMm - palletLengthMm / 2);
            var distB = Math.Abs(placements[b].XMm - palletLengthMm / 2);
            var cmpDist = distA.CompareTo(distB);
            if (cmpDist != 0) return cmpDist;

            // 优先级 3：确定性 X 坐标降序
            var cmpX = placements[b].XMm.CompareTo(placements[a].XMm);
            if (cmpX != 0) return cmpX;

            return a.CompareTo(b);
        });

        var ready = new SortedSet<int>(comparer);
        for (var i = 0; i < n; i++)
        {
            if (inDegree[i] == 0) ready.Add(i);
        }

        var sortedIndices = new List<int>(n);
        while (ready.Count > 0)
        {
            var u = ready.Min;
            ready.Remove(u);
            sortedIndices.Add(u);

            foreach (var v in adjacency[u])
            {
                inDegree[v]--;
                if (inDegree[v] == 0) ready.Add(v);
            }
        }

        // 容灾保底：若图中有环导致未排全，将剩余未排箱位按比较器补入
        if (sortedIndices.Count < n)
        {
            var remaining = Enumerable.Range(0, n).Except(sortedIndices).OrderBy(i => i, comparer);
            sortedIndices.AddRange(remaining);
        }

        var newPlacements = new List<BoxPlacement>(n);
        for (var seq = 1; seq <= sortedIndices.Count; seq++)
        {
            var original = placements[sortedIndices[seq - 1]];
            newPlacements.Add(original with
            {
                PlacementId = LayoutHelper.DeterministicId(pattern.Key, seq),
                Sequence = seq,
            });
        }

        return pattern with { Placements = newPlacements };
    }

    public static LayerPattern SortCollisionFreeSequence(
        LayerPattern pattern,
        AutoLayoutRequest request) =>
        SortCollisionFreeSequence(pattern, request.PalletLengthMm, request.PalletWidthMm, request.BoxLengthMm, request.BoxWidthMm);
}
