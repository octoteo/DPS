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
/// 3022 复扫与 3026 分流结果写回处理器（先写 3022 条码与 3026 目的地，后置位 3022 扫码完成）。
/// </summary>
internal sealed class Station3022WriteRoutingResultHandler(IDeviceInteractionLogger? logger = null) : IStationOperationHandler
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public string OperationKey => "Conveyor.V1:Operation.Station3022WriteRoutingResult";

    public async ValueTask<SideEffectDispatchResult> HandleAsync(
        DeviceId device,
        DeviceSideEffectDispatch dispatch,
        DeviceIoContext context,
        DispatchEvidence evidence,
        IDeviceIo deviceIo,
        CancellationToken cancellationToken)
    {
        string barcode = string.Empty;
        string route = string.Empty;
        string rejectReason = string.Empty;
        short destination = 1; // 默认及 Manual/异常兜底全部流向下层 (1: 下层/人工区, 2: 上层)

        using (var doc = JsonDocument.Parse(dispatch.PayloadJson))
        {
            var root = doc.RootElement;
            if (root.TryGetProperty("barcode", out var bProp))
            {
                barcode = bProp.GetString() ?? string.Empty;
            }
            if (root.TryGetProperty("route", out var rProp))
            {
                route = rProp.GetString() ?? string.Empty;
            }
            if (root.TryGetProperty("rejectReason", out var errProp))
            {
                rejectReason = errProp.GetString() ?? string.Empty;
            }
            if (root.TryGetProperty("destinationCode", out var dProp) && dProp.ValueKind == JsonValueKind.Number && dProp.TryGetInt16(out var code))
            {
                destination = code == 2 ? (short)2 : (short)1;
            }
            else if (string.Equals(route, "Upper", StringComparison.OrdinalIgnoreCase) && string.IsNullOrEmpty(rejectReason))
            {
                destination = 2;
            }
        }

        bool isSuccess = string.IsNullOrEmpty(rejectReason)
            && !string.IsNullOrWhiteSpace(barcode)
            && !string.Equals(barcode, "NoRead", StringComparison.OrdinalIgnoreCase);

        var conveyorDevice = string.Equals(device.Value, "CONVEYOR-01", StringComparison.OrdinalIgnoreCase)
            ? device
            : new DeviceId("CONVEYOR-01");

        // 1. 数据先行：写入 3022 条码（失败写 NoRead）与 3026 目的地（1=下层/人工/异常，2=上层）
        var barcodeWrite = await deviceIo.WriteAsync(
            conveyorDevice,
            ConveyorProfile.Station3022.Barcode,
            isSuccess ? barcode : "NoRead",
            context,
            cancellationToken).ConfigureAwait(false);
        if (barcodeWrite.TransportStatus != DeviceTransportStatus.ProtocolSucceeded)
        {
            return DeviceIoSideEffectDispatcher.FromTransport(
                dispatch,
                barcodeWrite.TransportStatus,
                $"Station3022 barcode write ended with status {barcodeWrite.TransportStatus}.",
                barcodeWrite.ProtocolStatus,
                barcodeWrite.FaultKind);
        }

        var destWrite = await deviceIo.WriteAsync(
            conveyorDevice,
            ConveyorProfile.Station3026.Destination,
            destination,
            context,
            cancellationToken).ConfigureAwait(false);

        logger?.Log(
            conveyorDevice.Value,
            DeviceInteractionType.ConveyorDivert,
            InteractionDirection.Outbound,
            destWrite.TransportStatus == DeviceTransportStatus.ProtocolSucceeded ? InteractionStatus.Success : InteractionStatus.Failed,
            stationId: "3026",
            correlationId: string.IsNullOrWhiteSpace(barcode) ? null : barcode,
            payloadSummary: JsonSerializer.Serialize(new
            {
                route = string.IsNullOrEmpty(route) ? "FallbackLower" : route,
                destination,
            }, JsonOptions),
            detail: $"3026 分流目的地写入: {(destination == 2 ? "2 (上层)" : "1 (下层/人工)")} ({destWrite.TransportStatus})");

        if (destWrite.TransportStatus != DeviceTransportStatus.ProtocolSucceeded)
        {
            return DeviceIoSideEffectDispatcher.FromTransport(
                dispatch,
                destWrite.TransportStatus,
                $"Station3026 destination write ended with status {destWrite.TransportStatus}.",
                destWrite.ProtocolStatus,
                destWrite.FaultKind);
        }

        // 2. 标志在后：置位 3022 扫码完成放行
        var doneWrite = await deviceIo.WriteAsync(
            conveyorDevice,
            ConveyorProfile.Station3022.ScanDone,
            true,
            context,
            cancellationToken).ConfigureAwait(false);

        logger?.Log(
            conveyorDevice.Value,
            DeviceInteractionType.ResultWriteback,
            InteractionDirection.Outbound,
            doneWrite.TransportStatus == DeviceTransportStatus.ProtocolSucceeded ? InteractionStatus.Success : InteractionStatus.Failed,
            stationId: "3022",
            correlationId: string.IsNullOrWhiteSpace(barcode) ? null : barcode,
            payloadSummary: JsonSerializer.Serialize(new
            {
                barcode = isSuccess ? barcode : "NoRead",
                destination,
                success = isSuccess,
                rejectReason,
            }, JsonOptions),
            detail: $"3022 分流扫码结果写回 ({doneWrite.TransportStatus})");

        return doneWrite.TransportStatus == DeviceTransportStatus.ProtocolSucceeded
            ? DeviceIoSideEffectDispatcher.Succeeded(dispatch, doneWrite.ProtocolStatus, null)
            : DeviceIoSideEffectDispatcher.FromTransport(
                dispatch,
                doneWrite.TransportStatus,
                $"Station3022 ScanDone write ended with status {doneWrite.TransportStatus}.",
                doneWrite.ProtocolStatus,
                doneWrite.FaultKind);
    }
}
