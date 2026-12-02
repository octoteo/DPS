using System.Text.Json;
using Domec.DPS.Application.Recipes;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Domain.Common;
using Domec.DPS.Domain.Recipes;
using Domec.DPS.Persistence.SqlSugar.Commands;
using SqlSugar;

namespace Domec.DPS.Persistence.SqlSugar.Recipes;

internal sealed class SqlSugarRecipeRepository(ISqlSugarClient database) : IRecipeRepository
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public ValueTask<RecipeVersion?> FindAsync(Guid recipeVersionId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(database.Queryable<RecipeVersionEntity>()
            .InSingle(recipeVersionId.ToString("D"))?.ToDomain());
    }

    public ValueTask<RecipeVersionPage> ReadPageAsync(
        RecipeVersionQuery query,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var source = database.Queryable<RecipeVersionEntity>();
        if (query.Lifecycle is not null)
        {
            var lifecycle = query.Lifecycle.Value.ToString();
            source = source.Where(entity => entity.Lifecycle == lifecycle);
        }
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var search = query.Search.Trim();
            source = source.Where(entity => entity.Code.Contains(search) || entity.Name.Contains(search));
        }
        var total = source.Count();
        var items = source
            .OrderBy(entity => entity.CodeNormalized, OrderByType.Asc)
            .OrderBy(entity => entity.Revision, OrderByType.Desc)
            .ToPageList(query.Page, query.PageSize)
            .Select(entity => entity.ToDomain())
            .ToArray();
        return ValueTask.FromResult(new RecipeVersionPage(items, query.Page, query.PageSize, total));
    }

    public ValueTask<IReadOnlyList<RecipeVersion>> ReadPublishedByDependencyAsync(
        Guid? materialId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var source = database.Queryable<RecipeVersionEntity>()
            .Where(entity => entity.Lifecycle == "Published");
        if (materialId is not null)
        {
            var dependencyId = materialId.Value.ToString("D");
            source = source.Where(entity =>
                entity.FinishedMaterialId == dependencyId ||
                entity.PackagingMaterialId == dependencyId);
        }
        IReadOnlyList<RecipeVersion> recipes = source
            .OrderBy(entity => entity.RecipeVersionId, OrderByType.Asc)
            .ToList()
            .Select(entity => entity.ToDomain())
            .ToArray();
        return ValueTask.FromResult(recipes);
    }

    public ValueTask<IReadOnlyList<RecipeVersion>> ReadPublishedByPackagingMaterialAsync(
        Guid packagingMaterialId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var pkgId = packagingMaterialId.ToString("D");
        IReadOnlyList<RecipeVersion> recipes = database.Queryable<RecipeVersionEntity>()
            .Where(entity => entity.Lifecycle == "Published" && entity.PackagingMaterialId == pkgId)
            .OrderBy(entity => entity.IsDefault, OrderByType.Desc)
            .OrderBy(entity => entity.Revision, OrderByType.Desc)
            .OrderBy(entity => entity.RecipeVersionId, OrderByType.Asc)
            .ToList()
            .Select(entity => entity.ToDomain())
            .ToArray();
        return ValueTask.FromResult(recipes);
    }

    public ValueTask SaveDraftAsync(
        RecipeVersion recipe,
        long? expectedVersion,
        RuntimeEventCursor cursor,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var entity = RecipeVersionEntity.FromDomain(recipe);
        ExecuteAtomic(recipe, cursor, () =>
        {
            if (expectedVersion is null)
            {
                database.Insertable(entity).ExecuteCommand();
                return;
            }
            var updated = database.Updateable(entity)
                .Where(current =>
                    current.RecipeVersionId == entity.RecipeVersionId &&
                    current.Version == expectedVersion.Value &&
                    (current.Lifecycle == "Draft" || current.Lifecycle == "ReviewReady" || current.Lifecycle == "Approved"))
                .ExecuteCommand();
            if (updated != 1)
            {
                throw VersionConflict(recipe.Id, expectedVersion.Value);
            }
        });
        return ValueTask.CompletedTask;
    }

    public ValueTask CreateRevisionAsync(
        Guid sourceRecipeVersionId,
        long sourceExpectedVersion,
        RecipeVersion revision,
        RuntimeEventCursor cursor,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var entity = RecipeVersionEntity.FromDomain(revision);
        ExecuteAtomic(revision, cursor, () =>
        {
            var sourceCount = database.Ado.GetInt(
                """
                SELECT COUNT(*)
                FROM recipe_versions
                WHERE recipe_version_id = @recipeVersionId
                  AND version = @version
                  AND lifecycle IN ('Published', 'NeedsRevalidation', 'Disabled');
                """,
                new SugarParameter("@recipeVersionId", sourceRecipeVersionId.ToString("D")),
                new SugarParameter("@version", sourceExpectedVersion));
            if (sourceCount != 1)
            {
                throw VersionConflict(sourceRecipeVersionId, sourceExpectedVersion);
            }
            database.Insertable(entity).ExecuteCommand();
        });
        return ValueTask.CompletedTask;
    }

    public ValueTask PublishAsync(
        RecipeVersion recipe,
        long expectedVersion,
        RuntimeEventCursor cursor,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var entity = RecipeVersionEntity.FromDomain(recipe);
        ExecuteAtomic(recipe, cursor, () =>
        {
            var updated = database.Updateable(entity)
                .Where(current =>
                    current.RecipeVersionId == entity.RecipeVersionId &&
                    current.Version == expectedVersion &&
                    current.Lifecycle == "Approved")
                .ExecuteCommand();
            if (updated != 1)
            {
                throw VersionConflict(recipe.Id, expectedVersion);
            }
        });
        return ValueTask.CompletedTask;
    }

    private void ExecuteAtomic(RecipeVersion recipe, RuntimeEventCursor cursor, Action writeRecipe)
    {
        var outbox = RecipeChangedOutbox(recipe, cursor);
        var result = database.Ado.UseTran(() =>
        {
            writeRecipe();
            database.Insertable(outbox).ExecuteCommand();
        });
        if (result.IsSuccess)
        {
            return;
        }
        if (IsRecipeUniqueConstraint(result.ErrorException))
        {
            throw new DomainRuleException("RecipeRevisionConflict",
                $"Recipe code/revision '{recipe.Definition.Code}/{recipe.Revision}' already exists.");
        }
        if (result.ErrorException is DomainRuleException domain)
        {
            throw domain;
        }
        throw new InvalidOperationException("Recipe persistence transaction failed.", result.ErrorException);
    }

    internal static OutboxEventEntity RecipeChangedOutbox(RecipeVersion recipe, RuntimeEventCursor cursor) => new()
    {
        EventId = Guid.NewGuid().ToString("D"),
        AggregateId = recipe.Id.ToString("D"),
        AggregateType = "RecipeVersion",
        EventType = "RecipeVersionChanged",
        PayloadJson = JsonSerializer.Serialize(new
        {
            recipeVersionId = recipe.Id,
            recipeId = recipe.RecipeId,
            recipe.Revision,
            recipe.Version,
            lifecycle = recipe.Lifecycle.ToString(),
            productionEligibility = (recipe.Lifecycle == RecipeLifecycle.NeedsRevalidation
                ? ProductionEligibilityStatus.Ineligible
                : recipe.ProductionEligibility?.Status ?? ProductionEligibilityStatus.NotEvaluated).ToString(),
            recipe.ContentHash,
        }, JsonOptions),
        OccurredAt = recipe.UpdatedAt.ToString("O"),
        ServerEpoch = cursor.ServerEpoch,
        SnapshotVersion = cursor.SnapshotVersion,
        StreamSequence = cursor.StreamSequence,
        Attempts = 0,
    };

    private static DomainRuleException VersionConflict(Guid recipeVersionId, long expectedVersion) =>
        new("RecipeVersionConflict",
            $"RecipeVersion '{recipeVersionId}' no longer has expected version {expectedVersion}.");

    private static bool IsRecipeUniqueConstraint(Exception? exception)
    {
        var detail = exception?.ToString() ?? string.Empty;
        return detail.Contains("UNIQUE constraint failed: recipe_versions", StringComparison.OrdinalIgnoreCase);
    }
}

internal static class RecipeRevalidationPersistence
{
    public static void Apply(
        ISqlSugarClient database,
        IReadOnlyList<RecipeRevalidationWrite> invalidations)
    {
        foreach (var invalidation in invalidations)
        {
            var entity = RecipeVersionEntity.FromDomain(invalidation.Recipe);
            var updated = database.Updateable(entity)
                .Where(current =>
                    current.RecipeVersionId == entity.RecipeVersionId &&
                    current.Version == invalidation.ExpectedVersion &&
                    current.Lifecycle == "Published")
                .ExecuteCommand();
            if (updated != 1)
            {
                throw new DomainRuleException("RecipeVersionConflict",
                    $"RecipeVersion '{invalidation.Recipe.Id}' no longer has expected version {invalidation.ExpectedVersion}.");
            }
            database.Insertable(SqlSugarRecipeRepository.RecipeChangedOutbox(
                invalidation.Recipe,
                invalidation.Cursor)).ExecuteCommand();
        }
    }
}
