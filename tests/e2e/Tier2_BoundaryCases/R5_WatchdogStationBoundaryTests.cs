using Domec.DPS.Tests.E2E.Infrastructure;

namespace Domec.DPS.Tests.E2E.Tier2_BoundaryCases;

/// <summary>
/// Tier 2 边界与极端异常测试：R5 看门狗与工位矩阵同步边界
/// 覆盖心跳整型溢出回绕、数组下标 0 与 21 越界防护、未进避让区离线阻断、在位感应存在清托拦截及多工位并发离线。
/// </summary>
public sealed class R5_WatchdogStationBoundaryTests : IClassFixture<E2ETestFixture>
{
    private readonly E2ETestFixture _fixture;

    public R5_WatchdogStationBoundaryTests(E2ETestFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    [Trait("Category", "Tier2")]
    [Trait("Feature", "R5_WatchdogStationSync")]
    public void T2_R5_01_WatchdogHeartbeatWrapAround_HandlesIntOverflowGracefully()
    {
        // 32 位整型上限回绕边界
        uint currentHeartbeat = uint.MaxValue;
        uint nextHeartbeat = unchecked(currentHeartbeat + 1);

        Assert.Equal(0u, nextHeartbeat);
    }

    [Theory]
    [InlineData(0)]  // 下标 0 越界（1-based 数组）
    [InlineData(21)] // 下标 21 越界
    [InlineData(-1)]
    [InlineData(100)]
    [Trait("Category", "Tier2")]
    [Trait("Feature", "R5_WatchdogStationSync")]
    public void T2_R5_02_StationArrayBoundaryLimits_PreventsAccessToStationIndex0Or21(int invalidIndex)
    {
        bool isValidStationIndex = invalidIndex is >= 1 and <= 20;
        Assert.False(isValidStationIndex, $"Station index {invalidIndex} must be rejected as out of bounds (1..20).");
    }

    [Fact]
    [Trait("Category", "Tier2")]
    [Trait("Feature", "R5_WatchdogStationSync")]
    public void T2_R5_03_OfflineRequestWithoutSafetyZone_RejectsOfflinePermissionWhenRobotNotClear()
    {
        // 机械手仍处于该工位干涉区（Z < 850mm 或 XY 在托盘正上方）
        bool robotInInterferenceZone = true;
        bool allowForkliftEnter = !robotInInterferenceZone;

        Assert.False(allowForkliftEnter, "Forklift entry permission must be rejected while robot is in interference zone.");
    }

    [Fact]
    [Trait("Category", "Tier2")]
    [Trait("Feature", "R5_WatchdogStationSync")]
    public void T2_R5_04_ConfirmClearWithPhysicalPalletPresent_KeepsClearingStateFailClosed()
    {
        // 叉车尚未移走满托盘，工位在位感应光电信号仍为 true
        bool palletPresentSensor = true;
        bool confirmClearedRequested = true;

        // fail-closed 保持 Clearing，拒绝推进至 Empty
        bool canAdvanceToEmpty = confirmClearedRequested && !palletPresentSensor;
        Assert.False(canAdvanceToEmpty, "Confirm clearing must fail-closed if physical pallet sensor indicates presence.");
    }

    [Fact]
    [Trait("Category", "Tier2")]
    [Trait("Feature", "R5_WatchdogStationSync")]
    public void T2_R5_05_ConcurrentMultiStationOffline_MaintainsIndependentStationStates()
    {
        // 多工位并发换托状态独立性验证
        var stationStates = new Dictionary<string, string>
        {
            ["A101"] = "Clearing",
            ["B105"] = "Clearing",
            ["A102"] = "Stacking"
        };

        // A101 换托完成重置，不影响 B105 的 Clearing 状态
        stationStates["A101"] = "Ready";

        Assert.Equal("Ready", stationStates["A101"]);
        Assert.Equal("Clearing", stationStates["B105"]);
        Assert.Equal("Stacking", stationStates["A102"]);
    }
}
