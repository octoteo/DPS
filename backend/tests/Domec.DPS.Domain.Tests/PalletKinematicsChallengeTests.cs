using Domec.DPS.Domain.Common;
using Domec.DPS.Domain.Production;
using Domec.DPS.Domain.Recipes;

namespace Domec.DPS.Domain.Tests;

public sealed class PalletKinematicsChallengeTests
{
    // =========================================================================
    // 1. 旋转角度归一化极限挑战 (NormalizeShortestAngle Boundary & Extreme)
    // =========================================================================

    [Theory]
    [InlineData(180, 180)]
    [InlineData(-180, -180)]
    [InlineData(180.0001, -179.9999)]
    [InlineData(-180.0001, 179.9999)]
    [InlineData(360, 0)]
    [InlineData(-360, 0)]
    [InlineData(540, 180)]
    [InlineData(-540, -180)]
    [InlineData(720, 0)]
    [InlineData(-720, 0)]
    [InlineData(36000090, 90)]
    [InlineData(-36000090, -90)]
    [InlineData(36000180, 180)]
    [InlineData(-36000180, -180)]
    public void NormalizeShortestAngle_HandlesExtremeAnglesCorrectly(decimal input, decimal expected)
    {
        var result = PalletKinematics.NormalizeShortestAngle(input);
        Assert.Equal(expected, result);
        Assert.True(result is >= -180m and <= 180m);
    }

    [Fact]
    public void NormalizeShortestAngle_HandlesDecimalMaxAndMinValueWithoutOverflow()
    {
        var maxResult = PalletKinematics.NormalizeShortestAngle(decimal.MaxValue);
        Assert.True(maxResult is >= -180m and <= 180m);

        var minResult = PalletKinematics.NormalizeShortestAngle(decimal.MinValue);
        Assert.True(minResult is >= -180m and <= 180m);
    }

    // =========================================================================
    // 2. 运动学预放抬升安全边界挑战 (SafeDeltaZ Boundary)
    // =========================================================================

    [Theory]
    [InlineData(0)]
    [InlineData(-0.0000001)]
    [InlineData(-1)]
    [InlineData(-200)]
    [InlineData(-10000)]
    [InlineData(100.0)]
    [InlineData(149.999)]
    [InlineData(0.001)]
    public void CalculatePlacement_RejectsSafeDeltaZBelowMinimum(decimal invalidSafeDeltaZ)
    {
        var origin = new StationOrigin(1000m, 2000m, 300m, 0m);
        var position = new PalletPositionSnapshot(1, 1, Guid.NewGuid(), 1, 100m, 200m, 50m, BoxRotation.Deg0, "Front");

        var ex = Assert.Throws<DomainRuleException>(() =>
            PalletKinematics.CalculatePlacement(origin, position, invalidSafeDeltaZ));
        Assert.Equal("InvalidSafeDeltaZ", ex.Code);
    }

    [Fact]
    public void CalculatePlacement_AcceptsMinimumSafeDeltaZ()
    {
        var origin = new StationOrigin(1000m, 2000m, 300m, 0m);
        var position = new PalletPositionSnapshot(1, 1, Guid.NewGuid(), 1, 100m, 200m, 50m, BoxRotation.Deg0, "Front");

        var result = PalletKinematics.CalculatePlacement(origin, position, PalletKinematics.MinSafeDeltaZ);
        Assert.Equal(500m, result.PrePlaceCoord.Z);
        Assert.Equal(350m, result.TargetCoord.Z);
    }

    // =========================================================================
    // 3. 负 Z 坐标与极端坐标叠加挑战 (Negative Z and Extreme Coordinates)
    // =========================================================================

    [Fact]
    public void CalculatePlacement_PermitsNegativeRelativeZ_WhenPhysicalSlotIsSunken()
    {
        var origin = new StationOrigin(1000m, 2000m, 300m, 0m);
        var position = new PalletPositionSnapshot(1, 1, Guid.NewGuid(), 1, 100m, 200m, -50m, BoxRotation.Deg0, "Front");

        var result = PalletKinematics.CalculatePlacement(origin, position, safeDeltaZ: 200m);

        Assert.Equal(250m, result.TargetCoord.Z);
        Assert.Equal(450m, result.PrePlaceCoord.Z);
    }

    // =========================================================================
    // 4. 实证缺陷证实：小角度旋转被强制截断为 0 度的重大物理误差
    // =========================================================================

    [Fact]
    public void Transform_EmpiricalChallenge_DemonstratesSignificantErrorOnSmallRotationAngles()
    {
        // 假设现场安装存在 0.5 度的轻微机械偏转或示教偏移
        const decimal smallAngle = 0.5m;
        const decimal relX = 1000m;
        const decimal relY = 1000m;

        var (_, target) = PalletKinematics.Transform(
            0m, 0m, 0m, smallAngle,
            relX, relY, 0m, 0m,
            200m);

        // 验证缺陷已修复：不再发生 int 截断为 0 度
        // 在物理几何上：0.5° 旋转时，点 (1000, 1000) 旋转后的真实坐标应为：
        // X = 1000*cos(0.5°) - 1000*sin(0.5°) ≈ 991.23538 mm
        // Y = 1000*sin(0.5°) + 1000*cos(0.5°) ≈ 1008.68846 mm
        var trueRad = (double)smallAngle * Math.PI / 180.0;
        var trueX = relX * (decimal)Math.Cos(trueRad) - relY * (decimal)Math.Sin(trueRad);
        var trueY = relX * (decimal)Math.Sin(trueRad) + relY * (decimal)Math.Cos(trueRad);

        var errorXMm = Math.Abs(target.X - trueX);
        var errorYMm = Math.Abs(target.Y - trueY);

        // 验证高精度：与理论值误差小于 0.0001 mm
        Assert.True(errorXMm < 0.0001m, $"X 轴误差 {errorXMm:F6} mm 超出精度容差");
        Assert.True(errorYMm < 0.0001m, $"Y 轴误差 {errorYMm:F6} mm 超出精度容差");
        Assert.Equal(991.23538m, target.X);
    }
}
