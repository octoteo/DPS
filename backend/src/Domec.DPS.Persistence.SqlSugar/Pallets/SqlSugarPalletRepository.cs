using Domec.DPS.Application.Pallets;
using Domec.DPS.Domain.Common;
using Domec.DPS.Domain.Pallets;
using SqlSugar;

namespace Domec.DPS.Persistence.SqlSugar.Pallets;

internal sealed class SqlSugarPalletRepository(ISqlSugarClient database) : IPalletRepository
{
    public ValueTask<Pallet?> FindAsync(Guid id, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(database.Queryable<PalletEntity>().InSingle(id.ToString("D"))?.ToDomain());
    }

    public ValueTask<Pallet?> FindByCodeAsync(string code, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var normalized = code.Trim().ToUpperInvariant();
        var entity = database.Queryable<PalletEntity>().First(x => x.CodeNormalized == normalized);
        return ValueTask.FromResult(entity?.ToDomain());
    }

    /// <summary>
    /// 读取全部启用托盘，按编码升序。
    /// 供配方编译校验托盘规格一致性（基准托盘规则）使用。
    /// </summary>
    public ValueTask<IReadOnlyList<Pallet>> ReadActiveAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var entities = database.Queryable<PalletEntity>()
            .Where(x => x.Status == nameof(PalletStatus.Active))
            .OrderBy(x => x.CodeNormalized)
            .ToList();
        IReadOnlyList<Pallet> pallets = entities.Select(x => x.ToDomain()).ToArray();
        return ValueTask.FromResult(pallets);
    }

    public ValueTask<PalletPage> ReadPageAsync(PalletQuery query, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var source = database.Queryable<PalletEntity>();
        if (!string.IsNullOrWhiteSpace(query.Area))
        {
            var area = query.Area.Trim();
            source = source.Where(x => x.Area == area);
        }

        if (query.Status is not null)
        {
            var statusStr = query.Status.Value.ToString();
            source = source.Where(x => x.Status == statusStr);
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var search = query.Search.Trim();
            source = source.Where(x =>
                x.Code.Contains(search) ||
                x.Name.Contains(search) ||
                (x.Notes != null && x.Notes.Contains(search)));
        }

        var total = source.Count();
        var items = source
            .OrderBy(x => x.Area, OrderByType.Asc)
            .OrderBy(x => x.CodeNormalized, OrderByType.Asc)
            .ToPageList(query.Page, query.PageSize)
            .Select(x => x.ToDomain())
            .ToArray();

        return ValueTask.FromResult(new PalletPage(items, query.Page, query.PageSize, total));
    }

    public ValueTask SaveAsync(Pallet pallet, long? expectedVersion, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var entity = PalletEntity.FromDomain(pallet);
        try
        {
            if (expectedVersion is null)
            {
                database.Insertable(entity).ExecuteCommand();
            }
            else
            {
                var updated = database.Updateable(entity)
                    .Where(x => x.PalletId == entity.PalletId && x.Version == expectedVersion.Value)
                    .ExecuteCommand();
                if (updated != 1)
                {
                    throw new DomainRuleException(
                        "PalletVersionConflict",
                        $"Pallet '{pallet.Id}' no longer has expected version {expectedVersion.Value}.");
                }
            }
        }
        catch (Exception exception) when (IsUniqueConstraint(exception))
        {
            throw new DomainRuleException("DuplicatePalletCode", $"PalletCode '{pallet.Code}' already exists.");
        }

        return ValueTask.CompletedTask;
    }

    public ValueTask<int> CountRuntimeReferencesAsync(string code, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(CountRuntimeReferencesCore(code));
    }

    public ValueTask DeleteAsync(Guid id, long expectedVersion, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var palletIdStr = id.ToString("D");
        var tran = database.Ado.UseTran(() =>
        {
            var existing = database.Queryable<PalletEntity>().InSingle(palletIdStr)
                ?? throw new DomainRuleException("PalletNotFound", $"Pallet '{id}' was not found.");

            if (existing.Version != expectedVersion)
            {
                throw new DomainRuleException(
                    "PalletVersionConflict",
                    $"Pallet '{id}' no longer has expected version {expectedVersion}.");
            }

            if (!string.Equals(existing.Status, nameof(PalletStatus.Inactive), StringComparison.Ordinal))
            {
                throw new DomainRuleException(
                    "ActivePalletCannotBeDeleted",
                    $"Active pallet '{existing.Code}' cannot be deleted; deactivate it first.");
            }

            var refCount = CountRuntimeReferencesCore(existing.Code);
            if (refCount > 0)
            {
                throw new DomainRuleException(
                    "PalletReferencedByProduction",
                    $"Pallet '{existing.Code}' cannot be deleted because it has {refCount} production runtime reference(s).");
            }

            var affected = database.Ado.ExecuteCommand(
                "DELETE FROM pallets WHERE pallet_id = @id AND version = @expectedVersion;",
                new { id = palletIdStr, expectedVersion });
            if (affected != 1)
            {
                throw new DomainRuleException(
                    "PalletVersionConflict",
                    $"Pallet '{id}' no longer has expected version {expectedVersion}.");
            }
        });

        if (!tran.IsSuccess)
        {
            if (tran.ErrorException is DomainRuleException domainEx)
            {
                throw domainEx;
            }

            throw new InvalidOperationException($"Failed to delete pallet '{id}'.", tran.ErrorException);
        }

        return ValueTask.CompletedTask;
    }

    private int CountRuntimeReferencesCore(string code)
    {
        var normalized = code.Trim().ToUpperInvariant();
        var palletId = database.Queryable<PalletEntity>()
            .Where(x => x.CodeNormalized == normalized)
            .Select(x => x.PalletId)
            .First();

        return database.Ado.GetInt(
            """
            SELECT
                (SELECT COUNT(*) FROM pallet_stations
                 WHERE (@palletId IS NOT NULL AND pallet_id = @palletId)
                    OR (pallet_station_id = @code AND (state <> 'Empty' OR current_cycle_id IS NOT NULL)))
              + (SELECT COUNT(*) FROM pallet_cycles
                 WHERE (@palletId IS NOT NULL AND pallet_id = @palletId)
                    OR pallet_station_id = @code)
              + (SELECT COUNT(*) FROM place_tasks WHERE pallet_station_id = @code);
            """,
            new { code = normalized, palletId });
    }

    private static bool IsUniqueConstraint(Exception exception) =>
        exception.ToString().Contains("UNIQUE constraint failed", StringComparison.OrdinalIgnoreCase);
}
