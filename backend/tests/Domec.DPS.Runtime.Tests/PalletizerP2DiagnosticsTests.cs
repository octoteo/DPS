using Domec.DPS.Runtime.Devices;
using Domec.DPS.Runtime.Projection;
using Microsoft.Extensions.Options;
using Xunit;

namespace Domec.DPS.Runtime.Tests;

public sealed class PalletizerP2DiagnosticsTests
{
    [Fact]
    public void PalletizerErrorCodes_EmergencyStopTripped_IsCorrectlyMapped()
    {
        Assert.Equal(1001, PalletizerErrorCodes.EmergencyStopTripped);
        Assert.Equal("EMERGENCY_STOP_TRIPPED", PalletizerErrorCodes.GetCodeName(PalletizerErrorCodes.EmergencyStopTripped));
        Assert.Equal("硬件急停回路断开或急停按钮被按下", PalletizerErrorCodes.GetDescription(PalletizerErrorCodes.EmergencyStopTripped));
    }

    [Theory]
    [InlineData(0, "SUCCESS", "正常无故障")]
    [InlineData(100, "ROBOT_STATE_CONFLICT_PICKED", "机械手处于已取料状态，需先执行放料任务")]
    [InlineData(230, "SUCTION_PRESSURE_FAULT", "真空吸盘气压不足或物料脱落报警")]
    [InlineData(1000, "COMMAND_CODE_INVALID", "非法控制命令号（仅支持5取料/15放料）")]
    public void PalletizerErrorCodes_StandardCodes_ReturnExpectedNamesAndDescriptions(
        int errorCode,
        string expectedCodeName,
        string expectedDescription)
    {
        Assert.Equal(expectedCodeName, PalletizerErrorCodes.GetCodeName(errorCode));
        Assert.Equal(expectedDescription, PalletizerErrorCodes.GetDescription(errorCode));
    }

    [Fact]
    public void PalletizerErrorCodes_StopAlarmBitRange_ReturnsFormattedAlarmInfo()
    {
        const int errorCode = 2005; // 2000 + bit 5
        Assert.Equal("STOP_ALARM_BIT_5", PalletizerErrorCodes.GetCodeName(errorCode));
        Assert.Equal("机械手停机报警 (位 5)", PalletizerErrorCodes.GetDescription(errorCode));
    }

    [Fact]
    public void RuntimeOperatingModeCoordinator_InitialAndTransitions_BehaveCorrectly()
    {
        var options = Options.Create(new RuntimeProjectionOptions
        {
            OperatingMode = "Manual"
        });

        var coordinator = new RuntimeOperatingModeCoordinator(options);
        Assert.Equal("Manual", coordinator.GetCurrentMode());

        // 切换至合法模式 Automatic
        bool success = coordinator.TrySetMode("Automatic", out var error);
        Assert.True(success);
        Assert.Null(error);
        Assert.Equal("Automatic", coordinator.GetCurrentMode());

        // 切换至非法模式
        bool fail = coordinator.TrySetMode("InvalidMode123", out var failError);
        Assert.False(fail);
        Assert.NotNull(failError);
        Assert.Contains("非法操作模式", failError);
        Assert.Equal("Automatic", coordinator.GetCurrentMode()); // 保持不变

        // 切换为空
        bool emptyFail = coordinator.TrySetMode("  ", out var emptyError);
        Assert.False(emptyFail);
        Assert.NotNull(emptyError);
        Assert.Equal("Automatic", coordinator.GetCurrentMode());
    }
}
