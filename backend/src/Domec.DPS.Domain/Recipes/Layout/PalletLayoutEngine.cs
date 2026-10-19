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

        // 工控防呆保护：单层理论容量 > 150 箱或单边尺寸 < 50mm 视为异常参数，防止 O(N^2) 算力死锁
        var theoreticalMax = (request.PalletLengthMm / request.BoxLengthMm) * (request.PalletWidthMm / request.BoxWidthMm);
        if (request.BoxLengthMm < 50m || request.BoxWidthMm < 50m || theoreticalMax > 150m)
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

        // 2.1 当为交替层规则时，执行成对互锁图样补全（Cross-Strategy Pairing 保底）
        if (request.LayerRuleKind == LayerRuleKind.Alternating)
        {
            for (var i = 0; i < rawCandidates.Count; i++)
            {
                var cand = rawCandidates[i];

                // 单箱物理极限：单层仅能放置 1 箱时，物理上无纵横缝隙可供搭接，优雅降级为直立柱通缝
                if (cand.Pattern.Placements.Count <= 1)
                {
                    cand = cand with
                    {
                        AlternatePattern = cand.Pattern,
                        InterlockingRatio = 0.0m,
                        InterlockingDescription = "直立柱通缝（无错缝咬合）",
                    };
                    rawCandidates[i] = cand;
                    continue;
                }

                if (cand.AlternatePattern is null || (cand.InterlockingRatio ?? 0m) < 0.30m)
                {
                    // 在同一候选集中寻找箱数相同且错缝率最高的目标候选作为交替层
                    var bestPartner = rawCandidates
                        .Where(p => p.Pattern.Placements.Count == cand.Pattern.Placements.Count &&
                                    p.Metadata.StrategyKey != cand.Metadata.StrategyKey)
                        .Select(p => new
                        {
                            Partner = p,
                            Ratio = RecipeGeometry.CalculateInterlockingRatio(
                                cand.Pattern.Placements,
                                p.Pattern.Placements,
                                request.BoxLengthMm,
                                request.BoxWidthMm),
                        })
                        .OrderByDescending(x => x.Ratio)
                        .FirstOrDefault();

                    if (bestPartner is not null && bestPartner.Ratio > 0.0m)
                    {
                        var shouldReplace = false;
                        if (cand.AlternatePattern is null || (cand.InterlockingRatio ?? 0m) <= 0.0m)
                        {
                            shouldReplace = true;
                        }
                        else if (enforceOutwardLabels)
                        {
                            // 在标签朝外一等公民下，优先选择未朝外箱数更少的交替层，严禁劣质配对破坏 100% 全朝外
                            var curAltOptimized = OptimizeLabelsOutwardBestEffort(cand.AlternatePattern, request.BoxLengthMm, request.BoxWidthMm);
                            var curInward = CountInwardPerimeterBoxes(curAltOptimized, request.BoxLengthMm, request.BoxWidthMm);

                            var newAltOptimized = OptimizeLabelsOutwardBestEffort(bestPartner.Partner.Pattern, request.BoxLengthMm, request.BoxWidthMm);
                            var newInward = CountInwardPerimeterBoxes(newAltOptimized, request.BoxLengthMm, request.BoxWidthMm);

                            if (newInward < curInward)
                            {
                                shouldReplace = true;
                            }
                            else if (newInward == curInward && bestPartner.Ratio > (cand.InterlockingRatio ?? 0m))
                            {
                                shouldReplace = true;
                            }
                        }
                        else if (bestPartner.Ratio > (cand.InterlockingRatio ?? 0m))
                        {
                            shouldReplace = true;
                        }

                        if (shouldReplace)
                        {
                            var desc = bestPartner.Ratio >= 0.30m
                                ? $"成对互锁对偶 ({bestPartner.Partner.Metadata.DisplayName})"
                                : $"跨策略配对弱咬合 ({bestPartner.Partner.Metadata.DisplayName})";
                            cand = cand with
                            {
                                AlternatePattern = bestPartner.Partner.Pattern,
                                InterlockingRatio = bestPartner.Ratio,
                                InterlockingDescription = desc,
                            };
                        }
                    }
                }

                // 物理真实验证守卫：若经过所有算子与跨策略配对后，搭接率仍归零或无交替层，如实标记直立柱通缝
                if (cand.AlternatePattern is null || (cand.InterlockingRatio ?? 0m) <= 0.0m)
                {
                    cand = cand with
                    {
                        AlternatePattern = cand.AlternatePattern ?? cand.Pattern,
                        InterlockingRatio = 0.0m,
                        InterlockingDescription = "直立柱通缝（无错缝咬合）",
                    };
                }

                rawCandidates[i] = cand;
            }
        }

        // 3. 执行外周标签面自动朝外优化与免干涉放料时序生成
        var processedCandidates = new List<GeneratedLayoutPattern>(rawCandidates.Count);
        foreach (var cand in rawCandidates)
        {
            var primaryPattern = cand.Pattern;
            if (enforceOutwardLabels)
            {
                primaryPattern = WithOutwardLabels(cand.Pattern, request.BoxLengthMm, request.BoxWidthMm) ??
                                 OptimizeLabelsOutwardBestEffort(cand.Pattern, request.BoxLengthMm, request.BoxWidthMm);
            }
            primaryPattern = LayoutHelper.SortCollisionFreeSequence(primaryPattern, request);

            LayerPattern? altPattern = null;
            if (cand.AlternatePattern is not null)
            {
                altPattern = cand.AlternatePattern;
                if (enforceOutwardLabels)
                {
                    altPattern = WithOutwardLabels(altPattern, request.BoxLengthMm, request.BoxWidthMm) ??
                                 OptimizeLabelsOutwardBestEffort(altPattern, request.BoxLengthMm, request.BoxWidthMm);
                }
                altPattern = LayoutHelper.SortCollisionFreeSequence(altPattern, request);
            }

            var (util, offset) = LayoutHelper.CalculateMetrics(primaryPattern, request);
            decimal? ratio = altPattern is not null
                ? RecipeGeometry.CalculateInterlockingRatio(primaryPattern.Placements, altPattern.Placements, request.BoxLengthMm, request.BoxWidthMm)
                : cand.InterlockingRatio;

            var desc = cand.InterlockingDescription;
            if (request.LayerRuleKind == LayerRuleKind.Alternating)
            {
                if (primaryPattern.Placements.Count <= 1 || (ratio ?? 0m) <= 0.0m)
                {
                    ratio = 0.0m;
                    desc = "直立柱通缝（无错缝咬合）";
                }
                else if ((ratio ?? 0m) < 0.30m && desc != null && desc.Contains("互锁"))
                {
                    desc = desc.Replace("互锁", "弱咬合");
                }
                else if ((ratio ?? 0m) >= 0.30m && desc != null && desc.Contains("弱咬合"))
                {
                    desc = desc.Replace("弱咬合", "互锁");
                }
            }

            processedCandidates.Add(cand with
            {
                Pattern = primaryPattern,
                AlternatePattern = altPattern,
                InterlockingRatio = ratio,
                InterlockingDescription = desc,
                Metadata = cand.Metadata with
                {
                    AreaUtilizationRatio = util,
                    CenterOfMassOffsetMm = offset,
                },
            });
        }

        var workableCandidates = processedCandidates;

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
                // 若候选箱数大于 target，截取前 target 箱并重新居中与排序
                matched = eligible.Select(c =>
                {
                    if (c.Pattern.Placements.Count == target.Value) return c;
                    var truncatedPrimary = LayoutHelper.Center(c.Pattern with { Placements = c.Pattern.Placements.Take(target.Value).ToArray() }, request);
                    truncatedPrimary = LayoutHelper.SortCollisionFreeSequence(truncatedPrimary, request);

                    LayerPattern? truncatedAlt = null;
                    if (c.AlternatePattern is not null)
                    {
                        truncatedAlt = LayoutHelper.Center(c.AlternatePattern with { Placements = c.AlternatePattern.Placements.Take(target.Value).ToArray() }, request);
                        truncatedAlt = LayoutHelper.SortCollisionFreeSequence(truncatedAlt, request);
                    }

                    var (util, offset) = LayoutHelper.CalculateMetrics(truncatedPrimary, request);
                    decimal? ratio;
                    string? truncDesc;

                    if (target.Value <= 1)
                    {
                        truncatedAlt = truncatedPrimary;
                        ratio = 0.0m;
                        truncDesc = "直立柱通缝（无错缝咬合）";
                    }
                    else
                    {
                        ratio = truncatedAlt is not null
                            ? RecipeGeometry.CalculateInterlockingRatio(truncatedPrimary.Placements, truncatedAlt.Placements, request.BoxLengthMm, request.BoxWidthMm)
                            : c.InterlockingRatio;

                        truncDesc = c.InterlockingDescription;
                        if (request.LayerRuleKind == LayerRuleKind.Alternating)
                        {
                            if ((ratio ?? 0m) <= 0.0m)
                            {
                                truncDesc = "直立柱通缝（无错缝咬合）";
                            }
                            else if ((ratio ?? 0m) < 0.30m && truncDesc != null && truncDesc.Contains("互锁"))
                            {
                                truncDesc = truncDesc.Replace("互锁", "弱咬合");
                            }
                            else if ((ratio ?? 0m) >= 0.30m && truncDesc != null && truncDesc.Contains("弱咬合"))
                            {
                                truncDesc = truncDesc.Replace("弱咬合", "互锁");
                            }
                        }
                    }

                    return c with
                    {
                        Pattern = truncatedPrimary,
                        AlternatePattern = truncatedAlt,
                        InterlockingRatio = ratio,
                        InterlockingDescription = truncDesc,
                        Metadata = c.Metadata with
                        {
                            AreaUtilizationRatio = util,
                            CenterOfMassOffsetMm = offset,
                        },
                    };
                }).Where(c => LayoutHelper.ValidatePhysics(c.Pattern, request) && (c.AlternatePattern == null || LayoutHelper.ValidatePhysics(c.AlternatePattern, request))).ToList();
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

        // 5. 确定性综合排序（消除帕累托倒错，外周标签朝外与层排布规则同为一等公民）：
        if (request.LayerRuleKind == LayerRuleKind.Alternating)
        {
            var maxBoxCount = matched.Count > 0 ? matched.Max(c => c.Pattern.Placements.Count) : 0;
            var capacityThreshold = Math.Max(1, Math.Min(maxBoxCount - 1, (int)Math.Ceiling(maxBoxCount * 0.8m)));
            return matched
                // 1. 容量分层：近满载方案优先排在第 0 梯队
                .OrderBy(c => c.Pattern.Placements.Count >= capacityThreshold ? 0 : 1)
                // 2. 标签朝外零缺陷优先门限（当 enforceOutwardLabels 开启时，双层 100% 全朝外方案优先排在第 0 梯队）
                .ThenBy(c => enforceOutwardLabels
                    ? ((CountInwardPerimeterBoxes(c.Pattern, request.BoxLengthMm, request.BoxWidthMm) +
                        (c.AlternatePattern != null ? CountInwardPerimeterBoxes(c.AlternatePattern, request.BoxLengthMm, request.BoxWidthMm) : 0)) == 0 ? 0 : 1)
                    : 0)
                // 3. 错缝搭接率门限（>= 30% 优先）
                .ThenBy(c => (c.InterlockingRatio ?? 0m) >= 0.30m ? 0 : 1)
                // 4. 外周未朝外箱数（主层与交替层之和）升序（一等公民严格落实）
                .ThenBy(c => enforceOutwardLabels
                    ? (CountInwardPerimeterBoxes(c.Pattern, request.BoxLengthMm, request.BoxWidthMm) +
                       (c.AlternatePattern != null ? CountInwardPerimeterBoxes(c.AlternatePattern, request.BoxLengthMm, request.BoxWidthMm) : 0))
                    : 0)
                // 5. 错缝搭接率降序
                .ThenByDescending(c => c.InterlockingRatio ?? 0m)
                // 6. 箱数降序
                .ThenByDescending(c => c.Pattern.Placements.Count)
                // 7. 面积利用率降序
                .ThenByDescending(c => c.Metadata.AreaUtilizationRatio)
                // 8. 偏心距与空白面积
                .ThenBy(c => c.Metadata.CenterOfMassOffsetMm)
                .ThenBy(c => LayoutHelper.BlankArea(c.Pattern, request))
                .ThenBy(c => c.Metadata.StrategyKey, StringComparer.Ordinal)
                .ToArray();
        }

        if (enforceOutwardLabels)
        {
            var maxBoxCount = matched.Count > 0 ? matched.Max(c => c.Pattern.Placements.Count) : 0;
            var capacityThreshold = Math.Max(1, Math.Min(maxBoxCount - 1, (int)Math.Ceiling(maxBoxCount * 0.8m)));
            return matched
                // 容量分层：近满载方案（>= capacityThreshold）优先排在第 0 梯队，避免极低利用率方案反客为主
                .OrderBy(c => c.Pattern.Placements.Count >= capacityThreshold ? 0 : 1)
                .ThenBy(c => CountInwardPerimeterBoxes(c.Pattern, request.BoxLengthMm, request.BoxWidthMm))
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
