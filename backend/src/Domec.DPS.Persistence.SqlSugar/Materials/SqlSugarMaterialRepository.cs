using Domec.DPS.Application.Materials;
using Domec.DPS.Application.Recipes;
using Domec.DPS.Domain.Common;
using Domec.DPS.Domain.Materials;
using Domec.DPS.Persistence.SqlSugar.Recipes;
using SqlSugar;

namespace Domec.DPS.Persistence.SqlSugar.Materials;

internal sealed class SqlSugarMaterialRepository(ISqlSugarClient database) : IMaterialRepository
{
    public ValueTask<Material?> FindAsync(Guid id, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(database.Queryable<MaterialEntity>().InSingle(id.ToString("D"))?.ToDomain());
    }

    public ValueTask<Material?> FindByCodeAsync(string code, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var normalized = code.Trim().ToUpperInvariant();
        var entity = database.Queryable<MaterialEntity>().First(x => x.CodeNormalized == normalized);
        return ValueTask.FromResult(entity?.ToDomain());
    }

    public ValueTask<MaterialPage> ReadPageAsync(MaterialQuery query, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var source = database.Queryable<MaterialEntity>();
        if (query.Kind is not null) source = source.Where(x => x.Kind == query.Kind.Value.ToString());
        if (query.Status is not null) source = source.Where(x => x.Status == query.Status.Value.ToString());
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var search = query.Search.Trim();
            source = source.Where(x => x.Code.Contains(search) || x.Name.Contains(search) || (x.Spec != null && x.Spec.Contains(search)));
        }
        var total = source.Count();
        var items = source.OrderBy(x => x.CodeNormalized, OrderByType.Asc)
            .ToPageList(query.Page, query.PageSize)
            .Select(x => x.ToDomain()).ToArray();
        return ValueTask.FromResult(new MaterialPage(items, query.Page, query.PageSize, total));
    }

    public ValueTask SaveAsync(Material material, long? expectedVersion, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        SaveCore(material, expectedVersion);
        return ValueTask.CompletedTask;
    }

    public ValueTask SaveAndInvalidateRecipesAsync(
        Material material,
        long? expectedVersion,
        IReadOnlyList<RecipeRevalidationWrite> recipeInvalidations,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var result = database.Ado.UseTran(() =>
        {
            SaveCore(material, expectedVersion);
            RecipeRevalidationPersistence.Apply(database, recipeInvalidations);
        });
        if (!result.IsSuccess)
        {
            ThrowPersistenceFailure(material, result.ErrorException!);
        }
        return ValueTask.CompletedTask;
    }

    public ValueTask<int> CountRecipeReferencesAsync(Guid materialId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var materialIdStr = materialId.ToString("D");
        var count = database.Queryable<RecipeVersionEntity>()
            .Where(rv => rv.FinishedMaterialId == materialIdStr || rv.PackagingMaterialId == materialIdStr)
            .Count();
        return ValueTask.FromResult(count);
    }

    public ValueTask<int> CountBomReferencesAsync(Guid materialId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var materialIdStr = materialId.ToString("D");
        var headerCount = database.Queryable<MaterialBomHeaderEntity>()
            .Where(h => h.PackagingMaterialId == materialIdStr)
            .Count();
        var itemCount = database.Queryable<MaterialBomItemEntity>()
            .Where(i => i.FinishedMaterialId == materialIdStr)
            .Count();
        return ValueTask.FromResult(headerCount + itemCount);
    }

    public ValueTask<int> CountBatchReferencesAsync(Guid materialId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var materialIdStr = materialId.ToString("D");
        var count = database.Ado.GetInt(
            """
            SELECT COUNT(*)
            FROM batches
            WHERE finished_material_id = @id
               OR recipe_version_id IN (
                   SELECT recipe_version_id FROM recipe_versions WHERE packaging_material_id = @id
               );
            """,
            new { id = materialIdStr });
        return ValueTask.FromResult(count);
    }

    public ValueTask<int> CountPalletCycleReferencesAsync(Guid materialId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var materialIdStr = materialId.ToString("D");
        var count = database.Ado.GetInt(
            """
            SELECT COUNT(*)
            FROM pallet_cycles
            WHERE finished_material_id = @id
               OR recipe_version_id IN (
                   SELECT recipe_version_id FROM recipe_versions WHERE packaging_material_id = @id
               );
            """,
            new { id = materialIdStr });
        return ValueTask.FromResult(count);
    }

    public ValueTask DeleteAsync(Guid id, long expectedVersion, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var materialIdStr = id.ToString("D");
        var affected = database.Ado.ExecuteCommand(
            "DELETE FROM materials WHERE material_id = @id AND version = @expectedVersion;",
            new { id = materialIdStr, expectedVersion });
        if (affected != 1)
        {
            throw new DomainRuleException("MaterialVersionConflict",
                $"Material '{id}' no longer has expected version {expectedVersion}.");
        }
        return ValueTask.CompletedTask;
    }

    public ValueTask<MaterialRecipeUsagePage> ReadRecipeUsagesPageAsync(
        Guid materialId,
        int page,
        int pageSize,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var materialIdStr = materialId.ToString("D");
        var queryable = database.Queryable<RecipeVersionEntity>()
            .Where(rv => rv.FinishedMaterialId == materialIdStr || rv.PackagingMaterialId == materialIdStr);
        var total = queryable.Count();
        var entities = queryable
            .OrderBy(rv => rv.Code, OrderByType.Asc)
            .OrderBy(rv => rv.Revision, OrderByType.Desc)
            .OrderBy(rv => rv.RecipeVersionId, OrderByType.Asc)
            .ToPageList(page, pageSize);
        var items = entities.Select(rv => new MaterialRecipeUsageItem(
            Guid.Parse(rv.RecipeVersionId),
            Guid.Parse(rv.RecipeId),
            rv.Code,
            rv.Name,
            rv.Revision,
            rv.Lifecycle,
            rv.Version)).ToArray();
        return ValueTask.FromResult(new MaterialRecipeUsagePage(items, page, pageSize, total));
    }

    private void SaveCore(Material material, long? expectedVersion)
    {
        var entity = MaterialEntity.FromDomain(material);
        try
        {
            if (expectedVersion is null)
            {
                database.Insertable(entity).ExecuteCommand();
            }
            else
            {
                var updated = database.Updateable(entity)
                    .Where(x => x.MaterialId == entity.MaterialId && x.Version == expectedVersion.Value)
                    .ExecuteCommand();
                if (updated != 1)
                    throw new DomainRuleException("MaterialVersionConflict",
                        $"Material '{material.Id}' no longer has expected version {expectedVersion.Value}.");
            }
        }
        catch (Exception exception) when (IsUniqueConstraint(exception))
        {
            throw new DomainRuleException("MaterialCodeConflict", $"MaterialCode '{material.Code}' already exists.");
        }
    }

    private static void ThrowPersistenceFailure(Material material, Exception exception)
    {
        if (exception is DomainRuleException domain)
        {
            throw domain;
        }
        if (IsUniqueConstraint(exception))
        {
            throw new DomainRuleException("MaterialCodeConflict", $"MaterialCode '{material.Code}' already exists.");
        }
        throw new InvalidOperationException("Material and Recipe dependency transaction failed.", exception);
    }

    private static bool IsUniqueConstraint(Exception exception) =>
        exception.ToString().Contains("UNIQUE constraint failed", StringComparison.OrdinalIgnoreCase);
}
