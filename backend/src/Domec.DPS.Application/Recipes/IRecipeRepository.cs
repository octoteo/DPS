using Domec.DPS.Application.Runtime;
using Domec.DPS.Domain.Recipes;

namespace Domec.DPS.Application.Recipes;

public interface IRecipeRepository
{
    ValueTask<RecipeVersion?> FindAsync(Guid recipeVersionId, CancellationToken cancellationToken);

    ValueTask<RecipeVersionPage> ReadPageAsync(
        RecipeVersionQuery query,
        CancellationToken cancellationToken);

    ValueTask<IReadOnlyList<RecipeVersion>> ReadPublishedByDependencyAsync(
        Guid? materialId,
        CancellationToken cancellationToken);

    ValueTask<IReadOnlyList<RecipeVersion>> ReadPublishedByPackagingMaterialAsync(
        Guid packagingMaterialId,
        CancellationToken cancellationToken) =>
        ReadPublishedByDependencyAsync(packagingMaterialId, cancellationToken);

    ValueTask SaveDraftAsync(
        RecipeVersion recipe,
        long? expectedVersion,
        RuntimeEventCursor cursor,
        CancellationToken cancellationToken);

    ValueTask CreateRevisionAsync(
        Guid sourceRecipeVersionId,
        long sourceExpectedVersion,
        RecipeVersion revision,
        RuntimeEventCursor cursor,
        CancellationToken cancellationToken);

    ValueTask PublishAsync(
        RecipeVersion recipe,
        long expectedVersion,
        RuntimeEventCursor cursor,
        CancellationToken cancellationToken);
}

public sealed record RecipeRevalidationWrite(
    RecipeVersion Recipe,
    long ExpectedVersion,
    RuntimeEventCursor Cursor);

public sealed record RecipeVersionQuery(
    int Page,
    int PageSize,
    RecipeLifecycle? Lifecycle,
    string? Search);

public sealed record RecipeVersionPage(
    IReadOnlyList<RecipeVersion> Items,
    int Page,
    int PageSize,
    int Total);

public interface IRecipeCompilationService
{
    ValueTask<RecipeCompilationResult> CompileAsync(
        RecipeDefinition definition,
        CancellationToken cancellationToken);
}

public interface IRecipeConstraintSource
{
    ValueTask<RecipeSiteConstraints> ReadAsync(CancellationToken cancellationToken);
}
