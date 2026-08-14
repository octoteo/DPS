using Domec.DPS.Application.Capabilities;
using Domec.DPS.Domain.Capabilities;
using Domec.DPS.Persistence.SqlSugar.Materials;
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
        return ValueTask.FromResult(new CapabilityImpact(
            affected,
            0,
            RecipeEligibilityIntegrationAvailable: false,
            ["RECIPE_CAPABILITY_REVALIDATION_NOT_IMPLEMENTED"]));
    }
}
