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
        }

        var conveyorDevice = string.Equals(device.Value, "CONVEYOR-01", StringComparison.OrdinalIgnoreCase)
            ? device
            : new DeviceId("CONVEYOR-01");

        // 1. 数据先行：写入真实条码或 NoRead
        await deviceIo.WriteAsync(conveyorDevice, ConveyorProfile.Station3011.Barcode, isSuccess ? barcode : "NoRead", context, cancellationToken).ConfigureAwait(false);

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

        logger?.Log(
            conveyorDevice.Value,
            DeviceInteractionType.ResultWriteback,
            InteractionDirection.Outbound,
            flagWrite.TransportStatus == DeviceTransportStatus.ProtocolSucceeded ? InteractionStatus.Success : InteractionStatus.Failed,
            stationId: "3011",
            correlationId: barcode,
            payloadSummary: $"{{\"barcode\":\"{barcode}\",\"success\":{isSuccess.ToString().ToLowerInvariant()}}}",
            detail: $"3011 扫码结果写回 ({flagWrite.TransportStatus})");

        return flagWrite.TransportStatus == DeviceTransportStatus.ProtocolSucceeded
            ? DeviceIoSideEffectDispatcher.Succeeded(dispatch, flagWrite.ProtocolStatus, null)
            : DeviceIoSideEffectDispatcher.FromTransport(dispatch, flagWrite.TransportStatus, $"Station3011 write ended with status {flagWrite.TransportStatus}.", flagWrite.ProtocolStatus, flagWrite.FaultKind);
    }
}
