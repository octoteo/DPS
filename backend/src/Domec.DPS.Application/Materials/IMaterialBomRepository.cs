using Domec.DPS.Application.Runtime;
using Domec.DPS.Domain.Materials;

namespace Domec.DPS.Application.Materials;

public enum BomImportConflictStrategy
{
    Fail,
    SkipConflict,
    Reassign,
}

public sealed record BomHeaderQuery(
    int Page,
    int PageSize,
    string? Keyword = null,
    bool? IsEnabled = null);

public sealed record BomHeaderSummary(
    Guid BomId,
    string BomCode,
    Guid PackagingMaterialId,
    string PackagingMaterialCode,
    string PackagingMaterialName,
    string PackagingMaterialStatus,
    decimal? LengthMm,
    decimal? WidthMm,
    decimal? HeightMm,
    decimal? TareWeightKg,
    bool IsEnabled,
    string? Notes,
    int EnabledItemCount,
    int TotalItemCount,
    long Version,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

public sealed record BomKpiSummary(
    int TotalHeaderCount,
    int EnabledHeaderCount,
    int BoundFinishedMaterialCount,
    int UnboundFinishedMaterialCount);

public sealed record BomHeaderPage(
    IReadOnlyList<BomHeaderSummary> Items,
    int Page,
    int PageSize,
    int Total,
    BomKpiSummary Kpi);

public sealed record BomItemView(
    Guid ItemId,
    Guid BomId,
    Guid FinishedMaterialId,
    string FinishedMaterialCode,
    string FinishedMaterialName,
    string? FinishedMaterialSpec,
    string FinishedMaterialStatus,
    string UnitOfMeasure,
    int PackQuantity,
    decimal? NominalGrossWeightKg,
    decimal? NominalNetWeightKg,
    bool IsEnabled,
    string? Notes,
    long Version,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

public sealed record BomDetailView(
    BomHeaderSummary Header,
    IReadOnlyList<BomItemView> Items);

public sealed record UnboundFinishedMaterialView(
    Guid MaterialId,
    string Code,
    string Name,
    string? Spec,
    string Status,
    string UnitOfMeasure);

public sealed record UnboundFinishedMaterialPage(
    IReadOnlyList<UnboundFinishedMaterialView> Items,
    int Page,
    int PageSize,
    int Total);

public sealed record BomActiveConflict(
    Guid ConflictingItemId,
    Guid ConflictingBomId,
    string ConflictingBomCode,
    string ConflictingPackagingMaterialCode,
    long ConflictingItemVersion);

/// <summary>
/// 可开单成品视图：成品可被生产开单（<c>Pallet.StartCycle</c>）的判定结果。
///
/// 语义（Why）：开单链路的真实判定是「成品 → 生效 BOM → BOM 包装物料 → 已发布配方」，
/// 配方的业务粒度是包装规格而非成品，因此同一纸箱规格可承载多个成品。
/// 此处只暴露开单必需的字段，避免把配方内部结构泄露到开单下拉。
/// </summary>
public sealed record OrderableFinishedMaterialView(
    Guid MaterialId,
    string Code,
    string Name,
    string? Spec,
    string PackagingMaterialCode,
    string RecipeCode);

public sealed record OrderableFinishedMaterialPage(
    IReadOnlyList<OrderableFinishedMaterialView> Items,
    int Total);

public sealed record BomImportItemEntry(
    string PackagingMaterialCode,
    string FinishedMaterialCode,
    int PackQuantity,
    decimal? NominalGrossWeightKg = null,
    decimal? NominalNetWeightKg = null,
    bool IsEnabled = true,
    string? Notes = null);

public sealed record BomBatchImportReport(
    int CreatedHeaderCount,
    int CreatedItemCount,
    int UpdatedItemCount,
    int SkippedCount,
    int ReassignedCount,
    int AutoDisabledInactiveCount,
    IReadOnlyList<string> Messages);

public sealed record BomBatchRemoveResult(
    int DisabledCount,
    int DeletedCount);

public interface IMaterialBomRepository
{
    ValueTask<BomHeaderPage> ReadHeaderPageAsync(BomHeaderQuery query, CancellationToken cancellationToken);

    ValueTask<UnboundFinishedMaterialPage> ReadUnboundFinishedMaterialsAsync(
        int page,
        int pageSize,
        string? keyword,
        CancellationToken cancellationToken);

    ValueTask<BomDetailView?> GetHeaderDetailAsync(Guid bomId, CancellationToken cancellationToken);

    ValueTask<MaterialBomHeader?> FindHeaderAsync(Guid bomId, CancellationToken cancellationToken);

    ValueTask<MaterialBomHeader?> FindHeaderByPackagingMaterialIdAsync(
        Guid packagingMaterialId,
        CancellationToken cancellationToken);

    ValueTask<MaterialBomItem?> FindItemAsync(Guid itemId, CancellationToken cancellationToken);

    ValueTask<ResolvedMaterialBom?> FindActiveByFinishedMaterialCodeAsync(
        string finishedMaterialCode,
        CancellationToken cancellationToken);

    /// <summary>
    /// 读取全部可开单成品（开单下拉数据源）。
    ///
    /// 判定口径必须与 <c>PalletStartCycleCommandExecutor</c> 完全同源，否则会出现
    /// 「下拉选得到但开单失败」或「能开单但下拉不显示」。条件为：
    /// 1. 成品物料为 FinishedGoods 且未停用；
    /// 2. 存在生效 BOM（BOM 头与明细均启用）；
    /// 3. BOM 的包装物料未停用，且存在以其为包装物料的「已发布」配方。
    /// 返回结果按成品编码升序，便于下拉稳定展示。
    /// </summary>
    /// <param name="keyword">可选模糊关键字，匹配成品编码或名称。</param>
    ValueTask<OrderableFinishedMaterialPage> ReadOrderableFinishedMaterialsAsync(
        string? keyword,
        CancellationToken cancellationToken);

    ValueTask<BomActiveConflict?> FindActiveConflictAsync(
        Guid finishedMaterialId,
        Guid? excludeBomId,
        CancellationToken cancellationToken);

    ValueTask<int> CountEnabledItemsAsync(Guid bomId, CancellationToken cancellationToken);

    ValueTask SaveHeaderAsync(
        MaterialBomHeader header,
        long? expectedVersion,
        string changeKind,
        RuntimeEventCursor cursor,
        CancellationToken cancellationToken);

    ValueTask DeleteHeaderAsync(
        MaterialBomHeader header,
        long expectedVersion,
        bool physicalDelete,
        RuntimeEventCursor cursor,
        CancellationToken cancellationToken);

    ValueTask<BomBatchRemoveResult> BatchDeleteHeadersAsync(
        IReadOnlyList<(MaterialBomHeader Header, long ExpectedVersion)> toDisable,
        IReadOnlyList<(MaterialBomHeader Header, long ExpectedVersion)> toPhysicalDelete,
        RuntimeEventCursor cursor,
        CancellationToken cancellationToken);

    ValueTask SaveItemAsync(
        MaterialBomItem item,
        long? expectedVersion,
        MaterialBomHeader parentHeader,
        MaterialBomItem? conflictToDisable,
        long? conflictExpectedVersion,
        string changeKind,
        RuntimeEventCursor cursor,
        CancellationToken cancellationToken);

    ValueTask RemoveItemAsync(
        MaterialBomItem item,
        long expectedVersion,
        MaterialBomHeader parentHeader,
        bool physicalDelete,
        RuntimeEventCursor cursor,
        CancellationToken cancellationToken);

    ValueTask<BomBatchRemoveResult> BatchRemoveItemsAsync(
        MaterialBomHeader parentHeader,
        IReadOnlyList<(MaterialBomItem Item, long ExpectedVersion)> toDisable,
        IReadOnlyList<(MaterialBomItem Item, long ExpectedVersion)> toPhysicalDelete,
        RuntimeEventCursor cursor,
        CancellationToken cancellationToken);

    ValueTask<BomBatchImportReport> BatchImportAsync(
        IReadOnlyList<MaterialBomHeader> newHeaders,
        IReadOnlyList<(MaterialBomItem Item, long? ExpectedVersion, bool IsNew)> itemWrites,
        IReadOnlyList<(MaterialBomItem ConflictItem, long ExpectedVersion)> conflictsToDisable,
        int skippedCount,
        int reassignedCount,
        int autoDisabledInactiveCount,
        IReadOnlyList<string> messages,
        RuntimeEventCursor cursor,
        CancellationToken cancellationToken);
}
