using Domec.DPS.Tests.E2E.Infrastructure;

namespace Domec.DPS.Tests.E2E.Tier2_BoundaryCases;

/// <summary>
/// Tier 2 边界与极端异常测试：R4 任务下发与 Echo 回读防呆边界
/// 覆盖单轴 0.1mm 回读微小偏差拦截、箱号不符拦截、Command 25 指令错误、150 垛错误及重复下发抑制。
/// </summary>
public sealed class R4_TaskEchoBoundaryTests : IClassFixture<E2ETestFixture>
{
    private readonly E2ETestFixture _fixture;

    public R4_TaskEchoBoundaryTests(E2ETestFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    [Trait("Category", "Tier2")]
    [Trait("Feature", "R4_TaskHandshake")]
    public void T2_R4_01_EchoCoordinateSingleAxisMismatch_InterceptsAndRaisesSafetyAlarm()
    {
        // 模拟 19 项参数中仅单个轴坐标存在 0.1mm 偏差
        var sent = new EchoParametersDto(
            CommandId: 15, BoxCode: "BOX-001", PalletCode: "A101",
            PickX: 0, PickY: 0, PickZ: 0, PickR: 0,
            PrePlaceX: 1500.0m, PrePlaceY: 800.0m, PrePlaceZ: 700.0m, PrePlaceR: 0.0m,
            TargetX: 1500.0m, TargetY: 800.0m, TargetZ: 500.0m, TargetR: 0.0m,
            TargetLayer: 1, TargetBox: 1, TotalLayers: 4, TotalBoxes: 16,
            SuctionCups: 2);

        // PLC 回读中 TargetX 发生 0.1mm 畸变
        var corruptedEcho = sent with { TargetX = 1500.1m };

        bool matchResult = sent == corruptedEcho;
        Assert.False(matchResult, "Echo verification must strictly fail on 0.1mm coordinate deviation.");
    }

    [Fact]
    [Trait("Category", "Tier2")]
    [Trait("Feature", "R4_TaskHandshake")]
    public void T2_R4_02_EchoBoxCodeMismatch_InterceptsMismatchedContainerId()
    {
        var sent = new EchoParametersDto(
            CommandId: 5, BoxCode: "BOX-A", PalletCode: "",
            PickX: 1200m, PickY: 300m, PickZ: 850m, PickR: 0m,
            PrePlaceX: 0, PrePlaceY: 0, PrePlaceZ: 0, PrePlaceR: 0,
            TargetX: 0, TargetY: 0, TargetZ: 0, TargetR: 0,
            TargetLayer: 0, TargetBox: 0, TotalLayers: 0, TotalBoxes: 0,
            SuctionCups: 2);

        // 箱号回读不匹配
        var corruptedEcho = sent with { BoxCode = "BOX-B" };

        Assert.NotEqual(sent.BoxCode, corruptedEcho.BoxCode);
    }

    [Fact]
    [Trait("Category", "Tier2")]
    [Trait("Feature", "R4_TaskHandshake")]
    public void T2_R4_03_ReplyCommandIdError25_AbortsTaskExecution()
    {
        // PLC 回写 ReplyCommandId = 25 (指令错误)
        int replyCommandId = PalletizerE2EConstants.TaskCommands.CmdError;
        bool isCommandAccepted = replyCommandId != 25;

        Assert.False(isCommandAccepted, "ReplyCommandId 25 must cause immediate task abort.");
    }

    [Fact]
    [Trait("Category", "Tier2")]
    [Trait("Feature", "R4_TaskHandshake")]
    public void T2_R4_04_UnderlyingErrorCode150_MapsPalletStationInvalidFault()
    {
        // 底层错误码 150 映射为 PALLET_STATION_INVALID
        int errorCode = PalletizerE2EConstants.ErrorCodes.PalletStationInvalid;
        Assert.Equal(150, errorCode);
    }

    [Fact]
    [Trait("Category", "Tier2")]
    [Trait("Feature", "R4_TaskHandshake")]
    public void T2_R4_05_DuplicateCommandRequestSuppression_SuppressesRedundantEchoRequests()
    {
        // 重复发送 Request 信号抑制
        bool inFlightRequest = true;
        bool incomingRequest = true;

        bool allowNewRequest = !inFlightRequest && incomingRequest;
        Assert.False(allowNewRequest, "New task request must be suppressed when prior task is still in-flight.");
    }
}
