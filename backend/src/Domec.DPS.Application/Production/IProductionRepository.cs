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
