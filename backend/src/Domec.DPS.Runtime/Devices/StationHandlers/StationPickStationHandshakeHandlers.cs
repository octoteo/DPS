using System;
using System.Diagnostics;
using System.Text.Json;
using Domec.DPS.Domain.Production;
using Domec.DPS.Runtime.Commands;
using Domec.DPS.Runtime.Inspection;
using Microsoft.Extensions.Options;
using System.Threading;
using System.Threading.Tasks;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Production;
using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Communication.Abstractions.Io;
using Domec.DPS.Domain.Common;
using Domec.DPS.Domain.Devices;
using Domec.DPS.Runtime.Devices;
using Domec.DPS.Runtime.Devices.InteractionLogs;

namespace Domec.DPS.Runtime.Devices.StationHandlers;

/// <summary>
/// 抓取位（3028 / 3032）通道准入的共用规则：
/// 数据点在前、PickDone 提交标志最后；随后撤销本区机械手请求，
/// 只有回读到新鲜且质量良好的 <c>ReplyRequest=false</c>，才证明同一组交互字段可被命令 15 复用。
/// 正常取料完成回写与恢复放料准入必须共用本实现，禁止任一道路径自行拼装握手顺序。
/// </summary>
internal static class PickStationChannelHandshake
{
    public static DevicePoint<short> QualityPoint(bool isAreaB) =>
        isAreaB ? ConveyorProfile.Station3032.WriteQualityFlag : ConveyorProfile.Station3028.QualityFlag;

    public static DevicePoint<bool> PickDonePoint(bool isAreaB) =>
        isAreaB ? ConveyorProfile.Station3032.PickDone : ConveyorProfile.Station3028.PickDone;

    public static DevicePoint<bool> PickRequestPoint(bool isAreaB) =>
        isAreaB ? ConveyorProfile.Station3032.PickRequest : ConveyorProfile.Station3028.PickRequest;

    public static DevicePoint<bool> RobotRequestPoint(bool isAreaB) =>
        isAreaB ? PalletizerRobotProfile.TaskB.Request : PalletizerRobotProfile.TaskA.Request;

    public static DevicePoint<bool> RobotReplyPoint(bool isAreaB) =>
        isAreaB ? PalletizerRobotProfile.TaskB.ReplyRequest : PalletizerRobotProfile.TaskA.ReplyRequest;

    public static string StationId(bool isAreaB) => isAreaB ? "3032" : "3028";

    public static async ValueTask<bool> OwnsRequestAsync(
        IInspectionRepository? inspection, IDeviceIo deviceIo, DeviceId device, bool isAreaB,
        Guid? cycleId, string? barcode, CancellationToken cancellationToken)
    {
        if (inspection is null || cycleId is null || string.IsNullOrWhiteSpace(barcode))
        {
            return false;
        }
        var request = PickRequestPoint(isAreaB);
        var current = await inspection.FindOpenArrivalCycleAsync(request.Key.Key, cancellationToken).ConfigureAwait(false);
        if (current is null || current.CycleId != cycleId || current.Status is ArrivalCycleStatus.Closed or ArrivalCycleStatus.Blocked ||
            !string.Equals(current.Barcode, barcode, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
        var fresh = new DeviceIoOptions { ReadMode = ReadMode.RequireFresh };
        var point = isAreaB ? ConveyorProfile.Station3032.Barcode : ConveyorProfile.Station3028.Barcode;
        var live = await deviceIo.ReadAsync(device, point, fresh, cancellationToken).ConfigureAwait(false);
        return live is { Quality: DeviceQuality.Good, Freshness: DeviceFreshness.Fresh, Value: string value } &&
            string.Equals(value.Trim(), barcode, StringComparison.OrdinalIgnoreCase) &&
            await deviceIo.ReadAsync(device, request, fresh, cancellationToken).ConfigureAwait(false)
                is { Quality: DeviceQuality.Good, Freshness: DeviceFreshness.Fresh, Value: true };
    }

    /// <summary>
    /// 补写前核对「当前到位箱」归属的分类结果。
    /// 只有 <see cref="IdentityConflict"/> 才允许触发换箱阻断；读取不可用或请求撤销必须按暂停/取消处理。
    /// </summary>
    internal enum ArrivalDataOwnership
    {
        Owned,
        IdentityConflict,
        BarcodeUnavailable,
        DataReadyRevoked,
        DataReadyUnavailable,
    }

    /// <summary>
    /// 补写前核对「当前到位箱」是否就是本条确认要确认的那一箱，并区分冲突与不可用。
    /// <para>
    /// 先读取新鲜条码，再读取最新的 DataReady：PLC 已撤销请求说明本轮握手结束，
    /// 不得再置位确认，也不得据条码脏数据或换箱后的 New Barcode 误判身份冲突；
    /// 仅当条码先被读到且 DataReady 在条码读取之后仍为新鲜可信高电平、且两者明确不同时，
    /// 才归类为身份冲突。把 DataReady 放在条码之后读取，消除「先见高电平、后换箱」的时间窗。
    /// </para>
    /// </summary>
    public static async ValueTask<ArrivalDataOwnership> ClassifyArrivalDataOwnershipAsync(
        IDeviceIo deviceIo, DeviceId device, bool isAreaB,
        string? expectedBarcode, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(expectedBarcode))
        {
            return ArrivalDataOwnership.BarcodeUnavailable;
        }
        var fresh = new DeviceIoOptions { ReadMode = ReadMode.RequireFresh };
        var barcodePoint = isAreaB ? ConveyorProfile.Station3032.Barcode : ConveyorProfile.Station3028.Barcode;
        var liveBarcode = await deviceIo.ReadAsync(device, barcodePoint, fresh, cancellationToken).ConfigureAwait(false);
        if (liveBarcode is not { Quality: DeviceQuality.Good, Freshness: DeviceFreshness.Fresh, Value: string current } ||
            string.IsNullOrWhiteSpace(current))
        {
            return ArrivalDataOwnership.BarcodeUnavailable;
        }
        var readyPoint = isAreaB ? ConveyorProfile.Station3032.DataReady : ConveyorProfile.Station3028.DataReady;
        var ready = await deviceIo.ReadAsync(device, readyPoint, fresh, cancellationToken).ConfigureAwait(false);
        if (ready is not { Quality: DeviceQuality.Good, Freshness: DeviceFreshness.Fresh })
        {
            return ArrivalDataOwnership.DataReadyUnavailable;
        }
        if (ready.Value is not true)
        {
            // 请求已撤销：本轮确认已过期，直接取消，不阻断周期。
            return ArrivalDataOwnership.DataReadyRevoked;
        }
        return string.Equals(current.Trim(), expectedBarcode.Trim(), StringComparison.OrdinalIgnoreCase)
            ? ArrivalDataOwnership.Owned
            : ArrivalDataOwnership.IdentityConflict;
    }

    public static async ValueTask<DeviceWriteResult> WriteQualityAsync(
        IDeviceIo deviceIo,
        DeviceId conveyor,
        bool isAreaB,
        short qualityFlag,
        DeviceIoContext context,
        DispatchEvidence evidence,
        CancellationToken cancellationToken)
    {
        var write = await deviceIo
            .WriteAsync(conveyor, QualityPoint(isAreaB), qualityFlag, context, cancellationToken)
            .ConfigureAwait(false);
        evidence.Observe(write.TransportStatus);
        return write;
    }

    public static async ValueTask<DeviceWriteResult> WritePickDoneAsync(
        IDeviceIo deviceIo,
        DeviceId conveyor,
        bool isAreaB,
        DeviceIoContext context,
        DispatchEvidence evidence,
        CancellationToken cancellationToken)
    {
        var write = await deviceIo
            .WriteAsync(conveyor, PickDonePoint(isAreaB), true, context, cancellationToken)
            .ConfigureAwait(false);
        evidence.Observe(write.TransportStatus);
        return write;
    }

    /// <summary>撤销本区机械手请求；请求位复位成功才允许继续核对回复电平。</summary>
    public static async ValueTask<DeviceWriteResult> ReleaseRobotRequestAsync(
        IDeviceIo deviceIo,
        DeviceId robot,
        bool isAreaB,
        DeviceIoContext context,
        DispatchEvidence evidence,
        CancellationToken cancellationToken)
    {
        var write = await deviceIo
            .WriteAsync(robot, RobotRequestPoint(isAreaB), false, context, cancellationToken)
            .ConfigureAwait(false);
        evidence.Observe(write.TransportStatus);
        return write;
    }

    /// <summary>
    /// 等待新鲜、质量良好的 <c>ReplyRequest=false</c>。
    /// 返回 null 表示超时或始终未取得可信低电平，调用方必须保留持箱事实并阻断放料。
    /// </summary>
    public static async ValueTask<bool> WaitRobotReplyLowAsync(
        IDeviceIo deviceIo,
        DeviceId robot,
        bool isAreaB,
        InspectionHardwareOptions hardware,
        CancellationToken cancellationToken)
    {
        var readOptions = new DeviceIoOptions { ReadMode = ReadMode.RequireFresh };
        var wait = Stopwatch.StartNew();
        do
        {
            var read = await deviceIo
                .ReadAsync(robot, RobotReplyPoint(isAreaB), readOptions, cancellationToken)
                .ConfigureAwait(false);
            if (read is { Quality: DeviceQuality.Good, Freshness: DeviceFreshness.Fresh, Value: false })
            {
                return true;
            }
            await Task.Delay(50, cancellationToken).ConfigureAwait(false);
        } while (wait.ElapsedMilliseconds < hardware.Handshake.AutoClearTimeoutMs);
        return false;
    }
}

/// <summary>
/// 抓取位（3028 / 3032）取料完成回写：先写不良品标识，最后写 PickDone 提交标志。
/// 该回写只在机械手持箱事实提交之后触发，避免输送线在机器人真正夹稳之前放行。
/// </summary>
internal sealed class StationPickDoneWritebackHandler(
    IOptions<InspectionRuntimeOptions> runtime,
    IOptions<InspectionHardwareOptions> hardware,
    IDeviceInteractionLogger? logger = null,
    IInspectionRepository? inspection = null) : IStationOperationHandler
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public string OperationKey => "Conveyor.V1:Operation.StationPickDoneWriteback";

    public async ValueTask<SideEffectDispatchResult> HandleAsync(
        DeviceId device,
        DeviceSideEffectDispatch dispatch,
        DeviceIoContext context,
        DispatchEvidence evidence,
        IDeviceIo deviceIo,
        CancellationToken cancellationToken)
    {
        var payload = JsonSerializer.Deserialize<PickDoneWriteback>(dispatch.PayloadJson, JsonOptions)
            ?? new PickDoneWriteback(null, null, null, null, null);
        var isAreaB = string.Equals(payload.Area, "Lower", StringComparison.OrdinalIgnoreCase) ||
                      string.Equals(payload.Area, "B", StringComparison.OrdinalIgnoreCase);
        var stationId = PickStationChannelHandshake.StationId(isAreaB);
        var conveyorDevice = new DeviceId(device.Value);
        var qualityFlag = string.Equals(payload.Decision, "Ok", StringComparison.OrdinalIgnoreCase) ? (short)1 : (short)2;

        if (payload.Area is not ("Upper" or "Lower" or "A" or "B") ||
            !await PickStationChannelHandshake.OwnsRequestAsync(inspection, deviceIo, conveyorDevice, isAreaB,
                payload.CycleId, payload.Barcode, cancellationToken).ConfigureAwait(false))
        {
            return DeviceIoSideEffectDispatcher.PreDispatchRejected(dispatch,
                $"{stationId} 请求、到位周期或实物箱号已变化，已停止回写。请核对机械手持箱状态后恢复。",
                "PickRequestOwnershipLost");
        }

        // 1. 数据先行：先写品质标识
        var qualityWrite = await PickStationChannelHandshake
            .WriteQualityAsync(deviceIo, conveyorDevice, isAreaB, qualityFlag, context, evidence, cancellationToken)
            .ConfigureAwait(false);
        if (qualityWrite.TransportStatus != DeviceTransportStatus.ProtocolSucceeded)
        {
            logger?.Log(
                conveyorDevice.Value,
                DeviceInteractionType.ResultWriteback,
                InteractionDirection.Outbound,
                InteractionStatus.Failed,
                stationId: stationId,
                correlationId: context.CorrelationId,
                barcode: payload.Barcode,
                detail: $"{stationId} 取料品质标识写入失败: {qualityWrite.TransportStatus}");
            return DeviceIoSideEffectDispatcher.FromTransport(dispatch, qualityWrite.TransportStatus,
                $"{stationId} 取料品质标识写入失败，请检查设备通信。", qualityWrite.ProtocolStatus, qualityWrite.FaultKind);
        }

        // 2. 标志在后：PickDone 作为本轮放行提交标志
        var doneWrite = await PickStationChannelHandshake
            .WritePickDoneAsync(deviceIo, conveyorDevice, isAreaB, context, evidence, cancellationToken)
            .ConfigureAwait(false);

        var succeeded = doneWrite.TransportStatus == DeviceTransportStatus.ProtocolSucceeded;
        logger?.Log(
            conveyorDevice.Value,
            DeviceInteractionType.ResultWriteback,
            InteractionDirection.Outbound,
            succeeded ? InteractionStatus.Success : InteractionStatus.Failed,
            stationId: stationId,
            correlationId: context.CorrelationId,
            barcode: payload.Barcode,
            payloadSummary: JsonSerializer.Serialize(new
            {
                payload.Barcode,
                payload.Decision,
                qualityFlag,
                pickDoneStatus = doneWrite.TransportStatus.ToString(),
                payload.RejectReason,
            }, JsonOptions),
            detail: succeeded
                ? $"{stationId} 取料完成回写完成 [{qualityFlag}]{(string.IsNullOrWhiteSpace(payload.RejectReason) ? string.Empty : $": {payload.RejectReason}")}"
                : $"{stationId} 取料完成回写失败: PickDone={doneWrite.TransportStatus}");

        if (!succeeded)
        {
            return DeviceIoSideEffectDispatcher.FromTransport(dispatch, doneWrite.TransportStatus,
                $"{stationId} 取料完成标志写入失败，请检查设备通信。", doneWrite.ProtocolStatus, doneWrite.FaultKind);
        }

        var robot = new DeviceId(runtime.Value.RobotFor(isAreaB ? PalletRoute.Lower : PalletRoute.Upper));
        var reset = await PickStationChannelHandshake
            .ReleaseRobotRequestAsync(deviceIo, robot, isAreaB, context, evidence, cancellationToken)
            .ConfigureAwait(false);
        if (reset.TransportStatus == DeviceTransportStatus.ProtocolSucceeded &&
            await PickStationChannelHandshake
                .WaitRobotReplyLowAsync(deviceIo, robot, isAreaB, hardware.Value, cancellationToken)
                .ConfigureAwait(false))
        {
            return DeviceIoSideEffectDispatcher.Succeeded(dispatch, reset.ProtocolStatus, null);
        }
        return DeviceIoSideEffectDispatcher.FromTransport(dispatch, DeviceTransportStatus.Unknown,
            $"{stationId} 已回写取料完成，机械手通道复位尚未确认。请核对持箱与握手状态后恢复放料。", reset.ProtocolStatus, reset.FaultKind);
    }

    private sealed record PickDoneWriteback(string? Barcode, string? Area, string? Decision, string? RejectReason, Guid? CycleId);
}

/// <summary>
/// 恢复放料通道准入：人工确认持箱后，确认持箱本身并不能证明上一轮取料交互已结束。
/// 本处理器与正常放料共用同一套抓取位通道规则，并在下发命令 15 之前核对：
/// 关联纸箱、执行区、取料任务与到位周期是否齐备；输送线回写是否需要补齐；
/// 本区机械手请求是否撤销成功以及回复是否已取得新鲜、质量良好的低电平。
/// 任一条件不成立都保留持箱事实并给出中文处置指引，绝不下发命令 15。
/// </summary>
internal sealed class StationPickChannelAdmissionHandler(
    IOptions<InspectionRuntimeOptions> runtime,
    IOptions<InspectionHardwareOptions> hardware,
    IDeviceInteractionLogger? logger = null,
    IInspectionRepository? inspection = null) : IStationOperationHandler
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public string OperationKey => "Conveyor.V1:Operation.PickChannelAdmission";

    public async ValueTask<SideEffectDispatchResult> HandleAsync(
        DeviceId device,
        DeviceSideEffectDispatch dispatch,
        DeviceIoContext context,
        DispatchEvidence evidence,
        IDeviceIo deviceIo,
        CancellationToken cancellationToken)
    {
        var payload = JsonSerializer.Deserialize<PickChannelAdmissionPayload>(dispatch.PayloadJson, JsonOptions);
        if (payload is null || string.IsNullOrWhiteSpace(payload.Barcode))
        {
            return DeviceIoSideEffectDispatcher.PreDispatchRejected(dispatch,
                "恢复放料通道准入载荷缺少纸箱号，已停止放料派发。请核对恢复案例后重新提交。", "InvalidSideEffectPayload");
        }
        if (!TryParseArea(payload.Area, out var isAreaB))
        {
            return DeviceIoSideEffectDispatcher.PreDispatchRejected(dispatch,
                $"纸箱「{payload.Barcode}」的恢复放料缺少有效执行区，无法核对机械手通道，已停止放料派发。请先核对 S2 分流结果与设备台账。", "ConfigurationError");
        }
        if (payload.CycleId is null || payload.PickTaskId is null || payload.PlaceTaskId is null)
        {
            return DeviceIoSideEffectDispatcher.PreDispatchRejected(dispatch,
                $"纸箱「{payload.Barcode}」的恢复放料缺少取料任务或抓取位到位周期关联，无法证明上一轮取料交互已结束，已停止放料派发。请核对取料握手记录后重新恢复。", "InvalidSideEffectPayload");
        }

        if (!Enum.TryParse<ArrivalCycleStatus>(payload.CycleStatus, ignoreCase: true, out var cycleStatus))
        {
            return DeviceIoSideEffectDispatcher.PreDispatchRejected(dispatch,
                $"纸箱「{payload.Barcode}」的恢复放料缺少有效到位周期阶段，无法证明上一轮取料交互是否结束，已停止放料派发。请核对取料握手记录后重新恢复。", "InvalidSideEffectPayload");
        }

        var stationId = PickStationChannelHandshake.StationId(isAreaB);
        var conveyorDevice = new DeviceId(device.Value);
        if (cycleStatus == ArrivalCycleStatus.Closed)
        {
            // 已关闭的历史周期绝不再补写 PickDone：此时的高电平请求只可能属于下一箱，
            // 若再次置位会让下一箱被误判为「已完成取料」而放行。
        }
        else
        {
            // 只有输送线请求仍保持高电平时才可能需要补写 PickDone；
            // 请求已撤销说明输送线已消费上一轮握手，禁止再次置位造成下一箱误放行。
            var requestRead = await deviceIo
                .ReadAsync(conveyorDevice, PickStationChannelHandshake.PickRequestPoint(isAreaB),
                    new DeviceIoOptions { ReadMode = ReadMode.RequireFresh }, cancellationToken)
                .ConfigureAwait(false);
            if (requestRead is not { Quality: DeviceQuality.Good, Freshness: DeviceFreshness.Fresh })
            {
                return DeviceIoSideEffectDispatcher.FromTransport(dispatch, DeviceTransportStatus.Unknown,
                    $"{stationId} 输送线取料请求电平读取失败或已失效，无法证明上一轮取料握手已结束。已保留持箱事实，请核对输送线与机械手状态后重新恢复。",
                    null, null);
            }
            if (requestRead.Value)
            {
                // 请求归属核对：当前高电平请求必须对应原纸箱的到位周期与实物箱号。
                if (string.IsNullOrWhiteSpace(payload.CurrentOpenBarcode))
                {
                    return DeviceIoSideEffectDispatcher.FromTransport(dispatch, DeviceTransportStatus.Unknown,
                        $"{stationId} 缺少当前箱号，已停止补写。请核对当前到位周期和实物箱号。", null, null);
                }
                var ownsRequest = payload.CurrentOpenCycleId is Guid openCycleId &&
                    openCycleId == payload.CycleId &&
                    string.Equals(payload.CurrentOpenBarcode, payload.Barcode, StringComparison.OrdinalIgnoreCase);
                if (!ownsRequest)
                {
                    var alreadyWritten = cycleStatus is
                        ArrivalCycleStatus.PickDone or ArrivalCycleStatus.PickChannelReleased;
                    if (!alreadyWritten)
                    {
                        // 尚未证明回写成功的周期无法证明当前请求归属：停止补写并人工核对。
                        return DeviceIoSideEffectDispatcher.FromTransport(dispatch, DeviceTransportStatus.Unknown,
                            $"{stationId} 当前取料请求无法证明属于纸箱「{payload.Barcode}」（可能已是下一箱），已停止补写 PickDone。已保留持箱事实，请核对输送线当前箱号与到位周期后重新恢复。",
                            null, null);
                    }
                    // 已回写过的周期：请求属于下一箱时只处理原机械手的通道释放，绝不重复置位 PickDone。
                }
                else
                {
                    if (!await PickStationChannelHandshake.OwnsRequestAsync(inspection, deviceIo, conveyorDevice,
                        isAreaB, payload.CycleId, payload.Barcode, cancellationToken).ConfigureAwait(false))
                    {
                        return DeviceIoSideEffectDispatcher.FromTransport(dispatch, DeviceTransportStatus.Unknown,
                            $"{stationId} 当前到位周期或实物箱号与恢复记录不符，已停止补写。请核对当前纸箱和机械手持箱状态。",
                            null, null);
                    }
                    var writeback = await WriteConveyorPickDoneAsync(
                        dispatch, deviceIo, conveyorDevice, isAreaB, context, evidence, cancellationToken).ConfigureAwait(false);
                    if (writeback is not null)
                    {
                        return writeback;
                    }
                }
            }
        }

        // 撤销本区机械手请求并确认回复已回到新鲜、质量良好的低电平。
        var robot = new DeviceId(runtime.Value.RobotFor(isAreaB ? PalletRoute.Lower : PalletRoute.Upper));
        var reset = await PickStationChannelHandshake
            .ReleaseRobotRequestAsync(deviceIo, robot, isAreaB, context, evidence, cancellationToken)
            .ConfigureAwait(false);
        if (reset.TransportStatus != DeviceTransportStatus.ProtocolSucceeded)
        {
            logger?.Log(
                robot.Value,
                DeviceInteractionType.HandshakeClear,
                InteractionDirection.Outbound,
                InteractionStatus.Failed,
                stationId: stationId,
                correlationId: context.CorrelationId,
                barcode: payload.Barcode,
                detail: $"恢复放料机械手请求复位失败: {reset.TransportStatus}");
            return DeviceIoSideEffectDispatcher.FromTransport(dispatch, reset.TransportStatus,
                $"{stationId} 机械手请求复位写入失败，已保留持箱事实。请检查设备通信后重新恢复。",
                reset.ProtocolStatus, reset.FaultKind);
        }
        var replyLow = await PickStationChannelHandshake
            .WaitRobotReplyLowAsync(deviceIo, robot, isAreaB, hardware.Value, cancellationToken)
            .ConfigureAwait(false);
        if (!replyLow)
        {
            return DeviceIoSideEffectDispatcher.FromTransport(dispatch, DeviceTransportStatus.Unknown,
                $"纸箱「{payload.Barcode}」的机械手通道复位尚未确认：未取得新鲜且质量良好的回复低电平。已保留持箱事实，请核对 PLC 回复信号后重新恢复。",
                reset.ProtocolStatus, reset.FaultKind);
        }
        return DeviceIoSideEffectDispatcher.Succeeded(dispatch, reset.ProtocolStatus, null);
    }

    /// <summary>
    /// 补写输送线取料完成。返回非 null 表示写入失败/未知，调用方必须阻断放料；
    /// 返回 null 表示品质标识与 PickDone 提交标志均写入成功。
    /// </summary>
    private static async ValueTask<SideEffectDispatchResult?> WriteConveyorPickDoneAsync(
        DeviceSideEffectDispatch dispatch,
        IDeviceIo deviceIo,
        DeviceId conveyorDevice,
        bool isAreaB,
        DeviceIoContext context,
        DispatchEvidence evidence,
        CancellationToken cancellationToken)
    {
        var stationId = PickStationChannelHandshake.StationId(isAreaB);
        var qualityWrite = await PickStationChannelHandshake
            .WriteQualityAsync(deviceIo, conveyorDevice, isAreaB, (short)1, context, evidence, cancellationToken)
            .ConfigureAwait(false);
        if (qualityWrite.TransportStatus != DeviceTransportStatus.ProtocolSucceeded)
        {
            return DeviceIoSideEffectDispatcher.FromTransport(dispatch, qualityWrite.TransportStatus,
                $"{stationId} 取料品质标识补写失败，已保留持箱事实。请检查设备通信后重新恢复。",
                qualityWrite.ProtocolStatus, qualityWrite.FaultKind);
        }
        var doneWrite = await PickStationChannelHandshake
            .WritePickDoneAsync(deviceIo, conveyorDevice, isAreaB, context, evidence, cancellationToken)
            .ConfigureAwait(false);
        if (doneWrite.TransportStatus != DeviceTransportStatus.ProtocolSucceeded)
        {
            return DeviceIoSideEffectDispatcher.FromTransport(dispatch, doneWrite.TransportStatus,
                $"{stationId} 取料完成标志补写失败，已保留持箱事实。请检查设备通信后重新恢复。",
                doneWrite.ProtocolStatus, doneWrite.FaultKind);
        }
        return null;
    }

    private static bool TryParseArea(string? area, out bool isAreaB)
    {
        isAreaB = string.Equals(area, "Lower", StringComparison.OrdinalIgnoreCase) ||
                  string.Equals(area, "B", StringComparison.OrdinalIgnoreCase);
        return isAreaB ||
               string.Equals(area, "Upper", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(area, "A", StringComparison.OrdinalIgnoreCase);
    }

    private sealed record PickChannelAdmissionPayload(
        string? Barcode,
        string? Area,
        Guid? CycleId,
        string? CycleStatus,
        string? StationPoint,
        Guid? PickTaskId,
        Guid? PlaceTaskId,
        Guid? CurrentOpenCycleId,
        string? CurrentOpenBarcode,
        string? CurrentOpenCycleStatus,
        bool WritebackPending);
}

/// <summary>
/// 抓取位（3028 / 3032）到位数据接收确认：写入 DataAck=true。
/// 该步骤必须与 DataReady 读取解耦：先落库本轮数据，再确认接收。
/// </summary>
internal sealed class StationArrivalDataAckHandler(
    IDeviceInteractionLogger? logger = null,
    IInspectionRepository? inspection = null) : IStationOperationHandler
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public string OperationKey => "Conveyor.V1:Operation.StationArrivalDataAck";

    public async ValueTask<SideEffectDispatchResult> HandleAsync(
        DeviceId device,
        DeviceSideEffectDispatch dispatch,
        DeviceIoContext context,
        DispatchEvidence evidence,
        IDeviceIo deviceIo,
        CancellationToken cancellationToken)
    {
        var payload = JsonSerializer.Deserialize<ArrivalAckWriteback>(dispatch.PayloadJson, JsonOptions)
            ?? new ArrivalAckWriteback(null, null, null, null);
        var isAreaB = string.Equals(payload.Area, "Lower", StringComparison.OrdinalIgnoreCase) ||
                      string.Equals(payload.Area, "B", StringComparison.OrdinalIgnoreCase);
        var stationId = isAreaB ? "3032" : "3028";
        var conveyorDevice = new DeviceId(device.Value);
        var ackPoint = isAreaB ? ConveyorProfile.Station3032.DataAck : ConveyorProfile.Station3028.DataAck;

        // 补写路径按历史周期取库，现场箱号可能已更换。必须先分类归属：
        // 只有「DataReady 仍为高、条码新鲜可读且与本轮记录明确不同」才属于真实身份冲突；
        // 条码质量不良、读数失鲜、DataReady 已撤销或周期已终结时，只取消本次过期确认，
        // 不得把正常纸箱误标为换箱或改写已结案/已推进周期状态。
        var ownership = await PickStationChannelHandshake.ClassifyArrivalDataOwnershipAsync(
            deviceIo, conveyorDevice, isAreaB, payload.Barcode, cancellationToken).ConfigureAwait(false);
        if (ownership != PickStationChannelHandshake.ArrivalDataOwnership.Owned)
        {
            if (ownership == PickStationChannelHandshake.ArrivalDataOwnership.IdentityConflict)
            {
                // 身份冲突必须留下可追溯、可处置的痕迹：把本周期阻断并给出中文指引，
                // 复用前端已有的阻断展示通道，避免操作员只能看到「没有任何反应」。
                if (inspection is not null && payload.CycleId is Guid conflictCycleId)
                {
                    var cycle = await inspection
                        .FindArrivalCycleAsync(ArrivalPointKeys.For(payload.ConveyorPoint ?? $"Station{stationId}.PickRequest"), conflictCycleId, cancellationToken)
                        .ConfigureAwait(false);
                    // 只有仍处于「等待数据/等待取料」的有效周期才允许因身份冲突被阻断；
                    // 已进入规划/已派发/已持箱/已结案的周期已经越过数据接收阶段，
                    // 迟到的确认不得再把正在推进的周期改写为 Blocked。
                    if (cycle is not null &&
                        cycle.Status is ArrivalCycleStatus.AwaitingData or ArrivalCycleStatus.AwaitingPick)
                    {
                        var expected = cycle.Version;
                        cycle.Block(
                            "PickArrivalIdentityConflict",
                            $"抓取位 {stationId} 本轮数据属于纸箱「{payload.Barcode}」，但现场读到的箱号不同。" +
                            "已停止数据接收确认，避免把新箱数据误判为已接收。请核对现场实物与纸箱标签，" +
                            "确认后使用「重新采集当前到位数据」完成人工核实恢复。",
                            DateTimeOffset.UtcNow);
                        try
                        {
                            await inspection.UpdateArrivalCycleAsync(cycle, expected, cancellationToken).ConfigureAwait(false);
                        }
                        catch (DomainRuleException)
                        {
                            // 并发推进：保持原状，由编排侧下一轮对账重新判定。
                        }
                    }
                }
                return DeviceIoSideEffectDispatcher.PreDispatchRejected(dispatch,
                    $"抓取位 {stationId} 当前到位箱号与本轮数据接收确认不一致，已停止补写确认。" +
                    "请核对现场纸箱与输送线数据，确认后使用「重新采集当前到位数据」恢复。",
                    "ArrivalDataOwnershipLost");
            }

            var detail = ownership switch
            {
                PickStationChannelHandshake.ArrivalDataOwnership.DataReadyRevoked =>
                    $"抓取位 {stationId} 数据请求（DataReady）已撤销，本次过期确认已取消，未改写原到位周期。",
                PickStationChannelHandshake.ArrivalDataOwnership.DataReadyUnavailable =>
                    $"抓取位 {stationId} 数据请求（DataReady）读取质量不良或失鲜，已暂停本次确认，等待可信数据重试。",
                _ =>
                    $"抓取位 {stationId} 当前条码暂时无法读取或质量不良，已暂停本次确认，等待可信读数重试。",
            };
            // 未派发原因保持确定性终态：不能让长期不可读的确认占住设备待派发队列队首，
            // 由编排侧按重试预算重新生成带新身份的确认信号。
            return DeviceIoSideEffectDispatcher.PreDispatchRejected(dispatch, detail, "ArrivalDataOwnershipLost");
        }

        // 迟到确认不得改写已终结周期：周期已结案、已阻断或已进入持箱/通道释放阶段时，
        // 即使现场仍残留高电平也拒绝写入并保留终态，由后续新周期自己的握手推进。
        if (inspection is not null && payload.CycleId is Guid verifiedCycleId)
        {
            var cycle = await inspection
                .FindArrivalCycleAsync(ArrivalPointKeys.For(payload.ConveyorPoint ?? $"Station{stationId}.PickRequest"), verifiedCycleId, cancellationToken)
                .ConfigureAwait(false);
            if (cycle is null)
            {
                return DeviceIoSideEffectDispatcher.PreDispatchRejected(dispatch,
                    $"抓取位 {stationId} 数据确认对应的到位周期已不可用，已停止过期确认写入。",
                    "ArrivalDataOwnershipLost");
            }
            if (cycle.Status is not (ArrivalCycleStatus.AwaitingData or ArrivalCycleStatus.AwaitingPick))
            {
                var statusLabel = cycle.Status switch
                {
                    ArrivalCycleStatus.Closed => "已结案",
                    ArrivalCycleStatus.Blocked => "已阻断",
                    ArrivalCycleStatus.PickDone => "已完成取料",
                    ArrivalCycleStatus.PickChannelReleased => "通道已释放",
                    ArrivalCycleStatus.Planning => "规划中",
                    ArrivalCycleStatus.PickDispatched => "已派发取料",
                    _ => "终态",
                };
                return DeviceIoSideEffectDispatcher.PreDispatchRejected(dispatch,
                    $"抓取位 {stationId} 本轮到位周期已处于「{statusLabel}」状态，迟到的数据确认已取消，未改变周期状态。",
                    "ArrivalDataOwnershipLost");
            }
        }

        var ackWrite = await deviceIo.WriteAsync(conveyorDevice, ackPoint, true, context, cancellationToken).ConfigureAwait(false);
        evidence.Observe(ackWrite.TransportStatus);

        var succeeded = ackWrite.TransportStatus == DeviceTransportStatus.ProtocolSucceeded;
        logger?.Log(
            conveyorDevice.Value,
            DeviceInteractionType.HandshakeClear,
            InteractionDirection.Outbound,
            succeeded ? InteractionStatus.Success : InteractionStatus.Failed,
            stationId: stationId,
            correlationId: context.CorrelationId,
            barcode: payload.Barcode,
            detail: succeeded
                ? $"{stationId} 数据接收确认已置位"
                : $"{stationId} 数据接收确认写入失败: {ackWrite.TransportStatus}");

        return succeeded
            ? DeviceIoSideEffectDispatcher.Succeeded(dispatch, ackWrite.ProtocolStatus, null)
            : DeviceIoSideEffectDispatcher.FromTransport(dispatch, ackWrite.TransportStatus,
                $"{stationId} 数据接收确认写入失败，请检查设备通信。", ackWrite.ProtocolStatus, ackWrite.FaultKind);
    }

    private sealed record ArrivalAckWriteback(string? Barcode, string? Area, Guid? CycleId, string? ConveyorPoint);
}

/// <summary>
/// 抓取位（3028 / 3032）握手复位：撤销 DataAck 和/或 PickDone。
/// DataReady 与 PickRequest 是两套独立握手，必须分别收尾：
/// 输送线确认接收后会撤销 DataReady，此时只能解除 DataAck，不得结案整个到位周期，
/// 否则取料请求会查到一个已关闭的周期。下一箱必须关联新的到位周期。
/// </summary>
internal sealed class StationArrivalHandshakeResetHandler(
    IDeviceInteractionLogger? logger = null,
    IInspectionRepository? inspection = null) : IStationOperationHandler
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public string OperationKey => "Conveyor.V1:Operation.StationArrivalHandshakeReset";

    public async ValueTask<SideEffectDispatchResult> HandleAsync(
        DeviceId device,
        DeviceSideEffectDispatch dispatch,
        DeviceIoContext context,
        DispatchEvidence evidence,
        IDeviceIo deviceIo,
        CancellationToken cancellationToken)
    {
        var payload = JsonSerializer.Deserialize<ArrivalResetWriteback>(dispatch.PayloadJson, JsonOptions)
            ?? new ArrivalResetWriteback(null, null, null, null);
        var isAreaB = string.Equals(payload.Area, "Lower", StringComparison.OrdinalIgnoreCase) ||
                      string.Equals(payload.Area, "B", StringComparison.OrdinalIgnoreCase);
        var stationId = isAreaB ? "3032" : "3028";
        var conveyorDevice = new DeviceId(device.Value);
        var ackPoint = isAreaB ? ConveyorProfile.Station3032.DataAck : ConveyorProfile.Station3028.DataAck;
        var donePoint = isAreaB ? ConveyorProfile.Station3032.PickDone : ConveyorProfile.Station3028.PickDone;
        var readyPoint = isAreaB ? ConveyorProfile.Station3032.DataReady : ConveyorProfile.Station3028.DataReady;
        var requestPoint = isAreaB ? ConveyorProfile.Station3032.PickRequest : ConveyorProfile.Station3028.PickRequest;
        var stationPoint = ArrivalPointKeys.For(payload.ConveyorPoint ?? requestPoint.Key.Key);

        // 默认两路都复位；按 scope 只解除对应握手。
        var resetDataAck = !string.Equals(payload.Scope, "PickRequest", StringComparison.OrdinalIgnoreCase);
        var resetPickDone = !string.Equals(payload.Scope, "DataReady", StringComparison.OrdinalIgnoreCase);

        // 物理写入前复核归属：旧周期或已过期计划在延迟执行时，现场可能已完成本箱握手并进入下一箱。
        // 若无法证明计划仍属于原周期原握手，必须停止派发，避免清除下一箱的 DataAck/PickDone 输出。
        // 载荷缺少周期号的历史下降沿复位没有周期归属可比对，保留实时电平守卫按 scope 执行幂等复位；
        // 实时电平读数不可信（非 Good/Fresh）时不能证明新一轮尚未开始，一律 fail-closed。
        if (inspection is not null && payload.CycleId is Guid cycleId)
        {
            var cycle = await inspection.FindArrivalCycleAsync(stationPoint, cycleId, cancellationToken)
                .ConfigureAwait(false);
            if (cycle is null)
            {
                return DeviceIoSideEffectDispatcher.PreDispatchRejected(dispatch,
                    $"抓取位 {stationId} 复位计划对应的到位周期已不可用，已按过期复位停止派发，避免清除当前握手输出。" +
                    "请核对现场纸箱与输送线握手状态。",
                    "StaleArrivalHandshakeReset");
            }
            var openCycle = await inspection.FindOpenArrivalCycleAsync(stationPoint, cancellationToken)
                .ConfigureAwait(false);
            if (openCycle is not null && openCycle.CycleId != cycleId)
            {
                return DeviceIoSideEffectDispatcher.PreDispatchRejected(dispatch,
                    $"抓取位 {stationId} 已有新的到位周期，旧的复位计划已过期并停止派发，避免清除下一箱的握手输出。" +
                    "请核对当前纸箱与输送线握手状态。",
                    "StaleArrivalHandshakeReset");
            }
        }

        var fresh = new DeviceIoOptions { ReadMode = ReadMode.RequireFresh };
        if (resetDataAck)
        {
            // DataAck 复位只应在 DataReady 已撤销时执行；若已重新为高，说明新一轮数据握手已开始。
            var ready = await deviceIo.ReadAsync(conveyorDevice, readyPoint, fresh, cancellationToken)
                .ConfigureAwait(false);
            if (ready is not { Quality: DeviceQuality.Good, Freshness: DeviceFreshness.Fresh })
            {
                return DeviceIoSideEffectDispatcher.PreDispatchRejected(dispatch,
                    $"抓取位 {stationId} 数据请求（DataReady）读数不可用，无法证明旧复位仍属于原握手，已暂停复位。请检查设备通信后重试。",
                    "StaleArrivalHandshakeReset");
            }
            if (ready is { Quality: DeviceQuality.Good, Freshness: DeviceFreshness.Fresh, Value: true })
            {
                return DeviceIoSideEffectDispatcher.PreDispatchRejected(dispatch,
                    $"抓取位 {stationId} 数据请求（DataReady）已重新升为高电平，旧的复位计划已过期并停止派发，避免清除当前确认标志。" +
                    "请核对当前纸箱与输送线握手状态。",
                    "StaleArrivalHandshakeReset");
            }
        }
        if (resetPickDone)
        {
            // PickDone 复位只应在取料请求已撤销后执行；若请求重新为高，说明新一轮取料握手已开始。
            var request = await deviceIo.ReadAsync(conveyorDevice, requestPoint, fresh, cancellationToken)
                .ConfigureAwait(false);
            if (request is not { Quality: DeviceQuality.Good, Freshness: DeviceFreshness.Fresh })
            {
                return DeviceIoSideEffectDispatcher.PreDispatchRejected(dispatch,
                    $"抓取位 {stationId} 取料请求（PickRequest）读数不可用，无法证明旧复位仍属于原握手，已暂停复位。请检查设备通信后重试。",
                    "StaleArrivalHandshakeReset");
            }
            if (request is { Quality: DeviceQuality.Good, Freshness: DeviceFreshness.Fresh, Value: true })
            {
                return DeviceIoSideEffectDispatcher.PreDispatchRejected(dispatch,
                    $"抓取位 {stationId} 取料请求（PickRequest）已重新升为高电平，旧的复位计划已过期并停止派发，避免清除当前取料完成标志。" +
                    "请核对当前纸箱与输送线握手状态。",
                    "StaleArrivalHandshakeReset");
            }
        }

        var ackStatus = DeviceTransportStatus.ProtocolSucceeded;
        var doneStatus = DeviceTransportStatus.ProtocolSucceeded;
        string? ackProtocol = null;
        string? doneProtocol = null;
        DeviceIoFaultKind? ackFault = null;
        DeviceIoFaultKind? doneFault = null;

        if (resetDataAck)
        {
            var ackWrite = await deviceIo.WriteAsync(conveyorDevice, ackPoint, false, context, cancellationToken).ConfigureAwait(false);
            evidence.Observe(ackWrite.TransportStatus);
            ackStatus = ackWrite.TransportStatus;
            ackProtocol = ackWrite.ProtocolStatus;
            ackFault = ackWrite.FaultKind;
        }
        if (resetPickDone)
        {
            var doneWrite = await deviceIo.WriteAsync(conveyorDevice, donePoint, false, context, cancellationToken).ConfigureAwait(false);
            evidence.Observe(doneWrite.TransportStatus);
            doneStatus = doneWrite.TransportStatus;
            doneProtocol = doneWrite.ProtocolStatus;
            doneFault = doneWrite.FaultKind;
        }

        var succeeded = ackStatus == DeviceTransportStatus.ProtocolSucceeded
            && doneStatus == DeviceTransportStatus.ProtocolSucceeded;
        logger?.Log(
            conveyorDevice.Value,
            DeviceInteractionType.HandshakeClear,
            InteractionDirection.Outbound,
            succeeded ? InteractionStatus.Success : InteractionStatus.Failed,
            stationId: stationId,
            correlationId: context.CorrelationId,
            barcode: payload.Barcode,
            detail: succeeded
                ? $"{stationId} 握手已复位（DataAck={resetDataAck}, PickDone={resetPickDone}）"
                : $"{stationId} 握手复位未全部成功: DataAck={ackStatus}, PickDone={doneStatus}");

        if (ackStatus != DeviceTransportStatus.ProtocolSucceeded)
        {
            return DeviceIoSideEffectDispatcher.FromTransport(dispatch, ackStatus,
                $"{stationId} 数据接收标志复位失败，请检查设备通信。", ackProtocol, ackFault);
        }
        return doneStatus == DeviceTransportStatus.ProtocolSucceeded
            ? DeviceIoSideEffectDispatcher.Succeeded(dispatch, doneProtocol, null)
            : DeviceIoSideEffectDispatcher.FromTransport(dispatch, doneStatus,
                $"{stationId} 取料完成标志复位失败，请检查设备通信。", doneProtocol, doneFault);
    }

    private sealed record ArrivalResetWriteback(
        string? Barcode,
        string? Area,
        string? Scope,
        Guid? CycleId = null,
        string? ConveyorPoint = null);
}

/// <summary>
/// 人工确认后的抓取位当前到位数据重新采集：
/// 读取新鲜 DataReady、条码、毛净重、箱规、品质字段并返回原始读数，
/// 由编排侧派生新周期并写回 DataAck；用于「身份冲突且 DataReady 持续高电平无新上升沿」的恢复。
/// 任一读数不可用或质量不良均返回远端失败，不写确认、不猜测数据。
/// </summary>
internal sealed class StationPickArrivalRecollectHandler(
    IDeviceInteractionLogger? logger = null,
    IInspectionRepository? inspection = null) : IStationOperationHandler
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public string OperationKey => "Conveyor.V1:Operation.RecollectPickArrival";

    public async ValueTask<SideEffectDispatchResult> HandleAsync(
        DeviceId device,
        DeviceSideEffectDispatch dispatch,
        DeviceIoContext context,
        DispatchEvidence evidence,
        IDeviceIo deviceIo,
        CancellationToken cancellationToken)
    {
        var payload = JsonSerializer.Deserialize<RecollectRequestPayload>(dispatch.PayloadJson, JsonOptions);
        if (payload is null || payload.NewCycleId is null || payload.SupersedesCycleId is null ||
            payload.Area is not ("Upper" or "Lower" or "A" or "B"))
        {
            return DeviceIoSideEffectDispatcher.PreDispatchRejected(dispatch,
                "重新采集抓取位到位数据载荷缺少有效周期或执行区，已停止采集。请刷新页面后重试。",
                "InvalidSideEffectPayload");
        }
        var isAreaB = string.Equals(payload.Area, "Lower", StringComparison.OrdinalIgnoreCase) ||
                      string.Equals(payload.Area, "B", StringComparison.OrdinalIgnoreCase);
        var stationId = isAreaB ? "3032" : "3028";
        var conveyorDevice = new DeviceId(device.Value);
        // 人工重采计划可能因队列延迟在旧矛盾周期被其他链路处置后才执行：
        // 写入前复核被替换周期仍是身份冲突阻断态且当前没有其他活动周期，防止误建重复周期。
        if (inspection is not null)
        {
            var stationPoint = payload.StationPoint ?? $"Station{stationId}.Arrival";
            var superseded = await inspection
                .FindArrivalCycleAsync(stationPoint, payload.SupersedesCycleId.Value, cancellationToken)
                .ConfigureAwait(false);
            if (superseded is null ||
                superseded.Status != ArrivalCycleStatus.Blocked ||
                !string.Equals(superseded.BlockedReason, "PickArrivalIdentityConflict", StringComparison.Ordinal) ||
                superseded.Area != (isAreaB ? PalletRoute.Lower : PalletRoute.Upper))
            {
                return DeviceIoSideEffectDispatcher.PreDispatchRejected(dispatch,
                    $"抓取位 {stationId} 的旧身份冲突周期已不再处于可重新采集的阻断状态，已停止重新采集。请刷新过站记录后按最新提示处置。",
                    "StalePickArrivalRecollect");
            }
            var active = await inspection.FindOpenArrivalCycleAsync(stationPoint, cancellationToken).ConfigureAwait(false);
            if (active is not null)
            {
                return DeviceIoSideEffectDispatcher.PreDispatchRejected(dispatch,
                    $"抓取位 {stationId} 当前已有活动到位周期，已停止重复重新采集。请刷新过站记录后按最新提示处置。",
                    "StalePickArrivalRecollect");
            }
        }
        var fresh = new DeviceIoOptions { ReadMode = ReadMode.RequireFresh };
        var readyPoint = isAreaB ? ConveyorProfile.Station3032.DataReady : ConveyorProfile.Station3028.DataReady;
        var barcodePoint = isAreaB ? ConveyorProfile.Station3032.Barcode : ConveyorProfile.Station3028.Barcode;
        var grossPoint = isAreaB ? ConveyorProfile.Station3032.GrossWeight : ConveyorProfile.Station3028.GrossWeight;
        var netPoint = isAreaB ? ConveyorProfile.Station3032.NetWeight : ConveyorProfile.Station3028.NetWeight;
        var lengthPoint = isAreaB ? ConveyorProfile.Station3032.BoxLength : ConveyorProfile.Station3028.BoxLength;
        var widthPoint = isAreaB ? ConveyorProfile.Station3032.BoxWidth : ConveyorProfile.Station3028.BoxWidth;
        var heightPoint = isAreaB ? ConveyorProfile.Station3032.BoxHeight : ConveyorProfile.Station3028.BoxHeight;

        try
        {
            var ready = await deviceIo.ReadAsync(conveyorDevice, readyPoint, fresh, cancellationToken).ConfigureAwait(false);
            if (ready is not { Quality: DeviceQuality.Good, Freshness: DeviceFreshness.Fresh, Value: true })
            {
                return DeviceIoSideEffectDispatcher.FromTransport(dispatch, DeviceTransportStatus.ProtocolRejected,
                    $"抓取位 {stationId} 数据请求（DataReady）未保持新鲜高电平，无法重新采集当前纸箱数据。请核对现场纸箱与输送线信号后重试。",
                    "PickArrivalNotReady", DeviceIoFaultKind.RemoteFailed);
            }
            var barcodeRead = await deviceIo.ReadAsync(conveyorDevice, barcodePoint, fresh, cancellationToken).ConfigureAwait(false);
            if (barcodeRead is not { Quality: DeviceQuality.Good, Freshness: DeviceFreshness.Fresh, Value: string rawBarcode } ||
                string.IsNullOrWhiteSpace(rawBarcode))
            {
                return DeviceIoSideEffectDispatcher.FromTransport(dispatch, DeviceTransportStatus.ProtocolRejected,
                    $"抓取位 {stationId} 当前条码无法读取或质量不良，已停止重新采集。请检查纸箱标签与读码器后重试。",
                    "PickArrivalBarcodeUnavailable", DeviceIoFaultKind.RemoteFailed);
            }
            var gross = await ReadFloatAsync(deviceIo, conveyorDevice, grossPoint, fresh, cancellationToken).ConfigureAwait(false);
            var net = await ReadFloatAsync(deviceIo, conveyorDevice, netPoint, fresh, cancellationToken).ConfigureAwait(false);
            var length = await ReadFloatAsync(deviceIo, conveyorDevice, lengthPoint, fresh, cancellationToken).ConfigureAwait(false);
            var width = await ReadFloatAsync(deviceIo, conveyorDevice, widthPoint, fresh, cancellationToken).ConfigureAwait(false);
            var height = await ReadFloatAsync(deviceIo, conveyorDevice, heightPoint, fresh, cancellationToken).ConfigureAwait(false);
            short? qualityFlag = null;
            if (isAreaB)
            {
                var quality = await deviceIo.ReadAsync(conveyorDevice, ConveyorProfile.Station3032.QualityFlag, fresh, cancellationToken).ConfigureAwait(false);
                if (quality is { Quality: DeviceQuality.Good, Freshness: DeviceFreshness.Fresh })
                {
                    qualityFlag = quality.Value;
                }
            }
            if (gross is not > 0 || net is not >= 0 ||
                length is not > 0 || width is not > 0 || height is not > 0 ||
                (isAreaB && qualityFlag is not (1 or 2)))
            {
                return DeviceIoSideEffectDispatcher.FromTransport(dispatch, DeviceTransportStatus.ProtocolRejected,
                    $"抓取位 {stationId} 当前毛净重、箱规或品质读数不完整，无法建立新到位数据。请核对输送线数据后重试。",
                    "PickArrivalDataIncomplete", DeviceIoFaultKind.RemoteFailed);
            }
            var reading = JsonSerializer.Serialize(new PickArrivalRecollectReading(
                rawBarcode.Trim(), gross.Value, net.Value, length.Value, width.Value, height.Value, qualityFlag), JsonOptions);
            logger?.Log(conveyorDevice.Value, DeviceInteractionType.IoPointRead, InteractionDirection.Inbound,
                InteractionStatus.Success, stationId: stationId, correlationId: context.CorrelationId,
                barcode: rawBarcode.Trim(), detail: $"{stationId} 人工确认重新采集到位数据成功");
            return DeviceIoSideEffectDispatcher.Succeeded(dispatch, null, reading);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (DeviceIoException)
        {
            return DeviceIoSideEffectDispatcher.FromTransport(dispatch, DeviceTransportStatus.ProtocolRejected,
                $"抓取位 {stationId} 当前数据读取失败，已停止重新采集。请检查设备通信后重试。",
                "PickArrivalIoFailed", DeviceIoFaultKind.RemoteFailed);
        }
    }

    private static async ValueTask<decimal?> ReadFloatAsync(
        IDeviceIo deviceIo, DeviceId device, DevicePoint<float> point, DeviceIoOptions fresh, CancellationToken cancellationToken)
    {
        var read = await deviceIo.ReadAsync(device, point, fresh, cancellationToken).ConfigureAwait(false);
        return read is { Quality: DeviceQuality.Good, Freshness: DeviceFreshness.Fresh, Value: float value } &&
               float.IsFinite(value)
            ? (decimal)value
            : null;
    }

    private sealed record RecollectRequestPayload(
        string? Barcode,
        string? Area,
        Guid? NewCycleId,
        Guid? SupersedesCycleId,
        string? StationPoint);

    private sealed record PickArrivalRecollectReading(
        string Barcode,
        decimal GrossWeightKg,
        decimal NetWeightKg,
        decimal BoxLengthMm,
        decimal BoxWidthMm,
        decimal BoxHeightMm,
        short? ArrivalQualityFlag);
}
