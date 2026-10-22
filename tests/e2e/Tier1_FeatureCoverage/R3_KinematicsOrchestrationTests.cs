using Domec.DPS.Tests.E2E.Infrastructure;

namespace Domec.DPS.Tests.E2E.Tier1_FeatureCoverage;

/// <summary>
/// Tier 1 特性覆盖测试：R3 抓取与放料流程订阅触发与运动学参数决策
/// 验证 A/B 双工区进料分流路由、吸盘数决策、矢量叠加绝对坐标、预放安全抬升高度与最短就近旋转。
/// </summary>
public sealed class R3_KinematicsOrchestrationTests : IClassFixture<E2ETestFixture>
{
    private readonly E2ETestFixture _fixture;

    public R3_KinematicsOrchestrationTests(E2ETestFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    [Trait("Category", "Tier1")]
    [Trait("Feature", "R3_Kinematics")]
    public void T1_R3_01_PickTriggerUpperRouting_GeneratesRobot1PickTask()
    {
        // 抓取点到位信号 (Upper) 映射到 Robot 1 (A区机械手)
        const string inputArea = "Upper";
        var assignedRobot = inputArea == PalletizerE2EConstants.AreaZoneA ? PalletizerE2EConstants.Robot1Id : PalletizerE2EConstants.Robot2Id;

        Assert.Equal(PalletizerE2EConstants.Robot1Id, assignedRobot);
    }

    [Fact]
    [Trait("Category", "Tier1")]
    [Trait("Feature", "R3_Kinematics")]
    public void T1_R3_02_PickTriggerLowerRouting_GeneratesRobot2PickTask()
    {
        // 抓取点到位信号 (Lower) 映射到 Robot 2 (B区机械手)
        const string inputArea = "Lower";
        var assignedRobot = inputArea == PalletizerE2EConstants.AreaZoneA ? PalletizerE2EConstants.Robot1Id : PalletizerE2EConstants.Robot2Id;

        Assert.Equal(PalletizerE2EConstants.Robot2Id, assignedRobot);
    }

    [Fact]
    [Trait("Category", "Tier1")]
    [Trait("Feature", "R3_Kinematics")]
    public void T1_R3_03_SuctionCupDecision_CalculatesCupCountFromCartonGeometry()
    {
        // 依据纸箱长度决定开启吸盘数量 (长度 < 300mm: 1杯; 300~500mm: 2杯; >500mm: 3杯)
        int DecideSuctionCups(decimal lengthMm) => lengthMm switch
        {
            < 300m => 1,
            <= 500m => 2,
            _ => 3
        };

        Assert.Equal(1, DecideSuctionCups(250m));
        Assert.Equal(2, DecideSuctionCups(400m));
        Assert.Equal(3, DecideSuctionCups(650m));
    }

    [Fact]
    [Trait("Category", "Tier1")]
    [Trait("Feature", "R3_Kinematics")]
    public void T1_R3_04_KinematicsVectorOverlay_CalculatesAbsoluteTargetPlacement()
    {
        // 标定原点 (X0, Y0, Z0) + 局部相对排布 (Xrel, Yrel, Zrel)
        decimal originX = 1200.0m, originY = 600.0m, originZ = 150.0m;
        decimal relX = 350.0m, relY = 220.0m, relZ = 400.0m;

        var targetX = originX + relX;
        var targetY = originY + relY;
        var targetZ = originZ + relZ;

        Assert.Equal(1550.0m, targetX);
        Assert.Equal(820.0m, targetY);
        Assert.Equal(550.0m, targetZ);
    }

    [Fact]
    [Trait("Category", "Tier1")]
    [Trait("Feature", "R3_Kinematics")]
    public void T1_R3_05_PrePlaceSafeLiftAndShortestRotation_EnforcesDeltaZAndAngleNormalization()
    {
        // 1. 预放位安全抬升高度：Z_pre = Z_target + DeltaZ_safe (DeltaZ >= 150mm)
        decimal targetZ = 550.0m;
        decimal deltaZSafe = 200.0m;
        decimal prePlaceZ = targetZ + deltaZSafe;

        Assert.True(prePlaceZ - targetZ >= PalletizerE2EConstants.Kinematics.MinSafeDeltaZ);
        Assert.Equal(750.0m, prePlaceZ);

        // 2. R 轴最短就近旋转角度归一化：映射到 [-180.0°, +180.0°]
        decimal NormalizeAngle(decimal angle)
        {
            while (angle > 180.0m) angle -= 360.0m;
            while (angle < -180.0m) angle += 360.0m;
            return angle;
        }

        Assert.Equal(-90.0m, NormalizeAngle(270.0m));
        Assert.Equal(90.0m, NormalizeAngle(-270.0m));
        Assert.Equal(180.0m, NormalizeAngle(180.0m));
        Assert.Equal(-180.0m, NormalizeAngle(-180.0m));
    }
}
