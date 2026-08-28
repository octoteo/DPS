namespace Domec.DPS.Domain.Recipes;

public enum RecipeLifecycle
{
    Draft,
    ReviewReady,
    Approved,
    Published,
    NeedsRevalidation,
    Disabled,
}

public enum LayerRuleKind
{
    SinglePatternRepeat,
    Alternating,
}

public enum BoxRotation
{
    Deg0 = 0,
    Deg90 = 90,
    Deg180 = 180,
    Deg270 = 270,
}

public enum RecipeValidationSeverity
{
    Blocking,
    Warning,
    NotEvaluated,
}

public enum ProductionEligibilityStatus
{
    Eligible,
    Ineligible,
    NotEvaluated,
}

public sealed record BoxPlacement(
    Guid PlacementId,
    int Sequence,
    decimal XMm,
    decimal YMm,
    BoxRotation Rotation,
    string LabelFace);

public sealed record LayerPattern(
    string Key,
    IReadOnlyList<BoxPlacement> Placements);

public sealed record LayerRule(
    LayerRuleKind Kind,
    string PrimaryPatternKey,
    string? AlternatePatternKey,
    int LayerCount);

public sealed record RecipeDefinition(
    string Code,
    string Name,
    Guid FinishedMaterialId,
    Guid PackagingMaterialId,
    decimal? NominalPackedUnitWeightKg,
    IReadOnlyList<LayerPattern> Patterns,
    LayerRule LayerRule);

public sealed record MaterialRevisionSnapshot(
    Guid MaterialId,
    long Version,
    string Code,
    string Name,
    string Kind,
    string Status);

public sealed record PackagingMaterialRevisionSnapshot(
    Guid MaterialId,
    long Version,
    string Code,
    string Name,
    string Kind,
    string Status,
    decimal LengthMm,
    decimal WidthMm,
    decimal HeightMm,
    bool EnabledForPalletizing);

public sealed record CapabilityRevisionSnapshot(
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

public sealed record RecipeDependencySnapshot(
    MaterialRevisionSnapshot FinishedMaterial,
    PackagingMaterialRevisionSnapshot PackagingMaterial,
    CapabilityRevisionSnapshot OperationalCapability);

public sealed record PalletSpecificationSnapshot(
    string Version,
    decimal UsableLengthMm,
    decimal UsableWidthMm,
    decimal MaximumHeightMm,
    decimal MaximumLoadKg);

public sealed record RecipeSiteConstraints(
    string? GripperAndLabelRulesVersion,
    IReadOnlyList<string> AllowedLabelFaces,
    decimal? MinimumSupportRatio,
    decimal? MaximumCenterOfMassOffsetMm,
    PalletSpecificationSnapshot? PalletSpecification)
{
    public static RecipeSiteConstraints Unconfigured { get; } = new(
        null,
        [],
        null,
        null,
        null);
}

public sealed record ExpandedBoxPlacement(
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

public sealed record ExpandedPalletLayout(
    decimal NominalPalletLengthMm,
    decimal NominalPalletWidthMm,
    int LayerCount,
    int TotalBoxes,
    decimal TotalHeightMm,
    IReadOnlyList<ExpandedBoxPlacement> Placements);

public sealed record RecipeValidationIssue(
    string Code,
    RecipeValidationSeverity Severity,
    string Path,
    string Message);

public sealed record ProductionEligibility(
    ProductionEligibilityStatus Status,
    IReadOnlyList<string> ReasonCodes);

public sealed record RecipeCompilationResult(
    ExpandedPalletLayout Layout,
    RecipeDependencySnapshot Dependencies,
    RecipeSiteConstraints SiteConstraints,
    string RuleSetVersion,
    IReadOnlyList<RecipeValidationIssue> Issues,
    ProductionEligibility Eligibility,
    string ContentHash)
{
    public bool HasBlockingIssues => Issues.Any(issue => issue.Severity == RecipeValidationSeverity.Blocking);
}

public sealed record AutoLayoutRequest(
    decimal PalletLengthMm,
    decimal PalletWidthMm,
    decimal BoxLengthMm,
    decimal BoxWidthMm,
    decimal GapMm,
    string LabelFace);
