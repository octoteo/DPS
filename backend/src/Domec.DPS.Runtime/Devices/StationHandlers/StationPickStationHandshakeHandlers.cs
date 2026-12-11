using System;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Domec.DPS.Application.Commands;
using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Communication.Abstractions.Io;
using Domec.DPS.Domain.Devices;
using Domec.DPS.Runtime.Devices;
using Domec.DPS.Runtime.Devices.InteractionLogs;

namespace Domec.DPS.Runtime.Devices.StationHandlers;

/// <summary>
/// 抓取位（3028 / 3032）取料完成回写：先写不良品标识，最后写 PickDone 提交标志。
/// 该回写只在机械手持箱事实提交之后触发，避免输送线在机器人真正夹稳之前放行。
/// </summary>
internal sealed class StationPickDoneWritebackHandler(IDeviceInteractionLogger? logger = null) : IStationOperationHandler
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
            ?? new PickDoneWriteback(null, null, null, null);
        var isAreaB = string.Equals(payload.Area, "Lower", StringComparison.OrdinalIgnoreCase) ||
                      string.Equals(payload.Area, "B", StringComparison.OrdinalIgnoreCase);
        var stationId = isAreaB ? "3032" : "3028";
        var conveyorDevice = new DeviceId(device.Value);
        var qualityFlag = string.Equals(payload.Decision, "Ok", StringComparison.OrdinalIgnoreCase) ? (short)1 : (short)2;

        var qualityPoint = isAreaB ? ConveyorProfile.Station3032.WriteQualityFlag : ConveyorProfile.Station3028.QualityFlag;
        var pickDonePoint = isAreaB ? ConveyorProfile.Station3032.PickDone : ConveyorProfile.Station3028.PickDone;

        // 1. 数据先行：先写品质标识
        var qualityWrite = await deviceIo.WriteAsync(conveyorDevice, qualityPoint, qualityFlag, context, cancellationToken).ConfigureAwait(false);
        evidence.Observe(qualityWrite.TransportStatus);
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
        var doneWrite = await deviceIo.WriteAsync(conveyorDevice, pickDonePoint, true, context, cancellationToken).ConfigureAwait(false);
        evidence.Observe(doneWrite.TransportStatus);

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

        return succeeded
            ? DeviceIoSideEffectDispatcher.Succeeded(dispatch, doneWrite.ProtocolStatus, null)
            : DeviceIoSideEffectDispatcher.FromTransport(dispatch, doneWrite.TransportStatus,
                $"{stationId} 取料完成标志写入失败，请检查设备通信。", doneWrite.ProtocolStatus, doneWrite.FaultKind);
    }

    private sealed record PickDoneWriteback(string? Barcode, string? Area, string? Decision, string? RejectReason);
}

/// <summary>
/// 抓取位（3028 / 3032）到位数据接收确认：写入 DataAck=true。
/// 该步骤必须与 DataReady 读取解耦：先落库本轮数据，再确认接收。
/// </summary>
internal sealed class StationArrivalDataAckHandler(IDeviceInteractionLogger? logger = null) : IStationOperationHandler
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
            ?? new ArrivalAckWriteback(null, null);
        var isAreaB = string.Equals(payload.Area, "Lower", StringComparison.OrdinalIgnoreCase) ||
                      string.Equals(payload.Area, "B", StringComparison.OrdinalIgnoreCase);
        var stationId = isAreaB ? "3032" : "3028";
        var conveyorDevice = new DeviceId(device.Value);
        var ackPoint = isAreaB ? ConveyorProfile.Station3032.DataAck : ConveyorProfile.Station3028.DataAck;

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

    private sealed record ArrivalAckWriteback(string? Barcode, string? Area);
}

/// <summary>
/// 抓取位（3028 / 3032）握手复位：撤销 DataAck 和/或 PickDone。
/// DataReady 与 PickRequest 是两套独立握手，必须分别收尾：
/// 输送线确认接收后会撤销 DataReady，此时只能解除 DataAck，不得结案整个到位周期，
/// 否则取料请求会查到一个已关闭的周期。下一箱必须关联新的到位周期。
/// </summary>
internal sealed class StationArrivalHandshakeResetHandler(IDeviceInteractionLogger? logger = null) : IStationOperationHandler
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
            ?? new ArrivalResetWriteback(null, null, null);
        var isAreaB = string.Equals(payload.Area, "Lower", StringComparison.OrdinalIgnoreCase) ||
                      string.Equals(payload.Area, "B", StringComparison.OrdinalIgnoreCase);
        var stationId = isAreaB ? "3032" : "3028";
        var conveyorDevice = new DeviceId(device.Value);
        var ackPoint = isAreaB ? ConveyorProfile.Station3032.DataAck : ConveyorProfile.Station3028.DataAck;
        var donePoint = isAreaB ? ConveyorProfile.Station3032.PickDone : ConveyorProfile.Station3028.PickDone;

        // 默认两路都复位；按 scope 只解除对应握手。
        var resetDataAck = !string.Equals(payload.Scope, "PickRequest", StringComparison.OrdinalIgnoreCase);
        var resetPickDone = !string.Equals(payload.Scope, "DataReady", StringComparison.OrdinalIgnoreCase);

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

    private sealed record ArrivalResetWriteback(string? Barcode, string? Area, string? Scope);
}
