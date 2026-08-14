using Domec.DPS.Domain.Capabilities;
using SqlSugar;

namespace Domec.DPS.Persistence.SqlSugar.Capabilities;

[SugarTable("packaging_capability_profiles")]
internal sealed class CapabilityProfileEntity
{
    [SugarColumn(ColumnName = "profile_id", IsPrimaryKey = true)] public string ProfileId { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "scope")] public string Scope { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "revision")] public long Revision { get; set; }
    [SugarColumn(ColumnName = "dimension_policy")] public string DimensionPolicy { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "min_length_mm")] public decimal MinLengthMm { get; set; }
    [SugarColumn(ColumnName = "max_length_mm")] public decimal MaxLengthMm { get; set; }
    [SugarColumn(ColumnName = "min_width_mm")] public decimal MinWidthMm { get; set; }
    [SugarColumn(ColumnName = "max_width_mm")] public decimal MaxWidthMm { get; set; }
    [SugarColumn(ColumnName = "min_height_mm")] public decimal MinHeightMm { get; set; }
    [SugarColumn(ColumnName = "max_height_mm")] public decimal MaxHeightMm { get; set; }
    [SugarColumn(ColumnName = "lifecycle")] public string Lifecycle { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "based_on_profile_id", IsNullable = true)] public string? BasedOnProfileId { get; set; }
    [SugarColumn(ColumnName = "based_on_version", IsNullable = true)] public long? BasedOnVersion { get; set; }
    [SugarColumn(ColumnName = "reason")] public string Reason { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "created_by")] public string CreatedBy { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "activated_by", IsNullable = true)] public string? ActivatedBy { get; set; }
    [SugarColumn(ColumnName = "version")] public long Version { get; set; }
    [SugarColumn(ColumnName = "created_at")] public string CreatedAt { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "updated_at")] public string UpdatedAt { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "activated_at", IsNullable = true)] public string? ActivatedAt { get; set; }
    [SugarColumn(ColumnName = "superseded_at", IsNullable = true)] public string? SupersededAt { get; set; }

    public static CapabilityProfileEntity FromDomain(PackagingCapabilityProfile profile) => new()
    {
        ProfileId = profile.Id.ToString("D"), Scope = profile.Scope.ToString(), Revision = profile.Revision,
        DimensionPolicy = profile.DimensionPolicy.ToString(), MinLengthMm = profile.MinLengthMm,
        MaxLengthMm = profile.MaxLengthMm, MinWidthMm = profile.MinWidthMm, MaxWidthMm = profile.MaxWidthMm,
        MinHeightMm = profile.MinHeightMm, MaxHeightMm = profile.MaxHeightMm,
        Lifecycle = profile.Lifecycle.ToString(), BasedOnProfileId = profile.BasedOnProfileId?.ToString("D"),
        BasedOnVersion = profile.BasedOnVersion, Reason = profile.Reason, CreatedBy = profile.CreatedBy,
        ActivatedBy = profile.ActivatedBy, Version = profile.Version,
        CreatedAt = profile.CreatedAt.ToString("O"), UpdatedAt = profile.UpdatedAt.ToString("O"),
        ActivatedAt = profile.ActivatedAt?.ToString("O"), SupersededAt = profile.SupersededAt?.ToString("O"),
    };

    public PackagingCapabilityProfile ToDomain() => PackagingCapabilityProfile.Rehydrate(
        Guid.Parse(ProfileId), Enum.Parse<CapabilityScope>(Scope), Revision,
        Enum.Parse<DimensionPolicy>(DimensionPolicy), MinLengthMm, MaxLengthMm, MinWidthMm, MaxWidthMm,
        MinHeightMm, MaxHeightMm, Enum.Parse<CapabilityLifecycle>(Lifecycle),
        BasedOnProfileId is null ? null : Guid.Parse(BasedOnProfileId), BasedOnVersion, Reason, CreatedBy,
        ActivatedBy, Version, Parse(CreatedAt), Parse(UpdatedAt), ParseNullable(ActivatedAt), ParseNullable(SupersededAt));

    private static DateTimeOffset Parse(string value) =>
        DateTimeOffset.Parse(value, System.Globalization.CultureInfo.InvariantCulture);

    private static DateTimeOffset? ParseNullable(string? value) => value is null ? null : Parse(value);
}
