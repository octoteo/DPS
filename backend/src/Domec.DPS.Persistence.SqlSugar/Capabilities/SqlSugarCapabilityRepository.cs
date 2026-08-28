using Domec.DPS.Application.Capabilities;
using Domec.DPS.Application.Recipes;
using Domec.DPS.Domain.Capabilities;
using Domec.DPS.Domain.Common;
using Domec.DPS.Persistence.SqlSugar.Recipes;
using SqlSugar;

namespace Domec.DPS.Persistence.SqlSugar.Capabilities;

internal sealed class SqlSugarCapabilityRepository(ISqlSugarClient database) : ICapabilityRepository
{
    public ValueTask<PackagingCapabilityProfile?> FindAsync(Guid id, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(database.Queryable<CapabilityProfileEntity>()
            .InSingle(id.ToString("D"))?.ToDomain());
    }

    public ValueTask<PackagingCapabilityProfile?> FindActiveAsync(
        CapabilityScope scope,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var scopeValue = scope.ToString();
        var entity = database.Queryable<CapabilityProfileEntity>()
            .Where(x => x.Scope == scopeValue && x.Lifecycle == "Active")
            .OrderBy(x => x.Revision, OrderByType.Desc)
            .First();
        return ValueTask.FromResult(entity?.ToDomain());
    }

    public ValueTask<IReadOnlyList<PackagingCapabilityProfile>> ReadAllAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        IReadOnlyList<PackagingCapabilityProfile> result = database.Queryable<CapabilityProfileEntity>()
            .OrderBy(x => x.Scope, OrderByType.Asc)
            .OrderBy(x => x.Revision, OrderByType.Desc)
            .ToList()
            .Select(x => x.ToDomain())
            .ToArray();
        return ValueTask.FromResult(result);
    }

    public ValueTask<long> NextRevisionAsync(CapabilityScope scope, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var scopeValue = scope.ToString();
        var revisions = database.Queryable<CapabilityProfileEntity>()
            .Where(x => x.Scope == scopeValue)
            .Select(x => x.Revision)
            .ToList();
        return ValueTask.FromResult(revisions.Count == 0 ? 1L : revisions.Max() + 1L);
    }

    public ValueTask SaveDraftAsync(
        PackagingCapabilityProfile profile,
        long? expectedVersion,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var entity = CapabilityProfileEntity.FromDomain(profile);
        try
        {
            if (expectedVersion is null)
            {
                database.Insertable(entity).ExecuteCommand();
            }
            else
            {
                var updated = database.Updateable(entity)
                    .Where(x => x.ProfileId == entity.ProfileId && x.Version == expectedVersion.Value && x.Lifecycle == "Draft")
                    .ExecuteCommand();
                if (updated != 1)
                    throw VersionConflict(profile.Id, expectedVersion.Value);
            }
        }
        catch (Exception exception) when (IsUniqueConstraint(exception))
        {
            throw new DomainRuleException("CapabilityRevisionConflict",
                $"Capability revision {profile.Scope}/{profile.Revision} already exists.");
        }
        return ValueTask.CompletedTask;
    }

    public ValueTask ActivateAsync(
        PackagingCapabilityProfile draft,
        PackagingCapabilityProfile? previousActive,
        long expectedVersion,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ActivateCore(draft, previousActive, expectedVersion, []);
        return ValueTask.CompletedTask;
    }

    public ValueTask ActivateAndInvalidateRecipesAsync(
        PackagingCapabilityProfile draft,
        PackagingCapabilityProfile? previousActive,
        long expectedVersion,
        IReadOnlyList<RecipeRevalidationWrite> recipeInvalidations,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ActivateCore(draft, previousActive, expectedVersion, recipeInvalidations);
        return ValueTask.CompletedTask;
    }

    private void ActivateCore(
        PackagingCapabilityProfile draft,
        PackagingCapabilityProfile? previousActive,
        long expectedVersion,
        IReadOnlyList<RecipeRevalidationWrite> recipeInvalidations)
    {
        var draftEntity = CapabilityProfileEntity.FromDomain(draft);
        var previousEntity = previousActive is null ? null : CapabilityProfileEntity.FromDomain(previousActive);
        var result = database.Ado.UseTran(() =>
        {
            if (previousEntity is not null)
            {
                var previousVersion = previousEntity.Version - 1;
                var superseded = database.Updateable(previousEntity)
                    .Where(x => x.ProfileId == previousEntity.ProfileId && x.Version == previousVersion && x.Lifecycle == "Active")
                    .ExecuteCommand();
                if (superseded != 1)
                    throw VersionConflict(previousActive!.Id, previousVersion);
            }

            var activated = database.Updateable(draftEntity)
                .Where(x => x.ProfileId == draftEntity.ProfileId && x.Version == expectedVersion && x.Lifecycle == "Draft")
                .ExecuteCommand();
            if (activated != 1)
                throw VersionConflict(draft.Id, expectedVersion);

            RecipeRevalidationPersistence.Apply(database, recipeInvalidations);
        });
        if (!result.IsSuccess)
            throw result.ErrorException ?? new InvalidOperationException("Capability activation transaction failed.");
    }

    private static DomainRuleException VersionConflict(Guid profileId, long expectedVersion) =>
        new("CapabilityVersionConflict",
            $"Capability profile '{profileId}' no longer has expected version {expectedVersion}.");

    private static bool IsUniqueConstraint(Exception exception) =>
        exception.ToString().Contains("UNIQUE constraint failed", StringComparison.OrdinalIgnoreCase);
}
