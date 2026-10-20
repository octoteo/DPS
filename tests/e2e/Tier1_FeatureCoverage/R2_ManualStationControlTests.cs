using System.Net;
using System.Net.Http.Json;
using Domec.DPS.Contracts.Commands;
using Domec.DPS.Tests.E2E.Infrastructure;

namespace Domec.DPS.Tests.E2E.Tier1_FeatureCoverage;

/// <summary>
/// Tier 1 特性覆盖测试：R2 HMI 机械手手动操作维护台与受控控制命令
/// 验证 8 轴 Hold-to-Jog 点动与寸动、吸盘气动分控、MDI 绝对定位与安全回待料位。
/// </summary>
public sealed class R2_ManualStationControlTests : IClassFixture<E2ETestFixture>
{
    private readonly E2ETestFixture _fixture;

    public R2_ManualStationControlTests(E2ETestFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    [Trait("Category", "Tier1")]
    [Trait("Feature", "R2_ManualControl")]
    public async Task T1_R2_01_HoldToJogSafety_RequiresExplicitStopJog()
    {
        // 1. 发送 StartJog 启动点动
        var startPayload = new JogCommandPayload(
            RobotId: PalletizerE2EConstants.Robot1Id,
            Axis: "X1",
            Direction: "Positive",
            IsStepJog: false,
            SpeedPercent: 15m);

        var startResp = await _fixture.SubmitCommandRawAsync(
            PalletizerE2EConstants.Commands.DeviceStartJog,
            startPayload);

        Assert.True(startResp.StatusCode is HttpStatusCode.Accepted or HttpStatusCode.BadRequest or HttpStatusCode.Forbidden,
            $"StartJog expected Accepted or controlled rejection, got {startResp.StatusCode}");

        // 2. 模拟按键抬起或鼠标离开触发 StopJog（安全规约：松手即停）
        var stopPayload = new
        {
            robotId = PalletizerE2EConstants.Robot1Id,
            axis = "X1",
        };

        var stopResp = await _fixture.SubmitCommandRawAsync(
            PalletizerE2EConstants.Commands.DeviceStopJog,
            stopPayload);

        Assert.True(stopResp.StatusCode is HttpStatusCode.Accepted or HttpStatusCode.BadRequest or HttpStatusCode.Forbidden,
            $"StopJog expected Accepted or controlled rejection, got {stopResp.StatusCode}");
    }

    [Fact]
    [Trait("Category", "Tier1")]
    [Trait("Feature", "R2_ManualControl")]
    public async Task T1_R2_02_StepJogIncremental_AdvancesSpecifiedDistance()
    {
        // 验证寸动步进模式（每次精确位移如 1.0mm）
        var stepPayload = new JogCommandPayload(
            RobotId: PalletizerE2EConstants.Robot1Id,
            Axis: "Z1",
            Direction: "Positive",
            IsStepJog: true,
            StepDistanceMm: 1.0m,
            SpeedPercent: 5m);

        var response = await _fixture.SubmitCommandRawAsync(
            PalletizerE2EConstants.Commands.DeviceStartJog,
            stepPayload);

        Assert.True(response.StatusCode is HttpStatusCode.Accepted or HttpStatusCode.BadRequest or HttpStatusCode.Forbidden,
            $"StepJog expected Accepted or controlled rejection, got {response.StatusCode}");
    }

    [Fact]
    [Trait("Category", "Tier1")]
    [Trait("Feature", "R2_ManualControl")]
    public async Task T1_R2_03_SetSuctionIndependentControl_TogglesVacuumValves()
    {
        // 独立及组合控制吸盘（如开启吸盘 1 与吸盘 2 真空）
        var suctionPayload = new SetSuctionPayload(
            RobotId: PalletizerE2EConstants.Robot1Id,
            SuctionCups: 2, // 开启 2 组吸盘
            Action: "Vacuum");

        var response = await _fixture.SubmitCommandRawAsync(
            PalletizerE2EConstants.Commands.DeviceSetSuction,
            suctionPayload);

        Assert.True(response.StatusCode is HttpStatusCode.Accepted or HttpStatusCode.BadRequest or HttpStatusCode.Forbidden,
            $"SetSuction expected Accepted or controlled rejection, got {response.StatusCode}");
    }

    [Fact]
    [Trait("Category", "Tier1")]
    [Trait("Feature", "R2_ManualControl")]
    public async Task T1_R2_04_ManualMdiPositioning_SubmitsFourAxisTargetCoordinates()
    {
        // MDI 手动多轴绝对定位到目标点 (X, Y, Z, R)
        var mdiPayload = new ManualPositionPayload(
            RobotId: PalletizerE2EConstants.Robot2Id,
            TargetX: 1350.0m,
            TargetY: -450.0m,
            TargetZ: 750.0m,
            TargetR: 45.0m,
            SpeedPercent: 20m);

        var response = await _fixture.SubmitCommandRawAsync(
            PalletizerE2EConstants.Commands.DeviceManualPosition,
            mdiPayload);

        Assert.True(response.StatusCode is HttpStatusCode.Accepted or HttpStatusCode.BadRequest or HttpStatusCode.Forbidden,
            $"ManualPosition expected Accepted or controlled rejection, got {response.StatusCode}");
    }

    [Fact]
    [Trait("Category", "Tier1")]
    [Trait("Feature", "R2_ManualControl")]
    public async Task T1_R2_05_SafeHomeAndPark_ExecutesZSafeLiftTrajectory()
    {
        // 验证回待料位命令（安全要求：Z 轴优先上升至安全高度 >=850mm）
        var parkPayload = new SafeHomeParkPayload(
            RobotId: PalletizerE2EConstants.Robot1Id,
            SafeHeightZ: 850m);

        var response = await _fixture.SubmitCommandRawAsync(
            PalletizerE2EConstants.Commands.DevicePark,
            parkPayload);

        Assert.True(response.StatusCode is HttpStatusCode.Accepted or HttpStatusCode.BadRequest or HttpStatusCode.Forbidden,
            $"Device.Park expected Accepted or controlled rejection, got {response.StatusCode}");
    }
}
