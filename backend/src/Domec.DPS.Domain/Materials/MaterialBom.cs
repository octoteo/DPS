using Domec.DPS.Domain.Common;
using Domec.DPS.Domain.Materials;

namespace Domec.DPS.Domain.Materials;

/// <summary>
/// 物料清单头部聚合根（Header）：以包装物料（纸箱）为主体，1 款纸箱对应 1 套 BOM 头。
/// 物理尺寸与空箱皮重以基础物料表为唯一事实源，不冗余拷贝。
/// </summary>
public sealed class MaterialBomHeader
{
    private readonly List<MaterialBomItem> _items = [];

    private MaterialBomHeader() { }

    public Guid Id { get; private set; }
    public string BomCode { get; private set; } = string.Empty;
    public Guid PackagingMaterialId { get; private set; }
    public string PackagingMaterialCode { get; private set; } = string.Empty;
    public bool IsEnabled { get; private set; }
    public string? Notes { get; private set; }
    public string? CreatedBy { get; private set; }
    public long Version { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public IReadOnlyList<MaterialBomItem> Items => _items;

    /// <summary>新建包装纸箱 BOM 头部。</summary>
    public static MaterialBomHeader Create(
        Guid id,
        string? bomCode,
        Material packagingMaterial,
        bool isEnabled,
        string? notes,
        string? createdBy,
        DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(packagingMaterial);
        if (id == Guid.Empty)
        {
            throw new DomainRuleException("InvalidBomId", "BOM 主键标识不能为空。");
        }
        EnsurePackagingMaterial(packagingMaterial);
        EnsureEnabledAllowedForMaterial(isEnabled, packagingMaterial.Status, packagingMaterial.Code, "包装纸箱");

        var normalizedCode = NormalizeBomCode(bomCode, packagingMaterial.Code);

        return new MaterialBomHeader
        {
            Id = id,
            BomCode = normalizedCode,
            PackagingMaterialId = packagingMaterial.Id,
            PackagingMaterialCode = packagingMaterial.Code,
            IsEnabled = isEnabled,
            Notes = NormalizeOptional(notes, 512),
            CreatedBy = NormalizeOptional(createdBy, 128),
            Version = 1,
            CreatedAt = now,
            UpdatedAt = now,
        };
    }

    /// <summary>更新 BOM 头部编码、启用状态与备注。</summary>
    public void Update(
        string? bomCode,
        bool isEnabled,
        string? notes,
        MaterialStatus packagingMaterialStatus,
        DateTimeOffset now)
    {
        EnsureEnabledAllowedForMaterial(isEnabled, packagingMaterialStatus, PackagingMaterialCode, "包装纸箱");
        BomCode = NormalizeBomCode(bomCode, PackagingMaterialCode);
        IsEnabled = isEnabled;
        Notes = NormalizeOptional(notes, 512);
        UpdatedAt = now;
        Version++;
    }

    /// <summary>软停用 BOM 头部。</summary>
    public void Disable(DateTimeOffset now)
    {
        if (!IsEnabled)
        {
            return;
        }
        IsEnabled = false;
        UpdatedAt = now;
        Version++;
    }

    /// <summary>向 BOM 头部添加成品物料明细行。</summary>
    public MaterialBomItem AddItem(
        Guid itemId,
        Material finishedMaterial,
        MaterialStatus packagingMaterialStatus,
        int packQuantity,
        decimal? nominalGrossWeightKg,
        decimal? nominalNetWeightKg,
        bool isEnabled,
        string? notes,
        DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(finishedMaterial);
        if (_items.Any(item => item.FinishedMaterialId == finishedMaterial.Id))
        {
            throw new DomainRuleException(
                "DuplicateBomFinishedMaterial",
                $"包装纸箱「{PackagingMaterialCode}」的物料清单中已包含成品「{finishedMaterial.Code}」，请直接编辑原明细行。");
        }

        var created = MaterialBomItem.Create(
            itemId,
            Id,
            finishedMaterial,
            packagingMaterialStatus,
            packQuantity,
            nominalGrossWeightKg,
            nominalNetWeightKg,
            isEnabled,
            notes,
            now);
        _items.Add(created);
        return created;
    }

    public static MaterialBomHeader Rehydrate(
        Guid id,
        string bomCode,
        Guid packagingMaterialId,
        string packagingMaterialCode,
        bool isEnabled,
        string? notes,
        string? createdBy,
        long version,
        DateTimeOffset createdAt,
        DateTimeOffset updatedAt,
        IEnumerable<MaterialBomItem>? items = null)
    {
        var header = new MaterialBomHeader
        {
            Id = id,
            BomCode = bomCode,
            PackagingMaterialId = packagingMaterialId,
            PackagingMaterialCode = packagingMaterialCode,
            IsEnabled = isEnabled,
            Notes = notes,
            CreatedBy = createdBy,
            Version = version,
            CreatedAt = createdAt,
            UpdatedAt = updatedAt,
        };
        if (items is not null)
        {
            header._items.AddRange(items);
        }
        return header;
    }

    internal static void EnsurePackagingMaterial(Material material)
    {
        if (material.Kind != MaterialKind.Packaging)
        {
            throw new DomainRuleException(
                "PackagingMaterialRequiredForBomHeader",
                $"物料「{material.Code}」类型为成品，不能作为 BOM 头部纸箱主体。请选择分类为「包装物料」的纸箱。");
        }
    }

    internal static void EnsureEnabledAllowedForMaterial(
        bool isEnabled,
        MaterialStatus materialStatus,
        string materialCode,
        string roleLabel)
    {
        if (isEnabled && materialStatus == MaterialStatus.Inactive)
        {
            throw new DomainRuleException(
                "InactiveMaterialCannotEnableBom",
                $"{roleLabel}「{materialCode}」当前处于「已停用」状态，禁止设为启用态 BOM（仅允许保留或导入为停用状态）。");
        }
    }

    private static string NormalizeBomCode(string? bomCode, string packagingMaterialCode)
    {
        var candidate = string.IsNullOrWhiteSpace(bomCode)
            ? $"BOM-{packagingMaterialCode}"
            : bomCode.Trim().ToUpperInvariant();
        if (candidate.Length is 0 or > 64)
        {
            throw new DomainRuleException("InvalidBomCode", "BOM 编码长度必须在 1 到 64 个字符之间。");
        }
        return candidate;
    }

    internal static string? NormalizeOptional(string? value, int maxLength)
    {
        var trimmed = value?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return null;
        }
        if (trimmed.Length > maxLength)
        {
            throw new DomainRuleException("BomFieldTooLong", $"备注文本长度不能超过 {maxLength} 个字符。");
        }
        return trimmed;
    }
}

/// <summary>
/// 物料清单明细实体（Detail）：定义适用该纸箱的成品物料及装箱参数。
/// </summary>
public sealed class MaterialBomItem
{
    private MaterialBomItem() { }

    public Guid Id { get; private set; }
    public Guid BomId { get; private set; }
    public Guid FinishedMaterialId { get; private set; }
    public string FinishedMaterialCode { get; private set; } = string.Empty;
    public int PackQuantity { get; private set; }
    public decimal? NominalGrossWeightKg { get; private set; }
    public decimal? NominalNetWeightKg { get; private set; }
    public bool IsEnabled { get; private set; }
    public string? Notes { get; private set; }
    public long Version { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    public static MaterialBomItem Create(
        Guid id,
        Guid bomId,
        Material finishedMaterial,
        MaterialStatus packagingMaterialStatus,
        int packQuantity,
        decimal? nominalGrossWeightKg,
        decimal? nominalNetWeightKg,
        bool isEnabled,
        string? notes,
        DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(finishedMaterial);
        if (id == Guid.Empty || bomId == Guid.Empty)
        {
            throw new DomainRuleException("InvalidBomItemId", "BOM 明细标识或所属 BOM 头标识不能为空。");
        }
        EnsureFinishedMaterial(finishedMaterial);
        MaterialBomHeader.EnsureEnabledAllowedForMaterial(isEnabled, packagingMaterialStatus, finishedMaterial.Code, "所属包装纸箱");
        MaterialBomHeader.EnsureEnabledAllowedForMaterial(isEnabled, finishedMaterial.Status, finishedMaterial.Code, "成品物料");
        ValidatePackParameters(packQuantity, nominalGrossWeightKg, nominalNetWeightKg);

        return new MaterialBomItem
        {
            Id = id,
            BomId = bomId,
            FinishedMaterialId = finishedMaterial.Id,
            FinishedMaterialCode = finishedMaterial.Code,
            PackQuantity = packQuantity,
            NominalGrossWeightKg = nominalGrossWeightKg,
            NominalNetWeightKg = nominalNetWeightKg,
            IsEnabled = isEnabled,
            Notes = MaterialBomHeader.NormalizeOptional(notes, 512),
            Version = 1,
            CreatedAt = now,
            UpdatedAt = now,
        };
    }

    public void Update(
        int packQuantity,
        decimal? nominalGrossWeightKg,
        decimal? nominalNetWeightKg,
        bool isEnabled,
        string? notes,
        MaterialStatus packagingMaterialStatus,
        MaterialStatus finishedMaterialStatus,
        DateTimeOffset now)
    {
        MaterialBomHeader.EnsureEnabledAllowedForMaterial(isEnabled, packagingMaterialStatus, FinishedMaterialCode, "所属包装纸箱");
        MaterialBomHeader.EnsureEnabledAllowedForMaterial(isEnabled, finishedMaterialStatus, FinishedMaterialCode, "成品物料");
        ValidatePackParameters(packQuantity, nominalGrossWeightKg, nominalNetWeightKg);

        PackQuantity = packQuantity;
        NominalGrossWeightKg = nominalGrossWeightKg;
        NominalNetWeightKg = nominalNetWeightKg;
        IsEnabled = isEnabled;
        Notes = MaterialBomHeader.NormalizeOptional(notes, 512);
        UpdatedAt = now;
        Version++;
    }

    public void Disable(DateTimeOffset now)
    {
        if (!IsEnabled)
        {
            return;
        }
        IsEnabled = false;
        UpdatedAt = now;
        Version++;
    }

    public static MaterialBomItem Rehydrate(
        Guid id,
        Guid bomId,
        Guid finishedMaterialId,
        string finishedMaterialCode,
        int packQuantity,
        decimal? nominalGrossWeightKg,
        decimal? nominalNetWeightKg,
        bool isEnabled,
        string? notes,
        long version,
        DateTimeOffset createdAt,
        DateTimeOffset updatedAt) => new()
        {
            Id = id,
            BomId = bomId,
            FinishedMaterialId = finishedMaterialId,
            FinishedMaterialCode = finishedMaterialCode,
            PackQuantity = packQuantity,
            NominalGrossWeightKg = nominalGrossWeightKg,
            NominalNetWeightKg = nominalNetWeightKg,
            IsEnabled = isEnabled,
            Notes = notes,
            Version = version,
            CreatedAt = createdAt,
            UpdatedAt = updatedAt,
        };

    private static void EnsureFinishedMaterial(Material material)
    {
        if (material.Kind != MaterialKind.FinishedGoods)
        {
            throw new DomainRuleException(
                "FinishedGoodsRequiredForBomItem",
                $"物料「{material.Code}」类型为包装物料，禁止作为 BOM 子项成品添加，避免循环引用。");
        }
    }

    private static void ValidatePackParameters(
        int packQuantity,
        decimal? nominalGrossWeightKg,
        decimal? nominalNetWeightKg)
    {
        if (packQuantity is < 1 or > 100_000)
        {
            throw new DomainRuleException("InvalidPackQuantity", "装箱数量必须为 1 到 100000 之间的正整数。");
        }
        if (nominalGrossWeightKg is <= 0 or > 10_000)
        {
            throw new DomainRuleException("InvalidNominalGrossWeight", "单箱标称毛重若填写，必须大于 0 且不超过 10000 kg。");
        }
        if (nominalNetWeightKg is <= 0 or > 10_000)
        {
            throw new DomainRuleException("InvalidNominalNetWeight", "单箱标称净重若填写，必须大于 0 且不超过 10000 kg。");
        }
        if (nominalGrossWeightKg.HasValue && nominalNetWeightKg.HasValue && nominalGrossWeightKg.Value < nominalNetWeightKg.Value)
        {
            throw new DomainRuleException(
                "GrossWeightLessThanNetWeight",
                $"单箱标称毛重（{nominalGrossWeightKg.Value:0.###} kg）不能小于单箱标称净重（{nominalNetWeightKg.Value:0.###} kg），请核对后重新填写。");
        }
    }
}

/// <summary>
/// 产线运行时及条码标签解析视图：通过成品物料编码确定性反查唯一生效纸箱、装箱参数与纸箱尺寸。
/// </summary>
public sealed record ResolvedMaterialBom(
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
    decimal? NominalNetWeightKg);
