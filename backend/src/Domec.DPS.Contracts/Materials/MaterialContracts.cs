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
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);

public sealed record MaterialPageResponse(
    IReadOnlyList<MaterialResponse> Items, int Page, int PageSize, int Total);

public sealed record MaterialSavePayload(
    Guid? MaterialId, string Code, string Name, MaterialKind Kind, MaterialStatus Status,
    decimal? LengthMm, decimal? WidthMm, decimal? HeightMm, string UnitOfMeasure,
    string? Barcode, string? Gtin, decimal? TareWeightKg, bool EnabledForPalletizing, string? Notes);
