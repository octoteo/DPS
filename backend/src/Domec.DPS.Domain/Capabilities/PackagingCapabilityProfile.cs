using Domec.DPS.Domain.Common;

namespace Domec.DPS.Domain.Capabilities;

public enum CapabilityScope
{
    Mechanical,
    Operational,
}

public enum DimensionPolicy
{
    NormalizedHorizontalSides,
    AxisLocked,
}

public enum CapabilityLifecycle
{
    Draft,
    Active,
    Superseded,
}

public sealed record PackagingDimensions(decimal LengthMm, decimal WidthMm, decimal HeightMm);

public sealed record CapabilityValidationResult(
    bool Eligible,
    string? Code,
    string Explanation,
    decimal HorizontalAMm,
    decimal HorizontalBMm,
    decimal HeightMm);

public sealed class PackagingCapabilityProfile
{
    private PackagingCapabilityProfile() { }

    public Guid Id { get; private set; }
    public CapabilityScope Scope { get; private set; }
    public long Revision { get; private set; }
    public DimensionPolicy DimensionPolicy { get; private set; }
    public decimal MinLengthMm { get; private set; }
    public decimal MaxLengthMm { get; private set; }
    public decimal MinWidthMm { get; private set; }
    public decimal MaxWidthMm { get; private set; }
    public decimal MinHeightMm { get; private set; }
    public decimal MaxHeightMm { get; private set; }
    public CapabilityLifecycle Lifecycle { get; private set; }
    public Guid? BasedOnProfileId { get; private set; }
    public long? BasedOnVersion { get; private set; }
    public string Reason { get; private set; } = string.Empty;
    public string CreatedBy { get; private set; } = string.Empty;
    public string? ActivatedBy { get; private set; }
    public long Version { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public DateTimeOffset? ActivatedAt { get; private set; }
    public DateTimeOffset? SupersededAt { get; private set; }

    public static PackagingCapabilityProfile CreateDraft(
        Guid id,
        CapabilityScope scope,
        long revision,
        DimensionPolicy dimensionPolicy,
        decimal minLengthMm,
        decimal maxLengthMm,
        decimal minWidthMm,
        decimal maxWidthMm,
        decimal minHeightMm,
        decimal maxHeightMm,
        Guid? basedOnProfileId,
        long? basedOnVersion,
        string reason,
        string createdBy,
        DateTimeOffset now)
    {
        if (revision < 1)
            throw new DomainRuleException("InvalidCapabilityRevision", "Capability revision must be positive.");
        var profile = new PackagingCapabilityProfile
        {
            Id = id,
            Scope = scope,
            Revision = revision,
            Lifecycle = CapabilityLifecycle.Draft,
            BasedOnProfileId = basedOnProfileId,
            BasedOnVersion = basedOnVersion,
            CreatedBy = Required(createdBy, "CreatedBy", 128),
            CreatedAt = now,
            Version = 1,
        };
        profile.ApplyDimensions(dimensionPolicy, minLengthMm, maxLengthMm, minWidthMm, maxWidthMm,
            minHeightMm, maxHeightMm, reason, now, incrementVersion: false);
        return profile;
    }

    public void UpdateDraft(
        DimensionPolicy dimensionPolicy,
        decimal minLengthMm,
        decimal maxLengthMm,
        decimal minWidthMm,
        decimal maxWidthMm,
        decimal minHeightMm,
        decimal maxHeightMm,
        string reason,
        DateTimeOffset now)
    {
        if (Lifecycle != CapabilityLifecycle.Draft)
            throw new DomainRuleException("ActiveCapabilityImmutable", "Only Draft capability profiles can be edited.");
        ApplyDimensions(dimensionPolicy, minLengthMm, maxLengthMm, minWidthMm, maxWidthMm,
            minHeightMm, maxHeightMm, reason, now, incrementVersion: true);
    }

    public void Activate(string actorUserId, DateTimeOffset now)
    {
        if (Lifecycle != CapabilityLifecycle.Draft)
            throw new DomainRuleException("CapabilityDraftRequired", "Only a Draft capability profile can be activated.");
        Lifecycle = CapabilityLifecycle.Active;
        ActivatedBy = Required(actorUserId, "ActivatedBy", 128);
        ActivatedAt = now;
        UpdatedAt = now;
        Version++;
    }

    public void Supersede(DateTimeOffset now)
    {
        if (Lifecycle != CapabilityLifecycle.Active)
            throw new DomainRuleException("ActiveCapabilityRequired", "Only an Active capability profile can be superseded.");
        Lifecycle = CapabilityLifecycle.Superseded;
        SupersededAt = now;
        UpdatedAt = now;
        Version++;
    }

    public bool Contains(PackagingCapabilityProfile candidate) =>
        DimensionPolicy == candidate.DimensionPolicy &&
        candidate.MinLengthMm >= MinLengthMm && candidate.MaxLengthMm <= MaxLengthMm &&
        candidate.MinWidthMm >= MinWidthMm && candidate.MaxWidthMm <= MaxWidthMm &&
        candidate.MinHeightMm >= MinHeightMm && candidate.MaxHeightMm <= MaxHeightMm;

    public CapabilityValidationResult Validate(PackagingDimensions dimensions)
    {
        RequirePositive(dimensions.LengthMm, "LengthMm");
        RequirePositive(dimensions.WidthMm, "WidthMm");
        RequirePositive(dimensions.HeightMm, "HeightMm");
        var horizontalA = DimensionPolicy == DimensionPolicy.NormalizedHorizontalSides
            ? Math.Max(dimensions.LengthMm, dimensions.WidthMm)
            : dimensions.LengthMm;
        var horizontalB = DimensionPolicy == DimensionPolicy.NormalizedHorizontalSides
            ? Math.Min(dimensions.LengthMm, dimensions.WidthMm)
            : dimensions.WidthMm;
        var eligible = horizontalA >= MinLengthMm && horizontalA <= MaxLengthMm &&
                       horizontalB >= MinWidthMm && horizontalB <= MaxWidthMm &&
                       dimensions.HeightMm >= MinHeightMm && dimensions.HeightMm <= MaxHeightMm;
        var labels = DimensionPolicy == DimensionPolicy.NormalizedHorizontalSides
            ? "LongSide/ShortSide/Height"
            : "Length/Width/Height";
        return new CapabilityValidationResult(
            eligible,
            eligible ? null : "PackagingDimensionsOutsideOperationalCapability",
            eligible
                ? $"Dimensions are within {labels} capability revision {Revision}."
                : $"Dimensions are outside {labels} capability revision {Revision}.",
            horizontalA,
            horizontalB,
            dimensions.HeightMm);
    }

    public static PackagingCapabilityProfile Rehydrate(
        Guid id, CapabilityScope scope, long revision, DimensionPolicy dimensionPolicy,
        decimal minLengthMm, decimal maxLengthMm, decimal minWidthMm, decimal maxWidthMm,
        decimal minHeightMm, decimal maxHeightMm, CapabilityLifecycle lifecycle,
        Guid? basedOnProfileId, long? basedOnVersion, string reason, string createdBy,
        string? activatedBy, long version, DateTimeOffset createdAt, DateTimeOffset updatedAt,
        DateTimeOffset? activatedAt, DateTimeOffset? supersededAt) => new()
    {
        Id = id, Scope = scope, Revision = revision, DimensionPolicy = dimensionPolicy,
        MinLengthMm = minLengthMm, MaxLengthMm = maxLengthMm,
        MinWidthMm = minWidthMm, MaxWidthMm = maxWidthMm,
        MinHeightMm = minHeightMm, MaxHeightMm = maxHeightMm,
        Lifecycle = lifecycle, BasedOnProfileId = basedOnProfileId, BasedOnVersion = basedOnVersion,
        Reason = reason, CreatedBy = createdBy, ActivatedBy = activatedBy, Version = version,
        CreatedAt = createdAt, UpdatedAt = updatedAt, ActivatedAt = activatedAt, SupersededAt = supersededAt,
    };

    private void ApplyDimensions(
        DimensionPolicy dimensionPolicy,
        decimal minLengthMm,
        decimal maxLengthMm,
        decimal minWidthMm,
        decimal maxWidthMm,
        decimal minHeightMm,
        decimal maxHeightMm,
        string reason,
        DateTimeOffset now,
        bool incrementVersion)
    {
        RequireRange(minLengthMm, maxLengthMm, "Length");
        RequireRange(minWidthMm, maxWidthMm, "Width");
        RequireRange(minHeightMm, maxHeightMm, "Height");
        DimensionPolicy = dimensionPolicy;
        MinLengthMm = minLengthMm;
        MaxLengthMm = maxLengthMm;
        MinWidthMm = minWidthMm;
        MaxWidthMm = maxWidthMm;
        MinHeightMm = minHeightMm;
        MaxHeightMm = maxHeightMm;
        Reason = Required(reason, "Reason", 512);
        UpdatedAt = now;
        if (incrementVersion) Version++;
    }

    private static void RequireRange(decimal minimum, decimal maximum, string axis)
    {
        RequirePositive(minimum, $"Min{axis}Mm");
        RequirePositive(maximum, $"Max{axis}Mm");
        if (minimum > maximum)
            throw new DomainRuleException($"Invalid{axis}CapabilityRange", $"Min{axis}Mm must not exceed Max{axis}Mm.");
    }

    private static void RequirePositive(decimal value, string field)
    {
        if (value <= 0 || value > 100_000)
            throw new DomainRuleException($"Invalid{field}", $"{field} must be within 0..100000 mm.");
    }

    private static string Required(string value, string field, int maxLength)
    {
        var normalized = value.Trim();
        if (normalized.Length is 0 || normalized.Length > maxLength)
            throw new DomainRuleException($"Invalid{field}", $"{field} must contain 1..{maxLength} characters.");
        return normalized;
    }
}
