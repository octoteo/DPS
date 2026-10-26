namespace Domec.DPS.Domain.Recipes;

/// <summary>
/// 自适应配方匹配上下文环境。
/// 封装目标测量几何尺寸、物理容差、旋转等价开关及扩展工况参数。
/// </summary>
public sealed record RecipeMatchingContext
{
    /// <summary>
    /// 目标测量长度（mm）。
    /// </summary>
    public decimal? TargetLengthMm { get; init; }

    /// <summary>
    /// 目标测量宽度（mm）。
    /// </summary>
    public decimal? TargetWidthMm { get; init; }

    /// <summary>
    /// 目标测量高度（mm）。
    /// </summary>
    public decimal? TargetHeightMm { get; init; }

    /// <summary>
    /// 几何尺寸工业容差（mm），默认 ±5.0mm。
    /// </summary>
    public decimal ToleranceMm { get; init; } = 5.0m;

    /// <summary>
    /// 是否允许水平 90° 旋转等价性匹配（长宽互换），默认 true。
    /// </summary>
    public bool AllowHorizontalRotation { get; init; } = true;

    /// <summary>
    /// 是否在无几何匹配候选时，安全回退到默认配方与最高版本（保持既有业务兼容）。
    /// </summary>
    public bool FallbackToDefaultIfNoMatch { get; init; } = true;

    /// <summary>
    /// 目标物料称重毛重（kg，预留扩展点）。
    /// </summary>
    public decimal? TargetGrossWeightKg { get; init; }

    /// <summary>
    /// 目标托盘规格编码（如 "1200x1000", 预留扩展点）。
    /// </summary>
    public string? TargetPalletSpecificationCode { get; init; }

    /// <summary>
    /// 目标工位最大限高（mm，预留扩展点）。
    /// </summary>
    public decimal? TargetMaxHeightMm { get; init; }

    /// <summary>
    /// 机械手抓手工具类型标识（预留扩展点）。
    /// </summary>
    public string? GripperToolType { get; init; }

    /// <summary>
    /// 自定义扩展元数据字典。
    /// </summary>
    public IReadOnlyDictionary<string, object>? CustomAttributes { get; init; }

    /// <summary>
    /// 是否具备有效的三维目标尺寸。
    /// </summary>
    public bool HasTargetDimensions =>
        TargetLengthMm is > 0 && TargetWidthMm is > 0 && TargetHeightMm is > 0;

    /// <summary>
    /// 便捷工厂方法：由基础长宽高构建上下文。
    /// </summary>
    public static RecipeMatchingContext FromDimensions(
        decimal? lengthMm,
        decimal? widthMm,
        decimal? heightMm,
        decimal toleranceMm = 5.0m,
        bool allowHorizontalRotation = true,
        bool fallbackToDefaultIfNoMatch = true) => new()
    {
        TargetLengthMm = lengthMm,
        TargetWidthMm = widthMm,
        TargetHeightMm = heightMm,
        ToleranceMm = toleranceMm,
        AllowHorizontalRotation = allowHorizontalRotation,
        FallbackToDefaultIfNoMatch = fallbackToDefaultIfNoMatch
    };
}

/// <summary>
/// 单项配方匹配规则评估结果值对象。
/// </summary>
public sealed record RecipeMatchResult(
    bool IsMatch,
    decimal Score,
    string RuleName,
    string? Reason = null,
    decimal DimensionalDeviationMm = 0m)
{
    public static RecipeMatchResult Pass(string ruleName, decimal score, decimal deviationMm = 0m, string? reason = null) =>
        new(true, score, ruleName, reason, deviationMm);

    public static RecipeMatchResult Reject(string ruleName, string reason) =>
        new(false, 0m, ruleName, reason);

    public static RecipeMatchResult Neutral(string ruleName, string? reason = null) =>
        new(true, 1.0m, ruleName, reason ?? "不适用或无约束，中立放行");
}

/// <summary>
/// 配方自适应匹配规则契约接口（遵循开闭原则 OCP）。
/// 实现类负责提供工艺过滤与量化评分。
/// </summary>
public interface IRecipeMatchingRule
{
    /// <summary>
    /// 规则执行优先级（数值越小越优先执行）。
    /// </summary>
    int Priority { get; }

    /// <summary>
    /// 规则唯一中文可辨识名称。
    /// </summary>
    string Name { get; }

    /// <summary>
    /// 评估候选配方是否满足本规则，并给出匹配得分与偏差。
    /// </summary>
    /// <param name="recipe">待评估已发布配方版本。</param>
    /// <param name="context">匹配上下文环境。</param>
    /// <returns>规则评估匹配结果。</returns>
    RecipeMatchResult Evaluate(RecipeVersion recipe, RecipeMatchingContext context);
}
