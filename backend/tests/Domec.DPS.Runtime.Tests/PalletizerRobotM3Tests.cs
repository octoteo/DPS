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
using StationHandlers = Domec.DPS.Runtime.Devices.StationHandlers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Domec.DPS.Runtime.Tests;

public sealed class PalletizerRobotM3Tests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 19, 12, 0, 0, TimeSpan.Zero);

    // =========================================================================
    // 1. 19 项 Echo 参数镜像校验测试 (PalletizerTaskEchoVerifier)
    // =========================================================================

    [Theory]
    [InlineData(false, SideEffectOutcome.Succeeded)]
    [InlineData(true, SideEffectOutcome.DispatchedButUnknown)]
    [InlineData(null, SideEffectOutcome.DispatchedButUnknown)]
    public async Task PickDoneWritebackRequiresFreshRobotReplyLow(bool? reply, SideEffectOutcome expected)
    {
        var io = new MockDeviceIo();
        if (reply.HasValue)
        {
            io.SetPointValue(PalletizerRobotProfile.TaskB.ReplyRequest, reply.Value);
        }
        io.SetPointValue(ConveyorProfile.Station3032.PickRequest, true);
        io.SetPointValue(ConveyorProfile.Station3032.Barcode, "BOX-ADMISSION");
        var handler = new StationHandlers.StationPickDoneWritebackHandler(
            Options.Create(new InspectionRuntimeOptions { Robot2DeviceId = "B-ROBOT" }),
            Options.Create(new InspectionHardwareOptions { Handshake = new() { AutoClearTimeoutMs = 1 } }),
            inspection: new MockInspectionRepo());
        var dispatch = CreateAdmissionDispatch() with { OperationKey = handler.OperationKey };
        var outcome = await handler.HandleAsync(new DeviceId(dispatch.DeviceId), dispatch,
            new DeviceIoContext(dispatch.CommandId), new DispatchEvidence(), io, CancellationToken.None);
        Assert.Equal(expected, outcome.Outcome);
        Assert.Equal(ConveyorProfile.Station3032.PickDone.Key, io.WrittenPoints[^2].Key);
        Assert.Equal((PalletizerRobotProfile.TaskB.Request.Key, (object?)false), io.WrittenPoints[^1]);
        Assert.Equal("B-ROBOT", io.LastWriteDevice);
    }

    [Fact]
    public async Task PickChannelAdmission_MissingArea_IsRejectedBeforeAnyDeviceWrite()
    {
        var io = new MockDeviceIo();
        var handler = new StationHandlers.StationPickChannelAdmissionHandler(
            Options.Create(new InspectionRuntimeOptions { Robot2DeviceId = "B-ROBOT" }),
            Options.Create(new InspectionHardwareOptions { Handshake = new() { AutoClearTimeoutMs = 1 } }));
        var payload = JsonSerializer.Serialize(new
        {
            barcode = "BOX-A",
            area = "",
            cycleId = Guid.NewGuid(),
            pickTaskId = Guid.NewGuid(),
            placeTaskId = Guid.NewGuid(),
            writebackPending = false,
        });
        var dispatch = new DeviceSideEffectDispatch(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
            "CONVEYOR-01", handler.OperationKey, payload, "cycle", 1, "epoch", Now);

        var result = await handler.HandleAsync(new DeviceId(dispatch.DeviceId), dispatch,
            new DeviceIoContext(dispatch.CommandId), new DispatchEvidence(), io, CancellationToken.None);

        // 缺失执行区属于确定性预派发拒绝：不写任何点位，命令按失败终态处理。
        Assert.Equal(SideEffectOutcome.NotDispatched, result.Outcome);
        Assert.Equal("ConfigurationError", result.ProtocolCode);
        Assert.Empty(io.WrittenPoints);
    }

    [Theory]
    [InlineData(true, false, false)]   // 回复仍保持高电平
    [InlineData(false, true, false)]   // 回复低电平但已失鲜
    [InlineData(false, false, true)]   // 回复质量异常
    public async Task PickChannelAdmission_RequiresFreshGoodReplyLow(
        bool replyHigh, bool replyStale, bool replyBadQuality)
    {
        var io = new MockDeviceIo();
        io.SetPointValue(ConveyorProfile.Station3032.PickRequest, false);
        io.SetPointValue(PalletizerRobotProfile.TaskB.ReplyRequest, replyHigh);
        if (replyStale)
        {
            io.StalePoints.Add(PalletizerRobotProfile.TaskB.ReplyRequest.Key);
        }
        if (replyBadQuality)
        {
            io.BadPoints.Add(PalletizerRobotProfile.TaskB.ReplyRequest.Key);
        }
        var handler = CreateAdmissionHandler();
        var dispatch = CreateAdmissionDispatch(area: "Lower", writebackPending: false);

        var result = await handler.HandleAsync(new DeviceId(dispatch.DeviceId), dispatch,
            new DeviceIoContext(dispatch.CommandId), new DispatchEvidence(), io, CancellationToken.None);

        // 任一条件不成立：保留持箱事实、返回未知，绝不放行命令 15；也不得补写输送线 PickDone。
        Assert.Equal(SideEffectOutcome.DispatchedButUnknown, result.Outcome);
        Assert.Contains("机械手通道复位尚未确认", result.Detail);
        Assert.DoesNotContain(io.WrittenPoints, point => point.Key == ConveyorProfile.Station3032.PickDone.Key);
        Assert.Equal((PalletizerRobotProfile.TaskB.Request.Key, (object?)false), io.WrittenPoints[^1]);
    }

    [Fact]
    public async Task PickChannelAdmission_WhenConveyorRequestHigh_CompletesPickDoneBeforeRelease()
    {
        var io = new MockDeviceIo();
        io.SetPointValue(ConveyorProfile.Station3032.PickRequest, true);
        io.SetPointValue(ConveyorProfile.Station3032.Barcode, "BOX-ADMISSION");
        io.SetPointValue(PalletizerRobotProfile.TaskB.ReplyRequest, false);
        var handler = CreateAdmissionHandler();
        var dispatch = CreateAdmissionDispatch(area: "Lower", writebackPending: false);

        var result = await handler.HandleAsync(new DeviceId(dispatch.DeviceId), dispatch,
            new DeviceIoContext(dispatch.CommandId), new DispatchEvidence(), io, CancellationToken.None);

        Assert.Equal(SideEffectOutcome.Succeeded, result.Outcome);
        // 数据在前、提交标志最后：品质 → PickDone → 撤销机械手请求。
        Assert.Equal(ConveyorProfile.Station3032.WriteQualityFlag.Key, io.WrittenPoints[^3].Key);
        Assert.Equal(ConveyorProfile.Station3032.PickDone.Key, io.WrittenPoints[^2].Key);
        Assert.Equal((PalletizerRobotProfile.TaskB.Request.Key, (object?)false), io.WrittenPoints[^1]);
        Assert.Equal("B-ROBOT", io.LastWriteDevice);
    }

    [Fact]
    public async Task PickChannelAdmission_WithPendingWriteback_WritesQualityAndPickDoneThenReleasesRobot()
    {
        var io = new MockDeviceIo();
        io.SetPointValue(ConveyorProfile.Station3032.PickRequest, true);
        io.SetPointValue(ConveyorProfile.Station3032.Barcode, "BOX-ADMISSION");
        io.SetPointValue(PalletizerRobotProfile.TaskB.ReplyRequest, false);
        var handler = CreateAdmissionHandler();
        var dispatch = CreateAdmissionDispatch(
            area: "Lower", writebackPending: true, cycleStatus: "PickDispatched");

        var result = await handler.HandleAsync(new DeviceId(dispatch.DeviceId), dispatch,
            new DeviceIoContext(dispatch.CommandId), new DispatchEvidence(), io, CancellationToken.None);

        Assert.Equal(SideEffectOutcome.Succeeded, result.Outcome);
        Assert.Equal(ConveyorProfile.Station3032.WriteQualityFlag.Key, io.WrittenPoints[^3].Key);
        Assert.Equal(ConveyorProfile.Station3032.PickDone.Key, io.WrittenPoints[^2].Key);
        Assert.Equal((PalletizerRobotProfile.TaskB.Request.Key, (object?)false), io.WrittenPoints[^1]);
    }

    /// <summary>
    /// P0-01 回归：原纸箱 A 的到位周期已关闭，输送线当前高电平请求属于下一箱 B。
    /// 人工恢复 A 时绝不能再为 B 补写 PickDone，否则 B 尚未取料就会被误放行。
    /// </summary>
    [Fact]
    public async Task PickChannelAdmission_ClosedCycle_NeverWritesPickDoneForNextBoxRequest()
    {
        var io = new MockDeviceIo();
        io.SetPointValue(ConveyorProfile.Station3032.PickRequest, true);
        io.SetPointValue(ConveyorProfile.Station3032.Barcode, "BOX-ADMISSION");
        io.SetPointValue(PalletizerRobotProfile.TaskB.ReplyRequest, false);
        var handler = CreateAdmissionHandler();
        var dispatch = CreateAdmissionDispatch(
            area: "Lower",
            writebackPending: false,
            cycleStatus: "Closed",
            currentOpenCycleId: Guid.NewGuid(),
            currentOpenBarcode: "BOX-NEXT");

        var result = await handler.HandleAsync(new DeviceId(dispatch.DeviceId), dispatch,
            new DeviceIoContext(dispatch.CommandId), new DispatchEvidence(), io, CancellationToken.None);

        Assert.Equal(SideEffectOutcome.Succeeded, result.Outcome);
        // 下一箱的 PickDone 写入次数必须为零：不写品质标识、不写完成标志。
        Assert.DoesNotContain(io.WrittenPoints, point => point.Key == ConveyorProfile.Station3032.PickDone.Key);
        Assert.DoesNotContain(io.WrittenPoints, point => point.Key == ConveyorProfile.Station3032.WriteQualityFlag.Key);
        // 只撤销原机械手请求，原纸箱 A 的通道释放仍可继续。
        Assert.Equal((PalletizerRobotProfile.TaskB.Request.Key, (object?)false), io.WrittenPoints[^1]);
    }

    [Fact]
    public async Task PickChannelAdmission_PickDoneCycle_NextBoxRequestHigh_SkipsPickDoneRewrite()
    {
        var io = new MockDeviceIo();
        io.SetPointValue(ConveyorProfile.Station3032.PickRequest, true);
        io.SetPointValue(ConveyorProfile.Station3032.Barcode, "BOX-ADMISSION");
        io.SetPointValue(PalletizerRobotProfile.TaskB.ReplyRequest, false);
        var handler = CreateAdmissionHandler();
        var dispatch = CreateAdmissionDispatch(
            area: "Lower",
            writebackPending: false,
            cycleStatus: "PickDone",
            currentOpenCycleId: Guid.NewGuid(),
            currentOpenBarcode: "BOX-NEXT");

        var result = await handler.HandleAsync(new DeviceId(dispatch.DeviceId), dispatch,
            new DeviceIoContext(dispatch.CommandId), new DispatchEvidence(), io, CancellationToken.None);

        Assert.Equal(SideEffectOutcome.Succeeded, result.Outcome);
        Assert.DoesNotContain(io.WrittenPoints, point => point.Key == ConveyorProfile.Station3032.PickDone.Key);
        Assert.Equal((PalletizerRobotProfile.TaskB.Request.Key, (object?)false), io.WrittenPoints[^1]);
    }

    [Fact]
    public async Task PickChannelAdmission_PendingWriteback_RequestOwnershipUnproven_StopsWriteback()
    {
        var io = new MockDeviceIo();
        io.SetPointValue(ConveyorProfile.Station3032.PickRequest, true);
        io.SetPointValue(ConveyorProfile.Station3032.Barcode, "BOX-ADMISSION");
        io.SetPointValue(PalletizerRobotProfile.TaskB.ReplyRequest, false);
        var handler = CreateAdmissionHandler();
        var dispatch = CreateAdmissionDispatch(
            area: "Lower",
            writebackPending: true,
            cycleStatus: "PickDispatched",
            currentOpenCycleId: Guid.NewGuid(),
            currentOpenBarcode: "BOX-NEXT");

        var result = await handler.HandleAsync(new DeviceId(dispatch.DeviceId), dispatch,
            new DeviceIoContext(dispatch.CommandId), new DispatchEvidence(), io, CancellationToken.None);

        Assert.Equal(SideEffectOutcome.DispatchedButUnknown, result.Outcome);
        Assert.Contains("无法证明属于", result.Detail);
        Assert.DoesNotContain(io.WrittenPoints, point => point.Key == ConveyorProfile.Station3032.PickDone.Key);
        Assert.DoesNotContain(io.WrittenPoints, point => point.Key == PalletizerRobotProfile.TaskB.Request.Key);
    }

    [Fact]
    public async Task PickChannelAdmission_PendingWriteback_OwnershipProven_WritesPickDone()
    {
        var io = new MockDeviceIo();
        io.SetPointValue(ConveyorProfile.Station3032.PickRequest, true);
        io.SetPointValue(ConveyorProfile.Station3032.Barcode, "BOX-ADMISSION");
        io.SetPointValue(PalletizerRobotProfile.TaskB.ReplyRequest, false);
        var handler = CreateAdmissionHandler();
        var dispatch = CreateAdmissionDispatch(
            area: "Lower", writebackPending: true, cycleStatus: "PickDispatched");

        var result = await handler.HandleAsync(new DeviceId(dispatch.DeviceId), dispatch,
            new DeviceIoContext(dispatch.CommandId), new DispatchEvidence(), io, CancellationToken.None);

        Assert.Equal(SideEffectOutcome.Succeeded, result.Outcome);
        Assert.Equal(ConveyorProfile.Station3032.WriteQualityFlag.Key, io.WrittenPoints[^3].Key);
        Assert.Equal(ConveyorProfile.Station3032.PickDone.Key, io.WrittenPoints[^2].Key);
    }

    [Fact]
    public async Task PickChannelAdmission_WithoutCycleAssociation_IsRejected()
    {
        var io = new MockDeviceIo();
        var handler = CreateAdmissionHandler();
        var dispatch = new DeviceSideEffectDispatch(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
            "CONVEYOR-01", handler.OperationKey,
            JsonSerializer.Serialize(new { barcode = "BOX-A", area = "Lower", writebackPending = true }),
            "cycle", 1, "epoch", Now);

        var result = await handler.HandleAsync(new DeviceId(dispatch.DeviceId), dispatch,
            new DeviceIoContext(dispatch.CommandId), new DispatchEvidence(), io, CancellationToken.None);

        Assert.Equal(SideEffectOutcome.NotDispatched, result.Outcome);
        Assert.Equal("InvalidSideEffectPayload", result.ProtocolCode);
        Assert.Empty(io.WrittenPoints);
    }

    [Theory]
    [InlineData("BOX-NEXT")]
    [InlineData("")]
    public async Task AdmissionRejectsChangedPhysicalBox(string barcode)
    {
        var io = new MockDeviceIo();
        var dispatch = CreateAdmissionDispatch();
        io.SetPointValue(ConveyorProfile.Station3032.PickRequest, true);
        io.SetPointValue(ConveyorProfile.Station3032.Barcode, barcode);
        var result = await CreateAdmissionHandler().HandleAsync(new DeviceId(dispatch.DeviceId), dispatch,
            new DeviceIoContext(dispatch.CommandId), new DispatchEvidence(), io, CancellationToken.None);
        Assert.Equal(SideEffectOutcome.DispatchedButUnknown, result.Outcome);
        Assert.Empty(io.WrittenPoints);
    }

    [Theory]
    [InlineData(false, "BOX-ADMISSION", true)]
    [InlineData(true, "BOX-NEXT", true)]
    [InlineData(true, "BOX-ADMISSION", false)]
    public async Task NormalPickDoneRejectsStaleRequest(bool high, string barcode, bool sameCycle)
    {
        var io = new MockDeviceIo();
        io.SetPointValue(ConveyorProfile.Station3032.PickRequest, high);
        io.SetPointValue(ConveyorProfile.Station3032.Barcode, barcode);
        var handler = new StationHandlers.StationPickDoneWritebackHandler(
            Options.Create(new InspectionRuntimeOptions()), Options.Create(new InspectionHardwareOptions()),
            inspection: new MockInspectionRepo());
        var dispatch = CreateAdmissionDispatch(cycleId: sameCycle ? AdmissionCycle : Guid.NewGuid()) with
        {
            OperationKey = handler.OperationKey
        };
        var result = await handler.HandleAsync(new DeviceId(dispatch.DeviceId), dispatch,
            new DeviceIoContext(dispatch.CommandId), new DispatchEvidence(), io, CancellationToken.None);
        Assert.Empty(io.WrittenPoints);
        Assert.True(SideEffectOutcomeExtensions.IsDeterministicPreDispatchRejection(result));
    }

    private static readonly Guid AdmissionCycle = Guid.NewGuid();

    private static StationHandlers.StationPickChannelAdmissionHandler CreateAdmissionHandler() =>
        new(Options.Create(new InspectionRuntimeOptions { Robot2DeviceId = "B-ROBOT" }),
            Options.Create(new InspectionHardwareOptions { Handshake = new() { AutoClearTimeoutMs = 1 } }),
            inspection: new MockInspectionRepo());

    private static DeviceSideEffectDispatch CreateAdmissionDispatch(
        string area = "Lower",
        bool writebackPending = false,
        string cycleStatus = "PickDone",
        Guid? cycleId = null,
        Guid? currentOpenCycleId = null,
        string? currentOpenBarcode = null)
    {
        var resolvedCycleId = cycleId ?? AdmissionCycle;
        var payload = JsonSerializer.Serialize(new
        {
            barcode = "BOX-ADMISSION",
            area,
            cycleId = resolvedCycleId,
            cycleStatus,
            stationPoint = area == "Lower" ? "Station3032.Arrival" : "Station3028.Arrival",
            taskId = Guid.NewGuid(),
            pickTaskId = Guid.NewGuid(),
            placeTaskId = Guid.NewGuid(),
            recoveryCommandId = Guid.NewGuid(),
            currentOpenCycleId = currentOpenCycleId ?? resolvedCycleId,
            currentOpenBarcode = currentOpenBarcode ?? "BOX-ADMISSION",
            currentOpenCycleStatus = cycleStatus,
            writebackPending,
        });
        return new DeviceSideEffectDispatch(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
            "CONVEYOR-01", "Conveyor.V1:Operation.PickChannelAdmission", payload, "cycle", 1, "epoch", Now);
    }

    [Fact]
    public void EchoVerifier_Cmd5_PerfectMatch_ReturnsSuccess()
    {
        var sent = new EchoParameters(
            5, "BOX-101", "",
            1200.00m, 300.00m, 850.00m, 0.00m,
            0m, 0m, 0m, 0m,
            0m, 0m, 0m, 0m,
            0, 0, 0, 0,
            2);

        var echoed = new EchoParameters(
            5, "BOX-101", "",
            1200.00m, 300.00m, 850.00m, 0.00m,
            0m, 0m, 0m, 0m,
            0m, 0m, 0m, 0m,
            0, 0, 0, 0,
            2);

        var result = PalletizerTaskEchoVerifier.Verify(sent, echoed);
        Assert.True(result.IsSuccess);
        Assert.Null(result.ErrorReason);
    }

    [Fact]
    public void EchoVerifier_Cmd5_WithinTolerance_0_04mm_ReturnsSuccess()
    {
        var sent = new EchoParameters(
            5, "BOX-101", "",
            1200.00m, 300.00m, 850.00m, 0.00m,
            0m, 0m, 0m, 0m,
            0m, 0m, 0m, 0m,
            0, 0, 0, 0,
            1);

        // 偏差 0.04mm，在 0.05mm 容差范围内
        var echoed = new EchoParameters(
            5, "BOX-101", "",
            1200.04m, 299.96m, 850.03m, 0.04m,
            0m, 0m, 0m, 0m,
            0m, 0m, 0m, 0m,
            0, 0, 0, 0,
            1);

        var result = PalletizerTaskEchoVerifier.Verify(sent, echoed);
        Assert.True(result.IsSuccess);
    }

    [Fact]
    public void EchoVerifier_Cmd5_ExceedsTolerance_0_1mm_ReturnsFailure()
    {
        var sent = new EchoParameters(
            5, "BOX-101", "",
            1200.00m, 300.00m, 850.00m, 0.00m,
            0m, 0m, 0m, 0m,
            0m, 0m, 0m, 0m,
            0, 0, 0, 0,
            2);

        // X 轴偏差 0.1mm，超出 0.05mm 容差，必须拦截报错
        var echoed = new EchoParameters(
            5, "BOX-101", "",
            1200.10m, 300.00m, 850.00m, 0.00m,
            0m, 0m, 0m, 0m,
            0m, 0m, 0m, 0m,
            0, 0, 0, 0,
            2);

        var result = PalletizerTaskEchoVerifier.Verify(sent, echoed);
        Assert.False(result.IsSuccess);
        Assert.Contains("取料X坐标偏差超过容差", result.ErrorReason);
        Assert.Contains("diff=0.1000mm", result.ErrorReason);
    }

    [Fact]
    public void EchoVerifier_Cmd5_BarcodeMismatch_ReturnsFailure()
    {
        var sent = new EchoParameters(
            5, "BOX-EXPECTED", "",
            1200.00m, 300.00m, 850.00m, 0.00m,
            0m, 0m, 0m, 0m,
            0m, 0m, 0m, 0m,
            0, 0, 0, 0,
            2);

        var echoed = new EchoParameters(
            5, "BOX-DIFF", "",
            1200.00m, 300.00m, 850.00m, 0.00m,
            0m, 0m, 0m, 0m,
            0m, 0m, 0m, 0m,
            0, 0, 0, 0,
            2);

        var result = PalletizerTaskEchoVerifier.Verify(sent, echoed);
        Assert.False(result.IsSuccess);
        Assert.Contains("箱号不匹配", result.ErrorReason);
    }

    [Fact]
    public void EchoVerifier_Cmd5_SuctionCupsMismatch_ReturnsFailure()
    {
        var sent = new EchoParameters(
            5, "BOX-101", "",
            1200.00m, 300.00m, 850.00m, 0.00m,
            0m, 0m, 0m, 0m,
            0m, 0m, 0m, 0m,
            0, 0, 0, 0,
            2);

        var echoed = new EchoParameters(
            5, "BOX-101", "",
            1200.00m, 300.00m, 850.00m, 0.00m,
            0m, 0m, 0m, 0m,
            0m, 0m, 0m, 0m,
            0, 0, 0, 0,
            1);

        var result = PalletizerTaskEchoVerifier.Verify(sent, echoed);
        Assert.False(result.IsSuccess);
        Assert.Contains("吸盘数量不匹配", result.ErrorReason);
    }

    [Fact]
    public void EchoVerifier_Cmd15_AllCoordinates_WithinTolerance_ReturnsSuccess()
    {
        var sent = new EchoParameters(
            15, "BOX-202", "PAL-01",
            0m, 0m, 0m, 0m,
            1500.00m, 800.00m, 1200.00m, 90.00m,
            1500.00m, 800.00m, 1000.00m, 90.00m,
            2, 5, 4, 20,
            3);

        var echoed = new EchoParameters(
            15, "BOX-202", "PAL-01",
            0m, 0m, 0m, 0m,
            1500.03m, 799.97m, 1200.02m, 90.01m,
            1499.98m, 800.02m, 1000.04m, 89.98m,
            2, 5, 4, 20,
            3);

        var result = PalletizerTaskEchoVerifier.Verify(sent, echoed);
        Assert.True(result.IsSuccess);
    }

    [Fact]
    public void EchoVerifier_Cmd15_TargetZ_ExceedsTolerance_ReturnsFailure()
    {
        var sent = new EchoParameters(
            15, "BOX-202", "PAL-01",
            0m, 0m, 0m, 0m,
            1500.00m, 800.00m, 1200.00m, 90.00m,
            1500.00m, 800.00m, 1000.00m, 90.00m,
            2, 5, 4, 20,
            3);

        // TargetCoordZ 偏差 0.1mm
        var echoed = new EchoParameters(
            15, "BOX-202", "PAL-01",
            0m, 0m, 0m, 0m,
            1500.00m, 800.00m, 1200.00m, 90.00m,
            1500.00m, 800.00m, 1000.10m, 90.00m,
            2, 5, 4, 20,
            3);

        var result = PalletizerTaskEchoVerifier.Verify(sent, echoed);
        Assert.False(result.IsSuccess);
        Assert.Contains("目标Z坐标偏差超过容差", result.ErrorReason);
    }

    [Fact]
    public void EchoVerifier_Cmd15_PalletCodeMismatch_ReturnsFailure()
    {
        var sent = new EchoParameters(
            15, "BOX-202", "PAL-A",
            0m, 0m, 0m, 0m,
            1500.00m, 800.00m, 1200.00m, 90.00m,
            1500.00m, 800.00m, 1000.00m, 90.00m,
            1, 1, 1, 1,
            1);

        var echoed = new EchoParameters(
            15, "BOX-202", "PAL-B",
            0m, 0m, 0m, 0m,
            1500.00m, 800.00m, 1200.00m, 90.00m,
            1500.00m, 800.00m, 1000.00m, 90.00m,
            1, 1, 1, 1,
            1);

        var result = PalletizerTaskEchoVerifier.Verify(sent, echoed);
        Assert.False(result.IsSuccess);
        Assert.Contains("垛编号不匹配", result.ErrorReason);
    }

    [Fact]
    public void EchoVerifier_Cmd15_TargetLayerMismatch_ReturnsFailure()
    {
        var sent = new EchoParameters(
            15, "BOX-202", "PAL-01",
            0m, 0m, 0m, 0m,
            1500.00m, 800.00m, 1200.00m, 90.00m,
            1500.00m, 800.00m, 1000.00m, 90.00m,
            2, 5, 4, 20,
            3);

        var echoed = new EchoParameters(
            15, "BOX-202", "PAL-01",
            0m, 0m, 0m, 0m,
            1500.00m, 800.00m, 1200.00m, 90.00m,
            1500.00m, 800.00m, 1000.00m, 90.00m,
            3, 5, 4, 20,
            3);

        var result = PalletizerTaskEchoVerifier.Verify(sent, echoed);
        Assert.False(result.IsSuccess);
        Assert.Contains("目标层数不匹配", result.ErrorReason);
    }

    // =========================================================================
    // 2. 15 种 PLC 错误代码映射验证 (PalletizerErrorCodes)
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
    public void ErrorCodes_MapsAll15CodesAccurately(int code, string expectedCodeName, string expectedDescSubstr)
    {
        var codeName = PalletizerErrorCodes.GetCodeName(code);
        var desc = PalletizerErrorCodes.GetDescription(code);

        Assert.Equal(expectedCodeName, codeName);
        Assert.Contains(expectedDescSubstr, desc);
    }

    [Fact]
    public void ErrorCodes_UnknownCode_ReturnsFallback()
    {
        var codeName = PalletizerErrorCodes.GetCodeName(9999);
        var desc = PalletizerErrorCodes.GetDescription(9999);

        Assert.Equal("UNKNOWN_PLC_ERROR_9999", codeName);
        Assert.Contains("9999", desc);
    }

    // =========================================================================
    // 3. 吸盘决策验证 (PalletKinematics.DecideSuctionCups & BarcodeLabel)
    // =========================================================================

    [Theory]
    [InlineData(150, 100, 3.0, 1)] // 小型箱 (长<=200 & 宽<=150 & 重<=5kg) -> 1
    [InlineData(300, 200, 8.0, 2)] // 中型箱 -> 2
    [InlineData(600, 450, 18.0, 3)] // 大型箱 (长>500 或 宽>400 或 重>15kg) -> 3
    public void DecideSuctionCups_ReturnsCorrectCupCount(double length, double width, double weight, int expectedCups)
    {
        var cups = PalletKinematics.DecideSuctionCups((decimal)length, (decimal)width, (decimal)weight);
        Assert.Equal(expectedCups, cups);

        var recipe = new RecipeProductionSnapshot(
            RecipeVersionId: Guid.NewGuid(),
            RecipeId: Guid.NewGuid(),
            RecipeRevision: 1,
            RecipeVersion: 1,
            RecipeCode: "SKU-TEST",
            RecipeName: "Test SKU",
            FinishedMaterialId: Guid.NewGuid(),
            FinishedMaterialVersion: 1,
            FinishedMaterialCode: "FG-01",
            PackagingMaterialId: Guid.NewGuid(),
            PackagingMaterialVersion: 1,
            PackagingMaterialCode: "PKG-01",
            LayerCount: 1,
            TotalBoxes: 1,
            NominalPackedUnitWeightKg: (decimal)weight,
            ContentHash: "hash-test",
            RuleSetVersion: "1.0",
            Positions: [],
            PackagingMaterialLengthMm: (decimal)length,
            PackagingMaterialWidthMm: (decimal)width,
            PackagingMaterialHeightMm: 100m);

        var flow = BarcodeLabel.CreateFromScan("BOX-CUP-TEST",recipe, Now);
        Assert.Equal(expectedCups, flow.DecideSuctionCups());
    }

    // =========================================================================
    // 4. PalletizerOrchestrationWorker 握手与状态机闭环测试
    // =========================================================================

    [Fact]
    public async Task Worker_ReplyRequest_WithReplyCommand25_RaisesAlarmAndResetsRequest()
    {
        var stubIo = new MockDeviceIo();
        // 设置 PLC 读取返回: ReplyCommandId = 25 (拒绝), ErrorCode = 110 (ROBOT_STATE_CONFLICT_PLACED)
        stubIo.SetPointValue(PalletizerRobotProfile.TaskA.ReplyCommandId, 25);
        stubIo.SetPointValue(PalletizerRobotProfile.TaskA.ErrorCode, 110);

        var mockRepo = new MockInspectionRepo();
        var pickTask = PickTask.Create(Guid.NewGuid(), "BOX-101", PalletRoute.Upper, "Robot1", 1, Now);
        pickTask.MarkSubmitted(1, Now);
        mockRepo.ActivePickTasks["Robot1"] = pickTask;

        var coordinator = new MockCoordinator();
        var alarmStore = new MockAlarmStore();

        var services = new ServiceCollection();
        services.AddSingleton<IDeviceIo>(stubIo);
        services.AddSingleton<IInspectionRepository>(mockRepo);
        services.AddSingleton<IAlarmStore>(alarmStore);
        var provider = services.BuildServiceProvider();

        var options = Options.Create(new InspectionRuntimeOptions { PlcDeviceId = "PLC-01", OrchestrationEnabled = true });
        var worker = new PalletizerOrchestrationWorker(provider, coordinator, options, NullLogger<PalletizerOrchestrationWorker>.Instance);

        await worker.HandleReplyRequestAsync(stubIo, new DeviceId("PLC-01"), "Upper", "Robot1", CancellationToken.None);

        // 验证 1: 产生了告警
        Assert.Single(alarmStore.RaisedAlarms);
        Assert.Equal("ROBOT_STATE_CONFLICT_PLACED", alarmStore.RaisedAlarms[0].Code);

        // 验证 2: Request 信号被复位为 false
        var reqWritten = stubIo.WrittenPoints.FirstOrDefault(p => p.Key == PalletizerRobotProfile.TaskA.Request.Key);
        Assert.Equal(false, reqWritten.Value);

        // 验证 3: 向 coordinator 提交了 Fail 信号
        Assert.Single(coordinator.Submissions);
        Assert.Contains("\"decision\":\"Fail\"", coordinator.Submissions[0].PayloadJson);
    }

    [Fact]
    public async Task Worker_ReplyRequest_EchoMatch_SubmitsAccepted()
    {
        var stubIo = new MockDeviceIo();
        stubIo.SetPointValue(PalletizerRobotProfile.TaskA.ReplyCommandId, 5);
        stubIo.SetPointValue(PalletizerRobotProfile.TaskA.ErrorCode, 0);

        // 镜像回读 19 项点位设置
        stubIo.SetPointValue(PalletizerRobotProfile.TaskA.EchoPickCoordX, 1200.00);
        stubIo.SetPointValue(PalletizerRobotProfile.TaskA.EchoPickCoordY, 300.00);
        stubIo.SetPointValue(PalletizerRobotProfile.TaskA.EchoPickCoordZ, 850.00);
        stubIo.SetPointValue(PalletizerRobotProfile.TaskA.EchoPickCoordR, 0.00);
        stubIo.SetPointValue(PalletizerRobotProfile.TaskA.EchoPrePlaceCoordX, 0.00);
        stubIo.SetPointValue(PalletizerRobotProfile.TaskA.EchoPrePlaceCoordY, 0.00);
        stubIo.SetPointValue(PalletizerRobotProfile.TaskA.EchoPrePlaceCoordZ, 0.00);
        stubIo.SetPointValue(PalletizerRobotProfile.TaskA.EchoPrePlaceCoordR, 0.00);
        stubIo.SetPointValue(PalletizerRobotProfile.TaskA.EchoTargetCoordX, 0.00);
        stubIo.SetPointValue(PalletizerRobotProfile.TaskA.EchoTargetCoordY, 0.00);
        stubIo.SetPointValue(PalletizerRobotProfile.TaskA.EchoTargetCoordZ, 0.00);
        stubIo.SetPointValue(PalletizerRobotProfile.TaskA.EchoTargetCoordR, 0.00);
        stubIo.SetPointValue(PalletizerRobotProfile.TaskA.EchoBoxCode, "BOX-101");
        stubIo.SetPointValue(PalletizerRobotProfile.TaskA.EchoPalletCode, "");
        stubIo.SetPointValue(PalletizerRobotProfile.TaskA.EchoTargetLayer, 0);
        stubIo.SetPointValue(PalletizerRobotProfile.TaskA.EchoTargetBox, 0);
        stubIo.SetPointValue(PalletizerRobotProfile.TaskA.EchoTotalLayers, 0);
        stubIo.SetPointValue(PalletizerRobotProfile.TaskA.EchoTotalBoxes, 0);
        stubIo.SetPointValue(PalletizerRobotProfile.TaskA.EchoSuctionCups, 2);

        var mockRepo = new MockInspectionRepo();
        var pickTask = PickTask.Create(
            Guid.NewGuid(), "BOX-101", PalletRoute.Upper, "Robot1", 1,
            new SpatialPoint4D(1200.00m, 300.00m, 850.00m, 0.00m),
            2, Now);
        pickTask.MarkSubmitted(1, Now);
        mockRepo.ActivePickTasks["Robot1"] = pickTask;

        var coordinator = new MockCoordinator();
        var alarmStore = new MockAlarmStore();

        var services = new ServiceCollection();
        services.AddSingleton<IDeviceIo>(stubIo);
        services.AddSingleton<IInspectionRepository>(mockRepo);
        services.AddSingleton<IAlarmStore>(alarmStore);
        var provider = services.BuildServiceProvider();

        var options = Options.Create(new InspectionRuntimeOptions { PlcDeviceId = "PLC-01", OrchestrationEnabled = true });
        var worker = new PalletizerOrchestrationWorker(provider, coordinator, options, NullLogger<PalletizerOrchestrationWorker>.Instance);

        await worker.HandleReplyRequestAsync(stubIo, new DeviceId("PLC-01"), "Upper", "Robot1", CancellationToken.None);

        // 验证: 无告警，提交 PickAccepted 推进至 Executing
        Assert.Empty(alarmStore.RaisedAlarms);
        Assert.Single(coordinator.Submissions);
        Assert.Contains(InspectionSignalKinds.PickAccepted, coordinator.Submissions[0].PayloadJson);
    }

    [Fact]
    public async Task Worker_TaskStatus_10_SubmitsPickDoneAndResetsRequest()
    {
        var stubIo = new MockDeviceIo();
        var mockRepo = new MockInspectionRepo();
        var pickTask = PickTask.Create(Guid.NewGuid(), "BOX-101", PalletRoute.Upper, "Robot1", 1, Now);
        pickTask.MarkSubmitted(1, Now);
        mockRepo.ActivePickTasks["Robot1"] = pickTask;

        var coordinator = new MockCoordinator();
        var alarmStore = new MockAlarmStore();

        var services = new ServiceCollection();
        services.AddSingleton<IDeviceIo>(stubIo);
        services.AddSingleton<IInspectionRepository>(mockRepo);
        services.AddSingleton<IAlarmStore>(alarmStore);
        var provider = services.BuildServiceProvider();

        var options = Options.Create(new InspectionRuntimeOptions { PlcDeviceId = "PLC-01", OrchestrationEnabled = true });
        var worker = new PalletizerOrchestrationWorker(provider, coordinator, options, NullLogger<PalletizerOrchestrationWorker>.Instance);

        // TaskStatus = 10 (取料完成)
        await worker.HandleTaskStatusAsync(stubIo, new DeviceId("PLC-01"), "Upper", "Robot1", 10, CancellationToken.None);

        // 验证 1: 提交 PickDone (Ok)
        Assert.Single(coordinator.Submissions);
        Assert.Contains(InspectionSignalKinds.PickDone, coordinator.Submissions[0].PayloadJson);
        Assert.Contains("\"decision\":\"Ok\"", coordinator.Submissions[0].PayloadJson);

        // 验证 2: Request 信号复位为 false
        var reqWritten = stubIo.WrittenPoints.FirstOrDefault(p => p.Key == PalletizerRobotProfile.TaskA.Request.Key);
        Assert.Equal(false, reqWritten.Value);
    }

    [Fact]
    public async Task Worker_TaskStatus_20_SubmitsPlaceDoneAndResetsRequest()
    {
        var stubIo = new MockDeviceIo();
        var mockRepo = new MockInspectionRepo();
        var position = new PalletPositionSnapshot(1, 2, Guid.NewGuid(), 1, 1500m, 800m, 1000m, BoxRotation.Deg90, "Front");
        var placeTask = PlaceTask.Create(Guid.NewGuid(), "BOX-101", PalletRoute.Upper, "Robot1", "A101", PalletRouteDomain.Upper, position, Now);
        placeTask.MarkSubmitted(1, Now);
        mockRepo.ActivePlaceTasks["Robot1"] = placeTask;

        var coordinator = new MockCoordinator();
        var alarmStore = new MockAlarmStore();

        var services = new ServiceCollection();
        services.AddSingleton<IDeviceIo>(stubIo);
        services.AddSingleton<IInspectionRepository>(mockRepo);
        services.AddSingleton<IAlarmStore>(alarmStore);
        var provider = services.BuildServiceProvider();

        var options = Options.Create(new InspectionRuntimeOptions { PlcDeviceId = "PLC-01", OrchestrationEnabled = true });
        var worker = new PalletizerOrchestrationWorker(provider, coordinator, options, NullLogger<PalletizerOrchestrationWorker>.Instance);

        // TaskStatus = 20 (放料完成)
        await worker.HandleTaskStatusAsync(stubIo, new DeviceId("PLC-01"), "Upper", "Robot1", 20, CancellationToken.None);

        // 验证 1: 提交 PlaceDone (Ok)
        Assert.Single(coordinator.Submissions);
        Assert.Contains(InspectionSignalKinds.PlaceDone, coordinator.Submissions[0].PayloadJson);
        Assert.Contains("\"decision\":\"Ok\"", coordinator.Submissions[0].PayloadJson);

        // 验证 2: Request 信号复位为 false
        var reqWritten = stubIo.WrittenPoints.FirstOrDefault(p => p.Key == PalletizerRobotProfile.TaskA.Request.Key);
        Assert.Equal(false, reqWritten.Value);
    }

    // =========================================================================
    // Mock / Stub 辅助类
    // =========================================================================

    private sealed class MockCoordinator : IProductionCoordinator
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

    private sealed class MockAlarmStore : IAlarmStore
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

    private sealed class MockDeviceIo : IDeviceIo
    {
        private readonly Dictionary<DevicePointKey, object?> _points = new();
        public string? LastWriteDevice { get; private set; }
        public List<(DevicePointKey Key, object? Value)> WrittenPoints { get; } = [];
        public HashSet<DevicePointKey> BadPoints { get; } = [];
        public HashSet<DevicePointKey> StalePoints { get; } = [];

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
                    BadPoints.Contains(point.Key) ? DeviceQuality.Bad : DeviceQuality.Good,
                    StalePoints.Contains(point.Key) ? DeviceFreshness.Stale : DeviceFreshness.Fresh,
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
            LastWriteDevice = device.Value;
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

    private sealed class MockInspectionRepo : IInspectionRepository
    {
        public ValueTask<ConveyorArrivalCycle?> FindOpenArrivalCycleAsync(string stationPoint, CancellationToken cancellationToken) =>
            ValueTask.FromResult<ConveyorArrivalCycle?>(ConveyorArrivalCycle.RecordDataReady(
                Guid.NewGuid(), "CONVEYOR-01", stationPoint, "3032", PalletRoute.Lower, AdmissionCycle,
                "BOX-ADMISSION", 10, 9, 400, 300, 200, 0, Now));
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
