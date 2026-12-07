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
/// 3012 握手清零复位处理器（将 ScaleDone 置为 false）。
/// </summary>
internal sealed class Station3012ClearHandshakeHandler(IDeviceInteractionLogger? logger = null) : IStationOperationHandler
{
    public string OperationKey => "Conveyor.V1:Operation.Station3012ClearHandshake";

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

        var doneWrite = await deviceIo.WriteAsync(conveyorDevice, ConveyorProfile.Station3012.ScaleDone, false, context, cancellationToken).ConfigureAwait(false);
        var qualityWrite = await deviceIo.WriteAsync(conveyorDevice, ConveyorProfile.Station3012.QualityFlag, (short)0, context, cancellationToken).ConfigureAwait(false);
        var grossWrite = await deviceIo.WriteAsync(conveyorDevice, ConveyorProfile.Station3012.GrossWeight, 0.0f, context, cancellationToken).ConfigureAwait(false);
        var netWrite = await deviceIo.WriteAsync(conveyorDevice, ConveyorProfile.Station3012.NetWeight, 0.0f, context, cancellationToken).ConfigureAwait(false);
        var succeeded = doneWrite.TransportStatus == DeviceTransportStatus.ProtocolSucceeded
            && qualityWrite.TransportStatus == DeviceTransportStatus.ProtocolSucceeded
            && grossWrite.TransportStatus == DeviceTransportStatus.ProtocolSucceeded
            && netWrite.TransportStatus == DeviceTransportStatus.ProtocolSucceeded;

        logger?.Log(
            conveyorDevice.Value,
            DeviceInteractionType.HandshakeClear,
            InteractionDirection.Outbound,
            succeeded ? InteractionStatus.Success : InteractionStatus.Failed,
            stationId: "3012",
            correlationId: string.IsNullOrWhiteSpace(context.CorrelationId) ? null : context.CorrelationId,
            detail: succeeded
                ? "3012 称重完成、不良品标识、毛重和净重已复位"
                : "3012 称重复位未全部成功，请检查各点位写入记录");

        return succeeded
            ? DeviceIoSideEffectDispatcher.Succeeded(dispatch, doneWrite.ProtocolStatus, null)
            : DeviceIoSideEffectDispatcher.FromTransport(dispatch, doneWrite.TransportStatus, $"Station3012 clear ended with status {doneWrite.TransportStatus}.", doneWrite.ProtocolStatus, doneWrite.FaultKind);
    }
}
