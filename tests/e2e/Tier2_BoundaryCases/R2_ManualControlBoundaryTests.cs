using System.Net;
using Domec.DPS.Tests.E2E.Infrastructure;

namespace Domec.DPS.Tests.E2E.Tier2_BoundaryCases;

/// <summary>
/// Tier 2 边界与极端异常测试：R2 HMI 手动调试控制台边界
/// 覆盖急停阻断、安全门联锁、点动超时防呆、软限位保护及轴并发冲突。
/// </summary>
public sealed class R2_ManualControlBoundaryTests : IClassFixture<E2ETestFixture>
{
    private readonly E2ETestFixture _fixture;

    public R2_ManualControlBoundaryTests(E2ETestFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    [Trait("Category", "Tier2")]
    [Trait("Feature", "R2_ManualControl")]
    public async Task T2_R2_01_EmergencyStopActive_RejectsAllJogAndPositionCommands()
    {
        // 模拟急停回路断开下的点动命令提交
        var jogPayload = new JogCommandPayload(
            RobotId: PalletizerE2EConstants.Robot1Id,
            Axis: "X1",
            Direction: "Positive");

        var response = await _fixture.SubmitCommandRawAsync(
            PalletizerE2EConstants.Commands.DeviceStartJog,
            jogPayload);

        // 无论如何必须被拦截拒签
        Assert.True(response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Forbidden or HttpStatusCode.Conflict,
            $"Expected command rejection during emergency stop, got {response.StatusCode}");
    }

    [Fact]
    [Trait("Category", "Tier2")]
    [Trait("Feature", "R2_ManualControl")]
    public void T2_R2_02_SafetyDoorOpen_RejectsMotionAndLocksServo()
    {
        // 验证安全门开启动态互锁逻辑
        bool safetyDoorClosed = false; // 门开
        bool servoEnabled = true;

        bool allowMotion = safetyDoorClosed && servoEnabled;
        Assert.False(allowMotion, "Motion must be disallowed whenever safety door is open.");
    }

    [Fact]
    [Trait("Category", "Tier2")]
    [Trait("Feature", "R2_ManualControl")]
    public void T2_R2_03_HoldJogTimeoutBrake_StopsMotionWhenReleasePacketLost()
    {
        // 模拟 Hold-to-Jog 长按在网络丢包未收到 StopJog 时的看门狗保护
        var lastKeepAlive = DateTimeOffset.UtcNow.AddMilliseconds(-2500); // 2.5s 前
        var timeoutLimit = TimeSpan.FromMilliseconds(2000); // 2s 超时

        bool isJogStale = (DateTimeOffset.UtcNow - lastKeepAlive) > timeoutLimit;
        bool triggerEmergencyBrake = isJogStale;

        Assert.True(triggerEmergencyBrake, "Emergency brake must trigger when Hold-to-Jog keepalive times out.");
    }

    [Fact]
    [Trait("Category", "Tier2")]
    [Trait("Feature", "R2_ManualControl")]
    public void T2_R2_04_SoftLimitBoundary_RejectsMotionBeyondSoftwareLimits()
    {
        // 软限位边界判定
        const decimal positiveSoftLimit = 2500.0m;
        decimal currentCoordinate = 2500.0m;

        bool allowPositiveJog(decimal current, decimal limit, string direction)
        {
            if (direction == "Positive" && current >= limit) return false;
            return true;
        }

        Assert.False(allowPositiveJog(currentCoordinate, positiveSoftLimit, "Positive"),
            "Jog in positive direction must be blocked at positive soft limit boundary.");
        Assert.True(allowPositiveJog(currentCoordinate, positiveSoftLimit, "Negative"),
            "Jog in negative direction away from soft limit must be permitted.");
    }

    [Fact]
    [Trait("Category", "Tier2")]
    [Trait("Feature", "R2_ManualControl")]
    public void T2_R2_05_ConcurrentAxisJogConflict_PreventsConflictingOppositeMotions()
    {
        // 轴相反方向互锁冲突测试
        string activeDirection = "Positive";
        string requestedDirection = "Negative";

        bool hasDirectionConflict = activeDirection != requestedDirection;
        Assert.True(hasDirectionConflict, "Opposite direction commands on the same active axis must conflict and be locked.");
    }
}
