#pragma warning disable CA1822 // Mark members as static
#pragma warning disable CA1305 // Specify IFormatProvider

using System.Text.Json;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Production;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Communication.Abstractions.Io;
using Domec.DPS.Domain.Commands;
using Domec.DPS.Domain.Common;
using Domec.DPS.Domain.Devices;
using Domec.DPS.Domain.Production;
using Domec.DPS.Domain.Recipes;
using Domec.DPS.Runtime.Commands;
using Domec.DPS.Runtime.Devices;
using Domec.DPS.Runtime.Inspection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Domec.DPS.Runtime.Tests;

/// <summary>
/// Milestone 3 实证对抗性挑战测试套件 (Empirical Challenger Test Suite)
/// 覆盖 5 大对抗维度：
/// 1. safeDeltaZ 边界验证 (< 150mm 严格拒绝，>= 150mm 正常接受)；
/// 2. 最短就近角映射与环绕测试 (270 -> -90, -270 -> 90, 360 -> 0, 180 -> 180, -180 -> -180, 540 -> 180 等)；
/// 3. 19 项 Echo 参数防呆校验器 (0.04mm 通过 vs 0.06mm/0.1mm 拦截，箱号/垛号不匹配拦截)；
/// 4. ReplyCommandId == 25 拒绝拦截与 15 种底层错误码映射；
/// 5. A/B 双工区在任务完成与失败后，Request = false 握手复位电平清除闭环。
/// </summary>
public sealed class PalletizerEmpiricalChallengerTests
{
    private static readonly DateTimeOffset TestTimestamp = new(2026, 10, 19, 16, 0, 0, TimeSpan.Zero);

    // =========================================================================
    // 挑战 1: safeDeltaZ 边界验证 (< 150mm 严格拒绝，>= 150mm 正常接受)
    // =========================================================================

    [Theory]
    [InlineData(149.9999999)]
    [InlineData(149.999)]
    [InlineData(149.0)]
    [InlineData(100.0)]
    [InlineData(50.0)]
    [InlineData(0.0)]
    [InlineData(-0.0001)]
    [InlineData(-150.0)]
    [InlineData(-1000.0)]
    public void SafeDeltaZ_Below150mm_StrictlyThrowsInvalidSafeDeltaZ(decimal invalidDeltaZ)
    {
        var origin = new StationOrigin(1000m, 2000m, 300m, 0m);
        var position = new PalletPositionSnapshot(1, 1, Guid.NewGuid(), 1, 100m, 200m, 50m, BoxRotation.Deg0, "Front");

        var ex = Assert.Throws<DomainRuleException>(() =>
            PalletKinematics.CalculatePlacement(origin, position, boxHeightMm: 200m, safeDeltaZ: invalidDeltaZ));

        Assert.Equal("InvalidSafeDeltaZ", ex.Code);
        Assert.Contains("Safe lift Delta Z must be at least 150mm", ex.Message);
    }

    [Theory]
    [InlineData(150.0)]
    [InlineData(150.0000001)]
    [InlineData(150.05)]
    [InlineData(200.0)]
    [InlineData(350.0)]
    [InlineData(500.0)]
    public void SafeDeltaZ_AtOrAbove150mm_IsAcceptedAndPrePlaceMaintainsCorrectLift(decimal validDeltaZ)
    {
        var origin = new StationOrigin(1000m, 2000m, 300m, 0m);
        var position = new PalletPositionSnapshot(1, 1, Guid.NewGuid(), 1, 100m, 200m, 50m, BoxRotation.Deg0, "Front");

        // 层底面 50 + 箱高 200 ⇒ 目标 Z = 300 + 50 + 200 = 550；预放 = 550 + 抬升
        var result = PalletKinematics.CalculatePlacement(
            origin, position, boxHeightMm: 200m, safeDeltaZ: validDeltaZ);

        Assert.Equal(550m, result.TargetCoord.Z);
        Assert.Equal(550m + validDeltaZ, result.PrePlaceCoord.Z);
        Assert.Equal(validDeltaZ, result.SafeDeltaZ);
    }

    // =========================================================================
    // 挑战 2: 最短角环绕与规范化测试
    // =========================================================================

    [Theory]
    [InlineData(270, -90)]
    [InlineData(-270, 90)]
    [InlineData(360, 0)]
    [InlineData(180, 180)]
    [InlineData(-180, -180)]
    [InlineData(540, 180)]
    [InlineData(-540, -180)]
    [InlineData(720, 0)]
    [InlineData(-720, 0)]
    [InlineData(90, 90)]
    [InlineData(-90, -90)]
    [InlineData(450, 90)]
    [InlineData(-450, -90)]
    [InlineData(181, -179)]
    [InlineData(-181, 179)]
    [InlineData(359.99, -0.01)]
    [InlineData(-359.99, 0.01)]
    public void ShortestAngleWrapping_NormalizesWithinNegative180ToPositive180(decimal inputDegrees, decimal expectedDegrees)
    {
        var normalized = PalletKinematics.NormalizeShortestAngle(inputDegrees);

        Assert.Equal(expectedDegrees, normalized);
        Assert.True(normalized >= -180m && normalized <= 180m, $"角度 {normalized} 超出 [-180, 180] 物理极限");
    }

    // =========================================================================
    // 挑战 3: 19 项 Echo 参数防呆校验器 (容差与编码匹配)
    // =========================================================================

    [Theory]
    [InlineData(0.00)]
    [InlineData(0.01)]
    [InlineData(0.04)]
    [InlineData(0.05)] // 刚好在 0.05mm 边界
    public void EchoVerifier_CoordinatesWithinTolerance_ReturnsSuccess(decimal deviation)
    {
        var sent = new EchoParameters(
            5, "BOX-101", "",
            1000m, 500m, 800m, 0m,
            0m, 0m, 0m, 0m,
            0m, 0m, 0m, 0m,
            0, 0, 0, 0,
            2);

        var echoed = new EchoParameters(
            5, "BOX-101", "",
            1000m + deviation, 500m - deviation, 800m + deviation, 0m + deviation,
            0m, 0m, 0m, 0m,
            0m, 0m, 0m, 0m,
            0, 0, 0, 0,
            2);

        var result = PalletizerTaskEchoVerifier.Verify(sent, echoed);
        Assert.True(result.IsSuccess, $"在偏差 {deviation}mm 时应通过校验，但失败：{result.ErrorReason}");
    }

    [Theory]
    [InlineData(0.05001)] // 略微超出 0.05mm
    [InlineData(0.06)]    // 0.06mm 偏离
    [InlineData(0.10)]    // 0.10mm 偏离
    public void EchoVerifier_Cmd5_PickCoordinatesExceedingTolerance_StrictlyRejects(decimal deviation)
    {
        var sent = new EchoParameters(
            5, "BOX-101", "",
            1000m, 500m, 800m, 0m,
            0m, 0m, 0m, 0m,
            0m, 0m, 0m, 0m,
            0, 0, 0, 0,
            2);

        // 逐轴挑战：PickCoordX
        var echoedX = sent with { PickCoordX = sent.PickCoordX + deviation };
        var resultX = PalletizerTaskEchoVerifier.Verify(sent, echoedX);
        Assert.False(resultX.IsSuccess);
        Assert.Contains("取料X坐标偏差超过容差", resultX.ErrorReason);

        // 逐轴挑战：PickCoordY
        var echoedY = sent with { PickCoordY = sent.PickCoordY + deviation };
        var resultY = PalletizerTaskEchoVerifier.Verify(sent, echoedY);
        Assert.False(resultY.IsSuccess);
        Assert.Contains("取料Y坐标偏差超过容差", resultY.ErrorReason);

        // 逐轴挑战：PickCoordZ
        var echoedZ = sent with { PickCoordZ = sent.PickCoordZ + deviation };
        var resultZ = PalletizerTaskEchoVerifier.Verify(sent, echoedZ);
        Assert.False(resultZ.IsSuccess);
        Assert.Contains("取料Z坐标偏差超过容差", resultZ.ErrorReason);

        // 逐轴挑战：PickCoordR
        var echoedR = sent with { PickCoordR = sent.PickCoordR + deviation };
        var resultR = PalletizerTaskEchoVerifier.Verify(sent, echoedR);
        Assert.False(resultR.IsSuccess);
        Assert.Contains("取料R轴角度偏差超过容差", resultR.ErrorReason);
    }

    [Theory]
    [InlineData(0.06)]
    [InlineData(0.10)]
    public void EchoVerifier_Cmd15_PlaceCoordinatesExceedingTolerance_StrictlyRejects(decimal deviation)
    {
        var sent = new EchoParameters(
            15, "BOX-202", "PAL-01",
            0m, 0m, 0m, 0m,
            1200m, 800m, 1000m, 90m,
            1200m, 800m, 800m, 90m,
            1, 2, 4, 16,
            3);

        // 预放 PrePlace 坐标超差验证
        var echoedPreX = sent with { PrePlaceCoordX = sent.PrePlaceCoordX + deviation };
        Assert.False(PalletizerTaskEchoVerifier.Verify(sent, echoedPreX).IsSuccess);

        var echoedPreZ = sent with { PrePlaceCoordZ = sent.PrePlaceCoordZ + deviation };
        Assert.False(PalletizerTaskEchoVerifier.Verify(sent, echoedPreZ).IsSuccess);

        // 目标 Target 坐标超差验证
        var echoedTargetY = sent with { TargetCoordY = sent.TargetCoordY - deviation };
        Assert.False(PalletizerTaskEchoVerifier.Verify(sent, echoedTargetY).IsSuccess);

        var echoedTargetR = sent with { TargetCoordR = sent.TargetCoordR + deviation };
        Assert.False(PalletizerTaskEchoVerifier.Verify(sent, echoedTargetR).IsSuccess);
    }

    [Fact]
    public void EchoVerifier_BoxCodeAndPalletCodeMismatch_StrictlyRejects()
    {
        var sent = new EchoParameters(
            15, "BOX-ORIGINAL", "PAL-A101",
            0m, 0m, 0m, 0m,
            1200m, 800m, 1000m, 90m,
            1200m, 800m, 800m, 90m,
            1, 1, 2, 8,
            2);

        // 1. 箱号不匹配拦截
        var badBox = sent with { BoxCode = "BOX-TAMPERED" };
        var boxResult = PalletizerTaskEchoVerifier.Verify(sent, badBox);
        Assert.False(boxResult.IsSuccess);
        Assert.Contains("箱号不匹配", boxResult.ErrorReason);

        // 2. 垛号不匹配拦截
        var badPallet = sent with { PalletCode = "PAL-B102" };
        var palletResult = PalletizerTaskEchoVerifier.Verify(sent, badPallet);
        Assert.False(palletResult.IsSuccess);
        Assert.Contains("垛编号不匹配", palletResult.ErrorReason);

        // 3. 规范要求支持首尾空格与大小写容差
        var normalizedSame = sent with { BoxCode = " box-original ", PalletCode = " pal-a101 " };
        var passResult = PalletizerTaskEchoVerifier.Verify(sent, normalizedSame);
        Assert.True(passResult.IsSuccess);
    }

    [Fact]
    public void EchoVerifier_VerifyAll19Parameters_DoubleOverload_OperatesIdentically()
    {
        var echoed = new EchoParameters(
            15, "BOX-DOUBLE", "PAL-DOUBLE",
            0m, 0m, 0m, 0m,
            1000.04m, 800.00m, 1000.00m, 0m,
            1000.00m, 800.00m, 800.00m, 0m,
            1, 1, 1, 1,
            2);

        // 0.04mm 偏差通过
        var passResult = PalletizerTaskEchoVerifier.VerifyAll19Parameters(
            15, "BOX-DOUBLE", "PAL-DOUBLE",
            0, 0, 0, 0,
            1000.00, 800.00, 1000.00, 0,
            1000.00, 800.00, 800.00, 0,
            1, 1, 1, 1,
            2, echoed);
        Assert.True(passResult.IsSuccess);

        // 0.06mm 偏差拒绝
        var echoedDeviated = echoed with { PrePlaceCoordX = 1000.06m };
        var failResult = PalletizerTaskEchoVerifier.VerifyAll19Parameters(
            15, "BOX-DOUBLE", "PAL-DOUBLE",
            0, 0, 0, 0,
            1000.00, 800.00, 1000.00, 0,
            1000.00, 800.00, 800.00, 0,
            1, 1, 1, 1,
            2, echoedDeviated);
        Assert.False(failResult.IsSuccess);
        Assert.Contains("预放X坐标偏差超过容差", failResult.ErrorReason);
    }

    // =========================================================================
    // 挑战 4: ReplyCommandId == 25 拒绝与 15 种底层错误码映射
    // =========================================================================

    [Theory]
    [InlineData(0, "SUCCESS", "正常无故障")]
    [InlineData(100, "ROBOT_STATE_CONFLICT_PICKED", "已取料状态")]
    [InlineData(110, "ROBOT_STATE_CONFLICT_PLACED", "已放料状态")]
    [InlineData(120, "PICK_COORDINATE_INVALID", "取料位坐标错误")]
    [InlineData(130, "PRE_PLACE_COORDINATE_INVALID", "预放位坐标错误")]
    [InlineData(140, "TARGET_COORDINATE_INVALID", "目标位坐标错误")]
    [InlineData(150, "PALLET_STATION_INVALID", "目标垛位编号无效")]
    [InlineData(160, "LAYER_INDEX_OUT_OF_RANGE", "目标层号超出")]
    [InlineData(170, "BOX_INDEX_INVALID", "目标箱号超出")]
    [InlineData(180, "PALLET_STATION_OFFLINE", "换托离线")]
    [InlineData(190, "DUPLICATE_PICK_COMMAND", "重复收到取料命令")]
    [InlineData(200, "DUPLICATE_PLACE_COMMAND", "重复收到放料命令")]
    [InlineData(210, "SUCTION_CUP_COUNT_INVALID", "吸盘开启数量配置无效")]
    [InlineData(230, "SUCTION_PRESSURE_FAULT", "真空吸盘气压不足")]
    [InlineData(1000, "COMMAND_CODE_INVALID", "非法控制命令号")]
    public void PalletizerErrorCodes_MapsAll15CodesAccurately(int code, string expectedName, string expectedDescSubstr)
    {
        Assert.Equal(expectedName, PalletizerErrorCodes.GetCodeName(code));
        Assert.Contains(expectedDescSubstr, PalletizerErrorCodes.GetDescription(code));

        if (code == 0)
        {
            Assert.True(PalletizerErrorCodes.IsSuccess(code));
        }
        else
        {
            Assert.False(PalletizerErrorCodes.IsSuccess(code));
        }
    }

    [Fact]
    public async Task Worker_ZoneA_ReplyCommandId25_RejectsTask_RaisesAlarm_AndClearsRequest()
    {
        var (worker, stubIo, alarmStore, coordinator) = CreateTestHarness(
            isAreaA: true,
            replyCommandId: 25,
            errorCode: 150, // 垛位无效
            activePickTask: true);

        await worker.HandleReplyRequestAsync(stubIo, new DeviceId("PLC-01"), "Upper", "Robot1", CancellationToken.None);

        // 1. 验证报警触发
        Assert.Single(alarmStore.RaisedAlarms);
        Assert.Equal("PALLET_STATION_INVALID", alarmStore.RaisedAlarms[0].Code);

        // 2. 验证 Request 被复位为 false
        var written = stubIo.WrittenPoints.LastOrDefault(p => p.Key == PalletizerRobotProfile.TaskA.Request.Key);
        Assert.Equal(false, written.Value);

        // 3. 验证向 coordinator 提交了 Fail 信号
        Assert.Single(coordinator.Submissions);
        Assert.Contains("\"decision\":\"Fail\"", coordinator.Submissions[0].PayloadJson);
    }

    [Fact]
    public async Task Worker_ZoneB_ReplyCommandId25_RejectsTask_RaisesAlarm_AndClearsRequest()
    {
        var (worker, stubIo, alarmStore, coordinator) = CreateTestHarness(
            isAreaA: false,
            replyCommandId: 25,
            errorCode: 230, // 吸盘气压故障
            activePlaceTask: true);

        await worker.HandleReplyRequestAsync(stubIo, new DeviceId("PLC-01"), "Lower", "Robot2", CancellationToken.None);

        // 1. 验证报警触发
        Assert.Single(alarmStore.RaisedAlarms);
        Assert.Equal("SUCTION_PRESSURE_FAULT", alarmStore.RaisedAlarms[0].Code);

        // 2. 验证 TaskB.Request 被复位为 false
        var written = stubIo.WrittenPoints.LastOrDefault(p => p.Key == PalletizerRobotProfile.TaskB.Request.Key);
        Assert.Equal(false, written.Value);

        // 3. 验证向 coordinator 提交了 Fail 信号
        Assert.Single(coordinator.Submissions);
        Assert.Contains("\"decision\":\"Fail\"", coordinator.Submissions[0].PayloadJson);
    }

    // =========================================================================
    // 挑战 5: Request = false 握手复位清除闭环 (A/B 双工区全场景)
    // =========================================================================

    [Fact]
    public async Task Worker_ZoneA_PickDone_TaskStatus10_ClearsRequest()
    {
        var (worker, stubIo, _, coordinator) = CreateTestHarness(isAreaA: true, activePickTask: true);

        // PLC 汇报 TaskStatus = 10 (取料完成)
        await worker.HandleTaskStatusAsync(stubIo, new DeviceId("PLC-01"), "Upper", "Robot1", 10, CancellationToken.None);

        // 验证提交 PickDone(Ok)
        Assert.Single(coordinator.Submissions);
        Assert.Contains(InspectionSignalKinds.PickDone, coordinator.Submissions[0].PayloadJson);
        Assert.Contains("\"decision\":\"Ok\"", coordinator.Submissions[0].PayloadJson);

        // 验证 TaskA.Request 被复位为 false
        var req = stubIo.WrittenPoints.LastOrDefault(p => p.Key == PalletizerRobotProfile.TaskA.Request.Key);
        Assert.Equal(false, req.Value);
    }

    [Fact]
    public async Task Worker_ZoneB_PlaceDone_TaskStatus20_ClearsRequest()
    {
        var (worker, stubIo, _, coordinator) = CreateTestHarness(isAreaA: false, activePlaceTask: true);

        // PLC 汇报 TaskStatus = 20 (放料完成)
        await worker.HandleTaskStatusAsync(stubIo, new DeviceId("PLC-01"), "Lower", "Robot2", 20, CancellationToken.None);

        // 验证提交 PlaceDone(Ok)
        Assert.Single(coordinator.Submissions);
        Assert.Contains(InspectionSignalKinds.PlaceDone, coordinator.Submissions[0].PayloadJson);
        Assert.Contains("\"decision\":\"Ok\"", coordinator.Submissions[0].PayloadJson);

        // 验证 TaskB.Request 被复位为 false
        var req = stubIo.WrittenPoints.LastOrDefault(p => p.Key == PalletizerRobotProfile.TaskB.Request.Key);
        Assert.Equal(false, req.Value);
    }

    [Fact]
    public async Task Worker_ZoneA_PickFailed_TaskStatus30_ClearsRequest()
    {
        var (worker, stubIo, _, coordinator) = CreateTestHarness(isAreaA: true, activePickTask: true, errorCode: 230);

        // PLC 汇报 TaskStatus = 30 (取料失败)
        await worker.HandleTaskStatusAsync(stubIo, new DeviceId("PLC-01"), "Upper", "Robot1", 30, CancellationToken.None);

        // 验证提交 PickDone(Fail)
        Assert.Single(coordinator.Submissions);
        Assert.Contains(InspectionSignalKinds.PickDone, coordinator.Submissions[0].PayloadJson);
        Assert.Contains("\"decision\":\"Fail\"", coordinator.Submissions[0].PayloadJson);

        // 验证 TaskA.Request 被复位为 false
        var req = stubIo.WrittenPoints.LastOrDefault(p => p.Key == PalletizerRobotProfile.TaskA.Request.Key);
        Assert.Equal(false, req.Value);
    }

    [Fact]
    public async Task Worker_ZoneB_EchoMismatch_ClearsRequestAndRaisesAlarm()
    {
        var (worker, stubIo, alarmStore, coordinator) = CreateTestHarness(
            isAreaA: false,
            replyCommandId: 15,
            errorCode: 0,
            activePlaceTask: true);

        // 模拟回显篡改：预放 Z 轴偏移 0.1mm (超出 0.05mm 容差)
        stubIo.SetPointValue(PalletizerRobotProfile.TaskB.EchoPrePlaceCoordZ, 1000.10);

        await worker.HandleReplyRequestAsync(stubIo, new DeviceId("PLC-01"), "Lower", "Robot2", CancellationToken.None);

        // 1. 验证报警生成
        Assert.Single(alarmStore.RaisedAlarms);
        Assert.Equal("ECHO_MISMATCH", alarmStore.RaisedAlarms[0].Code);

        // 2. 验证 TaskB.Request 被复位为 false
        var req = stubIo.WrittenPoints.LastOrDefault(p => p.Key == PalletizerRobotProfile.TaskB.Request.Key);
        Assert.Equal(false, req.Value);

        // 3. 验证向 coordinator 提交了 Fail 信号
        Assert.Single(coordinator.Submissions);
        Assert.Contains("\"decision\":\"Fail\"", coordinator.Submissions[0].PayloadJson);
    }

    [Fact]
    public async Task Worker_ZoneA_PlaceDone_TaskStatus20_ClearsRequest()
    {
        var (worker, stubIo, _, coordinator) = CreateTestHarness(isAreaA: true, activePlaceTask: true);

        await worker.HandleTaskStatusAsync(stubIo, new DeviceId("PLC-01"), "Upper", "Robot1", 20, CancellationToken.None);

        Assert.Single(coordinator.Submissions);
        Assert.Contains(InspectionSignalKinds.PlaceDone, coordinator.Submissions[0].PayloadJson);
        Assert.Contains("\"decision\":\"Ok\"", coordinator.Submissions[0].PayloadJson);

        var req = stubIo.WrittenPoints.LastOrDefault(p => p.Key == PalletizerRobotProfile.TaskA.Request.Key);
        Assert.Equal(false, req.Value);
    }

    [Fact]
    public async Task Worker_ZoneB_PickDone_TaskStatus10_ClearsRequest()
    {
        var (worker, stubIo, _, coordinator) = CreateTestHarness(isAreaA: false, activePickTask: true);

        await worker.HandleTaskStatusAsync(stubIo, new DeviceId("PLC-01"), "Lower", "Robot2", 10, CancellationToken.None);

        Assert.Single(coordinator.Submissions);
        Assert.Contains(InspectionSignalKinds.PickDone, coordinator.Submissions[0].PayloadJson);
        Assert.Contains("\"decision\":\"Ok\"", coordinator.Submissions[0].PayloadJson);

        var req = stubIo.WrittenPoints.LastOrDefault(p => p.Key == PalletizerRobotProfile.TaskB.Request.Key);
        Assert.Equal(false, req.Value);
    }

    [Fact]
    public async Task Worker_ZoneB_PickFailed_TaskStatus30_ClearsRequest()
    {
        var (worker, stubIo, _, coordinator) = CreateTestHarness(isAreaA: false, activePickTask: true, errorCode: 120);

        await worker.HandleTaskStatusAsync(stubIo, new DeviceId("PLC-01"), "Lower", "Robot2", 30, CancellationToken.None);

        Assert.Single(coordinator.Submissions);
        Assert.Contains(InspectionSignalKinds.PickDone, coordinator.Submissions[0].PayloadJson);
        Assert.Contains("\"decision\":\"Fail\"", coordinator.Submissions[0].PayloadJson);

        var req = stubIo.WrittenPoints.LastOrDefault(p => p.Key == PalletizerRobotProfile.TaskB.Request.Key);
        Assert.Equal(false, req.Value);
    }

    [Fact]
    public async Task Worker_ZoneA_EchoMismatch_ClearsRequestAndRaisesAlarm()
    {
        var (worker, stubIo, alarmStore, coordinator) = CreateTestHarness(
            isAreaA: true,
            replyCommandId: 5,
            errorCode: 0,
            activePickTask: true);

        // 模拟回显篡改：取料 X 轴偏移 0.06mm (超出 0.05mm 容差)
        stubIo.SetPointValue(PalletizerRobotProfile.TaskA.EchoPickCoordX, 1200.06);

        await worker.HandleReplyRequestAsync(stubIo, new DeviceId("PLC-01"), "Upper", "Robot1", CancellationToken.None);

        Assert.Single(alarmStore.RaisedAlarms);
        Assert.Equal("ECHO_MISMATCH", alarmStore.RaisedAlarms[0].Code);

        var req = stubIo.WrittenPoints.LastOrDefault(p => p.Key == PalletizerRobotProfile.TaskA.Request.Key);
        Assert.Equal(false, req.Value);

        Assert.Single(coordinator.Submissions);
        Assert.Contains("\"decision\":\"Fail\"", coordinator.Submissions[0].PayloadJson);
    }

    [Fact]
    public async Task Worker_HandleTaskStatus_WhenNoActiveTask_DoesNotSubmitOrResetRequest()
    {
        var (worker, stubIo, _, coordinator) = CreateTestHarness(isAreaA: true);

        await worker.HandleTaskStatusAsync(stubIo, new DeviceId("PLC-01"), "Upper", "Robot1", 10, CancellationToken.None);
        await worker.HandleTaskStatusAsync(stubIo, new DeviceId("PLC-01"), "Upper", "Robot1", 20, CancellationToken.None);
        await worker.HandleTaskStatusAsync(stubIo, new DeviceId("PLC-01"), "Upper", "Robot1", 30, CancellationToken.None);

        Assert.Empty(coordinator.Submissions);
        Assert.Empty(stubIo.WrittenPoints);
    }

    // =========================================================================
    // 测试辅助工厂与 Test Harness
    // =========================================================================

    private static (PalletizerOrchestrationWorker Worker, ChallengerMockDeviceIo DeviceIo, ChallengerMockAlarmStore AlarmStore, ChallengerMockCoordinator Coordinator)
        CreateTestHarness(
            bool isAreaA,
            int replyCommandId = 5,
            int errorCode = 0,
            bool activePickTask = false,
            bool activePlaceTask = false)
    {
        var stubIo = new ChallengerMockDeviceIo();
        var mockRepo = new ChallengerMockInspectionRepo();
        var coordinator = new ChallengerMockCoordinator();
        var alarmStore = new ChallengerMockAlarmStore();

        var repCmdPoint = isAreaA ? PalletizerRobotProfile.TaskA.ReplyCommandId : PalletizerRobotProfile.TaskB.ReplyCommandId;
        var errCodePoint = isAreaA ? PalletizerRobotProfile.TaskA.ErrorCode : PalletizerRobotProfile.TaskB.ErrorCode;

        stubIo.SetPointValue(repCmdPoint, replyCommandId);
        stubIo.SetPointValue(errCodePoint, errorCode);

        var robotId = isAreaA ? "Robot1" : "Robot2";

        if (activePickTask)
        {
            var pickTask = PickTask.Create(
                Guid.NewGuid(), "BOX-101", isAreaA ? PalletRoute.Upper : PalletRoute.Lower, robotId, 1,
                new SpatialPoint4D(1200.00m, 300.00m, 850.00m, 0.00m),
                2, TestTimestamp);
            pickTask.MarkSubmitted(1, TestTimestamp);
            mockRepo.ActivePickTasks[robotId] = pickTask;

            if (isAreaA)
            {
                stubIo.SetPointValue(PalletizerRobotProfile.TaskA.EchoPickCoordX, 1200.00);
                stubIo.SetPointValue(PalletizerRobotProfile.TaskA.EchoPickCoordY, 300.00);
                stubIo.SetPointValue(PalletizerRobotProfile.TaskA.EchoPickCoordZ, 850.00);
                stubIo.SetPointValue(PalletizerRobotProfile.TaskA.EchoPickCoordR, 0.00);
                stubIo.SetPointValue(PalletizerRobotProfile.TaskA.EchoBoxCode, "BOX-101");
                stubIo.SetPointValue(PalletizerRobotProfile.TaskA.EchoSuctionCups, 2);
            }
            else
            {
                stubIo.SetPointValue(PalletizerRobotProfile.TaskB.EchoPickCoordX, 1200.00);
                stubIo.SetPointValue(PalletizerRobotProfile.TaskB.EchoPickCoordY, 300.00);
                stubIo.SetPointValue(PalletizerRobotProfile.TaskB.EchoPickCoordZ, 850.00);
                stubIo.SetPointValue(PalletizerRobotProfile.TaskB.EchoPickCoordR, 0.00);
                stubIo.SetPointValue(PalletizerRobotProfile.TaskB.EchoBoxCode, "BOX-101");
                stubIo.SetPointValue(PalletizerRobotProfile.TaskB.EchoSuctionCups, 2);
            }
        }

        if (activePlaceTask)
        {
            var layerNum = isAreaA ? 2 : 1;
            var position = new PalletPositionSnapshot(1, layerNum, Guid.NewGuid(), 1, 1500m, 800m, 800m, BoxRotation.Deg90, "Front");
            var placeTask = PlaceTask.Create(
                Guid.NewGuid(), "BOX-202", isAreaA ? PalletRoute.Upper : PalletRoute.Lower, robotId, "PAL-01",
                isAreaA ? PalletRouteDomain.Upper : PalletRouteDomain.Lower, position,
                new SpatialPoint4D(1500m, 800m, 1000m, 90m),
                new SpatialPoint4D(1500m, 800m, 800m, 90m),
                suctionCups: 3,
                now: TestTimestamp,
                palletCode: "PAL-01",
                totalLayers: 2,
                totalBoxes: 8);
            placeTask.MarkSubmitted(1, TestTimestamp);
            mockRepo.ActivePlaceTasks[robotId] = placeTask;

            if (isAreaA)
            {
                stubIo.SetPointValue(PalletizerRobotProfile.TaskA.EchoPrePlaceCoordX, 1500.00);
                stubIo.SetPointValue(PalletizerRobotProfile.TaskA.EchoPrePlaceCoordY, 800.00);
                stubIo.SetPointValue(PalletizerRobotProfile.TaskA.EchoPrePlaceCoordZ, 1000.00);
                stubIo.SetPointValue(PalletizerRobotProfile.TaskA.EchoPrePlaceCoordR, 90.00);
                stubIo.SetPointValue(PalletizerRobotProfile.TaskA.EchoTargetCoordX, 1500.00);
                stubIo.SetPointValue(PalletizerRobotProfile.TaskA.EchoTargetCoordY, 800.00);
                stubIo.SetPointValue(PalletizerRobotProfile.TaskA.EchoTargetCoordZ, 800.00);
                stubIo.SetPointValue(PalletizerRobotProfile.TaskA.EchoTargetCoordR, 90.00);
                stubIo.SetPointValue(PalletizerRobotProfile.TaskA.EchoBoxCode, "BOX-202");
                stubIo.SetPointValue(PalletizerRobotProfile.TaskA.EchoPalletCode, "PAL-01");
                stubIo.SetPointValue(PalletizerRobotProfile.TaskA.EchoTargetLayer, 1);
                stubIo.SetPointValue(PalletizerRobotProfile.TaskA.EchoTargetBox, 2);
                stubIo.SetPointValue(PalletizerRobotProfile.TaskA.EchoTotalLayers, 1);
                stubIo.SetPointValue(PalletizerRobotProfile.TaskA.EchoTotalBoxes, 1);
                stubIo.SetPointValue(PalletizerRobotProfile.TaskA.EchoSuctionCups, 3);
            }
            else
            {
                stubIo.SetPointValue(PalletizerRobotProfile.TaskB.EchoPrePlaceCoordX, 1500.00);
                stubIo.SetPointValue(PalletizerRobotProfile.TaskB.EchoPrePlaceCoordY, 800.00);
                stubIo.SetPointValue(PalletizerRobotProfile.TaskB.EchoPrePlaceCoordZ, 1000.00);
                stubIo.SetPointValue(PalletizerRobotProfile.TaskB.EchoPrePlaceCoordR, 90.00);
                stubIo.SetPointValue(PalletizerRobotProfile.TaskB.EchoTargetCoordX, 1500.00);
                stubIo.SetPointValue(PalletizerRobotProfile.TaskB.EchoTargetCoordY, 800.00);
                stubIo.SetPointValue(PalletizerRobotProfile.TaskB.EchoTargetCoordZ, 800.00);
                stubIo.SetPointValue(PalletizerRobotProfile.TaskB.EchoTargetCoordR, 90.00);
                stubIo.SetPointValue(PalletizerRobotProfile.TaskB.EchoBoxCode, "BOX-202");
                stubIo.SetPointValue(PalletizerRobotProfile.TaskB.EchoPalletCode, "PAL-01");
                stubIo.SetPointValue(PalletizerRobotProfile.TaskB.EchoTargetLayer, 1);
                stubIo.SetPointValue(PalletizerRobotProfile.TaskB.EchoTargetBox, 2);
                stubIo.SetPointValue(PalletizerRobotProfile.TaskB.EchoTotalLayers, 1);
                stubIo.SetPointValue(PalletizerRobotProfile.TaskB.EchoTotalBoxes, 1);
                stubIo.SetPointValue(PalletizerRobotProfile.TaskB.EchoSuctionCups, 3);
            }
        }

        var services = new ServiceCollection();
        services.AddSingleton<IDeviceIo>(stubIo);
        services.AddSingleton<IInspectionRepository>(mockRepo);
        services.AddSingleton<IAlarmStore>(alarmStore);
        var provider = services.BuildServiceProvider();

        var options = Options.Create(new InspectionRuntimeOptions { PlcDeviceId = "PLC-01", OrchestrationEnabled = true });
        var worker = new PalletizerOrchestrationWorker(provider, coordinator, options, NullLogger<PalletizerOrchestrationWorker>.Instance);

        return (worker, stubIo, alarmStore, coordinator);
    }

    private sealed class ChallengerMockCoordinator : IProductionCoordinator
    {
        public List<CommandSubmission> Submissions { get; } = [];

        public ValueTask<CommandReceipt> SubmitAsync(CommandSubmission submission, CancellationToken cancellationToken)
        {
            Submissions.Add(submission);
            return ValueTask.FromResult(new CommandReceipt(
                submission.CommandId,
                submission.CorrelationId ?? "",
                ProductionCommandStatus.Accepted,
                DateTimeOffset.UtcNow,
                1,
                false));
        }

        public ValueTask<ProductionCommand?> FindAsync(Guid commandId, CancellationToken cancellationToken) =>
            ValueTask.FromResult<ProductionCommand?>(null);

        public ValueTask<CommandExecutionResult> ExecuteCommandAsync(Guid commandId, CancellationToken cancellationToken) =>
            ValueTask.FromResult(CommandExecutionResult.Completed());

        public ValueTask RecordOutcomeAsync(Guid commandId, CommandExecutionResult result, CancellationToken cancellationToken) =>
            ValueTask.CompletedTask;

        public ValueTask RecordSideEffectResultAsync(SideEffectDispatchResult result, CancellationToken cancellationToken) =>
            ValueTask.CompletedTask;
    }

    private sealed class ChallengerMockAlarmStore : IAlarmStore
    {
        public List<AlarmRecord> RaisedAlarms { get; } = [];

        public ValueTask RaiseAsync(AlarmRecord alarm, RuntimeEventCursor cursor, CancellationToken cancellationToken)
        {
            RaisedAlarms.Add(alarm);
            return ValueTask.CompletedTask;
        }

        public ValueTask<AlarmRecord?> FindAsync(string alarmId, CancellationToken cancellationToken) =>
            ValueTask.FromResult(RaisedAlarms.FirstOrDefault(a => a.AlarmId == alarmId));

        public ValueTask<IReadOnlyList<AlarmRecord>> ListActiveAsync(int limit, CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlyList<AlarmRecord>>(RaisedAlarms);

        public ValueTask UpdateAsync(AlarmRecord alarm, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken) =>
            ValueTask.CompletedTask;
    }

    private sealed class ChallengerMockDeviceIo : IDeviceIo
    {
        private readonly Dictionary<DevicePointKey, object?> _points = new();
        public List<(DevicePointKey Key, object? Value)> WrittenPoints { get; } = [];

        public void SetPointValue<T>(DevicePoint<T> point, T value)
        {
            _points[point.Key] = value;
        }

        public ValueTask<DeviceValue<T>> ReadAsync<T>(DeviceId device, DevicePoint<T> point, DeviceIoOptions options, CancellationToken cancellationToken = default)
        {
            if (_points.TryGetValue(point.Key, out var val))
            {
                var converted = (T)Convert.ChangeType(val!, typeof(T), System.Globalization.CultureInfo.InvariantCulture);
                return ValueTask.FromResult(new DeviceValue<T>(
                    converted,
                    DeviceQuality.Good,
                    DeviceFreshness.Fresh,
                    null,
                    DateTimeOffset.UtcNow,
                    1,
                    1,
                    null));
            }
            return ValueTask.FromResult(new DeviceValue<T>(
                default!,
                DeviceQuality.Bad,
                DeviceFreshness.Stale,
                null,
                DateTimeOffset.UtcNow,
                1,
                1,
                null));
        }

        public ValueTask<DeviceWriteResult> WriteAsync<T>(DeviceId device, DevicePoint<T> point, T value, DeviceIoContext context, CancellationToken cancellationToken = default)
        {
            _points[point.Key] = value;
            WrittenPoints.Add((point.Key, value));
            return ValueTask.FromResult(new DeviceWriteResult(DeviceTransportStatus.ProtocolSucceeded, "Good", DateTimeOffset.UtcNow));
        }

        public ValueTask<DeviceWriteResult> WriteAsync<T>(DeviceId device, DevicePoint<T> point, T value, DeviceIoContext context, DeviceIoOptions options, CancellationToken cancellationToken = default) =>
            WriteAsync(device, point, value, context, cancellationToken);

        public DeviceValue<T> Read<T>(DeviceId device, DevicePoint<T> point, DeviceIoOptions? options = null, CancellationToken cancellationToken = default) =>
            throw new NotImplementedException();

        public ValueTask<DeviceValue<T>> ReadAsync<T>(DeviceId device, DevicePoint<T> point, CancellationToken cancellationToken = default) =>
            ReadAsync(device, point, new DeviceIoOptions(), cancellationToken);

        public DeviceWriteResult Write<T>(DeviceId device, DevicePoint<T> point, T value, DeviceIoContext context, DeviceIoOptions? options = null, CancellationToken cancellationToken = default) =>
            throw new NotImplementedException();

        public IDisposable Observe(DeviceId device, IReadOnlyCollection<DevicePointKey> points, Action<DeviceChange> callback, DeviceIoOptions? options = null, CancellationToken cancellationToken = default) =>
            throw new NotImplementedException();

        public IAsyncEnumerable<DeviceChange> ObserveAsync(DeviceId device, IReadOnlyCollection<DevicePointKey> points, CancellationToken cancellationToken = default) =>
            throw new NotImplementedException();

        public IAsyncEnumerable<DeviceChange> ObserveAsync(DeviceId device, IReadOnlyCollection<DevicePointKey> points, DeviceIoOptions options, CancellationToken cancellationToken = default) =>
            throw new NotImplementedException();

        public DeviceInvokeResult<TResponse> Invoke<TRequest, TResponse>(DeviceId device, DeviceOperation<TRequest, TResponse> operation, TRequest request, DeviceIoContext context, DeviceIoOptions? options = null, CancellationToken cancellationToken = default) =>
            throw new NotImplementedException();

        public ValueTask<DeviceInvokeResult<TResponse>> InvokeAsync<TRequest, TResponse>(DeviceId device, DeviceOperation<TRequest, TResponse> operation, TRequest request, DeviceIoContext context, CancellationToken cancellationToken = default) =>
            throw new NotImplementedException();

        public ValueTask<DeviceInvokeResult<TResponse>> InvokeAsync<TRequest, TResponse>(DeviceId device, DeviceOperation<TRequest, TResponse> operation, TRequest request, DeviceIoContext context, DeviceIoOptions options, CancellationToken cancellationToken = default) =>
            throw new NotImplementedException();
    }

    private sealed class ChallengerMockInspectionRepo : IInspectionRepository
    {
        private int _dummy;

        public Dictionary<string, PickTask> ActivePickTasks { get; } = new();
        public Dictionary<string, PlaceTask> ActivePlaceTasks { get; } = new();

        public ValueTask<PickTask?> FindActivePickTaskForRobotAsync(string robotId, CancellationToken cancellationToken)
        {
            ActivePickTasks.TryGetValue(robotId, out var task);
            return ValueTask.FromResult(task);
        }

        public ValueTask<PlaceTask?> FindActivePlaceTaskForRobotAsync(string robotId, CancellationToken cancellationToken)
        {
            ActivePlaceTasks.TryGetValue(robotId, out var task);
            return ValueTask.FromResult(task);
        }

        public ValueTask<InspectionRejectionCommit> TryCommitQrRejectionAsync(InspectionEvent inspectionEvent, RuntimeEventCursor cursor, CancellationToken cancellationToken) { _dummy++; return ValueTask.FromResult(new InspectionRejectionCommit(true, 1L)); }
        public ValueTask<BarcodeLabel?> FindBarcodeLabelAsync(string barcode, CancellationToken cancellationToken) { _dummy++; return ValueTask.FromResult<BarcodeLabel?>(null); }
        public ValueTask<long> CommitBarcodeLabelIdentityAsync(BarcodeLabel flow, long? expectedExistingVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken) { _dummy++; return ValueTask.FromResult(1L); }
        public ValueTask<bool> TryCommitScaleRequestAsync(BarcodeLabel flow, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken) { _dummy++; return ValueTask.FromResult(true); }
        public ValueTask<InspectionRejectionCommit> TryCommitScaleRejectionAsync(InspectionEvent inspectionEvent, RuntimeEventCursor cursor, CancellationToken cancellationToken) { _dummy++; return ValueTask.FromResult(new InspectionRejectionCommit(true, 1L)); }
        public ValueTask<long> CommitWeightResultAsync(BarcodeLabel flow, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken) { _dummy++; return ValueTask.FromResult(1L); }
        public ValueTask<bool> TryCommitCompletionEvidenceAsync(BarcodeLabel? flow, long? expectedVersion, InspectionEvent? inspectionEvent, RuntimeEventCursor cursor, CancellationToken cancellationToken) { _dummy++; return ValueTask.FromResult(true); }
        public ValueTask<bool> TryCommitRoutingRequestAsync(BarcodeLabel flow, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken) { _dummy++; return ValueTask.FromResult(true); }
        public ValueTask<long> CommitRouteDecisionAsync(BarcodeLabel flow, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken, PalletCycleStart? cycleStart = null) { _dummy++; return ValueTask.FromResult(1L); }
        public ValueTask<bool> TryCommitRoutingCompletionAsync(BarcodeLabel? flow, long? expectedVersion, InspectionEvent? inspectionEvent, RuntimeEventCursor cursor, CancellationToken cancellationToken) { _dummy++; return ValueTask.FromResult(true); }
        public ValueTask<InspectionRejectionCommit> TryCommitRoutingRejectionAsync(InspectionEvent inspectionEvent, RuntimeEventCursor cursor, CancellationToken cancellationToken) { _dummy++; return ValueTask.FromResult(new InspectionRejectionCommit(true, 1L)); }
        public ValueTask<BarcodeLabel?> FindFirstBarcodeLabelInStageAsync(LinePassStage stage, CancellationToken cancellationToken) { _dummy++; return ValueTask.FromResult<BarcodeLabel?>(null); }
        public ValueTask<BarcodeLabelPage> ReadBarcodeLabelsAsync(BarcodeLabelQuery query, CancellationToken cancellationToken) { _dummy++; return ValueTask.FromResult(new BarcodeLabelPage([], 1, 10, 0, 0, 0, 0)); }
        public ValueTask<IReadOnlyList<BarcodeLabel>> ReadInFlightBarcodeLabelsAsync(CancellationToken cancellationToken) { _dummy++; return ValueTask.FromResult<IReadOnlyList<BarcodeLabel>>([]); }
        public ValueTask<bool> HasUnfinishedTaskForRobotAsync(string robotId, CancellationToken cancellationToken) { _dummy++; return ValueTask.FromResult(false); }
        public ValueTask<long> TryCommitPickRequestAsync(PickTask task, BarcodeLabel flow, long expectedFlowVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken) { _dummy++; return ValueTask.FromResult(1L); }
        public ValueTask<PickTask?> FindPickTaskAsync(Guid taskId, CancellationToken cancellationToken) { _dummy++; return ValueTask.FromResult<PickTask?>(null); }
        public ValueTask<IReadOnlyList<PickTask>> ReadPickTasksByBarcodeAsync(string barcode, CancellationToken cancellationToken) { _dummy++; return ValueTask.FromResult<IReadOnlyList<PickTask>>([]); }
        public ValueTask<IReadOnlyList<PlaceTask>> ReadPlaceTasksByBarcodeAsync(string barcode, CancellationToken cancellationToken) { _dummy++; return ValueTask.FromResult<IReadOnlyList<PlaceTask>>([]); }
        public ValueTask UpdatePickTaskAsync(PickTask task, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken) { _dummy++; return ValueTask.CompletedTask; }
        public ValueTask<BarcodeLabel> UpdateBarcodeLabelSimpleAsync(BarcodeLabel flow, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken) { _dummy++; return ValueTask.FromResult(flow); }
        public ValueTask<long> TryCommitPlaceTaskAsync(PlaceTask task, BarcodeLabel flow, long expectedFlowVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken, PalletCycleStart? cycleStart = null) { _dummy++; return ValueTask.FromResult(1L); }
        public ValueTask<PlaceTask?> FindPlaceTaskAsync(Guid taskId, CancellationToken cancellationToken) { _dummy++; return ValueTask.FromResult<PlaceTask?>(null); }
        public ValueTask UpdatePlaceTaskAsync(PlaceTask task, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken) { _dummy++; return ValueTask.CompletedTask; }
        public ValueTask<bool> TryCommitPlaceDoneAsync(PlaceTask task, long expectedTaskVersion, PalletStation station, long expectedStationVersion, BarcodeLabel flow, long expectedFlowVersion, RuntimeEventCursor cursor, RuntimeEventCursor stationCursor, CancellationToken cancellationToken) { _dummy++; return ValueTask.FromResult(true); }
        public ValueTask<bool> TryCommitPickFailureAsync(PickTask task, long expectedTaskVersion, BarcodeLabel flow, long expectedFlowVersion, string failureReason, RuntimeEventCursor cursor, CancellationToken cancellationToken) { _dummy++; return ValueTask.FromResult(true); }
        public ValueTask<bool> TryCommitPlaceFailureAsync(PlaceTask task, long expectedTaskVersion, BarcodeLabel flow, long expectedFlowVersion, string failureReason, RuntimeEventCursor cursor, CancellationToken cancellationToken) { _dummy++; return ValueTask.FromResult(true); }
        public ValueTask<bool> MarkRobotTaskUnknownAsync(Guid taskId, bool isPickTask, string reason, RuntimeEventCursor cursor, CancellationToken cancellationToken) { _dummy++; return ValueTask.FromResult(true); }
        public ValueTask<long> ReadMaxSeqAsync(string cursorKey, CancellationToken cancellationToken) { _dummy++; return ValueTask.FromResult(0L); }
    }
}
