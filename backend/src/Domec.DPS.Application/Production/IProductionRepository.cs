using Domec.DPS.Application.Runtime;
using Domec.DPS.Domain.Production;

namespace Domec.DPS.Application.Production;

public interface IProductionRepository
{
    ValueTask<PalletStation?> FindPalletStationAsync(
        string palletStationId,
        CancellationToken cancellationToken);

    ValueTask<IReadOnlyList<PalletStation>> ReadPalletStationsAsync(CancellationToken cancellationToken);

    async ValueTask<IReadOnlyList<PalletStation>> ReadBoundPalletStationsAsync(CancellationToken cancellationToken)
    {
        var stations = await ReadPalletStationsAsync(cancellationToken).ConfigureAwait(false);
        return stations.Where(station => station.Configuration.PlcIndex.HasValue).ToArray();
    }

    ValueTask<PalletCycle?> FindPalletCycleAsync(Guid palletCycleId, CancellationToken cancellationToken);

    ValueTask<PalletCyclePage> ReadCompletedPalletCyclesAsync(int page, int pageSize, CancellationToken cancellationToken);

    ValueTask<ProductionOrderPage> ReadProductionOrdersAsync(ProductionOrderQuery query, CancellationToken cancellationToken) =>
        ValueTask.FromResult(new ProductionOrderPage([], query.Page, query.PageSize, 0, new ProductionOrderSummary(0, 0, 0, 0)));

    ValueTask RegisterPalletStationAsync(PalletStation station, RuntimeEventCursor cursor, CancellationToken cancellationToken);

    ValueTask StartPalletCycleAsync(
        PalletStation station,
        long expectedStateVersion,
        RuntimeEventCursor cursor,
        CancellationToken cancellationToken);

    ValueTask UpdatePalletStationAsync(
        PalletStation station,
        long expectedStateVersion,
        RuntimeEventCursor cursor,
        CancellationToken cancellationToken);

    ValueTask UpdatePalletStationConfigurationAsync(
        PalletStation station,
        long expectedStateVersion,
        RuntimeEventCursor cursor,
        CancellationToken cancellationToken) =>
        UpdatePalletStationAsync(station, expectedStateVersion, cursor, cancellationToken);
}

public sealed record PalletCyclePage(IReadOnlyList<PalletCycle> Items, int Page, int PageSize, int Total,
    IReadOnlyList<CompletedMaterialTotal> MaterialTotals);

public sealed record CompletedMaterialTotal(string FinishedMaterialCode, string? FinishedMaterialName, int Pallets, long Boxes);

public sealed record ProductionOrderQuery(
    int Page,
    int PageSize,
    string? BusinessDate = null,
    PalletCycleStatus? Status = null,
    Guid? PalletId = null,
    string? PalletStationId = null,
    string? Search = null);

public sealed record ProductionOrderSummary(
    int TotalOrders,
    int ActiveOrders,
    int CompletedOrders,
    long TotalBoxes);

public sealed record ProductionOrderPage(
    IReadOnlyList<PalletCycle> Items,
    int Page,
    int PageSize,
    int Total,
    ProductionOrderSummary Summary);
