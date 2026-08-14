using Domec.DPS.Domain.Capabilities;
using Domec.DPS.Domain.Common;

namespace Domec.DPS.Domain.Tests;

public sealed class PackagingCapabilityProfileTests
{
    [Fact]
    public void NormalizedPolicyExplainsLongAndShortSides()
    {
        var profile = Draft(CapabilityScope.Mechanical, DimensionPolicy.NormalizedHorizontalSides,
            200, 500, 100, 300, 50, 400);
        var result = profile.Validate(new PackagingDimensions(150, 250, 100));
        Assert.True(result.Eligible);
        Assert.Equal(250, result.HorizontalAMm);
        Assert.Equal(150, result.HorizontalBMm);
        Assert.Contains("LongSide/ShortSide/Height", result.Explanation, StringComparison.Ordinal);
    }

    [Fact]
    public void AxisLockedDoesNotRotateDimensions()
    {
        var profile = Draft(CapabilityScope.Mechanical, DimensionPolicy.AxisLocked,
            200, 500, 100, 300, 50, 400);
        var result = profile.Validate(new PackagingDimensions(150, 250, 100));
        Assert.False(result.Eligible);
        Assert.Equal(150, result.HorizontalAMm);
        Assert.Equal("PackagingDimensionsOutsideOperationalCapability", result.Code);
    }

    [Fact]
    public void OperationalMustBeSamePolicyAndSubsetAndActiveIsImmutable()
    {
        var mechanical = Draft(CapabilityScope.Mechanical, DimensionPolicy.AxisLocked,
            100, 500, 100, 400, 50, 300);
        var operational = Draft(CapabilityScope.Operational, DimensionPolicy.AxisLocked,
            120, 450, 110, 350, 60, 250);
        Assert.True(mechanical.Contains(operational));
        operational.Activate("engineer", DateTimeOffset.UtcNow);
        var error = Assert.Throws<DomainRuleException>(() => operational.UpdateDraft(
            DimensionPolicy.AxisLocked, 120, 440, 110, 340, 60, 240, "edit", DateTimeOffset.UtcNow));
        Assert.Equal("ActiveCapabilityImmutable", error.Code);
    }

    private static PackagingCapabilityProfile Draft(
        CapabilityScope scope, DimensionPolicy policy,
        decimal minLength, decimal maxLength, decimal minWidth, decimal maxWidth,
        decimal minHeight, decimal maxHeight) => PackagingCapabilityProfile.CreateDraft(
            Guid.NewGuid(), scope, 1, policy, minLength, maxLength, minWidth, maxWidth,
            minHeight, maxHeight, null, null, "test only", "test-user", DateTimeOffset.UnixEpoch);
}
