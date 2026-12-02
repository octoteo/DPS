using System;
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
/// 3011 握手清零复位处理器（将 ScanDone 与 ScanFailed 置为 false）。
/// </summary>
internal sealed class Station3011ClearHandshakeHandler(IDeviceInteractionLogger? logger = null) : IStationOperationHandler
{
    public string OperationKey => "Conveyor.V1:Operation.Station3011ClearHandshake";

    public async ValueTask<SideEffectDispatchResult> HandleAsync(
        DeviceId device,
        DeviceSideEffectDispatch dispatch,
        DeviceIoContext context,
        DispatchEvidence evidence,
        IDeviceIo deviceIo,
        CancellationToken cancellationToken)
    {
        var conveyorDevice = string.Equals(device.Value, "CONVEYOR-01", StringComparison.OrdinalIgnoreCase)
            ? device
            : new DeviceId("CONVEYOR-01");

        var doneWrite = await deviceIo.WriteAsync(conveyorDevice, ConveyorProfile.Station3011.ScanDone, false, context, cancellationToken).ConfigureAwait(false);
        var failedWrite = await deviceIo.WriteAsync(conveyorDevice, ConveyorProfile.Station3011.ScanFailed, false, context, cancellationToken).ConfigureAwait(false);
        var allSucceeded = doneWrite.TransportStatus == DeviceTransportStatus.ProtocolSucceeded
            && failedWrite.TransportStatus == DeviceTransportStatus.ProtocolSucceeded;

        logger?.Log(
            conveyorDevice.Value,
            DeviceInteractionType.HandshakeClear,
            InteractionDirection.Outbound,
            allSucceeded ? InteractionStatus.Success : InteractionStatus.Failed,
            stationId: "3011",
            correlationId: string.IsNullOrWhiteSpace(context.CorrelationId) ? null : context.CorrelationId,
            detail: allSucceeded
                ? "3011 扫码完成/失败标志清零复位 (ScanDone=false, ScanFailed=false)"
                : $"3011 扫码标志清零失败: ScanDone={doneWrite.TransportStatus}, ScanFailed={failedWrite.TransportStatus}");

        if (doneWrite.TransportStatus != DeviceTransportStatus.ProtocolSucceeded)
        {
            return DeviceIoSideEffectDispatcher.FromTransport(dispatch, doneWrite.TransportStatus, $"Station3011 clear ScanDone ended with status {doneWrite.TransportStatus}.", doneWrite.ProtocolStatus, doneWrite.FaultKind);
        }

        return failedWrite.TransportStatus == DeviceTransportStatus.ProtocolSucceeded
            ? DeviceIoSideEffectDispatcher.Succeeded(dispatch, failedWrite.ProtocolStatus, null)
            : DeviceIoSideEffectDispatcher.FromTransport(dispatch, failedWrite.TransportStatus, $"Station3011 clear ended with status {failedWrite.TransportStatus}.", failedWrite.ProtocolStatus, failedWrite.FaultKind);
    }
}
