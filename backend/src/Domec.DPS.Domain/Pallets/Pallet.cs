using Domec.DPS.Domain.Common;

namespace Domec.DPS.Domain.Pallets;

/// <summary>
/// 托盘基础资料状态枚举（对应封闭字典 PalletStatus）。
/// </summary>
public enum PalletStatus
{
    Active,
    Inactive,
}

/// <summary>
/// 托盘基础资料领域聚合根。
/// 负责强制执行编码规范化、编码不可修改、尺寸与最大载重边界以及启用态完整性不变量。
/// </summary>
public sealed class Pallet
{
    private Pallet() { }

    public Guid Id { get; private set; }
    public string Code { get; private set; } = string.Empty;
    public string CodeNormalized { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public string Area { get; private set; } = string.Empty;
    public PalletStatus Status { get; private set; }
    public decimal? LengthMm { get; private set; }
    public decimal? WidthMm { get; private set; }
    public decimal? HeightMm { get; private set; }
    public decimal? MaxLoadKg { get; private set; }

    /// <summary>
    /// 码垎总高上限（托盘 + 全部箱体）。与 <see cref="HeightMm"/>（托盘本体厚度）语义不同，
    /// 供配方编译的 PalletSpecificationSnapshot.MaximumHeightMm 使用。
    /// </summary>
    public decimal? MaxStackHeightMm { get; private set; }
    public string? Notes { get; private set; }
    public long Version { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    /// <summary>
    /// 创建新的托盘基础资料实体（初始版本号为 1）。
    /// </summary>
    public static Pallet Create(
        Guid id,
        string code,
        string name,
        string area,
        PalletStatus status,
        decimal? lengthMm,
        decimal? widthMm,
        decimal? heightMm,
        decimal? maxLoadKg,
        decimal? maxStackHeightMm,
        string? notes,
        DateTimeOffset now)
    {
        var pallet = new Pallet { Id = id, CreatedAt = now, Version = 1 };
        pallet.Apply(
            code,
            name,
            area,
            status,
            lengthMm,
            widthMm,
            heightMm,
            maxLoadKg,
            maxStackHeightMm,
            notes,
            now,
            incrementVersion: false,
            isUpdate: false);
        return pallet;
    }

    /// <summary>
    /// 更新现有托盘基础资料实体并递增版本号；强制编码不可变。
    /// </summary>
    public void Update(
        string code,
        string name,
        string area,
        PalletStatus status,
        decimal? lengthMm,
        decimal? widthMm,
        decimal? heightMm,
        decimal? maxLoadKg,
        decimal? maxStackHeightMm,
        string? notes,
        DateTimeOffset now)
    {
        Apply(
            code,
            name,
            area,
            status,
            lengthMm,
            widthMm,
            heightMm,
            maxLoadKg,
            maxStackHeightMm,
            notes,
            now,
            incrementVersion: true,
            isUpdate: true);
    }

    /// <summary>
    /// 从持久化存储重建领域对象。
    /// </summary>
    public static Pallet Rehydrate(
        Guid id,
        string code,
        string codeNormalized,
        string name,
        string area,
        PalletStatus status,
        decimal? lengthMm,
        decimal? widthMm,
        decimal? heightMm,
        decimal? maxLoadKg,
        decimal? maxStackHeightMm,
        string? notes,
        long version,
        DateTimeOffset createdAt,
        DateTimeOffset updatedAt) => new()
    {
        Id = id,
        Code = code,
        CodeNormalized = codeNormalized,
        Name = name,
        Area = area,
        Status = status,
        LengthMm = lengthMm,
        WidthMm = widthMm,
        HeightMm = heightMm,
        MaxLoadKg = maxLoadKg,
        MaxStackHeightMm = maxStackHeightMm,
        Notes = notes,
        Version = version,
        CreatedAt = createdAt,
        UpdatedAt = updatedAt,
    };

    private void Apply(
        string code,
        string name,
        string area,
        PalletStatus status,
        decimal? lengthMm,
        decimal? widthMm,
        decimal? heightMm,
        decimal? maxLoadKg,
        decimal? maxStackHeightMm,
        string? notes,
        DateTimeOffset now,
        bool incrementVersion,
        bool isUpdate)
    {
        var normalizedCode = NormalizeCode(code);
        if (isUpdate && !string.Equals(CodeNormalized, normalizedCode, StringComparison.Ordinal))
        {
            throw new DomainRuleException(
                "PalletCodeImmutable",
                "Pallet code cannot be modified once created.");
        }

        if (!Enum.IsDefined(status))
        {
            throw new DomainRuleException("InvalidPalletStatus", "Pallet status is invalid.");
        }

        var normalizedName = Required(name, "PalletName", 64);
        var normalizedArea = Required(area, "PalletArea", 32);
        var normalizedNotes = Optional(notes, 512);

        ValidateRangeIfPresent(lengthMm, 100m, 5000m, "PalletLengthMm", "mm");
        ValidateRangeIfPresent(widthMm, 100m, 5000m, "PalletWidthMm", "mm");
        ValidateRangeIfPresent(heightMm, 10m, 1000m, "PalletHeightMm", "mm");
        ValidateRangeIfPresent(maxLoadKg, 1m, 10000m, "PalletMaxLoadKg", "kg");

        // 码垎限高：容纳托盘本体 + 全部箱体，上限取工控常规区间 500~5000mm。
        ValidateRangeIfPresent(maxStackHeightMm, 500m, 5000m, "PalletMaxStackHeightMm", "mm");

        // 启用托盘前必须具备完整尺寸、码垎限高与最大载重，防止未确认生产值进入启用状态。
        if (status == PalletStatus.Active &&
            (lengthMm is null || widthMm is null || heightMm is null ||
             maxLoadKg is null || maxStackHeightMm is null))
        {
            throw new DomainRuleException(
                "PalletSpecificationIncomplete",
                "启用托盘前必须补齐完整的正数长、宽、高、码垎限高与最大载重。");
        }

        Code = normalizedCode;
        CodeNormalized = normalizedCode;
        Name = normalizedName;
        Area = normalizedArea;
        Status = status;
        LengthMm = lengthMm;
        WidthMm = widthMm;
        HeightMm = heightMm;
        MaxLoadKg = maxLoadKg;
        MaxStackHeightMm = maxStackHeightMm;
        Notes = normalizedNotes;
        UpdatedAt = now;
        if (incrementVersion)
        {
            Version++;
        }
    }

    public static string NormalizeCode(string? value)
    {
        var trimmed = value?.Trim() ?? string.Empty;
        if (trimmed.Length is 0 or > 32 ||
            !trimmed.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-'))
        {
            throw new DomainRuleException(
                "InvalidPalletCode",
                "PalletCode must contain 1..32 ASCII letters, digits, '_' or '-'.");
        }

        return trimmed.ToUpperInvariant();
    }

    private static string Required(string? value, string field, int maxLength)
    {
        var normalized = value?.Trim() ?? string.Empty;
        if (normalized.Length is 0 || normalized.Length > maxLength)
        {
            throw new DomainRuleException(
                $"Invalid{field}",
                $"{field} must contain 1..{maxLength} characters.");
        }

        return normalized;
    }

    private static string? Optional(string? value, int maxLength)
    {
        var normalized = value?.Trim();
        if (string.IsNullOrEmpty(normalized))
        {
            return null;
        }

        if (normalized.Length > maxLength)
        {
            throw new DomainRuleException(
                "FieldTooLong",
                $"Optional text must not exceed {maxLength} characters.");
        }

        return normalized;
    }

    private static void ValidateRangeIfPresent(
        decimal? value,
        decimal min,
        decimal max,
        string field,
        string unit)
    {
        if (value is not null && (value.Value < min || value.Value > max))
        {
            throw new DomainRuleException(
                $"Invalid{field}",
                $"{field} must be within {min}..{max} {unit}.");
        }
    }
}
