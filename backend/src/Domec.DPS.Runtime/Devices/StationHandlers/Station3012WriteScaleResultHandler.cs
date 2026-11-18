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
/// 3012 称重结果写回处理器（先写毛重、净重、良品标识，后写称重完成标志）。
/// </summary>
internal sealed class Station3012WriteScaleResultHandler(IDeviceInteractionLogger? logger = null) : IStationOperationHandler
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public string OperationKey => "Conveyor.V1:Operation.Station3012WriteScaleResult";

    public async ValueTask<SideEffectDispatchResult> HandleAsync(
        DeviceId device,
        DeviceSideEffectDispatch dispatch,
        DeviceIoContext context,
        DispatchEvidence evidence,
        IDeviceIo deviceIo,
        CancellationToken cancellationToken)
    {
        double gross = 0.0;
        double net = 0.0;
        int qualityFlag = 2; // 默认 NG 防御

        using (var doc = JsonDocument.Parse(dispatch.PayloadJson))
        {
            var root = doc.RootElement;
            if (root.TryGetProperty("grossWeight", out var gProp))
            {
                gross = gProp.GetDouble();
            }
            if (root.TryGetProperty("netWeight", out var nProp))
            {
                net = nProp.GetDouble();
            }
            else
            {
                net = gross;
            }

            if (root.TryGetProperty("qualityFlag", out var qfProp))
            {
                qualityFlag = qfProp.GetInt32();
            }
            else if (root.TryGetProperty("decision", out var dProp))
            {
                qualityFlag = string.Equals(dProp.GetString(), "Continue", StringComparison.OrdinalIgnoreCase) ? 1 : 2;
            }
        }

        var conveyorDevice = string.Equals(device.Value, "CONVEYOR-01", StringComparison.OrdinalIgnoreCase)
            ? device
            : new DeviceId("CONVEYOR-01");

        // 1. 数据先行：写入毛重、净重、品质标志
        await deviceIo.WriteAsync(conveyorDevice, ConveyorProfile.Station3012.GrossWeight, gross, context, cancellationToken).ConfigureAwait(false);
        await deviceIo.WriteAsync(conveyorDevice, ConveyorProfile.Station3012.NetWeight, net, context, cancellationToken).ConfigureAwait(false);
        await deviceIo.WriteAsync(conveyorDevice, ConveyorProfile.Station3012.QualityFlag, qualityFlag, context, cancellationToken).ConfigureAwait(false);

        // 2. 标志在后：置位 ScaleDone 完成标志
        var doneWrite = await deviceIo.WriteAsync(conveyorDevice, ConveyorProfile.Station3012.ScaleDone, true, context, cancellationToken).ConfigureAwait(false);

        logger?.Log(
            conveyorDevice.Value,
            DeviceInteractionType.ResultWriteback,
            InteractionDirection.Outbound,
            doneWrite.TransportStatus == DeviceTransportStatus.ProtocolSucceeded ? InteractionStatus.Success : InteractionStatus.Failed,
            stationId: "3012",
            payloadSummary: $"{{\"gross\":{gross},\"net\":{net},\"flag\":{qualityFlag}}}",
            detail: $"3012 称重结果写回 ({doneWrite.TransportStatus})");

        return doneWrite.TransportStatus == DeviceTransportStatus.ProtocolSucceeded
            ? DeviceIoSideEffectDispatcher.Succeeded(dispatch, doneWrite.ProtocolStatus, null)
            : DeviceIoSideEffectDispatcher.FromTransport(dispatch, doneWrite.TransportStatus, $"Station3012 write ended with status {doneWrite.TransportStatus}.", doneWrite.ProtocolStatus, doneWrite.FaultKind);
    }
}
