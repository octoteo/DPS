using Domec.DPS.Application.Capabilities;
using Domec.DPS.Domain.Capabilities;
using Domec.DPS.Persistence.SqlSugar.Materials;
using Domec.DPS.Persistence.SqlSugar.Recipes;
using SqlSugar;

namespace Domec.DPS.Persistence.SqlSugar.Capabilities;

internal sealed class SqlSugarCapabilityImpactReader(ISqlSugarClient database) : ICapabilityImpactReader
{
    public ValueTask<CapabilityImpact> ReadAsync(
        PackagingCapabilityProfile candidate,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        cancellationToken.ThrowIfCancellationRequested();
        var packaging = database.Queryable<MaterialEntity>()
            .Where(x => x.Kind == "Packaging")
            .ToList();
        var affected = packaging.Count(material =>
            material.LengthMm is null || material.WidthMm is null || material.HeightMm is null ||
            !candidate.Validate(new PackagingDimensions(
                material.LengthMm.Value,
                material.WidthMm.Value,
                material.HeightMm.Value)).Eligible);
        var affectedRecipes = database.Queryable<RecipeVersionEntity>()
            .Where(recipe =>
                recipe.Lifecycle == "Published" ||
                recipe.Lifecycle == "NeedsRevalidation")
            .ToList()
            .Count(recipe =>
            {
                var publication = recipe.ToDomain().Publication
                    ?? throw new InvalidDataException(
                        $"Published RecipeVersion '{recipe.RecipeVersionId}' has no frozen publication snapshot.");
                var frozen = publication.Dependencies.PackagingMaterial;
                return !candidate.Validate(new PackagingDimensions(
                    frozen.LengthMm,
                    frozen.WidthMm,
                    frozen.HeightMm)).Eligible;
            });
        return ValueTask.FromResult(new CapabilityImpact(
            affected,
            affectedRecipes,
            RecipeEligibilityIntegrationAvailable: true,
            []));
    }
}
