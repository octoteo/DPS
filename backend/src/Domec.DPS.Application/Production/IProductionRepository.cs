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

    /// <summary>
    /// 保存单据的编辑结果（托盘改绑 / 成品变更 / 备注）。
    ///
    /// 提供默认实现（Why）：该接口被大量测试桩实现。若声明为抽象成员，
    /// 每个不涉及单据编辑的测试都要补一个空方法，会制造大量与本次改动无关的噪音。
    /// 默认抛异常而不是默默成功：真正调用到它时立即暴露“未实现”，而不是假成功。
    /// </summary>
    ValueTask UpdatePalletCycleAsync(
        PalletCycle cycle,
        long expectedVersion,
        RuntimeEventCursor cursor,
        CancellationToken cancellationToken) =>
        throw new NotSupportedException("当前仓储未实现单据编辑。");

    /// <summary>
    /// 批量软删除/物理删除单据。同样提供会显式报错的默认实现。
    /// 返回本次事务中实际被复位（current_cycle_id 指向被删单据）的工位号，
    /// 供执行器仅对这些工位做矩阵/叉车联动，避免误伤历史单据站号当前承载的新周期。
    /// </summary>
    ValueTask<IReadOnlyList<string>> BatchDeletePalletCyclesAsync(
        IReadOnlyList<(PalletCycle Cycle, long ExpectedVersion)> toSoftDelete,
        IReadOnlyList<(PalletCycle Cycle, long ExpectedVersion)> toPhysicalDelete,
        string actorUserId,
        string reason,
        RuntimeEventCursor cursor,
        CancellationToken cancellationToken) =>
        throw new NotSupportedException("当前仓储未实现单据删除。");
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
    string? Search = null,

    /// <summary>
    /// 是否包含已软删除的单据。
    ///
    /// 默认 false：台账是操作员日常作业视图，误删的废弃单不应干扰新单识别。
    /// 追溯场景可显式传 true 查看全部（含已删除）。
    /// </summary>
    bool IncludeDeleted = false);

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
