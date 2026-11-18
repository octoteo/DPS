using System;
using System.Threading;
using System.Threading.Tasks;
using Domec.DPS.Application.Commands;
using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Communication.Abstractions.Io;
using Domec.DPS.Runtime.Devices;

namespace Domec.DPS.Runtime.Devices.StationHandlers;

/// <summary>
/// 3011 握手清零复位处理器（将 ScanDone 与 ScanFailed 置为 false）。
/// </summary>
internal sealed class Station3011ClearHandshakeHandler : IStationOperationHandler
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

        await deviceIo.WriteAsync(conveyorDevice, ConveyorProfile.Station3011.ScanDone, false, context, cancellationToken).ConfigureAwait(false);
        var failedWrite = await deviceIo.WriteAsync(conveyorDevice, ConveyorProfile.Station3011.ScanFailed, false, context, cancellationToken).ConfigureAwait(false);

        return failedWrite.TransportStatus == DeviceTransportStatus.ProtocolSucceeded
            ? DeviceIoSideEffectDispatcher.Succeeded(dispatch, failedWrite.ProtocolStatus, null)
            : DeviceIoSideEffectDispatcher.FromTransport(dispatch, failedWrite.TransportStatus, $"Station3011 clear ended with status {failedWrite.TransportStatus}.", failedWrite.ProtocolStatus, failedWrite.FaultKind);
    }
}
