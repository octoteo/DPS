using Domec.DPS.Domain.Common;
using Domec.DPS.Domain.Recipes;

namespace Domec.DPS.Domain.Production;

public enum PalletStationState
{
    Empty,
    Active,
    Full,
    Clearing,
    Reconciling,
    Blocked,
}

public enum PalletCycleStatus
{
    Active,
    Clearing,
    Completed,
    ForceEnded,
    Terminated,

    /// <summary>
    /// 软删除：业务行保留以维持追溯，但不再参与生产统计与台账默认视图。
    ///
    /// 存在理由（Why）：生产单据是追溯链条上的事实，物理删除会丢失“曾有这笔作业”的证据。
    /// 软删除让操作员能清理误开的废弃单，同时保住被删除人/时间/原因的可审计事实。
    /// </summary>
    Deleted,
}

public enum LabelSource
{
    MesSync,
    ExcelImport,
    LineScan,
    Manual,
}

public enum LabelStatus
{
    Created,
    InProgress,
    Completed,
    Ng,
    Voided,
}

public enum LinePassStage
{
    Idle,
    Identified,
    Weighing,
    Judged,
    Weighed,
    RejectedNg,
    Routing,
    RouteCommitted,
    Routed,
    Picking,
    HeldByRobot,
    Placing,
    Placed,
    Blocked,
}

public enum LabelBlockReason
{
    WeightEvidenceInvalid,
    WeightPolicyUnconfigured,
    WeightBaselineMissing,
    ScaleResultUnknown,
    CompletionConflict,
    RouteIdentityMismatch,
    RouteReadFailed,
    RoutePolicyUnconfigured,
    RouteDomainUnavailable,
    RouteCompletionConflict,
    PickIdentityMismatch,
    RobotBusy,
    PickFailed,
    PlaceTargetUnavailable,
    PlaceFailed,

    /// <summary>S2 分流时工位状态持续变化，有界重选次数耗尽；已按人工旁路放行，需人工核对工位台账。</summary>
    RouteReselectionExhausted,
}

public enum RobotTaskStatus
{
    Planned,
    Submitted,
    Executing,
    Done,
    Failed,
    Unknown,
}

public sealed record PalletPositionSnapshot(
    int GlobalSequence,
    int LayerNumber,
    Guid PlacementId,
    int LayerSequence,
    decimal XMm,
    decimal YMm,
    decimal ZMm,
    BoxRotation Rotation,
    string LabelFace);

public sealed record RecipeProductionSnapshot(
    Guid RecipeVersionId,
    Guid RecipeId,
    long RecipeRevision,
    long RecipeVersion,
    string RecipeCode,
    string RecipeName,
    Guid FinishedMaterialId,
    long FinishedMaterialVersion,
    string FinishedMaterialCode,
    Guid PackagingMaterialId,
    long PackagingMaterialVersion,
    string PackagingMaterialCode,
    int LayerCount,
    int TotalBoxes,
    decimal? NominalPackedUnitWeightKg,
    string ContentHash,
    string RuleSetVersion,
    IReadOnlyList<PalletPositionSnapshot> Positions,
    decimal PackagingMaterialLengthMm = 0m,
    decimal PackagingMaterialWidthMm = 0m,
    decimal PackagingMaterialHeightMm = 0m,
    string? FinishedMaterialName = null)
{
    public static RecipeProductionSnapshot Capture(RecipeVersion recipe)
    {
        ArgumentNullException.ThrowIfNull(recipe);
        if (recipe.Publication is not null && recipe.Publication.RuleSetVersion != RecipeGeometry.RuleSetVersion)
            throw new DomainRuleException("RecipeRuleSetRevalidationRequired", "配方尚未通过当前物理规则验证，请创建新修订并重新发布。");
        if (recipe.Lifecycle != RecipeLifecycle.Published || recipe.Publication is null)
        {
            throw new DomainRuleException(
                "PublishedRecipeRequiredForProduction",
                "新的生产作业绑定要求配方版本必须处于不可变的「已发布」生命周期状态。");
        }
        if (recipe.Publication.Layout.TotalBoxes < 1 || string.IsNullOrWhiteSpace(recipe.Publication.ContentHash))
        {
            throw new DomainRuleException(
                "InvalidRecipeProductionSnapshot",
                "已发布的配方版本必须包含非空的固化垛型布局与内容哈希值。");
        }

        var dependencies = recipe.Publication.Dependencies;
        return new RecipeProductionSnapshot(
            recipe.Id,
            recipe.RecipeId,
            recipe.Revision,
            recipe.Version,
            recipe.Definition.Code,
            recipe.Definition.Name,
            dependencies.FinishedMaterial.MaterialId,
            dependencies.FinishedMaterial.Version,
            dependencies.FinishedMaterial.Code,
            dependencies.PackagingMaterial.MaterialId,
            dependencies.PackagingMaterial.Version,
            dependencies.PackagingMaterial.Code,
            recipe.Publication.Layout.LayerCount,
            recipe.Publication.Layout.TotalBoxes,
            recipe.Definition.NominalPackedUnitWeightKg,
            recipe.Publication.ContentHash,
            recipe.Publication.RuleSetVersion,
            recipe.Publication.Layout.Placements.Select(position => new PalletPositionSnapshot(
                position.GlobalSequence,
                position.LayerNumber,
                position.PlacementId,
                position.LayerSequence,
                position.XMm,
                position.YMm,
                position.ZMm,
                position.Rotation,
                position.LabelFace)).ToArray(),
            dependencies.PackagingMaterial.LengthMm,
            dependencies.PackagingMaterial.WidthMm,
            dependencies.PackagingMaterial.HeightMm,
            dependencies.FinishedMaterial.Name);
    }
}

public sealed record PalletPlacement(
    int GlobalSequence,
    int LayerNumber,
    Guid PlacementId,
    DateTimeOffset CommittedAt);
