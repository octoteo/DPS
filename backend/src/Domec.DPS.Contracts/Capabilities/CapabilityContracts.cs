using System.Text.Json.Serialization;

namespace Domec.DPS.Contracts.Capabilities;

[JsonConverter(typeof(JsonStringEnumConverter<CapabilityScope>))]
public enum CapabilityScope { Mechanical, Operational }

[JsonConverter(typeof(JsonStringEnumConverter<DimensionPolicy>))]
public enum DimensionPolicy { NormalizedHorizontalSides, AxisLocked }

[JsonConverter(typeof(JsonStringEnumConverter<CapabilityLifecycle>))]
public enum CapabilityLifecycle { Draft, Active, Superseded }

public sealed record CapabilityRangeResponse(decimal Minimum, decimal Maximum);

public sealed record CapabilityProfileResponse(
    Guid Id,
    long Version,
    CapabilityScope Scope,
    long Revision,
    DimensionPolicy DimensionPolicy,
    CapabilityRangeResponse LengthMm,
    CapabilityRangeResponse WidthMm,
    CapabilityRangeResponse HeightMm,
    CapabilityLifecycle Lifecycle,
    Guid? BasedOnProfileId,
    long? BasedOnVersion,
    string Reason,
    string CreatedBy,
    string? ActivatedBy,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    DateTimeOffset? ActivatedAt,
    DateTimeOffset? SupersededAt);

public sealed record CapabilityImpactResponse(
    int AffectedPackagingMaterialCount,
    int AffectedPublishedRecipeCount,
    bool RecipeEligibilityIntegrationAvailable,
    IReadOnlyList<string> DisabledReasons);

public sealed record CapabilityOverviewResponse(
    CapabilityProfileResponse? ActiveMechanical,
    CapabilityProfileResponse? ActiveOperational,
    IReadOnlyList<CapabilityProfileResponse> Profiles,
    CapabilityImpactResponse Impact);

public sealed record CapabilitySaveDraftPayload(
    Guid? ProfileId,
    CapabilityScope Scope,
    DimensionPolicy DimensionPolicy,
    decimal MinLengthMm,
    decimal MaxLengthMm,
    decimal MinWidthMm,
    decimal MaxWidthMm,
    decimal MinHeightMm,
    decimal MaxHeightMm);

public sealed record CapabilityActivatePayload(Guid ProfileId);
