using System.Text.Json.Serialization;

namespace Domec.DPS.Contracts.Materials;

[JsonConverter(typeof(JsonStringEnumConverter<MaterialKind>))]
public enum MaterialKind { FinishedGoods, Packaging }

[JsonConverter(typeof(JsonStringEnumConverter<MaterialStatus>))]
public enum MaterialStatus { Active, Inactive, NeedsMapping }

public sealed record MaterialDimensionsResponse(decimal Length, decimal Width, decimal Height);

public sealed record MaterialPalletizingEligibilityResponse(
    bool Eligible,
    string? Code,
    string? DisabledReason,
    Guid? CapabilityProfileId,
    long? CapabilityRevision,
    long? CapabilityVersion);

public sealed record MaterialResponse(
    Guid Id, long Version, string Code, string Name, MaterialKind Kind, MaterialStatus Status,
    MaterialDimensionsResponse? DimensionsMm, string UnitOfMeasure, string? Barcode, string? Gtin,
    decimal? TareWeightKg, bool EnabledForPalletizing,
    MaterialPalletizingEligibilityResponse PalletizingEligibility, string? Notes,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt,
    string? Spec = null,
    decimal? LengthMm = null,
    decimal? WidthMm = null,
    decimal? HeightMm = null,
    string? LabelFace = null);

public sealed record MaterialPageResponse(
    IReadOnlyList<MaterialResponse> Items, int Page, int PageSize, int Total);

public sealed record MaterialSavePayload(
    Guid? MaterialId, string Code, string Name, MaterialKind Kind, MaterialStatus Status,
    decimal? LengthMm, decimal? WidthMm, decimal? HeightMm, string UnitOfMeasure,
    string? Barcode, string? Gtin, decimal? TareWeightKg, bool EnabledForPalletizing, string? Notes,
    string? Spec = null,
    string? LabelFace = null);

public sealed record MaterialDeletePayload(Guid MaterialId);

public sealed record MaterialRecipeUsageResponse(
    Guid RecipeVersionId,
    Guid RecipeId,
    string RecipeCode,
    string RecipeName,
    long Revision,
    string Lifecycle,
    long Version);

public sealed record MaterialRecipeUsagePageResponse(
    IReadOnlyList<MaterialRecipeUsageResponse> Items,
    int Page,
    int PageSize,
    int Total);

public sealed record MaterialDetailResponse(
    MaterialResponse Material,
    int RecipeUsageCount,
    IReadOnlyList<MaterialRecipeUsageResponse> RecentRecipeUsages,
    int ProductionBatchCount,
    int PalletCycleCount);
