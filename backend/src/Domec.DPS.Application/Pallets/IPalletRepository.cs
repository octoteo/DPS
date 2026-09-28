using Domec.DPS.Domain.Pallets;

namespace Domec.DPS.Application.Pallets;

/// <summary>
/// 托盘基础资料仓储契约。
/// </summary>
public interface IPalletRepository
{
    ValueTask<Pallet?> FindAsync(Guid id, CancellationToken cancellationToken);
    ValueTask<Pallet?> FindByCodeAsync(string code, CancellationToken cancellationToken);
    ValueTask<PalletPage> ReadPageAsync(PalletQuery query, CancellationToken cancellationToken);
    ValueTask SaveAsync(Pallet pallet, long? expectedVersion, CancellationToken cancellationToken);
    ValueTask<int> CountRuntimeReferencesAsync(string code, CancellationToken cancellationToken);
    ValueTask DeleteAsync(Guid id, long expectedVersion, CancellationToken cancellationToken);
}

public sealed record PalletQuery(
    int Page,
    int PageSize,
    string? Area,
    PalletStatus? Status,
    string? Search);

public sealed record PalletPage(
    IReadOnlyList<Pallet> Items,
    int Page,
    int PageSize,
    int Total);
