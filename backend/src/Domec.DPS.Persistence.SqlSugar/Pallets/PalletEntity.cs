using System.Globalization;
using Domec.DPS.Domain.Pallets;
using SqlSugar;

namespace Domec.DPS.Persistence.SqlSugar.Pallets;

[SugarTable("pallets")]
internal sealed class PalletEntity
{
    [SugarColumn(ColumnName = "pallet_id", IsPrimaryKey = true)] public string PalletId { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "code")] public string Code { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "code_normalized")] public string CodeNormalized { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "name")] public string Name { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "area")] public string Area { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "length_mm", IsNullable = true)] public decimal? LengthMm { get; set; }
    [SugarColumn(ColumnName = "width_mm", IsNullable = true)] public decimal? WidthMm { get; set; }
    [SugarColumn(ColumnName = "height_mm", IsNullable = true)] public decimal? HeightMm { get; set; }
    [SugarColumn(ColumnName = "max_load_kg", IsNullable = true)] public decimal? MaxLoadKg { get; set; }
    /// <summary>码垎总高上限（托盘 + 全部箱体），供配方编译使用。</summary>
    [SugarColumn(ColumnName = "max_stack_height_mm", IsNullable = true)] public decimal? MaxStackHeightMm { get; set; }
    [SugarColumn(ColumnName = "status")] public string Status { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "notes", IsNullable = true)] public string? Notes { get; set; }
    [SugarColumn(ColumnName = "version")] public long Version { get; set; }
    [SugarColumn(ColumnName = "created_at")] public string CreatedAt { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "updated_at")] public string UpdatedAt { get; set; } = string.Empty;

    public static PalletEntity FromDomain(Pallet pallet) => new()
    {
        PalletId = pallet.Id.ToString("D"),
        Code = pallet.Code,
        CodeNormalized = pallet.CodeNormalized,
        Name = pallet.Name,
        Area = pallet.Area,
        LengthMm = pallet.LengthMm,
        WidthMm = pallet.WidthMm,
        HeightMm = pallet.HeightMm,
        MaxLoadKg = pallet.MaxLoadKg,
        MaxStackHeightMm = pallet.MaxStackHeightMm,
        Status = pallet.Status.ToString(),
        Notes = pallet.Notes,
        Version = pallet.Version,
        CreatedAt = pallet.CreatedAt.ToString("O"),
        UpdatedAt = pallet.UpdatedAt.ToString("O"),
    };

    public Pallet ToDomain() => Pallet.Rehydrate(
        Guid.Parse(PalletId),
        Code,
        CodeNormalized,
        Name,
        Area,
        Enum.Parse<PalletStatus>(Status),
        LengthMm,
        WidthMm,
        HeightMm,
        MaxLoadKg,
        MaxStackHeightMm,
        Notes,
        Version,
        DateTimeOffset.Parse(CreatedAt, CultureInfo.InvariantCulture),
        DateTimeOffset.Parse(UpdatedAt, CultureInfo.InvariantCulture));
}
