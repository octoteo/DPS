using System.Globalization;
using Domec.DPS.Domain.Materials;
using SqlSugar;

namespace Domec.DPS.Persistence.SqlSugar.Materials;

[SugarTable("material_bom_headers")]
internal sealed class MaterialBomHeaderEntity
{
    [SugarColumn(ColumnName = "bom_id", IsPrimaryKey = true)] public string BomId { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "bom_code")] public string BomCode { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "bom_code_normalized")] public string BomCodeNormalized { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "packaging_material_id")] public string PackagingMaterialId { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "packaging_material_code")] public string PackagingMaterialCode { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "pack_quantity")] public int PackQuantity { get; set; } = 1;
    [SugarColumn(ColumnName = "nominal_gross_weight_kg", IsNullable = true)] public decimal? NominalGrossWeightKg { get; set; }
    [SugarColumn(ColumnName = "nominal_net_weight_kg", IsNullable = true)] public decimal? NominalNetWeightKg { get; set; }
    [SugarColumn(ColumnName = "is_enabled")] public int IsEnabled { get; set; } = 1;
    [SugarColumn(ColumnName = "notes", IsNullable = true)] public string? Notes { get; set; }
    [SugarColumn(ColumnName = "created_by", IsNullable = true)] public string? CreatedBy { get; set; }
    [SugarColumn(ColumnName = "version")] public long Version { get; set; }
    [SugarColumn(ColumnName = "created_at")] public string CreatedAt { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "updated_at")] public string UpdatedAt { get; set; } = string.Empty;

    public static MaterialBomHeaderEntity FromDomain(MaterialBomHeader header) => new()
    {
        BomId = header.Id.ToString("D"),
        BomCode = header.BomCode,
        BomCodeNormalized = header.BomCode.Trim().ToUpperInvariant(),
        PackagingMaterialId = header.PackagingMaterialId.ToString("D"),
        PackagingMaterialCode = header.PackagingMaterialCode,
        PackQuantity = header.PackQuantity,
        NominalGrossWeightKg = header.NominalGrossWeightKg,
        NominalNetWeightKg = header.NominalNetWeightKg,
        IsEnabled = header.IsEnabled ? 1 : 0,
        Notes = header.Notes,
        CreatedBy = header.CreatedBy,
        Version = header.Version,
        CreatedAt = header.CreatedAt.ToString("O"),
        UpdatedAt = header.UpdatedAt.ToString("O"),
    };

    public MaterialBomHeader ToDomain(IEnumerable<MaterialBomItem>? items = null) =>
        MaterialBomHeader.Rehydrate(
            Guid.Parse(BomId),
            BomCode,
            Guid.Parse(PackagingMaterialId),
            PackagingMaterialCode,
            PackQuantity,
            NominalGrossWeightKg,
            NominalNetWeightKg,
            IsEnabled != 0,
            Notes,
            CreatedBy,
            Version,
            DateTimeOffset.Parse(CreatedAt, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
            DateTimeOffset.Parse(UpdatedAt, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
            items);
}

[SugarTable("material_bom_items")]
internal sealed class MaterialBomItemEntity
{
    [SugarColumn(ColumnName = "item_id", IsPrimaryKey = true)] public string ItemId { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "bom_id")] public string BomId { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "finished_material_id")] public string FinishedMaterialId { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "finished_material_code")] public string FinishedMaterialCode { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "is_enabled")] public int IsEnabled { get; set; } = 1;
    [SugarColumn(ColumnName = "notes", IsNullable = true)] public string? Notes { get; set; }
    [SugarColumn(ColumnName = "version")] public long Version { get; set; }
    [SugarColumn(ColumnName = "created_at")] public string CreatedAt { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "updated_at")] public string UpdatedAt { get; set; } = string.Empty;

    public static MaterialBomItemEntity FromDomain(MaterialBomItem item) => new()
    {
        ItemId = item.Id.ToString("D"),
        BomId = item.BomId.ToString("D"),
        FinishedMaterialId = item.FinishedMaterialId.ToString("D"),
        FinishedMaterialCode = item.FinishedMaterialCode,
        IsEnabled = item.IsEnabled ? 1 : 0,
        Notes = item.Notes,
        Version = item.Version,
        CreatedAt = item.CreatedAt.ToString("O"),
        UpdatedAt = item.UpdatedAt.ToString("O"),
    };

    public MaterialBomItem ToDomain() =>
        MaterialBomItem.Rehydrate(
            Guid.Parse(ItemId),
            Guid.Parse(BomId),
            Guid.Parse(FinishedMaterialId),
            FinishedMaterialCode,
            IsEnabled != 0,
            Notes,
            Version,
            DateTimeOffset.Parse(CreatedAt, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
            DateTimeOffset.Parse(UpdatedAt, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind));
}
