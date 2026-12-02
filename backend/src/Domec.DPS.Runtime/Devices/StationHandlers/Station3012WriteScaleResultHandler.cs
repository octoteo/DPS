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
        short qualityFlag = 2; // 默认 NG 防御

        using (var doc = JsonDocument.Parse(dispatch.PayloadJson))
        {
            var root = doc.RootElement;
            if (root.TryGetProperty("qualityFlag", out var qfProp) && qfProp.ValueKind == JsonValueKind.Number)
            {
                qualityFlag = qfProp.GetInt16();
            }
            else if (root.TryGetProperty("decision", out var dProp) && dProp.ValueKind == JsonValueKind.String)
            {
                qualityFlag = string.Equals(dProp.GetString(), "Continue", StringComparison.OrdinalIgnoreCase) ? (short)1 : (short)2;
            }
        }

        var conveyorDevice = string.Equals(device.Value, "CONVEYOR-01", StringComparison.OrdinalIgnoreCase)
            ? device
            : new DeviceId("CONVEYOR-01");

        // 1. 数据先行：仅写入品质标志（毛重/净重已由 3011 扫码阶段写入，3012 不再覆盖）
        await deviceIo.WriteAsync(conveyorDevice, ConveyorProfile.Station3012.QualityFlag, qualityFlag, context, cancellationToken).ConfigureAwait(false);

        // 2. 标志在后：置位 ScaleDone 完成标志
        var doneWrite = await deviceIo.WriteAsync(conveyorDevice, ConveyorProfile.Station3012.ScaleDone, true, context, cancellationToken).ConfigureAwait(false);

        logger?.Log(
            conveyorDevice.Value,
            DeviceInteractionType.ResultWriteback,
            InteractionDirection.Outbound,
            doneWrite.TransportStatus == DeviceTransportStatus.ProtocolSucceeded ? InteractionStatus.Success : InteractionStatus.Failed,
            stationId: "3012",
            payloadSummary: $"{{\"flag\":{qualityFlag}}}",
            detail: $"3012 称重结果写回 ({doneWrite.TransportStatus})");

        return doneWrite.TransportStatus == DeviceTransportStatus.ProtocolSucceeded
            ? DeviceIoSideEffectDispatcher.Succeeded(dispatch, doneWrite.ProtocolStatus, null)
            : DeviceIoSideEffectDispatcher.FromTransport(dispatch, doneWrite.TransportStatus, $"Station3012 write ended with status {doneWrite.TransportStatus}.", doneWrite.ProtocolStatus, doneWrite.FaultKind);
    }
}
