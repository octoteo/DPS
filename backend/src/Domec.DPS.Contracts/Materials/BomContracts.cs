using System.Text.Json.Serialization;

namespace Domec.DPS.Contracts.Materials;

[JsonConverter(typeof(JsonStringEnumConverter<BomImportConflictStrategy>))]
public enum BomImportConflictStrategy
{
    Fail,
    SkipConflict,
    Reassign,
}

public sealed record BomCreateHeaderPayload(
    Guid PackagingMaterialId,
    string? BomCode = null,
    int PackQuantity = 1,
    decimal? NominalGrossWeightKg = null,
    decimal? NominalNetWeightKg = null,
    bool IsEnabled = true,
    string? Notes = null);

public sealed record BomUpdateHeaderPayload(
    Guid BomId,
    string? BomCode = null,
    int PackQuantity = 1,
    decimal? NominalGrossWeightKg = null,
    decimal? NominalNetWeightKg = null,
    bool IsEnabled = true,
    string? Notes = null);

public sealed record BomDeleteHeaderPayload(
    Guid BomId,
    bool PhysicalDelete = false,
    string? Reason = null);

public sealed record BomBatchDeleteHeaderEntryPayload(
    Guid BomId,
    long ExpectedVersion);

public sealed record BomBatchDeleteHeadersPayload(
    IReadOnlyList<BomBatchDeleteHeaderEntryPayload> Headers,
    bool PhysicalDelete = false,
    string? Reason = null);

public sealed record BomAddItemPayload(
    Guid BomId,
    Guid FinishedMaterialId,
    bool IsEnabled = true,
    string? Notes = null,
    bool ReassignFromConflict = false);

public sealed record BomUpdateItemPayload(
    Guid ItemId,
    bool IsEnabled = true,
    string? Notes = null,
    bool ReassignFromConflict = false);

public sealed record BomRemoveItemPayload(
    Guid ItemId,
    bool PhysicalDelete = false,
    string? Reason = null);

public sealed record BomBatchRemoveItemEntryPayload(
    Guid ItemId,
    long ExpectedVersion);

public sealed record BomBatchRemoveItemsPayload(
    Guid BomId,
    IReadOnlyList<BomBatchRemoveItemEntryPayload> Items,
    bool PhysicalDelete = false,
    string? Reason = null);

public sealed record BomImportItemPayload(
    string PackagingMaterialCode,
    string FinishedMaterialCode,
    int PackQuantity,
    decimal? NominalGrossWeightKg = null,
    decimal? NominalNetWeightKg = null,
    bool IsEnabled = true,
    string? Notes = null,
    string? BomCode = null);

public sealed record BomBatchImportPayload(
    IReadOnlyList<BomImportItemPayload> Items,
    BomImportConflictStrategy ConflictStrategy = BomImportConflictStrategy.Fail);

public sealed record BomHeaderResponse(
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

public sealed record BomKpiSummaryResponse(
    int TotalHeaderCount,
    int EnabledHeaderCount,
    int BoundFinishedMaterialCount,
    int UnboundFinishedMaterialCount,
    int RecipeCoverageCount);

public sealed record BomHeaderPageResponse(
    IReadOnlyList<BomHeaderResponse> Items,
    int Page,
    int PageSize,
    int Total,
    BomKpiSummaryResponse Kpi);

public sealed record BomItemResponse(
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

public sealed record BomDetailResponse(
    BomHeaderResponse Header,
    IReadOnlyList<BomItemResponse> Items);

public sealed record UnboundFinishedMaterialResponse(
    Guid MaterialId,
    string Code,
    string Name,
    string? Spec,
    string Status,
    string UnitOfMeasure);

public sealed record UnboundFinishedMaterialPageResponse(
    IReadOnlyList<UnboundFinishedMaterialResponse> Items,
    int Page,
    int PageSize,
    int Total);

public sealed record ResolvedMaterialBomResponse(
    Guid BomId,
    string BomCode,
    Guid PackagingMaterialId,
    string PackagingMaterialCode,
    string PackagingMaterialName,
    decimal? PackagingLengthMm,
    decimal? PackagingWidthMm,
    decimal? PackagingHeightMm,
    decimal? PackagingTareWeightKg,
    Guid FinishedMaterialId,
    string FinishedMaterialCode,
    string FinishedMaterialName,
    int PackQuantity,
    decimal? NominalGrossWeightKg,
    decimal? NominalNetWeightKg,
    Guid? PublishedRecipeVersionId,
    string? PublishedRecipeCode,
    string? PublishedRecipeName);

public sealed record BomChanged(
    Guid BomId,
    string BomCode,
    string PackagingMaterialCode,
    string ChangeKind,
    long Version,
    DateTimeOffset ChangedAt);
