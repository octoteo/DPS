using Domec.DPS.Domain.Materials;
using SqlSugar;

namespace Domec.DPS.Persistence.SqlSugar.Materials;

[SugarTable("materials")]
internal sealed class MaterialEntity
{
    [SugarColumn(ColumnName = "material_id", IsPrimaryKey = true)] public string MaterialId { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "code")] public string Code { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "code_normalized")] public string CodeNormalized { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "name")] public string Name { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "kind")] public string Kind { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "status")] public string Status { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "length_mm", IsNullable = true)] public decimal? LengthMm { get; set; }
    [SugarColumn(ColumnName = "width_mm", IsNullable = true)] public decimal? WidthMm { get; set; }
    [SugarColumn(ColumnName = "height_mm", IsNullable = true)] public decimal? HeightMm { get; set; }
    [SugarColumn(ColumnName = "unit_of_measure")] public string UnitOfMeasure { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "barcode", IsNullable = true)] public string? Barcode { get; set; }
    [SugarColumn(ColumnName = "gtin", IsNullable = true)] public string? Gtin { get; set; }
    [SugarColumn(ColumnName = "tare_weight_kg", IsNullable = true)] public decimal? TareWeightKg { get; set; }
    [SugarColumn(ColumnName = "enabled_for_palletizing")] public int EnabledForPalletizing { get; set; }
    [SugarColumn(ColumnName = "notes", IsNullable = true)] public string? Notes { get; set; }
    [SugarColumn(ColumnName = "spec", IsNullable = true)] public string? Spec { get; set; }
    [SugarColumn(ColumnName = "label_face", IsNullable = true)] public string? LabelFace { get; set; }
    [SugarColumn(ColumnName = "version")] public long Version { get; set; }
    [SugarColumn(ColumnName = "created_at")] public string CreatedAt { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "updated_at")] public string UpdatedAt { get; set; } = string.Empty;

    public static MaterialEntity FromDomain(Material material) => new()
    {
        MaterialId = material.Id.ToString("D"), Code = material.Code,
        CodeNormalized = material.Code.ToUpperInvariant(), Name = material.Name,
        Kind = material.Kind.ToString(), Status = material.Status.ToString(),
        LengthMm = material.LengthMm, WidthMm = material.WidthMm, HeightMm = material.HeightMm,
        UnitOfMeasure = material.UnitOfMeasure, Barcode = material.Barcode, Gtin = material.Gtin,
        TareWeightKg = material.TareWeightKg, EnabledForPalletizing = material.EnabledForPalletizing ? 1 : 0,
        Notes = material.Notes, Spec = material.Spec, LabelFace = material.LabelFace, Version = material.Version,
        CreatedAt = material.CreatedAt.ToString("O"), UpdatedAt = material.UpdatedAt.ToString("O"),
    };

    public Material ToDomain() => Material.Rehydrate(
        Guid.Parse(MaterialId), Code, Name, Enum.Parse<MaterialKind>(Kind), Enum.Parse<MaterialStatus>(Status),
        LengthMm, WidthMm, HeightMm, UnitOfMeasure, Barcode, Gtin, TareWeightKg,
        EnabledForPalletizing != 0, Notes, Version,
        DateTimeOffset.Parse(CreatedAt, System.Globalization.CultureInfo.InvariantCulture),
        DateTimeOffset.Parse(UpdatedAt, System.Globalization.CultureInfo.InvariantCulture),
        Spec, LabelFace);
}
