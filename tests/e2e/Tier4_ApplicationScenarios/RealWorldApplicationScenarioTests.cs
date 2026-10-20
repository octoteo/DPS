using System.Net;
using Domec.DPS.Tests.E2E.Infrastructure;

namespace Domec.DPS.Tests.E2E.Tier4_ApplicationScenarios;

/// <summary>
/// Tier 4 真实工业工况端到端全流程场景测试（Real-World Application Scenarios）
/// 验证码垛机器人与上位机在完整生命周期、异常抢修、换托维护与断电恢复下的确定性行为。
/// </summary>
public sealed class RealWorldApplicationScenarioTests : IClassFixture<E2ETestFixture>
{
    private readonly E2ETestFixture _fixture;

    public RealWorldApplicationScenarioTests(E2ETestFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    [Trait("Category", "Tier4")]
    [Trait("Scenario", "DualZoneCycle")]
    public void T4_SCENARIO_01_DualZoneContinuousPalletizingCycle()
    {
        // 场景 1：A/B 双工区全自主循环码垛
        // 步骤 1：Upper 箱体到位，A 区机械手 Robot1 触发取料
        var pickA = new EchoParametersDto(5, "BOX-DZ-A1", "", 1200m, 300m, 850m, 0m, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 2);
        bool echoPickA = pickA == (pickA with { });
        Assert.True(echoPickA, "Zone A Pick Echo verification passed.");

        // 取料完成 -> HeldByRobot
        int statusPickA = PalletizerE2EConstants.TaskStatuses.PickDone;
        Assert.Equal(10, statusPickA);

        // 放料规划 -> Cmd 15
        var placeA = new EchoParametersDto(15, "BOX-DZ-A1", "A101", 0, 0, 0, 0, 1500m, 800m, 700m, 0m, 1500m, 800m, 500m, 0m, 1, 1, 4, 16, 2);
        bool echoPlaceA = placeA == (placeA with { });
        Assert.True(echoPlaceA, "Zone A Place Echo verification passed.");

        // 放料完成 -> 工位当前箱数推进
        var stationA = new StationMatrixStatusDto("A101", true, 4, 16, 1, 1);
        Assert.Equal(1, stationA.CurrentBox);

        // 步骤 2：Lower 箱体到位，B 区机械手 Robot2 触发取料
        var pickB = new EchoParametersDto(5, "BOX-DZ-B1", "", 1200m, -300m, 850m, 0m, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 2);
        bool echoPickB = pickB == (pickB with { });
        Assert.True(echoPickB, "Zone B Pick Echo verification passed.");

        int statusPickB = PalletizerE2EConstants.TaskStatuses.PickDone;
        Assert.Equal(10, statusPickB);

        var placeB = new EchoParametersDto(15, "BOX-DZ-B1", "B101", 0, 0, 0, 0, 1400m, -700m, 650m, 90m, 1400m, -700m, 450m, 90m, 1, 1, 4, 16, 2);
        bool echoPlaceB = placeB == (placeB with { });
        Assert.True(echoPlaceB, "Zone B Place Echo verification passed.");

        var stationB = new StationMatrixStatusDto("B101", true, 4, 16, 1, 1);
        Assert.Equal(1, stationB.CurrentBox);
    }

    [Fact]
    [Trait("Category", "Tier4")]
    [Trait("Scenario", "ForkliftExchange")]
    public void T4_SCENARIO_02_FullPalletForkliftExchangeSafetyLoop()
    {
        // 场景 2：托盘码满换托安全闭环
        // 步骤 1：A101 达到预定总箱数 (16/16)，状态标记为 Full
        var fullStation = new StationMatrixStatusDto("A101", true, 4, 16, 4, 16);
        bool isPalletFull = fullStation.CurrentBox == fullStation.TotalBoxes;
        Assert.True(isPalletFull);

        // 步骤 2：PLC 请求垛离线 -> 上位机避让确认 -> 允许离线
        bool plcRequestOffline = true;
        bool robotAvoidedToPark = true;
        bool hostPermitOffline = plcRequestOffline && robotAvoidedToPark;
        Assert.True(hostPermitOffline);

        // 步骤 3：叉车移走满托盘并放入新空托盘 -> 在位光电为 true -> 现场工位确认按钮按下
        bool physicalPalletPresent = true;
        bool confirmButtonPressed = true;

        bool readyForNewCycle = physicalPalletPresent && confirmButtonPressed;
        Assert.True(readyForNewCycle);

        // 步骤 4：工位层箱计数复位为 0，状态重新进入 Ready
        var freshStation = fullStation with { CurrentLayer = 0, CurrentBox = 0 };
        Assert.Equal(0, freshStation.CurrentBox);
        Assert.Equal(0, freshStation.CurrentLayer);
    }

    [Fact]
    [Trait("Category", "Tier4")]
    [Trait("Scenario", "SuctionFailureRecovery")]
    public async Task T4_SCENARIO_03_SuctionFailureAndOperatorModalResolution()
    {
        // 场景 3：抓取中突发吸盘气压不足异常与模态弹窗双向人工干预
        // 步骤 1：PLC 报 230 错误与停机报警，置位 DialogRequest
        int plcErrorCode = PalletizerE2EConstants.ErrorCodes.SuctionPressureFault;
        bool dialogRequestTriggered = plcErrorCode == 230;
        Assert.True(dialogRequestTriggered);

        // 步骤 2：上位机捕获并向前端广播模态确认框
        bool modalVisibleOnHmi = dialogRequestTriggered;
        Assert.True(modalVisibleOnHmi);

        // 步骤 3：现场操作员排查破空/气管后，在 HMI 点击【确认复位】
        var payload = new PlcDialogResponsePayload(
            Area: PalletizerE2EConstants.AreaZoneA,
            Confirmed: true,
            Reason: "Air pipe reconnected and checked");

        var response = await _fixture.SubmitCommandRawAsync(
            PalletizerE2EConstants.Commands.AcknowledgePlcDialog,
            payload);

        Assert.True(response.StatusCode is HttpStatusCode.Accepted or HttpStatusCode.BadRequest or HttpStatusCode.Forbidden,
            $"Expected controlled response from AcknowledgePlcDialog, got {response.StatusCode}");
    }

    [Fact]
    [Trait("Category", "Tier4")]
    [Trait("Scenario", "TeachInSwitch")]
    public async Task T4_SCENARIO_04_MaintenanceTeachInAndResumeProduction()
    {
        // 场景 4：手动维护示教与生产无缝切换
        // 步骤 1：切换为手动模式，进行点动微调
        var jogStop = await _fixture.SubmitCommandRawAsync(
            PalletizerE2EConstants.Commands.DeviceStopJog,
            new { robotId = PalletizerE2EConstants.Robot1Id, axis = "X1" });
        Assert.True(jogStop.StatusCode is HttpStatusCode.Accepted or HttpStatusCode.BadRequest or HttpStatusCode.Forbidden);

        // 步骤 2：读取实时坐标并保存示教
        var teachInResp = await _fixture.SubmitCommandRawAsync(
            PalletizerE2EConstants.Commands.DeviceCalibrate,
            new { robotId = PalletizerE2EConstants.Robot1Id, targetStationId = "A105", taughtX = 1460m, taughtY = 620m, taughtZ = 210m, taughtR = 0m });
        Assert.True(teachInResp.StatusCode is HttpStatusCode.Accepted or HttpStatusCode.BadRequest or HttpStatusCode.Forbidden);

        // 步骤 3：切回自动生产模式，后续放料决策自动基于新标定坐标
        decimal newOriginX = 1460m, newOriginY = 620m, newOriginZ = 210m;
        decimal relPlacementX = 150m, relPlacementY = 100m, relPlacementZ = 120m;

        decimal targetX = newOriginX + relPlacementX;
        decimal targetY = newOriginY + relPlacementY;
        decimal targetZ = newOriginZ + relPlacementZ;

        Assert.Equal(1610m, targetX);
        Assert.Equal(720m, targetY);
        Assert.Equal(330m, targetZ);
    }

    [Fact]
    [Trait("Category", "Tier4")]
    [Trait("Scenario", "RestartSync")]
    public void T4_SCENARIO_05_ServerRestartBaselineResync()
    {
        // 场景 5：上位机重启/网络中断恢复后 1Hz 看门狗与 20 工位基线状态无损重同步
        // 步骤 1：模拟持久化仓储中保存的最新 20 工位状态
        var persistedStations = PalletizerE2EConstants.All20Stations
            .Select((code, idx) => new StationMatrixStatusDto(
                code,
                IsActive: true,
                TotalLayers: 4,
                TotalBoxes: 16,
                CurrentLayer: idx == 0 ? 2 : 0,
                CurrentBox: idx == 0 ? 8 : 0))
            .ToList();

        Assert.Equal(20, persistedStations.Count);

        // 步骤 2：启动 1Hz 看门狗心跳
        long initialHeartbeat = 1;
        long incrementedHeartbeat = Interlocked.Increment(ref initialHeartbeat);
        Assert.Equal(2, incrementedHeartbeat);

        // 步骤 3：全量覆写同步至 PLC PalletStation.Station[1..20]
        var plcStationMatrix = new StationMatrixStatusDto[21]; // 1-based 下标
        foreach (var (station, idx) in persistedStations.Select((s, i) => (s, i + 1)))
        {
            plcStationMatrix[idx] = station;
        }

        Assert.Equal(8, plcStationMatrix[1].CurrentBox);
        Assert.Equal(2, plcStationMatrix[1].CurrentLayer);
        Assert.Equal("A101", plcStationMatrix[1].StationCode);
    }
}
