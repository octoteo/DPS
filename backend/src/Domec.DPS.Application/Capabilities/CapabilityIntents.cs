using Domec.DPS.Domain.Capabilities;

namespace Domec.DPS.Application.Capabilities;

public sealed record CapabilitySaveDraftIntent(
    Guid? ProfileId,
    CapabilityScope Scope,
    DimensionPolicy DimensionPolicy,
    decimal MinLengthMm,
    decimal MaxLengthMm,
    decimal MinWidthMm,
    decimal MaxWidthMm,
    decimal MinHeightMm,
    decimal MaxHeightMm);

public sealed record CapabilityActivateIntent(Guid ProfileId);
