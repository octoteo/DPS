using Domec.DPS.Application.Recipes;
using Domec.DPS.Domain.Capabilities;

namespace Domec.DPS.Application.Capabilities;

public interface ICapabilityRepository
{
    ValueTask<PackagingCapabilityProfile?> FindAsync(Guid id, CancellationToken cancellationToken);
    ValueTask<PackagingCapabilityProfile?> FindActiveAsync(CapabilityScope scope, CancellationToken cancellationToken);
    ValueTask<IReadOnlyList<PackagingCapabilityProfile>> ReadAllAsync(CancellationToken cancellationToken);
    ValueTask<long> NextRevisionAsync(CapabilityScope scope, CancellationToken cancellationToken);
    ValueTask SaveDraftAsync(PackagingCapabilityProfile profile, long? expectedVersion, CancellationToken cancellationToken);
    ValueTask ActivateAsync(
        PackagingCapabilityProfile draft,
        PackagingCapabilityProfile? previousActive,
        long expectedVersion,
        CancellationToken cancellationToken);

    ValueTask ActivateAndInvalidateRecipesAsync(
        PackagingCapabilityProfile draft,
        PackagingCapabilityProfile? previousActive,
        long expectedVersion,
        IReadOnlyList<RecipeRevalidationWrite> recipeInvalidations,
        CancellationToken cancellationToken);
}

public interface ICapabilityImpactReader
{
    ValueTask<CapabilityImpact> ReadAsync(
        PackagingCapabilityProfile candidate,
        CancellationToken cancellationToken);
}

public sealed record CapabilityImpact(
    int AffectedPackagingMaterialCount,
    int AffectedPublishedRecipeCount,
    bool RecipeEligibilityIntegrationAvailable,
    IReadOnlyList<string> DisabledReasons);
