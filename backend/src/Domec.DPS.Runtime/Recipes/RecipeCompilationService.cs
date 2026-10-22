using Domec.DPS.Application.Capabilities;
using Domec.DPS.Application.Materials;
using Domec.DPS.Application.Recipes;
using Domec.DPS.Domain.Capabilities;
using Domec.DPS.Domain.Common;
using Domec.DPS.Domain.Materials;
using Domec.DPS.Domain.Recipes;

namespace Domec.DPS.Runtime.Recipes;

internal sealed class RecipeCompilationService(
    IMaterialRepository materialRepository,
    ICapabilityRepository capabilityRepository,
    IRecipeConstraintSource constraintSource) : IRecipeCompilationService
{
    public const string RuleSetVersion = RecipeGeometry.RuleSetVersion;

    public async ValueTask<RecipeCompilationResult> CompileAsync(
        RecipeDefinition definition,
        CancellationToken cancellationToken)
    {
        var finished = await materialRepository.FindAsync(definition.FinishedMaterialId, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new DomainRuleException("FinishedMaterialNotFound",
                $"Finished Material '{definition.FinishedMaterialId}' was not found.");
        var packaging = await materialRepository.FindAsync(definition.PackagingMaterialId, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new DomainRuleException("PackagingMaterialNotFound",
                $"Packaging Material '{definition.PackagingMaterialId}' was not found.");
        var capability = await capabilityRepository.FindActiveAsync(CapabilityScope.Operational, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new DomainRuleException("ActiveOperationalCapabilityRequired",
                "Recipe validation requires an Active Operational Capability.");
        if (packaging.LengthMm is null || packaging.WidthMm is null || packaging.HeightMm is null)
        {
            throw new DomainRuleException("PackagingDimensionsRequired",
                "Packaging Material must have complete dimensions.");
        }
        var constraints = await constraintSource.ReadAsync(cancellationToken).ConfigureAwait(false);
        return RecipeCompiler.Compile(
            definition,
            Snapshot(finished, packaging, capability),
            constraints,
            RuleSetVersion);
    }

    private static RecipeDependencySnapshot Snapshot(
        Material finished,
        Material packaging,
        PackagingCapabilityProfile capability) => new(
        new MaterialRevisionSnapshot(
            finished.Id,
            finished.Version,
            finished.Code,
            finished.Name,
            finished.Kind.ToString(),
            finished.Status.ToString()),
        new PackagingMaterialRevisionSnapshot(
            packaging.Id,
            packaging.Version,
            packaging.Code,
            packaging.Name,
            packaging.Kind.ToString(),
            packaging.Status.ToString(),
            packaging.LengthMm!.Value,
            packaging.WidthMm!.Value,
            packaging.HeightMm!.Value,
            packaging.EnabledForPalletizing,
            packaging.LabelFace ?? "Right"),
        new CapabilityRevisionSnapshot(
            capability.Id,
            capability.Revision,
            capability.Version,
            capability.DimensionPolicy.ToString(),
            capability.MinLengthMm,
            capability.MaxLengthMm,
            capability.MinWidthMm,
            capability.MaxWidthMm,
            capability.MinHeightMm,
            capability.MaxHeightMm));
}

internal sealed class UnconfiguredRecipeConstraintSource : IRecipeConstraintSource
{
    public ValueTask<RecipeSiteConstraints> ReadAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(RecipeSiteConstraints.Unconfigured);
    }
}
