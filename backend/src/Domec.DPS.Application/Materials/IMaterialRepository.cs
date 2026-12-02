using Domec.DPS.Application.Recipes;
using Domec.DPS.Domain.Materials;

namespace Domec.DPS.Application.Materials;

public interface IMaterialRepository
{
    ValueTask<Material?> FindAsync(Guid id, CancellationToken cancellationToken);
    ValueTask<Material?> FindByCodeAsync(string code, CancellationToken cancellationToken);
    ValueTask<MaterialPage> ReadPageAsync(MaterialQuery query, CancellationToken cancellationToken);
    ValueTask SaveAsync(Material material, long? expectedVersion, CancellationToken cancellationToken);

    ValueTask SaveAndInvalidateRecipesAsync(
        Material material,
        long? expectedVersion,
        IReadOnlyList<RecipeRevalidationWrite> recipeInvalidations,
        CancellationToken cancellationToken);

    ValueTask<int> CountRecipeReferencesAsync(Guid materialId, CancellationToken cancellationToken);
    ValueTask<int> CountBomReferencesAsync(Guid materialId, CancellationToken cancellationToken) =>
        ValueTask.FromResult(0);
    ValueTask<int> CountBatchReferencesAsync(Guid materialId, CancellationToken cancellationToken);
    ValueTask<int> CountPalletCycleReferencesAsync(Guid materialId, CancellationToken cancellationToken);
    ValueTask DeleteAsync(Guid id, long expectedVersion, CancellationToken cancellationToken);
    ValueTask<MaterialRecipeUsagePage> ReadRecipeUsagesPageAsync(Guid materialId, int page, int pageSize, CancellationToken cancellationToken);
}

public sealed record MaterialQuery(int Page, int PageSize, MaterialKind? Kind, MaterialStatus? Status, string? Search);
public sealed record MaterialPage(IReadOnlyList<Material> Items, int Page, int PageSize, int Total);

public sealed record MaterialRecipeUsageItem(
    Guid RecipeVersionId,
    Guid RecipeId,
    string RecipeCode,
    string RecipeName,
    long Revision,
    string Lifecycle,
    long Version);

public sealed record MaterialRecipeUsagePage(
    IReadOnlyList<MaterialRecipeUsageItem> Items,
    int Page,
    int PageSize,
    int Total);
