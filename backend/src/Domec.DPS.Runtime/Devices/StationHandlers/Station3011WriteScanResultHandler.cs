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
/// 3011 扫码结果写回处理器（先写条码，后写完成/失败标志）。
/// </summary>
internal sealed class Station3011WriteScanResultHandler(IDeviceInteractionLogger? logger = null) : IStationOperationHandler
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public string OperationKey => "Conveyor.V1:Operation.Station3011WriteScanResult";

    public async ValueTask<SideEffectDispatchResult> HandleAsync(
        DeviceId device,
        DeviceSideEffectDispatch dispatch,
        DeviceIoContext context,
        DispatchEvidence evidence,
        IDeviceIo deviceIo,
        CancellationToken cancellationToken)
    {
        string barcode = string.Empty;
        bool isSuccess = false;
        double grossWeight = 0.0;
        double netWeight = 0.0;

        using (var doc = JsonDocument.Parse(dispatch.PayloadJson))
        {
            var root = doc.RootElement;
            if (root.TryGetProperty("barcode", out var bProp))
            {
                barcode = bProp.GetString() ?? string.Empty;
            }
            if (root.TryGetProperty("success", out var sProp))
            {
                isSuccess = sProp.GetBoolean();
            }
            else if (root.TryGetProperty("rejectReason", out var rProp))
            {
                isSuccess = string.IsNullOrEmpty(rProp.GetString()) && !string.IsNullOrEmpty(barcode) && !string.Equals(barcode, "NoRead", StringComparison.OrdinalIgnoreCase);
            }
            if (isSuccess && root.TryGetProperty("grossWeight", out var gProp) && gProp.ValueKind == JsonValueKind.Number)
            {
                grossWeight = gProp.GetDouble();
            }
            if (isSuccess && root.TryGetProperty("netWeight", out var nProp) && nProp.ValueKind == JsonValueKind.Number)
            {
                netWeight = nProp.GetDouble();
            }
        }

        var conveyorDevice = string.Equals(device.Value, "CONVEYOR-01", StringComparison.OrdinalIgnoreCase)
            ? device
            : new DeviceId("CONVEYOR-01");

        // 1. 数据先行：写入真实条码（或 NoRead）及扫码解析出的标称毛重/净重（失败写 0.0）
        var bcWrite = await deviceIo.WriteAsync(conveyorDevice, ConveyorProfile.Station3011.Barcode, isSuccess ? barcode : "NoRead", context, cancellationToken).ConfigureAwait(false);
        var grossWrite = await deviceIo.WriteAsync(conveyorDevice, ConveyorProfile.Station3012.GrossWeight, (float)(isSuccess ? grossWeight : 0.0), context, cancellationToken).ConfigureAwait(false);
        var netWrite = await deviceIo.WriteAsync(conveyorDevice, ConveyorProfile.Station3012.NetWeight, (float)(isSuccess ? netWeight : 0.0), context, cancellationToken).ConfigureAwait(false);

        // 2. 标志在后：根据结果置位 ScanDone 或 ScanFailed
        DeviceWriteResult flagWrite;
        if (isSuccess)
        {
            flagWrite = await deviceIo.WriteAsync(conveyorDevice, ConveyorProfile.Station3011.ScanDone, true, context, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            flagWrite = await deviceIo.WriteAsync(conveyorDevice, ConveyorProfile.Station3011.ScanFailed, true, context, cancellationToken).ConfigureAwait(false);
        }

        var allSucceeded = bcWrite.TransportStatus == DeviceTransportStatus.ProtocolSucceeded
            && grossWrite.TransportStatus == DeviceTransportStatus.ProtocolSucceeded
            && netWrite.TransportStatus == DeviceTransportStatus.ProtocolSucceeded
            && flagWrite.TransportStatus == DeviceTransportStatus.ProtocolSucceeded;

        var correlationId = string.IsNullOrWhiteSpace(barcode) ? null : barcode;
        logger?.Log(
            conveyorDevice.Value,
            DeviceInteractionType.ResultWriteback,
            InteractionDirection.Outbound,
            allSucceeded ? InteractionStatus.Success : InteractionStatus.Failed,
            stationId: "3011",
            correlationId: context.CorrelationId,
            barcode: correlationId,
            payloadSummary: JsonSerializer.Serialize(new
            {
                barcode,
                success = isSuccess,
                grossWeight = isSuccess ? grossWeight : 0.0,
                netWeight = isSuccess ? netWeight : 0.0,
            }, JsonOptions),
            detail: allSucceeded
                ? $"3011 扫码结果写回 [{(isSuccess ? "OK/ScanDone" : "NG/ScanFailed")}] ({flagWrite.TransportStatus})"
                : $"3011 扫码结果写回失败: Barcode={bcWrite.TransportStatus}, Gross={grossWrite.TransportStatus}, Net={netWrite.TransportStatus}, Flag={flagWrite.TransportStatus}");

        if (!allSucceeded)
        {
            var failedWrite = bcWrite.TransportStatus != DeviceTransportStatus.ProtocolSucceeded ? bcWrite
                : grossWrite.TransportStatus != DeviceTransportStatus.ProtocolSucceeded ? grossWrite
                : netWrite.TransportStatus != DeviceTransportStatus.ProtocolSucceeded ? netWrite
                : flagWrite;
            return DeviceIoSideEffectDispatcher.FromTransport(dispatch, failedWrite.TransportStatus, $"Station3011 write ended with status {failedWrite.TransportStatus}.", failedWrite.ProtocolStatus, failedWrite.FaultKind);
        }

        return DeviceIoSideEffectDispatcher.Succeeded(dispatch, flagWrite.ProtocolStatus, null);
    }
}
