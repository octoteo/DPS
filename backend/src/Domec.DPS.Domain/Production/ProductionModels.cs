using Domec.DPS.Domain.Common;
using Domec.DPS.Domain.Recipes;

namespace Domec.DPS.Domain.Production;

public enum BatchStatus
{
    Planned,
    Active,
    Completed,
    Cancelled,
}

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
}

public enum BoxFlowStage
{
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

public enum BoxFlowBlockReason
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
    decimal PackagingMaterialHeightMm = 0m)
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
                "A new production binding requires an immutable Published RecipeVersion.");
        }
        if (recipe.Publication.Eligibility.Status != ProductionEligibilityStatus.Eligible)
        {
            throw new DomainRuleException(
                "EligibleRecipeRequiredForProduction",
                $"RecipeVersion '{recipe.Id}' is {recipe.Publication.Eligibility.Status} and cannot create new production work.");
        }
        if (recipe.Publication.Layout.TotalBoxes < 1 || string.IsNullOrWhiteSpace(recipe.Publication.ContentHash))
        {
            throw new DomainRuleException(
                "InvalidRecipeProductionSnapshot",
                "The published RecipeVersion must contain a non-empty frozen layout and ContentHash.");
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
            dependencies.PackagingMaterial.HeightMm);
    }
}

public sealed record PalletPlacement(
    int GlobalSequence,
    int LayerNumber,
    Guid PlacementId,
    DateTimeOffset CommittedAt);

