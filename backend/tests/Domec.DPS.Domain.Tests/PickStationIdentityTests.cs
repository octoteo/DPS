using Domec.DPS.Domain.Common;
using Domec.DPS.Domain.Production;

namespace Domec.DPS.Domain.Tests;

/// <summary>
/// 抓取位身份与到位周期汇合。
/// 抓取位是输送线点位（3028/3032），不是托盘工位号；两者不可互相套用映射。
/// </summary>
public sealed class PickStationIdentityTests
{
    [Theory]
    [InlineData("3028", PalletRoute.Upper)]
    [InlineData("3032", PalletRoute.Lower)]
    [InlineData(" 3028 ", PalletRoute.Upper)]
    public void TryParsePickStationArea_ResolvesConveyorPickPoint(string point, PalletRoute expected)
    {
        Assert.True(PalletStationCalibration.TryParsePickStationArea(point, out var area));
        Assert.Equal(expected, area);
    }

    [Theory]
    [InlineData("A101")]
    [InlineData("B110")]
    [InlineData("3011")]
    [InlineData("")]
    [InlineData(null)]
    public void TryParsePickStationArea_DoesNotInventAreaFromOtherIdentifiers(string? point)
    {
        Assert.False(PalletStationCalibration.TryParsePickStationArea(point, out _));
    }

    [Fact]
    public void PickStationAreaAndPalletStationArea_AreDistinctIdentifierSpaces()
    {
        // 托盘工位号不可被当成抓取位点位；抓取位点位也不在托盘工位白名单里。
        Assert.False(PalletStationCalibration.TryParsePickStationArea("A101", out _));
        Assert.DoesNotContain("3028", PalletStationCalibration.ValidStationIdsAreaA);
        Assert.DoesNotContain("3032", PalletStationCalibration.ValidStationIdsAreaB);
    }

    [Fact]
    public void PickBaseline_UpperArea_CarriesItsOwnInwardDirections()
    {
        var upper = PalletStationCalibration.CreatePickBaseline(
            PalletRoute.Upper,
            new PickBaseline(1000m, 2000m, 850m, 0m,
                PickFrameKind.LocatingFaces, InwardUDeg: 0m, InwardVDeg: 90m, ApproachRDeg: 0m),
            "engineer:alice",
            DateTimeOffset.UnixEpoch);

        var lower = PalletStationCalibration.CreatePickBaseline(
            PalletRoute.Lower,
            new PickBaseline(1000m, 2000m, 850m, 180m,
                PickFrameKind.LocatingFaces, InwardUDeg: 180m, InwardVDeg: 270m, ApproachRDeg: 180m),
            "engineer:alice",
            DateTimeOffset.UnixEpoch);

        Assert.Equal(PalletStationCalibration.PickBaselineAreaA, upper.TargetId);
        Assert.Equal(PalletStationCalibration.PickBaselineAreaB, lower.TargetId);
        Assert.Equal(PalletRoute.Upper, upper.Area);
        Assert.Equal(PalletRoute.Lower, lower.Area);
        Assert.NotEqual(upper.InwardUDeg, lower.InwardUDeg);

        // 同一箱规在两区得到镜向坐标，证明两区标定各自生效。
        var box = (600m, 400m, 300m);
        var upperPoint = PalletKinematics.CalculatePickPoint(upper.PickBaseline, box.Item1, box.Item2, box.Item3);
        var lowerPoint = PalletKinematics.CalculatePickPoint(lower.PickBaseline, box.Item1, box.Item2, box.Item3);
        Assert.NotEqual(upperPoint.X, lowerPoint.X);
        Assert.NotEqual(upperPoint.Y, lowerPoint.Y);
    }
}
