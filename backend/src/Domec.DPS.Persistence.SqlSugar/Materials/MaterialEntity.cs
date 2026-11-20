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
        ParseIsoDateTimeOffset(CreatedAt),
        ParseIsoDateTimeOffset(UpdatedAt),
        Spec, LabelFace);

    private static DateTimeOffset ParseIsoDateTimeOffset(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return DateTimeOffset.UtcNow;
        }

        if (DateTimeOffset.TryParse(raw, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind, out var parsed))
        {
            return parsed;
        }

        // 容错处理诸如 "2026-11-19T03:00:260676Z"（缺少秒数小数点，第17-18位为秒，第19位起为微秒）
        var match = System.Text.RegularExpressions.Regex.Match(raw, @"^(\d{4}-\d{2}-\d{2}T\d{2}:\d{2}):(\d{2})(\d{6})Z$");
        if (match.Success)
        {
            var normalized = $"{match.Groups[1].Value}:{match.Groups[2].Value}.{match.Groups[3].Value}Z";
            if (DateTimeOffset.TryParse(normalized, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind, out var patched))
            {
                return patched;
            }
        }

        if (DateTimeOffset.TryParse(raw, out var fallback))
        {
            return fallback;
        }

        return DateTimeOffset.UtcNow;
    }
}
