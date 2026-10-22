using Domec.DPS.Application.Materials;
using Domec.DPS.Application.Recipes;
using Domec.DPS.Contracts;
using Domec.DPS.Contracts.Recipes;
using Domec.DPS.Domain.Common;
using Domec.DPS.Domain.Materials;
using Domec.DPS.Domain.Recipes;
using Microsoft.AspNetCore.Mvc;
using ContractRecipes = Domec.DPS.Contracts.Recipes;
using DomainRecipeLifecycle = Domec.DPS.Domain.Recipes.RecipeLifecycle;

namespace Domec.DPS.Server.Endpoints;

internal static class RecipeEndpoints
{
    public static IEndpointRouteBuilder MapRecipeEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/v1/recipes", GetPageAsync)
            .WithTags("Recipes")
            .Produces<RecipeVersionPageResponse>()
            .ProducesValidationProblem()
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .RequireAuthorization(Permissions.RecipeRead);
        endpoints.MapGet("/api/v1/recipes/layout-candidates", GetLayoutCandidatesAsync)
            .WithTags("Recipes")
            .Produces<AutoLayoutResponse>()
            .ProducesValidationProblem()
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .RequireAuthorization(Permissions.RecipeEdit);
        endpoints.MapGet("/api/v1/recipes/{recipeVersionId:guid}", GetVersionAsync)
            .WithTags("Recipes")
            .Produces<RecipeVersionResponse>()
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .RequireAuthorization(Permissions.RecipeRead);
        return endpoints;
    }

    private static async Task<IResult> GetPageAsync(
        int? page,
        int? pageSize,
        string? lifecycle,
        string? search,
        IRecipeRepository repository,
        IRecipeCompilationService compilationService,
        IMaterialRepository materialRepository,
        CancellationToken cancellationToken)
    {
        var requestedPage = page ?? 1;
        var requestedPageSize = pageSize ?? 50;
        var errors = new Dictionary<string, string[]>();
        if (requestedPage < 1) errors["page"] = ["page must be greater than or equal to 1."];
        if (requestedPageSize is < 1 or > 200) errors["pageSize"] = ["pageSize must be between 1 and 200."];
        if (search?.Length > 128) errors["search"] = ["search must not exceed 128 characters."];
        DomainRecipeLifecycle? parsedLifecycle = null;
        if (!string.IsNullOrWhiteSpace(lifecycle))
        {
            if (Enum.TryParse<DomainRecipeLifecycle>(lifecycle, ignoreCase: false, out var parsed))
            {
                parsedLifecycle = parsed;
            }
            else
            {
                errors["lifecycle"] = ["lifecycle is invalid."];
            }
        }
        if (errors.Count > 0) return Results.ValidationProblem(errors);

        var result = await repository.ReadPageAsync(
            new RecipeVersionQuery(requestedPage, requestedPageSize, parsedLifecycle, search),
            cancellationToken).ConfigureAwait(false);
        var items = new List<RecipeVersionSummaryResponse>(result.Items.Count);
        foreach (var recipe in result.Items)
        {
            var evaluation = await TryCompileAsync(recipe, compilationService, cancellationToken).ConfigureAwait(false);
            string? finishedMaterialCode = null;
            string? packagingMaterialCode = null;
            if (evaluation.Compilation is null && recipe.Publication is null)
            {
                finishedMaterialCode = await ResolveMaterialCodeAsync(
                    recipe.Definition.FinishedMaterialId,
                    materialRepository,
                    cancellationToken).ConfigureAwait(false);
                packagingMaterialCode = await ResolveMaterialCodeAsync(
                    recipe.Definition.PackagingMaterialId,
                    materialRepository,
                    cancellationToken).ConfigureAwait(false);
            }
            items.Add(RecipeContractMapper.Summary(
                recipe,
                evaluation.Compilation,
                evaluation.FailureCode,
                finishedMaterialCode,
                packagingMaterialCode));
        }
        return Results.Ok(new RecipeVersionPageResponse(items, result.Page, result.PageSize, result.Total));
    }

    private static async Task<IResult> GetVersionAsync(
        Guid recipeVersionId,
        IRecipeRepository repository,
        IRecipeCompilationService compilationService,
        CancellationToken cancellationToken)
    {
        var recipe = await repository.FindAsync(recipeVersionId, cancellationToken).ConfigureAwait(false);
        if (recipe is null) return Results.NotFound();
        var evaluation = await TryCompileAsync(recipe, compilationService, cancellationToken).ConfigureAwait(false);
        return Results.Ok(RecipeContractMapper.Version(recipe, evaluation.Compilation));
    }

    private static async Task<IResult> GetLayoutCandidatesAsync(
        Guid packagingMaterialId,
        decimal? gapMm,
        string? labelFace,
        int? targetBoxesPerLayer,
        bool? allowFallback,
        bool? enforceOutwardLabels,
        [FromQuery] ContractRecipes.LayerRuleKind? layerRuleKind,
        IMaterialRepository materialRepository,
        IRecipeConstraintSource constraintSource,
        CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>();
        if (packagingMaterialId == Guid.Empty) errors["packagingMaterialId"] = ["packagingMaterialId is required."];
        var gap = gapMm ?? 0;
        if (gap is < 0 or > 500) errors["gapMm"] = ["gapMm must be between 0 and 500."];
        var label = labelFace?.Trim() ?? "Front";
        if (targetBoxesPerLayer is < 0 or > 100) errors["targetBoxesPerLayer"] = ["目标每层箱数必须在 1～100 之间（0 表示自动最大化）。"];
        if (targetBoxesPerLayer == 0) targetBoxesPerLayer = null;
        if (label.Length is 0 or > 32) errors["labelFace"] = ["labelFace must contain 1..32 characters."];
        if (errors.Count > 0) return Results.ValidationProblem(errors);

        var material = await materialRepository.FindAsync(packagingMaterialId, cancellationToken).ConfigureAwait(false);
        if (material is null || material.Kind != MaterialKind.Packaging ||
            material.LengthMm is null || material.WidthMm is null)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["packagingMaterialId"] = ["An existing Packaging Material with complete dimensions is required."],
            });
        }
        var constraints = await constraintSource.ReadAsync(cancellationToken).ConfigureAwait(false);
        var domainLayerRuleKind = layerRuleKind == ContractRecipes.LayerRuleKind.Alternating
            ? Domec.DPS.Domain.Recipes.LayerRuleKind.Alternating
            : Domec.DPS.Domain.Recipes.LayerRuleKind.SinglePatternRepeat;

        var results = Domec.DPS.Domain.Recipes.Layout.PalletLayoutEngine.Shared.Resolve(
            new Domec.DPS.Domain.Recipes.AutoLayoutRequest(
                constraints.PalletSpecification?.UsableLengthMm ?? RecipeCompiler.NominalPalletLengthMm,
                constraints.PalletSpecification?.UsableWidthMm ?? RecipeCompiler.NominalPalletWidthMm,
                material.LengthMm.Value,
                material.WidthMm.Value,
                Math.Max(gap, constraints.MinimumBoxGapMm ?? 0),
                material.LabelFace ?? label,
                targetBoxesPerLayer,
                domainLayerRuleKind),
            allowFallback: allowFallback ?? false,
            enforceOutwardLabels: enforceOutwardLabels ?? false);

        if (results.Count == 0)
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["layout"] = ["当前箱数、间隙与固有标签面约束下没有可用候选，请人工调整并校验。"] });

        return Results.Ok(new AutoLayoutResponse(
            material.Id,
            material.Version,
            results.Select(r => new AutoLayoutCandidateResponse(
                r.Pattern.Key,
                r.Pattern.Placements.Count,
                r.Pattern.Placements.Select(RecipeContractMapper.Placement).ToArray(),
                r.Metadata.DisplayName,
                r.Metadata.Family.ToString(),
                r.Metadata.AreaUtilizationRatio,
                r.Metadata.CenterOfMassOffsetMm,
                r.Metadata.Diagnostics.Count > 0 ? r.Metadata.Diagnostics.ToArray() : null,
                r.AlternatePattern?.Placements.Select(RecipeContractMapper.Placement).ToArray(),
                r.InterlockingRatio,
                r.InterlockingDescription)).ToArray()));
    }

    private static async ValueTask<(RecipeCompilationResult? Compilation, string? FailureCode)> TryCompileAsync(
        RecipeVersion recipe,
        IRecipeCompilationService compilationService,
        CancellationToken cancellationToken)
    {
        try
        {
            var current = await compilationService.CompileAsync(recipe.Definition, cancellationToken).ConfigureAwait(false);
            if (recipe.Publication is { } publication && publication.RuleSetVersion != current.RuleSetVersion)
                current = RecipeCompiler.Compile(recipe.Definition, current.Dependencies, current.SiteConstraints, current.RuleSetVersion, publication.RuleSetVersion);
            return (current, null);
        }
        catch (DomainRuleException exception)
        {
            return (null, exception.Code);
        }
    }

    private static async ValueTask<string> ResolveMaterialCodeAsync(
        Guid materialId,
        IMaterialRepository materialRepository,
        CancellationToken cancellationToken)
    {
        var material = await materialRepository.FindAsync(materialId, cancellationToken).ConfigureAwait(false);
        return material?.Code ?? "Unknown";
    }
}

internal static class RecipeContractMapper
{
    public static RecipeVersionSummaryResponse Summary(
        RecipeVersion recipe,
        RecipeCompilationResult? current,
        string? failureCode,
        string? finishedMaterialCode,
        string? packagingMaterialCode)
    {
        var frozen = recipe.Publication;
        var evaluation = current ?? frozen;
        var eligibility = recipe.Lifecycle == DomainRecipeLifecycle.NeedsRevalidation
            ? new ProductionEligibility(
                Domec.DPS.Domain.Recipes.ProductionEligibilityStatus.Ineligible,
                ["RecipeNeedsRevalidation"])
            : current?.Eligibility ?? (failureCode is null
                ? frozen?.Eligibility ?? new ProductionEligibility(Domec.DPS.Domain.Recipes.ProductionEligibilityStatus.NotEvaluated, ["RecipeNotEvaluated"])
                : new ProductionEligibility(Domec.DPS.Domain.Recipes.ProductionEligibilityStatus.Ineligible, [failureCode]));
        var primary = recipe.Definition.Patterns.FirstOrDefault(pattern =>
            string.Equals(pattern.Key, recipe.Definition.LayerRule.PrimaryPatternKey, StringComparison.Ordinal));
        return new RecipeVersionSummaryResponse(
            recipe.Id,
            recipe.RecipeId,
            recipe.Revision,
            recipe.Version,
            recipe.Definition.Code,
            recipe.Definition.Name,
            Parse<ContractRecipes.RecipeLifecycle>(recipe.Lifecycle),
            evaluation?.Dependencies.FinishedMaterial.Code ?? finishedMaterialCode ?? "Unknown",
            evaluation?.Dependencies.PackagingMaterial.Code ?? packagingMaterialCode ?? "Unknown",
            recipe.Definition.LayerRule.LayerCount,
            primary?.Placements.Count ?? 0,
            evaluation?.Layout.TotalBoxes ?? 0,
            recipe.Definition.NominalPackedUnitWeightKg,
            Eligibility(eligibility),
            recipe.ContentHash,
            recipe.UpdatedAt);
    }

    public static RecipeVersionResponse Version(RecipeVersion recipe, RecipeCompilationResult? current) => new(
        recipe.Id,
        recipe.RecipeId,
        recipe.Revision,
        recipe.Version,
        recipe.Definition.Code,
        recipe.Definition.Name,
        Parse<ContractRecipes.RecipeLifecycle>(recipe.Lifecycle),
        recipe.Definition.FinishedMaterialId,
        recipe.Definition.PackagingMaterialId,
        recipe.Definition.NominalPackedUnitWeightKg,
        recipe.Definition.Patterns.Select(Pattern).ToArray(),
        new LayerRuleResponse(
            Parse<ContractRecipes.LayerRuleKind>(recipe.Definition.LayerRule.Kind),
            recipe.Definition.LayerRule.PrimaryPatternKey,
            recipe.Definition.LayerRule.AlternatePatternKey,
            recipe.Definition.LayerRule.LayerCount),
        recipe.Publication is null ? null : Publication(recipe.Publication),
        current is null ? null : Publication(
            current,
            recipe.Lifecycle == DomainRecipeLifecycle.NeedsRevalidation
                ? new ProductionEligibility(
                    Domec.DPS.Domain.Recipes.ProductionEligibilityStatus.Ineligible,
                    ["RecipeNeedsRevalidation"])
                : null),
        recipe.CreatedBy,
        recipe.PublishedBy,
        recipe.PublishReason,
        recipe.CreatedAt,
        recipe.UpdatedAt,
        recipe.PublishedAt);

    public static BoxPlacementResponse Placement(BoxPlacement placement) => new(
        placement.PlacementId,
        placement.Sequence,
        placement.XMm,
        placement.YMm,
        Parse<ContractRecipes.BoxRotation>(placement.Rotation),
        placement.LabelFace);

    private static LayerPatternResponse Pattern(LayerPattern pattern) => new(
        pattern.Key,
        pattern.Placements.Select(Placement).ToArray());

    private static RecipePublicationResponse Publication(
        RecipeCompilationResult compilation,
        ProductionEligibility? eligibilityOverride = null) => new(
        compilation.RuleSetVersion,
        new RecipeDependencySnapshotResponse(
            new MaterialRevisionSnapshotResponse(
                compilation.Dependencies.FinishedMaterial.MaterialId,
                compilation.Dependencies.FinishedMaterial.Version,
                compilation.Dependencies.FinishedMaterial.Code,
                compilation.Dependencies.FinishedMaterial.Name,
                compilation.Dependencies.FinishedMaterial.Kind,
                compilation.Dependencies.FinishedMaterial.Status),
            new PackagingMaterialRevisionSnapshotResponse(
                compilation.Dependencies.PackagingMaterial.MaterialId,
                compilation.Dependencies.PackagingMaterial.Version,
                compilation.Dependencies.PackagingMaterial.Code,
                compilation.Dependencies.PackagingMaterial.Name,
                compilation.Dependencies.PackagingMaterial.Kind,
                compilation.Dependencies.PackagingMaterial.Status,
                compilation.Dependencies.PackagingMaterial.LengthMm,
                compilation.Dependencies.PackagingMaterial.WidthMm,
                compilation.Dependencies.PackagingMaterial.HeightMm,
                compilation.Dependencies.PackagingMaterial.EnabledForPalletizing,
                compilation.Dependencies.PackagingMaterial.LabelFace),
            new CapabilityRevisionSnapshotResponse(
                compilation.Dependencies.OperationalCapability.ProfileId,
                compilation.Dependencies.OperationalCapability.Revision,
                compilation.Dependencies.OperationalCapability.Version,
                compilation.Dependencies.OperationalCapability.DimensionPolicy,
                compilation.Dependencies.OperationalCapability.MinLengthMm,
                compilation.Dependencies.OperationalCapability.MaxLengthMm,
                compilation.Dependencies.OperationalCapability.MinWidthMm,
                compilation.Dependencies.OperationalCapability.MaxWidthMm,
                compilation.Dependencies.OperationalCapability.MinHeightMm,
                compilation.Dependencies.OperationalCapability.MaxHeightMm)),
        new RecipeConstraintSnapshotResponse(
            compilation.SiteConstraints.GripperAndLabelRulesVersion,
            compilation.SiteConstraints.AllowedLabelFaces.ToArray(),
            compilation.SiteConstraints.MinimumSupportRatio,
            compilation.SiteConstraints.MaximumCenterOfMassOffsetMm,
            compilation.SiteConstraints.PalletSpecification is null
                ? null
                : new PalletSpecificationSnapshotResponse(
                    compilation.SiteConstraints.PalletSpecification.Version,
                    compilation.SiteConstraints.PalletSpecification.UsableLengthMm,
                    compilation.SiteConstraints.PalletSpecification.UsableWidthMm,
                    compilation.SiteConstraints.PalletSpecification.MaximumHeightMm,
                    compilation.SiteConstraints.PalletSpecification.MaximumLoadKg),
            compilation.SiteConstraints.MinimumBoxGapMm),
        new ExpandedPalletLayoutResponse(
            compilation.Layout.NominalPalletLengthMm,
            compilation.Layout.NominalPalletWidthMm,
            compilation.Layout.LayerCount,
            compilation.Layout.TotalBoxes,
            compilation.Layout.TotalHeightMm,
            compilation.Layout.Placements.Select(placement => new ExpandedBoxPlacementResponse(
                placement.GlobalSequence,
                placement.LayerNumber,
                placement.PatternKey,
                placement.PlacementId,
                placement.LayerSequence,
                placement.XMm,
                placement.YMm,
                placement.ZMm,
                Parse<ContractRecipes.BoxRotation>(placement.Rotation),
                placement.LabelFace)).ToArray()),
        compilation.Issues.Select(issue => new RecipeValidationIssueResponse(
            issue.Code,
            Parse<ContractRecipes.RecipeValidationSeverity>(issue.Severity),
            issue.Path,
            issue.Message)).ToArray(),
        Eligibility(eligibilityOverride ?? compilation.Eligibility),
        compilation.ContentHash);

    private static ProductionEligibilityResponse Eligibility(ProductionEligibility eligibility) => new(
        Parse<ContractRecipes.ProductionEligibilityStatus>(eligibility.Status),
        eligibility.ReasonCodes);

    private static T Parse<T>(Enum value) where T : struct, Enum =>
        Enum.Parse<T>(value.ToString(), ignoreCase: false);
}
