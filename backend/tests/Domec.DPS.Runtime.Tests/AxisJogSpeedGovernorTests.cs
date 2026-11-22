using Domec.DPS.Runtime.Devices;
using Xunit;

namespace Domec.DPS.Runtime.Tests;

/// <summary>
/// 单元测试：四轴运动学速度与加减速控制器 (AxisJogSpeedGovernor)。
/// 覆盖物理换算、减速度黄金比例、T1安全限速、Z轴干涉区降速与边界防呆。
/// </summary>
public sealed class AxisJogSpeedGovernorTests
{
    [Theory]
    [InlineData("X1", 10, 50.0, "mm/s")]
    [InlineData("X1", 25, 125.0, "mm/s")]
    [InlineData("X1", 50, 250.0, "mm/s")]
    [InlineData("X1", 100, 500.0, "mm/s")]
    [InlineData("Y1", 25, 100.0, "mm/s")]
    [InlineData("Y1", 100, 400.0, "mm/s")]
    [InlineData("Z1", 25, 75.0, "mm/s")]
    [InlineData("Z1", 100, 300.0, "mm/s")]
    [InlineData("R1", 25, 22.5, "°/s")]
    [InlineData("R1", 100, 90.0, "°/s")]
    public void Calculate_UnderFullSpeedAllowed_MapsToAccuratePhysicalUnits(
        string axis,
        decimal percent,
        double expectedSpeed,
        string expectedUnit)
    {
        // Act: 开启全速授权与安全高位无干涉
        var result = AxisJogSpeedGovernor.Calculate(
            axis,
            percent,
            currentZPosition: 1200.0,
            allowHighSpeedT2: true);

        // Assert
        Assert.Equal(expectedSpeed, result.Speed);
        Assert.Equal(expectedUnit, result.Unit);
        Assert.True(result.Acceleration > 0);
        Assert.True(result.Deceleration > 0);
    }

    [Fact]
    public void Calculate_Deceleration_MaintainsOptimalBrakingRatioOverAcceleration()
    {
        // Act: 验证减速度是否稳定高于加速度约 1.25 倍（实现起跳平滑且松手制动干脆）
        var result = AxisJogSpeedGovernor.Calculate("X1", 50m, currentZPosition: 1000.0);

        // Assert
        Assert.True(result.Deceleration >= result.Acceleration, "减速度必须大于等于加速度，确保松手即停");
        double ratio = result.Deceleration / result.Acceleration;
        Assert.InRange(ratio, 1.20, 1.30);
    }

    [Fact]
    public void Calculate_WhenT1ModeEnforced_ClampsSpeedToSafeCeiling()
    {
        // Act: 模拟未开启全速授权的严格 T1 示教安全模式，输入 100% 速度请求
        var result = AxisJogSpeedGovernor.Calculate(
            "X1",
            100m,
            currentZPosition: 1000.0,
            allowHighSpeedT2: false);

        // Assert: 即使输入 100% (本应 500 mm/s)，仍被强制限制在 T1 安全上限 250 mm/s
        Assert.Equal(250.0, result.Speed);
        Assert.True(result.IsClamped);
        Assert.Contains("T1", result.ClampReason);
    }

    [Fact]
    public void Calculate_WhenZBelowThreshold_EnforcesLowAltitudeInterferenceClamp()
    {
        // Act: Z 轴高度为 350mm（低于 500mm 干涉警戒线），X 轴全速 100% 点动
        var result = AxisJogSpeedGovernor.Calculate(
            "X1",
            100m,
            currentZPosition: 350.0,
            allowHighSpeedT2: true);

        // Assert: 触发干涉区降速，限制在额定 500 mm/s 的 20% (即 100 mm/s)
        Assert.Equal(100.0, result.Speed);
        Assert.True(result.IsClamped);
        Assert.Contains("低于500mm干涉线", result.ClampReason);
    }

    [Fact]
    public void Calculate_WhenZLow_DoesNotInterfereWithZAxisItself()
    {
        // Act: Z 轴自身在低位移动上升脱离时，不应被水平干涉限速压制
        var result = AxisJogSpeedGovernor.Calculate(
            "Z1",
            50m,
            currentZPosition: 350.0,
            allowHighSpeedT2: true);

        // Assert: Z 轴 50% 额定速度 300 * 0.5 = 150 mm/s 正常生效
        Assert.Equal(150.0, result.Speed);
        Assert.False(result.IsClamped);
    }

    [Theory]
    [InlineData(0, 50.0)]     // 0% 防呆自愈为 10%
    [InlineData(-20, 50.0)]   // 负数防呆自愈为 10%
    [InlineData(150, 500.0)]  // 超出 100% 自动收敛为 100%
    public void Calculate_ExtremeBoundaryInputs_SafelyConverges(decimal inputPercent, double expectedSpeed)
    {
        // Act
        var result = AxisJogSpeedGovernor.Calculate("X1", inputPercent, currentZPosition: 1000.0, allowHighSpeedT2: true);

        // Assert
        Assert.Equal(expectedSpeed, result.Speed);
        Assert.True(result.Speed >= 1.0);
    }

    [Fact]
    public void Calculate_ForMdiMultiAxisInterpolation_ProducesHarmonizedDynamics()
    {
        // Act: 模拟 MDI 绝对定位操作员在 30% 速度下，向目标 (X:1500, Y:800, Z:600, R:90) 下发插补
        decimal mdiSpeedPercent = 30m;
        double targetZ = 600.0;

        var mdiX = AxisJogSpeedGovernor.Calculate("X1", mdiSpeedPercent, targetZ, allowHighSpeedT2: true);
        var mdiY = AxisJogSpeedGovernor.Calculate("Y1", mdiSpeedPercent, targetZ, allowHighSpeedT2: true);
        var mdiZ = AxisJogSpeedGovernor.Calculate("Z1", mdiSpeedPercent, targetZ, allowHighSpeedT2: true);
        var mdiR = AxisJogSpeedGovernor.Calculate("R1", mdiSpeedPercent, targetZ, allowHighSpeedT2: true);

        // Assert: 四轴物理速度自适应换算
        Assert.Equal(150.0, mdiX.Speed); // 500 * 0.3
        Assert.Equal(120.0, mdiY.Speed); // 400 * 0.3
        Assert.Equal(90.0, mdiZ.Speed);  // 300 * 0.3
        Assert.Equal(27.0, mdiR.Speed);  // 90 * 0.3

        // Assert: 四轴减速度严格保持 1.25x 黄金制动比，防止多轴联动停车时产生机械冲击
        Assert.True(mdiX.Deceleration >= mdiX.Acceleration * 1.20);
        Assert.True(mdiY.Deceleration >= mdiY.Acceleration * 1.20);
        Assert.True(mdiZ.Deceleration >= mdiZ.Acceleration * 1.20);
        Assert.True(mdiR.Deceleration >= mdiR.Acceleration * 1.20);
    }
}
