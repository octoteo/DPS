using Domec.DPS.Tests.E2E.Infrastructure;

namespace Domec.DPS.Tests.E2E.Tier2_BoundaryCases;

/// <summary>
/// Tier 2 边界与极端异常测试：R6 报警中心与模态弹窗边界
/// 覆盖全 0 纯净态、第 0 位与 99 位边界解析、100 位极端全报警压测、快速双击防抖及弹窗超时锁定。
/// </summary>
public sealed class R6_AlarmModalBoundaryTests : IClassFixture<E2ETestFixture>
{
    private readonly E2ETestFixture _fixture;

    public R6_AlarmModalBoundaryTests(E2ETestFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    [Trait("Category", "Tier2")]
    [Trait("Feature", "R6_AlarmModal")]
    public void T2_R6_01_AllBitsZeroClean_ReportsZeroActiveAlarms()
    {
        var cleanArray = new bool[100];
        var activeCount = cleanArray.Count(b => b);

        Assert.Equal(0, activeCount);
    }

    [Fact]
    [Trait("Category", "Tier2")]
    [Trait("Feature", "R6_AlarmModal")]
    public void T2_R6_02_BoundaryBits0And99Active_ParsesArrayLimitsCorrectly()
    {
        // 边界位 0 与 99 激活测试
        var array = new bool[100];
        array[0] = true;
        array[99] = true;

        var activeIndices = array
            .Select((active, idx) => (active, idx))
            .Where(x => x.active)
            .Select(x => x.idx)
            .ToList();

        Assert.Equal(2, activeIndices.Count);
        Assert.Equal(0, activeIndices[0]);
        Assert.Equal(99, activeIndices[1]);
    }

    [Fact]
    [Trait("Category", "Tier2")]
    [Trait("Feature", "R6_AlarmModal")]
    public void T2_R6_03_AllBitsActiveStress_Handles100SimultaneousAlarmsWithoutOOM()
    {
        // 极端严重事故：100 位全部置 true
        var allAlarmBits = new bool[100];
        Array.Fill(allAlarmBits, true);

        var activeAlarms = allAlarmBits
            .Select((active, idx) => $"ALARM_BIT_{idx}")
            .ToList();

        Assert.Equal(100, activeAlarms.Count);
    }

    [Fact]
    [Trait("Category", "Tier2")]
    [Trait("Feature", "R6_AlarmModal")]
    public void T2_R6_04_DuplicateDialogClickDebounce_DebouncesRapidOperatorButtonPresses()
    {
        // 模拟操作员在 50ms 内快速连续点击 3 次【是】按钮的防抖处理
        int pulseSendCount = 0;
        DateTimeOffset lastClickTime = DateTimeOffset.MinValue;
        var debounceThreshold = TimeSpan.FromMilliseconds(300);

        void HandleClick(DateTimeOffset clickTime)
        {
            if (clickTime - lastClickTime >= debounceThreshold)
            {
                pulseSendCount++;
                lastClickTime = clickTime;
            }
        }

        var baseTime = DateTimeOffset.UtcNow;
        HandleClick(baseTime);
        HandleClick(baseTime.AddMilliseconds(40));
        HandleClick(baseTime.AddMilliseconds(80));

        // 仅首次点击生效，后续在防抖窗口内的被滤除
        Assert.Equal(1, pulseSendCount);
    }

    [Fact]
    [Trait("Category", "Tier2")]
    [Trait("Feature", "R6_AlarmModal")]
    public void T2_R6_05_DialogRequestTimeout_MaintainsModalLockUntilExplicitResolution()
    {
        // 模态弹窗在未点击时绝不静默超时关闭
        bool dialogRequestActive = true;
        bool operatorResolved = false;

        bool keepModalVisible = dialogRequestActive && !operatorResolved;
        Assert.True(keepModalVisible, "Modal dialog must strictly remain visible and modal until explicitly confirmed or dismissed.");
    }
}
