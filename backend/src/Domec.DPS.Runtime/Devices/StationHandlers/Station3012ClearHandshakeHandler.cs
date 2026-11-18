using System;
using System.Threading;
using System.Threading.Tasks;
using Domec.DPS.Application.Commands;
using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Communication.Abstractions.Io;
using Domec.DPS.Runtime.Devices;

namespace Domec.DPS.Runtime.Devices.StationHandlers;

/// <summary>
/// 3012 握手清零复位处理器（将 ScaleDone 置为 false）。
/// </summary>
internal sealed class Station3012ClearHandshakeHandler : IStationOperationHandler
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

        return doneWrite.TransportStatus == DeviceTransportStatus.ProtocolSucceeded
            ? DeviceIoSideEffectDispatcher.Succeeded(dispatch, doneWrite.ProtocolStatus, null)
            : DeviceIoSideEffectDispatcher.FromTransport(dispatch, doneWrite.TransportStatus, $"Station3012 clear ended with status {doneWrite.TransportStatus}.", doneWrite.ProtocolStatus, doneWrite.FaultKind);
    }
}
