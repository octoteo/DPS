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
        string barcode = string.Empty;
        string reason = string.Empty;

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
            if (root.TryGetProperty("barcode", out var bProp) && bProp.ValueKind == JsonValueKind.String)
            {
                barcode = bProp.GetString()?.Trim() ?? string.Empty;
            }
            if (root.TryGetProperty("reason", out var rProp) && rProp.ValueKind == JsonValueKind.String)
            {
                reason = rProp.GetString() ?? string.Empty;
            }
        }

        var conveyorDevice = string.Equals(device.Value, "CONVEYOR-01", StringComparison.OrdinalIgnoreCase)
            ? device
            : new DeviceId("CONVEYOR-01");

        // 1. 数据先行：仅写入品质标志（毛重/净重已由 3011 扫码阶段写入，3012 不再覆盖）
        var flagWrite = await deviceIo.WriteAsync(conveyorDevice, ConveyorProfile.Station3012.QualityFlag, qualityFlag, context, cancellationToken).ConfigureAwait(false);

        // 2. 标志在后：置位 ScaleDone 完成标志
        var doneWrite = await deviceIo.WriteAsync(conveyorDevice, ConveyorProfile.Station3012.ScaleDone, true, context, cancellationToken).ConfigureAwait(false);

        var allSucceeded = flagWrite.TransportStatus == DeviceTransportStatus.ProtocolSucceeded
            && doneWrite.TransportStatus == DeviceTransportStatus.ProtocolSucceeded;
        var label = qualityFlag == 1 ? "OK(1)" : "NG(2)";
        var correlationId = string.IsNullOrWhiteSpace(barcode) ? null : barcode;

        logger?.Log(
            conveyorDevice.Value,
            DeviceInteractionType.ResultWriteback,
            InteractionDirection.Outbound,
            allSucceeded ? InteractionStatus.Success : InteractionStatus.Failed,
            stationId: "3012",
            correlationId: context.CorrelationId,
            barcode: correlationId,
            payloadSummary: JsonSerializer.Serialize(new
            {
                barcode = correlationId,
                flag = qualityFlag,
                flagStatus = flagWrite.TransportStatus.ToString(),
                doneStatus = doneWrite.TransportStatus.ToString(),
                reason = string.IsNullOrWhiteSpace(reason) ? null : reason,
            }, JsonOptions),
            detail: allSucceeded
                ? $"3012 称重结果写回 [{label}] ({doneWrite.TransportStatus}){(string.IsNullOrWhiteSpace(reason) ? string.Empty : $": {reason}")}"
                : $"3012 称重结果写回失败 [{label}]: QualityFlag={flagWrite.TransportStatus}, ScaleDone={doneWrite.TransportStatus}");

        if (flagWrite.TransportStatus != DeviceTransportStatus.ProtocolSucceeded)
        {
            return DeviceIoSideEffectDispatcher.FromTransport(dispatch, flagWrite.TransportStatus, $"Station3012 QualityFlag write ended with status {flagWrite.TransportStatus}.", flagWrite.ProtocolStatus, flagWrite.FaultKind);
        }

        return doneWrite.TransportStatus == DeviceTransportStatus.ProtocolSucceeded
            ? DeviceIoSideEffectDispatcher.Succeeded(dispatch, doneWrite.ProtocolStatus, null)
            : DeviceIoSideEffectDispatcher.FromTransport(dispatch, doneWrite.TransportStatus, $"Station3012 write ended with status {doneWrite.TransportStatus}.", doneWrite.ProtocolStatus, doneWrite.FaultKind);
    }
}
