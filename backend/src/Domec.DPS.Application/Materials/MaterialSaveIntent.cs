using Domec.DPS.Domain.Materials;

namespace Domec.DPS.Application.Materials;

public sealed record MaterialSaveIntent(
    Guid? MaterialId,
    string Code,
    string Name,
    MaterialKind Kind,
    MaterialStatus Status,
    decimal? LengthMm,
    decimal? WidthMm,
    decimal? HeightMm,
    string UnitOfMeasure,
    string? Barcode,
    string? Gtin,
    decimal? TareWeightKg,
    bool EnabledForPalletizing,
    string? Notes,
    string? Spec = null,
    string? LabelFace = null);
