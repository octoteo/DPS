using System.Text.Json.Serialization;

namespace Domec.DPS.Contracts.Pallets;

[JsonConverter(typeof(JsonStringEnumConverter<PalletStatus>))]
public enum PalletStatus
{
    Active,
    Inactive,
}

public sealed record PalletDimensionsResponse(decimal Length, decimal Width, decimal Height);

public sealed record PalletResponse(
    Guid Id,
    long Version,
    string Code,
    string Name,
    string Area,
    PalletStatus Status,
    PalletDimensionsResponse? DimensionsMm,
    decimal? LengthMm,
    decimal? WidthMm,
    decimal? HeightMm,
    decimal? MaxLoadKg,
    decimal? MaxStackHeightMm,
    string? Notes,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

public sealed record PalletPageResponse(
    IReadOnlyList<PalletResponse> Items,
    int Page,
    int PageSize,
    int Total);

public sealed record PalletSavePayload(
    Guid? PalletId,
    string Code,
    string Name,
    string Area,
    PalletStatus Status,
    decimal? LengthMm,
    decimal? WidthMm,
    decimal? HeightMm,
    decimal? MaxLoadKg,
    decimal? MaxStackHeightMm,
    string? Notes);

public sealed record PalletDeletePayload(Guid PalletId);
