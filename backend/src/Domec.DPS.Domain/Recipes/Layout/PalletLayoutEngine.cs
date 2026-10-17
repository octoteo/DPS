using Domec.DPS.Domain.Recipes.Layout.Strategies;

namespace Domec.DPS.Domain.Recipes.Layout;

/// <summary>
/// 高可用、高扩展的工业码垛通用排布引擎。
/// 支持策略动态插拔、多维多指标打分与绝对保底容灾降级（Fallback Guarantee）。
/// </summary>
public sealed class PalletLayoutEngine
{
    private readonly IReadOnlyList<ILayoutTopologyStrategy> _strategies;

    public static PalletLayoutEngine Shared { get; } = new(
    [
        new GridTopologyStrategy(),
        new GuillotineCutTopologyStrategy(),
        new PinwheelTopologyStrategy(),
        new PerimeterFrameTopologyStrategy(),
    ]);

    public PalletLayoutEngine(IEnumerable<ILayoutTopologyStrategy> strategies)
    {
        _strategies = strategies.ToArray();
    }

    /// <summary>
    /// 求解托盘排布候选集合。
    /// 承诺：只要托盘长宽与纸箱长宽为正数且尺寸合理，100% 保证有解，绝不抛出阻断性校验异常。
    /// </summary>
    public IReadOnlyList<GeneratedLayoutPattern> Resolve(
        AutoLayoutRequest request,
        bool allowFallback = true,
        bool enforceOutwardLabels = false)
    {
        // 1. 基础物理合法性守卫（纯参数防护）
        if (request.PalletLengthMm <= 0 || request.PalletWidthMm <= 0 ||
            request.BoxLengthMm <= 0 || request.BoxWidthMm <= 0)
        {
            return Array.Empty<GeneratedLayoutPattern>();
        }

        // 2. 调度所有适用策略生成原始候选
        var rawCandidates = _strategies
            .Where(s => s.IsApplicable(request))
            .SelectMany(s => s.Generate(request))
            .Where(c => c.Pattern.Placements.Count > 0)
            .Where(c => LayoutHelper.ValidatePhysics(c.Pattern, request))
            .ToList();

        // 3. 执行外周标签面自动朝外优化（若开启，采用尽力而为 Best Effort 机制避免误杀）
        List<GeneratedLayoutPattern> workableCandidates;
        if (enforceOutwardLabels)
        {
            var labelOptimized = new List<GeneratedLayoutPattern>();
            foreach (var cand in rawCandidates)
            {
                var optimizedPattern = WithOutwardLabels(cand.Pattern, request.BoxLengthMm, request.BoxWidthMm);
                if (optimizedPattern is not null)
                {
                    var (util, offset) = LayoutHelper.CalculateMetrics(optimizedPattern, request);
                    labelOptimized.Add(cand with
                    {
                        Pattern = optimizedPattern,
                        Metadata = cand.Metadata with
                        {
                            AreaUtilizationRatio = util,
                            CenterOfMassOffsetMm = offset,
                        },
                    });
                }
                else
                {
                    // 尽力而为容灾优化：部分外周箱位因几何长宽比限制无法全部朝外时，尽力翻转可朝外箱位并保留方案
                    var bestEffortPattern = OptimizeLabelsOutwardBestEffort(cand.Pattern, request.BoxLengthMm, request.BoxWidthMm);
                    var (util, offset) = LayoutHelper.CalculateMetrics(bestEffortPattern, request);
                    labelOptimized.Add(cand with
                    {
                        Pattern = bestEffortPattern,
                        Metadata = cand.Metadata with
                        {
                            AreaUtilizationRatio = util,
                            CenterOfMassOffsetMm = offset,
                        },
                    });
                }
            }
            workableCandidates = labelOptimized.Count > 0 ? labelOptimized : rawCandidates;
        }
        else
        {
            workableCandidates = rawCandidates;
        }

        // 4. 高可用保底降级链（Fallback Guarantee）
        // 若用户指定箱数 <= 0，自动按未指定（自由最大化求解）处理
        var target = request.TargetBoxesPerLayer is > 0 ? request.TargetBoxesPerLayer : null;
        List<GeneratedLayoutPattern> matched;

        if (target is null)
        {
            // 用户未指定目标箱数：保留所有物理可行的候选，按箱数及综合指标排序
            matched = workableCandidates;
        }
        else
        {
            // 用户显式指定了目标箱数：
            // 优先查找等于或大于 target 的候选
            var eligible = workableCandidates.Where(c => c.Pattern.Placements.Count >= target.Value).ToList();
            if (eligible.Count > 0)
            {
                // 若候选箱数大于 target，截取前 target 箱并重新居中
                matched = eligible.Select(c =>
                {
                    if (c.Pattern.Placements.Count == target.Value) return c;
                    var truncated = LayoutHelper.Center(c.Pattern with { Placements = c.Pattern.Placements.Take(target.Value).ToArray() }, request);
                    var (util, offset) = LayoutHelper.CalculateMetrics(truncated, request);
                    return c with
                    {
                        Pattern = truncated,
                        Metadata = c.Metadata with
                        {
                            AreaUtilizationRatio = util,
                            CenterOfMassOffsetMm = offset,
                        },
                    };
                }).Where(c => LayoutHelper.ValidatePhysics(c.Pattern, request)).ToList();
            }
            else if (allowFallback)
            {
                // 【核心容灾降级】：指定的 target 超过物理最大承载容量（如 550x410 试图放 7 箱）
                // 绝不抛出 400 异常，优雅降级为最大可能方案，并打上诊断提示
                var maxCount = workableCandidates.Count > 0 ? workableCandidates.Max(c => c.Pattern.Placements.Count) : 0;
                var fallbackDiag = new[]
                {
                    $"指定目标箱数（{target.Value} 箱）超出托盘物理承载极限，已自动降级为理论最大物理容量排布（{maxCount} 箱）。",
                };

                matched = workableCandidates
                    .Where(c => c.Pattern.Placements.Count == maxCount)
                    .Select(c => c with
                    {
                        Metadata = c.Metadata with
                        {
                            Diagnostics = fallbackDiag,
                        },
                    })
                    .ToList();
            }
            else
            {
                // 严格模式（如存量断言测试）：目标不满足直接返回空集合
                matched = [];
            }
        }

        // 5. 确定性综合排序（消除帕累托倒错）：
        // 当开启 enforceOutwardLabels 时，外周未朝外箱数升序（0缺陷100%全朝外方案排在第一位）为首要目标；
        // 随后按：箱数降序 > 利用率降序 > 重心偏移升序 (高抗倾覆稳定性) > 留白面积升序 > 策略Key字典序
        if (enforceOutwardLabels)
        {
            return matched
                .OrderBy(c => CountInwardPerimeterBoxes(c.Pattern, request.BoxLengthMm, request.BoxWidthMm))
                .ThenByDescending(c => c.Pattern.Placements.Count)
                .ThenByDescending(c => c.Metadata.AreaUtilizationRatio)
                .ThenBy(c => c.Metadata.CenterOfMassOffsetMm)
                .ThenBy(c => LayoutHelper.BlankArea(c.Pattern, request))
                .ThenBy(c => c.Metadata.StrategyKey, StringComparer.Ordinal)
                .ToArray();
        }

        return matched
            .OrderByDescending(c => c.Pattern.Placements.Count)
            .ThenByDescending(c => c.Metadata.AreaUtilizationRatio)
            .ThenBy(c => c.Metadata.CenterOfMassOffsetMm)
            .ThenBy(c => LayoutHelper.BlankArea(c.Pattern, request))
            .ThenBy(c => c.Metadata.StrategyKey, StringComparer.Ordinal)
            .ToArray();
    }

    /// <summary>
    /// 计算处于托盘外周且标签未朝外的箱数。
    /// </summary>
    public static int CountInwardPerimeterBoxes(LayerPattern pattern, decimal length, decimal width)
    {
        var footprints = pattern.Placements.Select(p => RecipeGeometry.Bounds(p, length, width)).ToArray();
        var inwardCount = 0;
        for (var i = 0; i < footprints.Length; i++)
        {
            var exposed = RecipeGeometry.ExposedDirections(footprints[i], footprints, i);
            if (exposed.Count > 0 && !exposed.Contains(RecipeGeometry.LabelDirection(pattern.Placements[i])))
            {
                inwardCount++;
            }
        }
        return inwardCount;
    }

    /// <summary>
    /// 尽力而为外周标签朝外优化：对于可以安全朝外的箱位执行 180° 翻转，无法朝外的箱位安全保留原向。
    /// </summary>
    public static LayerPattern OptimizeLabelsOutwardBestEffort(LayerPattern pattern, decimal length, decimal width)
    {
        var footprints = pattern.Placements.Select(p => RecipeGeometry.Bounds(p, length, width)).ToArray();
        var placements = new List<BoxPlacement>(pattern.Placements.Count);

        for (var i = 0; i < footprints.Length; i++)
        {
            var box = pattern.Placements[i];
            var exposed = RecipeGeometry.ExposedDirections(footprints[i], footprints, i);
            if (exposed.Count > 0 && !exposed.Contains(RecipeGeometry.LabelDirection(box)))
            {
                var candidate = box with { Rotation = (BoxRotation)(((int)box.Rotation + 180) % 360) };
                if (exposed.Contains(RecipeGeometry.LabelDirection(candidate)))
                {
                    box = candidate;
                }
            }
            placements.Add(box);
        }

        return pattern with { Placements = placements };
    }

    /// <summary>
    /// 标签朝外严格判定与 180° 自适应翻转优化。若存在任何一个外周箱位无法朝外，则返回 null。
    /// </summary>
    public static LayerPattern? WithOutwardLabels(LayerPattern pattern, decimal length, decimal width)
    {
        var footprints = pattern.Placements.Select(p => RecipeGeometry.Bounds(p, length, width)).ToArray();
        var placements = new List<BoxPlacement>(pattern.Placements.Count);

        for (var i = 0; i < footprints.Length; i++)
        {
            var box = pattern.Placements[i];
            var exposed = RecipeGeometry.ExposedDirections(footprints[i], footprints, i);
            if (exposed.Count > 0 && !exposed.Contains(RecipeGeometry.LabelDirection(box)))
            {
                box = box with { Rotation = (BoxRotation)(((int)box.Rotation + 180) % 360) };
                if (!exposed.Contains(RecipeGeometry.LabelDirection(box)))
                {
                    return null;
                }
            }
            placements.Add(box);
        }

        return pattern with { Placements = placements };
    }
}
