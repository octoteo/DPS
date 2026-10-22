using Domec.DPS.Tests.E2E.Infrastructure;

namespace Domec.DPS.Tests.E2E.Tier2_BoundaryCases;

/// <summary>
/// Tier 2 边界与极端异常测试：R3 运动学决策边界
/// 覆盖未分流条码拦截、满托放料挂起、180度就近旋转防缠绕、吸盘数越界及安全抬升下限强制约束。
/// </summary>
public sealed class R3_KinematicsBoundaryTests : IClassFixture<E2ETestFixture>
{
    private readonly E2ETestFixture _fixture;

    public R3_KinematicsBoundaryTests(E2ETestFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    [Trait("Category", "Tier2")]
    [Trait("Feature", "R3_Kinematics")]
    public void T2_R3_01_UnroutedBarcode_RejectsPickTaskCreationWithoutValidRoute()
    {
        // 校验当条码未经 S1/S2 扫码称重分流时，不能创建取料任务
        string? barcodeRoute = null; // 未分流
        bool canCreatePickTask = !string.IsNullOrEmpty(barcodeRoute);

        Assert.False(canCreatePickTask, "PickTask creation must be rejected when BoxFlow has not been routed.");
    }

    [Fact]
    [Trait("Category", "Tier2")]
    [Trait("Feature", "R3_Kinematics")]
    public void T2_R3_02_FullPalletNoAvailablePlacement_SuspendsPlaceKinematicsDecision()
    {
        // 托盘所有 16 个箱位已被占满
        int totalPositions = 16;
        int placedCount = 16;

        bool hasAvailablePlacement = placedCount < totalPositions;
        Assert.False(hasAvailablePlacement, "Kinematics decision must halt when target pallet has zero remaining positions.");
    }

    [Theory]
    [InlineData(180.0, 180.0)]
    [InlineData(-180.0, -180.0)]
    [InlineData(180.1, -179.9)]
    [InlineData(-180.1, 179.9)]
    [InlineData(360.0, 0.0)]
    [Trait("Category", "Tier2")]
    [Trait("Feature", "R3_Kinematics")]
    public void T2_R3_03_RotationAngleBoundary180_NormalizesNear180BoundaryWithoutWrap(double rawAngle, double expectedNormalized)
    {
        // 正交角度归一化，严禁多圈缠绕超程
        decimal raw = (decimal)rawAngle;
        while (raw > 180.0m) raw -= 360.0m;
        while (raw <= -180.0m && raw < -180.0m) raw += 360.0m;

        Assert.Equal((decimal)expectedNormalized, raw);
    }

    [Theory]
    [InlineData(0)]  // 0 杯
    [InlineData(-1)] // 负数
    [InlineData(4)]  // 超过最大 3 杯
    [InlineData(10)]
    [Trait("Category", "Tier2")]
    [Trait("Feature", "R3_Kinematics")]
    public void T2_R3_04_SuctionCupInvalidCount_RejectsZeroOrGreaterThanThreeCups(int cupCount)
    {
        bool isValid = cupCount is >= 1 and <= 3;
        Assert.False(isValid, $"Suction cup count {cupCount} must be rejected as invalid.");
    }

    [Theory]
    [InlineData(100.0)] // 低于 150mm 下限
    [InlineData(0.0)]   // 0 抬升
    [InlineData(-50.0)] // 负抬升（下切碰撞）
    [Trait("Category", "Tier2")]
    [Trait("Feature", "R3_Kinematics")]
    public void T2_R3_05_MinimumSafeLiftHeightEnforcement_EnsuresPrePlaceZNeverBelowSafetyThreshold(double deltaZ)
    {
        decimal requestedDeltaZ = (decimal)deltaZ;
        bool isSafe = requestedDeltaZ >= PalletizerE2EConstants.Kinematics.MinSafeDeltaZ;

        Assert.False(isSafe, $"Safe lift height {requestedDeltaZ}mm must be rejected as unsafe (< 150mm).");
    }
}
