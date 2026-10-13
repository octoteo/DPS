using Domec.DPS.Domain.Common;

namespace Domec.DPS.Domain.Materials;

public enum MaterialKind
{
    FinishedGoods,
    Packaging,
}

public enum MaterialStatus
{
    Active,
    Inactive,
    NeedsMapping,
}

public sealed class Material
{
    private Material() { }

    public Guid Id { get; private set; }
    public string Code { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public string? Spec { get; private set; }
    public MaterialKind Kind { get; private set; }
    public MaterialStatus Status { get; private set; }
    public decimal? LengthMm { get; private set; }
    public decimal? WidthMm { get; private set; }
    public decimal? HeightMm { get; private set; }
    public string UnitOfMeasure { get; private set; } = string.Empty;
    public string? Barcode { get; private set; }
    public string? Gtin { get; private set; }
    public decimal? TareWeightKg { get; private set; }
    public bool EnabledForPalletizing { get; private set; }
    public string? LabelFace { get; private set; }
    public string? Notes { get; private set; }
    public long Version { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    public static Material Create(
        Guid id,
        string code,
        string name,
        MaterialKind kind,
        MaterialStatus status,
        decimal? lengthMm,
        decimal? widthMm,
        decimal? heightMm,
        string unitOfMeasure,
        string? barcode,
        string? gtin,
        decimal? tareWeightKg,
        bool enabledForPalletizing,
        string? notes,
        DateTimeOffset now,
        string? spec = null,
        bool capabilityValidated = false,
        string? labelFace = null)
    {
        var material = new Material { Id = id, CreatedAt = now, Version = 1 };
        material.Apply(code, name, kind, status, lengthMm, widthMm, heightMm, unitOfMeasure,
            barcode, gtin, tareWeightKg, enabledForPalletizing, notes, now, incrementVersion: false,
            spec: spec,
            capabilityValidated: capabilityValidated,
            isUpdate: false,
            labelFace: labelFace);
        return material;
    }

    public void Update(
        string code,
        string name,
        MaterialKind kind,
        MaterialStatus status,
        decimal? lengthMm,
        decimal? widthMm,
        decimal? heightMm,
        string unitOfMeasure,
        string? barcode,
        string? gtin,
        decimal? tareWeightKg,
        bool enabledForPalletizing,
        string? notes,
        DateTimeOffset now,
        string? spec = null,
        bool capabilityValidated = false,
        string? labelFace = null)
    {
        Apply(code, name, kind, status, lengthMm, widthMm, heightMm, unitOfMeasure,
            barcode, gtin, tareWeightKg, enabledForPalletizing, notes, now, incrementVersion: true,
            spec: spec,
            capabilityValidated: capabilityValidated,
            isUpdate: true,
            labelFace: labelFace);
    }

    public static Material Rehydrate(
        Guid id, string code, string name, MaterialKind kind, MaterialStatus status,
        decimal? lengthMm, decimal? widthMm, decimal? heightMm, string unitOfMeasure,
        string? barcode, string? gtin, decimal? tareWeightKg, bool enabledForPalletizing,
        string? notes, long version, DateTimeOffset createdAt, DateTimeOffset updatedAt,
        string? spec = null, string? labelFace = null) => new()
    {
        Id = id, Code = code, Name = name, Kind = kind, Status = status,
        LengthMm = lengthMm, WidthMm = widthMm, HeightMm = heightMm,
        UnitOfMeasure = unitOfMeasure, Barcode = barcode, Gtin = gtin,
        TareWeightKg = tareWeightKg, EnabledForPalletizing = enabledForPalletizing,
        LabelFace = string.IsNullOrWhiteSpace(labelFace)
            ? (kind == MaterialKind.Packaging ? "Right" : null)
            : labelFace.Trim(),
        Notes = notes, Version = version, CreatedAt = createdAt, UpdatedAt = updatedAt,
        Spec = spec,
    };

    private void Apply(
        string code, string name, MaterialKind kind, MaterialStatus status,
        decimal? lengthMm, decimal? widthMm, decimal? heightMm, string unitOfMeasure,
        string? barcode, string? gtin, decimal? tareWeightKg, bool enabledForPalletizing,
        string? notes, DateTimeOffset now, bool incrementVersion,
        string? spec, bool capabilityValidated, bool isUpdate,
        string? labelFace = null)
    {
        var normalizedCode = Required(code, "MaterialCode", 64).ToUpperInvariant();
        if (isUpdate)
        {
            if ((Status == MaterialStatus.Active || Status == MaterialStatus.Inactive) &&
                !string.Equals(Code, normalizedCode, StringComparison.OrdinalIgnoreCase))
            {
                throw new DomainRuleException("MaterialCodeImmutable",
                    "Material Code cannot be modified once Activated or Inactivated.");
            }

            if ((Status == MaterialStatus.Active || Status == MaterialStatus.Inactive) &&
                status == MaterialStatus.NeedsMapping)
            {
                throw new DomainRuleException("InvalidMaterialStatusTransition",
                    "Material cannot transition back to NeedsMapping from Active or Inactive.");
            }
        }

        Code = normalizedCode;
        Name = Required(name, "MaterialName", 128);
        Spec = Optional(spec, 128);
        UnitOfMeasure = Required(unitOfMeasure, "UnitOfMeasure", 16);
        Barcode = Optional(barcode, 128);
        Gtin = Optional(gtin, 32);
        Notes = Optional(notes, 512);

        if (kind == MaterialKind.Packaging)
        {
            if (status != MaterialStatus.NeedsMapping)
            {
                RequirePositive(lengthMm, "LengthMm");
                RequirePositive(widthMm, "WidthMm");
                RequirePositive(heightMm, "HeightMm");
            }
            else
            {
                ValidateOptionalPositive(lengthMm, "LengthMm");
                ValidateOptionalPositive(widthMm, "WidthMm");
                ValidateOptionalPositive(heightMm, "HeightMm");
            }
        }
        else if (lengthMm is not null || widthMm is not null || heightMm is not null || tareWeightKg is not null)
        {
            throw new DomainRuleException("FinishedGoodsPackagingFieldsNotAllowed",
                "FinishedGoods cannot define packaging dimensions or tare weight.");
        }

        if (tareWeightKg is <= 0)
        {
            throw new DomainRuleException("InvalidTareWeight", "TareWeightKg must be positive when configured.");
        }

        if (enabledForPalletizing && kind != MaterialKind.Packaging)
        {
            throw new DomainRuleException("PackagingMaterialRequiredForPalletizing",
                "Only Packaging Material can be enabled for palletizing.");
        }

        if (status == MaterialStatus.Active && enabledForPalletizing && !capabilityValidated)
        {
            throw new DomainRuleException("PackagingCapabilityNotConfigured",
                "EnabledForPalletizing requires Server validation against the Active Operational Capability.");
        }

        if (kind == MaterialKind.Packaging)
        {
            var face = string.IsNullOrWhiteSpace(labelFace) ? "Right" : labelFace.Trim();
            if (face is not ("Front" or "Back" or "Left" or "Right"))
            {
                throw new DomainRuleException("InvalidLabelFace", "LabelFace must be one of Front, Back, Left, Right.");
            }
            LabelFace = face;
        }
        else
        {
            LabelFace = null;
        }

        Kind = kind;
        Status = status;
        LengthMm = lengthMm;
        WidthMm = widthMm;
        HeightMm = heightMm;
        TareWeightKg = tareWeightKg;
        EnabledForPalletizing = enabledForPalletizing;
        UpdatedAt = now;
        if (incrementVersion) Version++;
    }

    private static string Required(string value, string field, int maxLength)
    {
        var normalized = value.Trim();
        if (normalized.Length is 0 || normalized.Length > maxLength)
            throw new DomainRuleException($"Invalid{field}", $"{field} must contain 1..{maxLength} characters.");
        return normalized;
    }

    private static string? Optional(string? value, int maxLength)
    {
        var normalized = value?.Trim();
        if (string.IsNullOrEmpty(normalized)) return null;
        if (normalized.Length > maxLength)
            throw new DomainRuleException("FieldTooLong", $"Optional text must not exceed {maxLength} characters.");
        return normalized;
    }

    private static void RequirePositive(decimal? value, string field)
    {
        if (value is null or <= 0 || value > 100_000)
            throw new DomainRuleException($"Invalid{field}", $"{field} must be within 0..100000 mm.");
    }

    private static void ValidateOptionalPositive(decimal? value, string field)
    {
        if (value is not null && (value <= 0 || value > 100_000))
            throw new DomainRuleException($"Invalid{field}", $"{field} must be within 0..100000 mm.");
    }
}
