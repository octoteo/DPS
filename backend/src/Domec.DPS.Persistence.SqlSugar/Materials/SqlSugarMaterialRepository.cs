using Domec.DPS.Application.Materials;
using Domec.DPS.Domain.Common;
using Domec.DPS.Domain.Materials;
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
            source = source.Where(x => x.Code.Contains(search) || x.Name.Contains(search));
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
        return ValueTask.CompletedTask;
    }

    private static bool IsUniqueConstraint(Exception exception) =>
        exception.ToString().Contains("UNIQUE constraint failed", StringComparison.OrdinalIgnoreCase);
}
