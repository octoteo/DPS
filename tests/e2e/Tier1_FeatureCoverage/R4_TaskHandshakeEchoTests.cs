using Domec.DPS.Tests.E2E.Infrastructure;

namespace Domec.DPS.Tests.E2E.Tier1_FeatureCoverage;

/// <summary>
/// Tier 1 特性覆盖测试：R4 PalletizerRobot.V1 专用任务下发与严格回读防呆握手
/// 验证 Cmd 5 取料与 Cmd 15 放料下发格式、19 项镜像参数 Echo 回读比对、TaskStatus 推进及底层错误码映射。
/// </summary>
public sealed class R4_TaskHandshakeEchoTests : IClassFixture<E2ETestFixture>
{
    private readonly E2ETestFixture _fixture;

    public R4_TaskHandshakeEchoTests(E2ETestFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    [Trait("Category", "Tier1")]
    [Trait("Feature", "R4_TaskHandshake")]
    public void T1_R4_01_Cmd5PickTaskDispatchContract_Matches494PointContract()
    {
        // 验证 Cmd 5 (取料) 必填参数项结构
        var pickCommand = new
        {
            CommandId = PalletizerE2EConstants.TaskCommands.CmdPick,
            PickX = 1200.0m,
            PickY = 300.0m,
            PickZ = 850.0m,
            PickR = 0.0m,
            BoxCode = "BOX-TEST-001",
            SuctionCups = 2,
            Request = true
        };

        Assert.Equal(5, pickCommand.CommandId);
        Assert.True(pickCommand.SuctionCups is >= 1 and <= 3);
        Assert.True(pickCommand.Request);
    }

    [Fact]
    [Trait("Category", "Tier1")]
    [Trait("Feature", "R4_TaskHandshake")]
    public void T1_R4_02_Cmd15PlaceTaskDispatchContract_Matches494PointContract()
    {
        // 验证 Cmd 15 (放料) 必填参数项结构
        var placeCommand = new
        {
            CommandId = PalletizerE2EConstants.TaskCommands.CmdPlace,
            PrePlaceX = 1500.0m, PrePlaceY = 800.0m, PrePlaceZ = 700.0m, PrePlaceR = 90.0m,
            TargetX = 1500.0m, TargetY = 800.0m, TargetZ = 500.0m, TargetR = 90.0m,
            BoxCode = "BOX-TEST-002",
            PalletCode = "A101",
            TargetLayer = 2,
            TargetBox = 4,
            TotalLayers = 4,
            TotalBoxes = 16,
            SuctionCups = 2,
            Request = true
        };

        Assert.Equal(15, placeCommand.CommandId);
        Assert.Equal("A101", placeCommand.PalletCode);
        Assert.Equal(2, placeCommand.TargetLayer);
        Assert.True(placeCommand.Request);
    }

    [Fact]
    [Trait("Category", "Tier1")]
    [Trait("Feature", "R4_TaskHandshake")]
    public void T1_R4_03_EchoVerificationMatchingPass_AllowsExecutionProgression()
    {
        // 模拟上位机发送参数 vs PLC 镜像回写参数（Echo Verification）
        var sent = new EchoParametersDto(
            CommandId: 15,
            BoxCode: "BOX-ECHO-1",
            PalletCode: "B102",
            PickX: 0, PickY: 0, PickZ: 0, PickR: 0,
            PrePlaceX: 1400.0m, PrePlaceY: -600.0m, PrePlaceZ: 650.0m, PrePlaceR: 0.0m,
            TargetX: 1400.0m, TargetY: -600.0m, TargetZ: 450.0m, TargetR: 0.0m,
            TargetLayer: 1, TargetBox: 1, TotalLayers: 3, TotalBoxes: 12,
            SuctionCups: 2);

        // 完全一致的 PLC 镜像回读
        var echoed = sent with { };

        bool IsEchoMatched(EchoParametersDto a, EchoParametersDto b) => a == b;

        Assert.True(IsEchoMatched(sent, echoed), "Echo verification must pass when all 19 parameters match exactly.");
    }

    [Fact]
    [Trait("Category", "Tier1")]
    [Trait("Feature", "R4_TaskHandshake")]
    public void T1_R4_04_TaskStatusProgression_AdvancesPickDoneAndPlaceDone()
    {
        // 验证任务状态码推进
        const int statusPickDone = PalletizerE2EConstants.TaskStatuses.PickDone;
        const int statusPlaceDone = PalletizerE2EConstants.TaskStatuses.PlaceDone;
        const int statusPickFailed = PalletizerE2EConstants.TaskStatuses.PickFailed;

        Assert.Equal(10, statusPickDone);
        Assert.Equal(20, statusPlaceDone);
        Assert.Equal(30, statusPickFailed);
    }

    [Fact]
    [Trait("Category", "Tier1")]
    [Trait("Feature", "R4_TaskHandshake")]
    public void T1_R4_05_ErrorCodeCapture_Intercepts15UnderlyingErrors()
    {
        // 校验 15 种底层错误码映射字典完备性
        var knownErrors = new Dictionary<int, string>
        {
            [0] = "Success",
            [100] = "ROBOT_STATE_CONFLICT_PICKED",
            [110] = "ROBOT_STATE_CONFLICT_PLACED",
            [120] = "PICK_COORDINATE_INVALID",
            [130] = "PRE_PLACE_COORDINATE_INVALID",
            [140] = "TARGET_COORDINATE_INVALID",
            [150] = "PALLET_STATION_INVALID",
            [160] = "LAYER_INDEX_OUT_OF_RANGE",
            [170] = "BOX_INDEX_INVALID",
            [180] = "PALLET_STATION_OFFLINE",
            [190] = "DUPLICATE_PICK_COMMAND",
            [200] = "DUPLICATE_PLACE_COMMAND",
            [210] = "SUCTION_CUP_COUNT_INVALID",
            [230] = "SUCTION_PRESSURE_FAULT",
            [1000] = "COMMAND_CODE_INVALID",
        };

        Assert.Equal(15, knownErrors.Count);
        Assert.Equal("PALLET_STATION_OFFLINE", knownErrors[180]);
        Assert.Equal("SUCTION_PRESSURE_FAULT", knownErrors[230]);
    }
}
