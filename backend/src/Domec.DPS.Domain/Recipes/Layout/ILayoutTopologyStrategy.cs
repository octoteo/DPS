namespace Domec.DPS.Domain.Recipes.Layout;

/// <summary>
/// 码垛排布拓扑族系枚举。
/// </summary>
public enum LayoutTopologyFamily
{
    /// <summary>
    /// 全向单块正交网格（全横或全竖）。
    /// </summary>
    OrthogonalGrid,

    /// <summary>
    /// 二分正交切分（横向切分或纵向切分）。
    /// </summary>
    GuillotineCut,

    /// <summary>
    /// 风车互锁（对角对调互锁或四象限旋转风车）。
    /// </summary>
    PinwheelInterlock,

    /// <summary>
    /// 工字型或回字型外周环绕。
    /// </summary>
    PerimeterFrame,

    /// <summary>
    /// 复合自适应排布。
    /// </summary>
    CustomComposite,
}

/// <summary>
/// 排布候选自描述元数据。
/// </summary>
public sealed record LayoutCandidateMetadata(
    string StrategyKey,
    string DisplayName,
    LayoutTopologyFamily Family,
    decimal AreaUtilizationRatio,
    decimal CenterOfMassOffsetMm,
    IReadOnlyList<string> Diagnostics);

/// <summary>
/// 带有工艺元数据与成对互锁图样的图层排布模式。
/// </summary>
public sealed record GeneratedLayoutPattern(
    LayerPattern Pattern,
    LayoutCandidateMetadata Metadata,
    LayerPattern? AlternatePattern = null,
    decimal? InterlockingRatio = null,
    string? InterlockingDescription = null);

/// <summary>
/// 码垛图层排布拓扑算子接口。
/// 遵循开闭原则（OCP），新增排布算法只需实现本接口并注册进引擎。
/// </summary>
public interface ILayoutTopologyStrategy
{
    string StrategyKey { get; }
    string DisplayName { get; }
    LayoutTopologyFamily Family { get; }
    bool IsApplicable(AutoLayoutRequest context);
    IEnumerable<GeneratedLayoutPattern> Generate(AutoLayoutRequest context);
}
