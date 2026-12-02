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
    bool? IsEnabled = null,
    bool? HasRecipe = null);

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
    int PackQuantity,
    decimal? NominalGrossWeightKg,
    decimal? NominalNetWeightKg,
    bool IsEnabled,
    string? Notes,
    int EnabledItemCount,
    int TotalItemCount,
    Guid? PublishedRecipeVersionId,
    string? PublishedRecipeCode,
    string? PublishedRecipeName,
    long Version,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

public sealed record BomKpiSummary(
    int TotalHeaderCount,
    int EnabledHeaderCount,
    int BoundFinishedMaterialCount,
    int UnboundFinishedMaterialCount,
    int RecipeCoverageCount);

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

public sealed record BomImportItemEntry(
    string PackagingMaterialCode,
    string FinishedMaterialCode,
    int PackQuantity,
    decimal? NominalGrossWeightKg = null,
    decimal? NominalNetWeightKg = null,
    bool IsEnabled = true,
    string? Notes = null,
    string? BomCode = null);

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

    ValueTask<MaterialBomHeader?> FindHeaderByCodeAsync(
        string bomCode,
        CancellationToken cancellationToken);

    ValueTask<IReadOnlyList<MaterialBomHeader>> FindHeadersByPackagingMaterialIdAsync(
        Guid packagingMaterialId,
        CancellationToken cancellationToken);

    ValueTask<MaterialBomItem?> FindItemAsync(Guid itemId, CancellationToken cancellationToken);

    ValueTask<ResolvedMaterialBom?> FindActiveByFinishedMaterialCodeAsync(
        string finishedMaterialCode,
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
