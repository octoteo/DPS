using Domec.DPS.Domain.Common;
using Domec.DPS.Domain.Production;
using Domec.DPS.Domain.Recipes;

namespace Domec.DPS.Domain.Tests;

public sealed class PalletKinematicsTests
{
    [Fact]
    public void CalculatePlacement_StandardZeroDegreeOrigin_PerformsVectorSuperposition()
    {
        // 工位标定原点 (1000, 2000, 300, 0°)
        var origin = new StationOrigin(1000m, 2000m, 300m, 0m);

        // 配方箱位局部坐标 (500, 400, 200, 0°)
        var position = new PalletPositionSnapshot(
            GlobalSequence: 1,
            LayerNumber: 1,
            PlacementId: Guid.NewGuid(),
            LayerSequence: 1,
            XMm: 500m,
            YMm: 400m,
            ZMm: 200m,
            Rotation: BoxRotation.Deg0,
            LabelFace: "Front");

        // 箱高 200mm：目标位 = 原点 Z 300 + 层底面 200 + 箱高 200 = 700mm
        var result = PalletKinematics.CalculatePlacement(origin, position, boxHeightMm: 200m, safeDeltaZ: 200m);

        // 目标位：(1000+500, 2000+400, 300+200+200, 0°)
        Assert.Equal(1500m, result.TargetCoord.X);
        Assert.Equal(2400m, result.TargetCoord.Y);
        Assert.Equal(700m, result.TargetCoord.Z);
        Assert.Equal(0m, result.TargetCoord.R);

        // 预放位：Z 轴抬升 200mm => (1500, 2400, 900, 0°)
        Assert.Equal(1500m, result.PrePlaceCoord.X);
        Assert.Equal(2400m, result.PrePlaceCoord.Y);
        Assert.Equal(900m, result.PrePlaceCoord.Z);
        Assert.Equal(0m, result.PrePlaceCoord.R);
    }

    [Fact]
    public void CalculatePlacement_NinetyDegreeStationOrigin_RotatesAndTranslatesCorrectly()
    {
        // 90° 工位坐标合成 (RCP-COORD-007)
        // 工位标定原点 (1000, 2000, 300, 90°)
        // cos(90°) = 0, sin(90°) = 1
        // targetX = X0 + (xRel*cos - yRel*sin) = 1000 + (500*0 - 400*1) = 600
        // targetY = Y0 + (xRel*sin + yRel*cos) = 2000 + (500*1 + 400*0) = 2500
        // targetZ = 300 + 200 + 150(箱高) = 650
        // targetR = 90° + 0° = 90°
        var origin = new StationOrigin(1000m, 2000m, 300m, 90m);

        var position = new PalletPositionSnapshot(
            GlobalSequence: 1,
            LayerNumber: 1,
            PlacementId: Guid.NewGuid(),
            LayerSequence: 1,
            XMm: 500m,
            YMm: 400m,
            ZMm: 200m,
            Rotation: BoxRotation.Deg0,
            LabelFace: "Front");

        var result = PalletKinematics.CalculatePlacement(origin, position, boxHeightMm: 150m, safeDeltaZ: 150m);

        Assert.Equal(600m, result.TargetCoord.X);
        Assert.Equal(2500m, result.TargetCoord.Y);
        Assert.Equal(650m, result.TargetCoord.Z);
        Assert.Equal(90m, result.TargetCoord.R);

        Assert.Equal(600m, result.PrePlaceCoord.X);
        Assert.Equal(2500m, result.PrePlaceCoord.Y);
        Assert.Equal(800m, result.PrePlaceCoord.Z);
        Assert.Equal(90m, result.PrePlaceCoord.R);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(90, 90)]
    [InlineData(180, 180)]
    [InlineData(270, -90)]
    [InlineData(360, 0)]
    [InlineData(-90, -90)]
    [InlineData(-180, -180)]
    [InlineData(-270, 90)]
    [InlineData(450, 90)]
    [InlineData(185, -175)]
    [InlineData(-185, 175)]
    public void NormalizeShortestAngle_NormalizesWithinNegative180ToPositive180(decimal input, decimal expected)
    {
        var result = PalletKinematics.NormalizeShortestAngle(input);
        Assert.Equal(expected, result);
        Assert.True(result is >= -180m and <= 180m);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-10)]
    [InlineData(-0.01)]
    public void CalculatePlacement_RejectsNonPositiveSafeDeltaZ(decimal invalidDeltaZ)
    {
        var origin = new StationOrigin(0m, 0m, 0m, 0m);
        var position = new PalletPositionSnapshot(
            1, 1, Guid.NewGuid(), 1, 0m, 0m, 0m, BoxRotation.Deg0, "Front");

        var ex = Assert.Throws<DomainRuleException>(() =>
            PalletKinematics.CalculatePlacement(origin, position, boxHeightMm: 200m, safeDeltaZ: invalidDeltaZ));
        Assert.Equal("InvalidSafeDeltaZ", ex.Code);
    }

    [Theory]
    [InlineData(250, 200, 3, 1)]   // 小件轻量 -> 1号吸盘
    [InlineData(350, 200, 4, 2)]   // 长度 > 300 -> 2号吸盘
    [InlineData(250, 280, 4, 2)]   // 宽度 > 250 -> 2号吸盘
    [InlineData(200, 200, 8, 2)]   // 重量 > 5kg -> 2号吸盘
    [InlineData(550, 200, 4, 3)]   // 长度 > 500 -> 3号吸盘
    [InlineData(200, 450, 4, 3)]   // 宽度 > 400 -> 3号吸盘
    [InlineData(200, 200, 18, 3)]  // 重量 > 15kg -> 3号吸盘
    public void DecideSuctionCups_ReturnsExpectedGradient(decimal length, decimal width, decimal weight, int expectedCups)
    {
        var cups = PalletKinematics.DecideSuctionCups(length, width, weight);
        Assert.Equal(expectedCups, cups);
    }

    [Fact]
    public void CalculatePlacement_FractionalAngleHalfDegree_MaintainsSubMillimeterPrecisionWithoutTruncation()
    {
        // 测试微调角度 0.5°：防止 (int) 截断为 0°
        // 沿 X 轴 1000mm 距离，0.5° 旋转产生约 8.73mm 的 Y 轴偏移
        var origin = new StationOrigin(0m, 0m, 0m, 0.5m);
        var position = new PalletPositionSnapshot(
            1, 1, Guid.NewGuid(), 1, 1000m, 0m, 0m, BoxRotation.Deg0, "Front");

        var result = PalletKinematics.CalculatePlacement(origin, position, boxHeightMm: 200m, safeDeltaZ: 200m);

        // 验证没有截断为 0 且具有高精度浮点分量
        Assert.NotEqual(0m, result.TargetCoord.Y);
        Assert.Equal(999.96192m, result.TargetCoord.X);
        Assert.Equal(8.72654m, result.TargetCoord.Y);
        Assert.Equal(0.5m, result.TargetCoord.R);
    }

    [Fact]
    public void CalculatePlacement_FractionalAngleNinetyPointFiveDegrees_CalculatesAccurateCoordinates()
    {
        // 测试微调角度 90.5°：防止 (int) 截断为 90°
        // cos(90.5°) ≈ -0.00872654, sin(90.5°) ≈ 0.99996192
        var origin = new StationOrigin(1000m, 1000m, 200m, 90.5m);
        var position = new PalletPositionSnapshot(
            1, 1, Guid.NewGuid(), 1, 1000m, 0m, 100m, BoxRotation.Deg0, "Front");

        var result = PalletKinematics.CalculatePlacement(origin, position, boxHeightMm: 200m, safeDeltaZ: 200m);

        // targetX = 1000 + 1000 * (-0.00872654) = 991.27346m
        // targetY = 1000 + 1000 * (0.99996192) = 1999.96192m
        // targetZ = 200 + 100 + 200(箱高) = 500m
        Assert.Equal(991.27346m, result.TargetCoord.X);
        Assert.Equal(1999.96192m, result.TargetCoord.Y);
        Assert.Equal(500m, result.TargetCoord.Z);
        Assert.Equal(90.5m, result.TargetCoord.R);
    }
}
