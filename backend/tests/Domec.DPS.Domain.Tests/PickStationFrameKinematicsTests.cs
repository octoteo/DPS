using Domec.DPS.Domain.Common;
using Domec.DPS.Domain.Production;

namespace Domec.DPS.Domain.Tests;

/// <summary>
/// 抓取位「定位面」取料坐标规划。
/// 样例独立核算：A/B 镜向靠边、长宽交换、不同箱高。
/// </summary>
public sealed class PickStationFrameKinematicsTests
{
    private static PickBaseline LocatingBaseline(
        decimal x, decimal y, decimal z,
        decimal inwardUDeg, decimal inwardVDeg, decimal approachRDeg,
        bool swap = false) =>
        new(x, y, z, approachRDeg, PickFrameKind.LocatingFaces, inwardUDeg, inwardVDeg, approachRDeg, swap);

    [Fact]
    public void CalculatePickPoint_AxisAlignedFrame_AddsHalfBoxExtentsAlongInwardDirections()
    {
        // O=(1000,2000,850)；u 沿 +X，v 沿 +Y；箱 600×400×300
        var baseline = LocatingBaseline(1000m, 2000m, 850m, inwardUDeg: 0m, inwardVDeg: 90m, approachRDeg: 0m);

        var point = PalletKinematics.CalculatePickPoint(baseline, 600m, 400m, 300m);

        // X = 1000 + 600/2 = 1300；Y = 2000 + 400/2 = 2200；Z = 850 + 300 = 1150
        Assert.Equal(1300m, point.X);
        Assert.Equal(2200m, point.Y);
        Assert.Equal(1150m, point.Z);
        Assert.Equal(0m, point.R);
    }

    [Fact]
    public void CalculatePickPoint_MirroredArea_UsesOwnInwardDirections()
    {
        // B 区镜向：u 沿 -X，v 沿 -Y
        var baseline = LocatingBaseline(1000m, 2000m, 850m, inwardUDeg: 180m, inwardVDeg: 270m, approachRDeg: 180m);

        var point = PalletKinematics.CalculatePickPoint(baseline, 600m, 400m, 300m);

        Assert.Equal(700m, point.X);
        Assert.Equal(1800m, point.Y);
        Assert.Equal(1150m, point.Z);
        Assert.Equal(180m, point.R);
    }

    [Fact]
    public void CalculatePickPoint_EntryRotatedNinetyDegrees_SwapsLengthAndWidthProjections()
    {
        var baseline = LocatingBaseline(0m, 0m, 0m, inwardUDeg: 0m, inwardVDeg: 90m, approachRDeg: 90m, swap: true);

        var point = PalletKinematics.CalculatePickPoint(baseline, 600m, 400m, 250m);

        // 交换后：u 上投影 400/2 = 200，v 上投影 600/2 = 300
        Assert.Equal(200m, point.X);
        Assert.Equal(300m, point.Y);
        Assert.Equal(250m, point.Z);
        Assert.Equal(90m, point.R);
    }

    [Theory]
    [InlineData(100, 100)]
    [InlineData(250, 250)]
    [InlineData(400, 400)]
    public void CalculatePickPoint_BoxHeightDrivesPickZFromConveyorBearingSurface(decimal boxHeight, decimal expectedZ)
    {
        var baseline = LocatingBaseline(0m, 0m, 850m, inwardUDeg: 0m, inwardVDeg: 90m, approachRDeg: 0m);

        var point = PalletKinematics.CalculatePickPoint(baseline, 400m, 300m, boxHeight);

        Assert.Equal(850m + expectedZ, point.Z);
    }

    [Fact]
    public void CalculatePickPoint_LegacyTeachPointFrame_IsRejectedBeforeDispatch()
    {
        // 历史示教点没有定位面语义，禁止用于生产取料规划。
        var legacy = new PickBaseline(1000m, 2000m, 850m, 0m);

        var ex = Assert.Throws<DomainRuleException>(() =>
            PalletKinematics.CalculatePickPoint(legacy, 600m, 400m, 300m));

        Assert.Equal("PickBaselineFrameUnconfirmed", ex.Code);
    }

    [Theory]
    [InlineData(0, 400, 300)]
    [InlineData(600, 0, 300)]
    [InlineData(600, 400, 0)]
    [InlineData(-600, 400, 300)]
    public void CalculatePickPoint_IncompleteBoxDimensions_BlocksInsteadOfGuessing(
        decimal length, decimal width, decimal height)
    {
        var baseline = LocatingBaseline(0m, 0m, 850m, inwardUDeg: 0m, inwardVDeg: 90m, approachRDeg: 0m);

        var ex = Assert.Throws<DomainRuleException>(() =>
            PalletKinematics.CalculatePickPoint(baseline, length, width, height));

        Assert.Equal("BoxDimensionRequired", ex.Code);
    }

    [Fact]
    public void CreatePickBaseline_LocatingFacesWithoutDirection_IsRejected()
    {
        var incomplete = new PickBaseline(
            0m, 0m, 0m, 0m, PickFrameKind.LocatingFaces, InwardUDeg: 0m, InwardVDeg: null, ApproachRDeg: 0m);

        var ex = Assert.Throws<DomainRuleException>(() =>
            PalletStationCalibration.CreatePickBaseline(PalletRoute.Upper, incomplete, "engineer:alice", DateTimeOffset.UnixEpoch));

        Assert.Equal("PickBaselineDirectionRequired", ex.Code);
    }

    [Fact]
    public void CreatePickBaseline_NonOrthogonalInwardDirections_IsRejected()
    {
        // 两个箱内方向相差 45°，无法构成矩形定位面。
        var skewed = LocatingBaseline(0m, 0m, 0m, inwardUDeg: 0m, inwardVDeg: 45m, approachRDeg: 0m);

        var ex = Assert.Throws<DomainRuleException>(() =>
            PalletStationCalibration.CreatePickBaseline(PalletRoute.Upper, skewed, "engineer:alice", DateTimeOffset.UnixEpoch));

        Assert.Equal("PickBaselineDirectionNotOrthogonal", ex.Code);
    }

    [Fact]
    public void ConfirmLocatingFaces_UpgradesLegacyBaselineAndBumpsVersion()
    {
        var now = DateTimeOffset.UnixEpoch;
        var legacy = PalletStationCalibration.CreatePickBaseline(
            PalletRoute.Upper, new PickBaseline(100m, 200m, 300m, 0m), "engineer:alice", now);

        Assert.False(legacy.PickBaseline.IsLocatingFrame);
        Assert.Throws<DomainRuleException>(() => legacy.AssertLocatingFrameUsable());

        legacy.ConfirmLocatingFaces(
            LocatingBaseline(100m, 200m, 300m, inwardUDeg: 0m, inwardVDeg: 90m, approachRDeg: 0m),
            "engineer:bob",
            now.AddMinutes(1));

        Assert.True(legacy.PickBaseline.IsLocatingFrame);
        Assert.Equal(2, legacy.Version);
        Assert.Equal(0m, legacy.InwardUDeg);
        Assert.Equal(90m, legacy.InwardVDeg);
        legacy.AssertLocatingFrameUsable();
    }

    [Fact]
    public void ConfirmLocatingFaces_OnStationCalibration_IsRejectedToProtectStationSemantics()
    {
        var now = DateTimeOffset.UnixEpoch;
        var station = PalletStationCalibration.CreateStation(
            "A101", new StationOrigin(1m, 2m, 3m, 4m), "engineer:alice", now);

        var ex = Assert.Throws<DomainRuleException>(() => station.ConfirmLocatingFaces(
            LocatingBaseline(0m, 0m, 0m, 0m, 90m, 0m), "engineer:bob", now));

        Assert.Equal("PickBaselineRequired", ex.Code);
    }
}
