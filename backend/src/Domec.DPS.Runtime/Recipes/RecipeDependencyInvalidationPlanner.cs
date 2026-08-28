using Domec.DPS.Application.Recipes;
using Domec.DPS.Application.Runtime;

namespace Domec.DPS.Runtime.Recipes;

internal sealed class RecipeDependencyInvalidationPlanner(
    IRecipeRepository repository,
    IRuntimeVersionClock versionClock)
{
    public async ValueTask<IReadOnlyList<RecipeRevalidationWrite>> PrepareAsync(
        Guid? materialId,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var recipes = await repository.ReadPublishedByDependencyAsync(materialId, cancellationToken)
            .ConfigureAwait(false);
        var writes = new List<RecipeRevalidationWrite>(recipes.Count);
        foreach (var recipe in recipes)
        {
            var expectedVersion = recipe.Version;
            recipe.MarkNeedsRevalidation(now);
            var (snapshotVersion, streamSequence) = versionClock.Advance();
            writes.Add(new RecipeRevalidationWrite(
                recipe,
                expectedVersion,
                new RuntimeEventCursor(versionClock.ServerEpoch, snapshotVersion, streamSequence)));
        }
        return writes;
    }
}
