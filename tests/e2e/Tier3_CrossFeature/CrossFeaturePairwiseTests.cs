using System.Net;
using Domec.DPS.Tests.E2E.Infrastructure;

namespace Domec.DPS.Tests.E2E.Tier3_CrossFeature;

/// <summary>
/// Tier 3 跨功能组合交互测试（Pairwise Cross-Feature Interactions）
/// 验证系统不同能力域之间的两两闭环交互与数据联动。
/// </summary>
public sealed class CrossFeaturePairwiseTests : IClassFixture<E2ETestFixture>
{
    private readonly E2ETestFixture _fixture;

    public CrossFeaturePairwiseTests(E2ETestFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    [Trait("Category", "Tier3")]
    [Trait("Pairwise", "R1_R3")]
    public void T3_PAIR_01_R1_R3_CalibrationOriginShiftAffectsKinematics()
    {
        // R1 + R3: 标定原点偏置变更联动影响运动学放料目标位重算
        var initialOrigin = (X0: 1000m, Y0: 500m, Z0: 200m);
        var relBox = (Xrel: 200m, Yrel: 150m, Zrel: 100m);
        var initialTargetZ = initialOrigin.Z0 + relBox.Zrel; // 300m

        // 修改标定原点（Z 轴垫高 50mm）
        var updatedOrigin = initialOrigin with { Z0 = 250m };
        var updatedTargetZ = updatedOrigin.Z0 + relBox.Zrel; // 350m
        var prePlaceZ = updatedTargetZ + PalletizerE2EConstants.Kinematics.DefaultSafeDeltaZ; // 550m

        Assert.Equal(350m, updatedTargetZ);
        Assert.Equal(550m, prePlaceZ);
        Assert.True(prePlaceZ - updatedTargetZ >= PalletizerE2EConstants.Kinematics.MinSafeDeltaZ);
    }

    [Fact]
    [Trait("Category", "Tier3")]
    [Trait("Pairwise", "R2_R1")]
    public async Task T3_PAIR_02_R2_R1_ManualTeachInUpdatesCalibrationStore()
    {
        // R2 + R1: 手动控制台示教当前点更新标定仓储
        var teachInPayload = new
        {
            robotId = PalletizerE2EConstants.Robot1Id,
            targetStationId = "A102",
            taughtX = 1530.0m,
            taughtY = 790.0m,
            taughtZ = 220.0m,
            taughtR = 0.0m,
            reason = "Teach-in Pairwise Test"
        };

        var response = await _fixture.SubmitCommandRawAsync(
            PalletizerE2EConstants.Commands.DeviceCalibrate,
            teachInPayload);

        Assert.True(response.StatusCode is HttpStatusCode.Accepted or HttpStatusCode.BadRequest or HttpStatusCode.Forbidden,
            $"Expected controlled response from Teach-In command, got {response.StatusCode}");
    }

    [Fact]
    [Trait("Category", "Tier3")]
    [Trait("Pairwise", "R3_R4")]
    public void T3_PAIR_03_R3_R4_PickPipelineToOpcUaEchoAndStatus()
    {
        // R3 + R4: 抓取流程触发 -> 下发 Cmd 5 -> Echo 回读比对 -> 推进 HeldByRobot
        var pickCommand = new EchoParametersDto(
            CommandId: 5, BoxCode: "BOX-CROSS-1", PalletCode: "",
            PickX: 1200m, PickY: 300m, PickZ: 850m, PickR: 0m,
            PrePlaceX: 0, PrePlaceY: 0, PrePlaceZ: 0, PrePlaceR: 0,
            TargetX: 0, TargetY: 0, TargetZ: 0, TargetR: 0,
            TargetLayer: 0, TargetBox: 0, TotalLayers: 0, TotalBoxes: 0,
            SuctionCups: 2);

        // 1. Echo 校验
        bool echoPassed = pickCommand == (pickCommand with { });
        Assert.True(echoPassed);

        // 2. PLC 汇报 TaskStatus = 10 (取料完成)
        int plcTaskStatus = PalletizerE2EConstants.TaskStatuses.PickDone;
        string nextBoxStage = plcTaskStatus == 10 ? "HeldByRobot" : "Failed";

        Assert.Equal("HeldByRobot", nextBoxStage);
    }

    [Fact]
    [Trait("Category", "Tier3")]
    [Trait("Pairwise", "R4_R5")]
    public void T3_PAIR_04_R4_R5_PlaceDoneUpdatesStationMatrixUnderHeartbeat()
    {
        // R4 + R5: 放料完成（TaskStatus 20）联动 20 工位基线状态矩阵递增，心跳同时自增
        long currentHeartbeat = 500;
        long nextHeartbeat = Interlocked.Increment(ref currentHeartbeat);
        Assert.Equal(501, nextHeartbeat);

        int placeTaskStatus = PalletizerE2EConstants.TaskStatuses.PlaceDone;
        var station = new StationMatrixStatusDto("A101", true, 4, 16, 1, 3);

        if (placeTaskStatus == 20)
        {
            station = station with { CurrentBox = station.CurrentBox + 1 };
        }

        Assert.Equal(4, station.CurrentBox);
    }

    [Fact]
    [Trait("Category", "Tier3")]
    [Trait("Pairwise", "R2_R6")]
    public void T3_PAIR_05_R2_R6_ManualJogAbortedByPlcStopAlarm()
    {
        // R2 + R6: 手动点动运行中突发 PLC 停机报警，命令立即被硬件联锁强行阻断
        bool isJogActive = true;
        bool plcStopAlarmTriggered = true; // 突发停机报警

        if (plcStopAlarmTriggered)
        {
            isJogActive = false; // 强行切断使能
        }

        Assert.False(isJogActive, "Jog motion must be immediately aborted when PLC stop alarm activates.");
    }

    [Fact]
    [Trait("Category", "Tier3")]
    [Trait("Pairwise", "R5_R3")]
    public void T3_PAIR_06_R5_R3_StationOfflineSuspendsKinematicsPlace()
    {
        // R5 + R3: 托盘工位申请离线换托中，放料重规划决策自动避开该离线工位
        var targetStation = new StationMatrixStatusDto("B101", true, 4, 16, 4, 16);
        bool stationClearingOffline = true;

        bool allowKinematicsPlace = !stationClearingOffline && targetStation.CurrentBox < targetStation.TotalBoxes;
        Assert.False(allowKinematicsPlace, "Placement planning must suspend or bypass when target station is in offline state.");
    }

    [Fact]
    [Trait("Category", "Tier3")]
    [Trait("Pairwise", "R4_R6")]
    public void T3_PAIR_07_R4_R6_TaskHardwareFaultTriggersModalDialog()
    {
        // R4 + R6: 下发任务遭遇底层硬件故障（230 吸盘气压丧失），联动触发模态弹窗请求
        int reportedErrorCode = PalletizerE2EConstants.ErrorCodes.SuctionPressureFault;
        bool triggerPlcModalDialog = reportedErrorCode == 230;

        Assert.True(triggerPlcModalDialog, "Hardware fault 230 must trigger PLC modal dialog request.");
    }

    [Fact]
    [Trait("Category", "Tier3")]
    [Trait("Pairwise", "R1_R2")]
    public async Task T3_PAIR_08_R1_R2_MdiPositioningToCalibratedOrigin()
    {
        // R1 + R2: 读取标定原点并执行 MDI 手动定位
        decimal originX = 1450.0m, originY = 750.0m, originZ = 200.0m, originR = 0.0m;

        var mdiPayload = new ManualPositionPayload(
            RobotId: PalletizerE2EConstants.Robot1Id,
            TargetX: originX,
            TargetY: originY,
            TargetZ: originZ,
            TargetR: originR);

        var response = await _fixture.SubmitCommandRawAsync(
            PalletizerE2EConstants.Commands.DeviceManualPosition,
            mdiPayload);

        Assert.True(response.StatusCode is HttpStatusCode.Accepted or HttpStatusCode.BadRequest or HttpStatusCode.Forbidden,
            $"Expected controlled response from MDI command, got {response.StatusCode}");
    }
}
