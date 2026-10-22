using System.Text.Json.Serialization;

namespace Domec.DPS.Contracts.Recipes;

[JsonConverter(typeof(JsonStringEnumConverter<RecipeLifecycle>))]
public enum RecipeLifecycle
{
    Draft,
    ReviewReady,
    Approved,
    Published,
    NeedsRevalidation,
    Disabled,
}

[JsonConverter(typeof(JsonStringEnumConverter<LayerRuleKind>))]
public enum LayerRuleKind
{
    SinglePatternRepeat,
    Alternating,
}

[JsonConverter(typeof(JsonStringEnumConverter<BoxRotation>))]
public enum BoxRotation
{
    Deg0 = 0,
    Deg90 = 90,
    Deg180 = 180,
    Deg270 = 270,
}

[JsonConverter(typeof(JsonStringEnumConverter<RecipeValidationSeverity>))]
public enum RecipeValidationSeverity
{
    Blocking,
    Warning,
    NotEvaluated,
}

[JsonConverter(typeof(JsonStringEnumConverter<ProductionEligibilityStatus>))]
public enum ProductionEligibilityStatus
{
    Eligible,
    Ineligible,
    NotEvaluated,
}

public sealed record BoxPlacementPayload(
    Guid PlacementId,
    int Sequence,
    decimal XMm,
    decimal YMm,
    BoxRotation Rotation,
    string LabelFace);

public sealed record LayerPatternPayload(
    string Key,
    IReadOnlyList<BoxPlacementPayload> Placements);

public sealed record LayerRulePayload(
    LayerRuleKind Kind,
    string PrimaryPatternKey,
    string? AlternatePatternKey,
    int LayerCount);

public sealed record RecipeSaveDraftPayload(
    Guid? RecipeVersionId,
    Guid? RecipeId,
    RecipeLifecycle Lifecycle,
    string Code,
    string Name,
    Guid FinishedMaterialId,
    Guid PackagingMaterialId,
    decimal? NominalPackedUnitWeightKg,
    IReadOnlyList<LayerPatternPayload> Patterns,
    LayerRulePayload LayerRule);

public sealed record RecipeCreateRevisionPayload(Guid SourceRecipeVersionId);

public sealed record RecipePublishPayload(Guid RecipeVersionId);

public sealed record AutoLayoutRequest(
    Guid PackagingMaterialId,
    decimal GapMm,
    string LabelFace,
    int? TargetBoxesPerLayer = null,
    LayerRuleKind LayerRuleKind = LayerRuleKind.SinglePatternRepeat);

public sealed record BoxPlacementResponse(
    Guid PlacementId,
    int Sequence,
    decimal XMm,
    decimal YMm,
    BoxRotation Rotation,
    string LabelFace);

public sealed record LayerPatternResponse(
    string Key,
    IReadOnlyList<BoxPlacementResponse> Placements);

public sealed record LayerRuleResponse(
    LayerRuleKind Kind,
    string PrimaryPatternKey,
    string? AlternatePatternKey,
    int LayerCount);

public sealed record AutoLayoutCandidateResponse(
    string Key,
    int BoxCount,
    IReadOnlyList<BoxPlacementResponse> Placements,
    string? DisplayName = null,
    string? TopologyFamily = null,
    decimal? AreaUtilizationRatio = null,
    decimal? CenterOfMassOffsetMm = null,
    IReadOnlyList<string>? Diagnostics = null,
    IReadOnlyList<BoxPlacementResponse>? AlternatePlacements = null,
    decimal? InterlockingRatio = null,
    string? InterlockingDescription = null);

public sealed record AutoLayoutResponse(
    Guid PackagingMaterialId,
    long PackagingMaterialVersion,
    IReadOnlyList<AutoLayoutCandidateResponse> Candidates);

public sealed record MaterialRevisionSnapshotResponse(
    Guid MaterialId,
    long Version,
    string Code,
    string Name,
    string Kind,
    string Status);

public sealed record PackagingMaterialRevisionSnapshotResponse(
    Guid MaterialId,
    long Version,
    string Code,
    string Name,
    string Kind,
    string Status,
    decimal LengthMm,
    decimal WidthMm,
    decimal HeightMm,
    bool EnabledForPalletizing,
    string? LabelFace = null);

public sealed record CapabilityRevisionSnapshotResponse(
    Guid ProfileId,
    long Revision,
    long Version,
    string DimensionPolicy,
    decimal MinLengthMm,
    decimal MaxLengthMm,
    decimal MinWidthMm,
    decimal MaxWidthMm,
    decimal MinHeightMm,
    decimal MaxHeightMm);

public sealed record RecipeDependencySnapshotResponse(
    MaterialRevisionSnapshotResponse FinishedMaterial,
    PackagingMaterialRevisionSnapshotResponse PackagingMaterial,
    CapabilityRevisionSnapshotResponse OperationalCapability);

public sealed record PalletSpecificationSnapshotResponse(
    string Version,
    decimal UsableLengthMm,
    decimal UsableWidthMm,
    decimal MaximumHeightMm,
    decimal MaximumLoadKg);

public sealed record RecipeConstraintSnapshotResponse(
    string? GripperAndLabelRulesVersion,
    IReadOnlyList<string> AllowedLabelFaces,
    decimal? MinimumSupportRatio,
    decimal? MaximumCenterOfMassOffsetMm,
    PalletSpecificationSnapshotResponse? PalletSpecification,
    decimal? MinimumBoxGapMm = null);

public sealed record ExpandedBoxPlacementResponse(
    int GlobalSequence,
    int LayerNumber,
    string PatternKey,
    Guid PlacementId,
    int LayerSequence,
    decimal XMm,
    decimal YMm,
    decimal ZMm,
    BoxRotation Rotation,
    string LabelFace);

public sealed record ExpandedPalletLayoutResponse(
    decimal NominalPalletLengthMm,
    decimal NominalPalletWidthMm,
    int LayerCount,
    int TotalBoxes,
    decimal TotalHeightMm,
    IReadOnlyList<ExpandedBoxPlacementResponse> Placements);

public sealed record RecipeValidationIssueResponse(
    string Code,
    RecipeValidationSeverity Severity,
    string Path,
    string Message);

public sealed record ProductionEligibilityResponse(
    ProductionEligibilityStatus Status,
    IReadOnlyList<string> ReasonCodes);

public sealed record RecipePublicationResponse(
    string RuleSetVersion,
    RecipeDependencySnapshotResponse Dependencies,
    RecipeConstraintSnapshotResponse Constraints,
    ExpandedPalletLayoutResponse Layout,
    IReadOnlyList<RecipeValidationIssueResponse> Issues,
    ProductionEligibilityResponse ProductionEligibility,
    string ContentHash);

public sealed record RecipeVersionSummaryResponse(
    Guid Id,
    Guid RecipeId,
    long Revision,
    long Version,
    string Code,
    string Name,
    RecipeLifecycle Lifecycle,
    string FinishedMaterialCode,
    string PackagingMaterialCode,
    int LayerCount,
    int BoxesPerLayer,
    int TotalBoxes,
    decimal? NominalPackedUnitWeightKg,
    ProductionEligibilityResponse ProductionEligibility,
    string? ContentHash,
    DateTimeOffset UpdatedAt);

public sealed record RecipeVersionPageResponse(
    IReadOnlyList<RecipeVersionSummaryResponse> Items,
    int Page,
    int PageSize,
    int Total);

public sealed record RecipeVersionResponse(
    Guid Id,
    Guid RecipeId,
    long Revision,
    long Version,
    string Code,
    string Name,
    RecipeLifecycle Lifecycle,
    Guid FinishedMaterialId,
    Guid PackagingMaterialId,
    decimal? NominalPackedUnitWeightKg,
    IReadOnlyList<LayerPatternResponse> Patterns,
    LayerRuleResponse LayerRule,
    RecipePublicationResponse? Publication,
    RecipePublicationResponse? CurrentEvaluation,
    string CreatedBy,
    string? PublishedBy,
    string? PublishReason,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    DateTimeOffset? PublishedAt);

public sealed record RecipeVersionChanged(
    Guid RecipeVersionId,
    Guid RecipeId,
    long Revision,
    long Version,
    RecipeLifecycle Lifecycle,
    ProductionEligibilityStatus ProductionEligibility,
    string? ContentHash,
    DateTimeOffset UpdatedAt);
