namespace Domec.DPS.Domain.Recipes;

/// <summary>
/// 码垛配方自适应多维特征匹配器。
/// 基于可扩展的 IRecipeMatchingRule 规则链体系，支持几何容差、90° 旋转等价、多候选评分优选与优雅降级。
/// 同时保留原有静态方法签名以 100% 保持向后兼容。
/// </summary>
public sealed class AdaptiveRecipeResolver
{
    private readonly IReadOnlyList<IRecipeMatchingRule> _rules;

    /// <summary>
    /// 默认全局共享实例（内置默认的 GeometricToleranceAndRotationRule）。
    /// </summary>
    public static AdaptiveRecipeResolver Default { get; } = new([new GeometricToleranceAndRotationRule()]);

    public AdaptiveRecipeResolver(IEnumerable<IRecipeMatchingRule> rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        _rules = rules.OrderBy(r => r.Priority).ToList();
    }

    /// <summary>
    /// 核心匹配实例方法：接收全功能上下文并依据规则链求解最优配方。
    /// </summary>
    public RecipeVersion? Resolve(IEnumerable<RecipeVersion> recipes, RecipeMatchingContext context)
    {
        ArgumentNullException.ThrowIfNull(recipes);
        ArgumentNullException.ThrowIfNull(context);

        var published = recipes.Where(r => r.Lifecycle == RecipeLifecycle.Published).ToList();
        if (published.Count == 0)
        {
            return null;
        }

        // 1. 规则链硬性过滤与多规则综合评分评估
        var evaluations = new List<(RecipeVersion Recipe, decimal TotalScore, decimal TotalDeviation)>();

        foreach (var recipe in published)
        {
            var isPassed = true;
            decimal totalScore = 0m;
            decimal totalDev = 0m;

            foreach (var rule in _rules)
            {
                var result = rule.Evaluate(recipe, context);
                if (!result.IsMatch)
                {
                    isPassed = false;
                    break;
                }
                totalScore += result.Score;
                totalDev += result.DimensionalDeviationMm;
            }

            if (isPassed)
            {
                evaluations.Add((recipe, totalScore, totalDev));
            }
        }

        // 2. 若存在通过规则过滤的候选，执行多目标综合最优排序（Pareto 优选）
        if (evaluations.Count > 0 && context.HasTargetDimensions)
        {
            return evaluations
                .OrderByDescending(e => e.TotalScore)               // 1. 规则综合得分最高优先
                .ThenBy(e => e.TotalDeviation)                     // 2. 几何偏差总和（曼哈顿距离）最小优先
                .ThenByDescending(e => e.Recipe.IsDefault)         // 3. 默认配方标记优先
                .ThenByDescending(e => e.Recipe.Revision)          // 4. 修订版本号最新优先
                .ThenBy(e => e.Recipe.Id)                          // 5. 确定性稳定决胜
                .Select(e => e.Recipe)
                .FirstOrDefault();
        }

        // 3. 无法匹配几何尺寸或未指定尺寸时，按业务规则挑选默认配方与最高修订版本
        if (context.FallbackToDefaultIfNoMatch || !context.HasTargetDimensions)
        {
            return published
                .OrderByDescending(r => r.IsDefault)
                .ThenByDescending(r => r.Revision)
                .ThenBy(r => r.Id)
                .FirstOrDefault();
        }

        return null;
    }

    #region 既有静态 API 向后兼容外观 (100% Backward Compatibility)

    /// <summary>
    /// 既有静态方法外观重载：
    /// 保持完全相同的参数列表与调用语义，内部委托给默认解析器实例。
    /// 默认采用工业 ±5mm 容差与水平 90° 旋转等价匹配。
    /// </summary>
    public static RecipeVersion? SelectBestRecipe(
        IEnumerable<RecipeVersion> recipes,
        decimal? targetLengthMm = null,
        decimal? targetWidthMm = null,
        decimal? targetHeightMm = null)
    {
        var context = RecipeMatchingContext.FromDimensions(targetLengthMm, targetWidthMm, targetHeightMm);
        return Default.Resolve(recipes, context);
    }

    /// <summary>
    /// 高级静态重载：支持显式指定匹配上下文。
    /// </summary>
    public static RecipeVersion? SelectBestRecipe(
        IEnumerable<RecipeVersion> recipes,
        RecipeMatchingContext context)
    {
        return Default.Resolve(recipes, context);
    }

    #endregion
}
