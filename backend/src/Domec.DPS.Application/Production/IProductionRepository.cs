using Domec.DPS.Application.Runtime;
using Domec.DPS.Domain.Production;

namespace Domec.DPS.Application.Production;

public interface IProductionRepository
{
    ValueTask<Batch?> FindBatchAsync(Guid batchId, CancellationToken cancellationToken);

    ValueTask<Batch?> FindActiveBatchAsync(CancellationToken cancellationToken);

    ValueTask<BatchPage> ReadBatchesAsync(BatchQuery query, CancellationToken cancellationToken);

    ValueTask CreateBatchAsync(
        Batch batch,
        RuntimeEventCursor cursor,
        CancellationToken cancellationToken);

    ValueTask UpdateBatchAsync(
        Batch batch,
        long expectedVersion,
        RuntimeEventCursor cursor,
        CancellationToken cancellationToken);

    ValueTask<PalletStation?> FindPalletStationAsync(
        string palletStationId,
        CancellationToken cancellationToken);

    ValueTask<IReadOnlyList<PalletStation>> ReadPalletStationsAsync(CancellationToken cancellationToken);

    ValueTask<PalletCycle?> FindPalletCycleAsync(Guid palletCycleId, CancellationToken cancellationToken);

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
}

public sealed record BatchQuery(
    int Page,
    int PageSize,
    BatchStatus? Status,
    string? Search);

public sealed record BatchPage(
    IReadOnlyList<Batch> Items,
    int Page,
    int PageSize,
    int Total);

