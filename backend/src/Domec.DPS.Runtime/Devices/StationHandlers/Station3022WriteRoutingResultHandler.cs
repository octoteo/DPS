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
/// 先回写复扫条码、箱规与分流数据，再提交扫码完成标志。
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
        var payload = JsonSerializer.Deserialize<RoutingWriteback>(dispatch.PayloadJson, JsonOptions)
            ?? new RoutingWriteback(null, null, null, null, null, null, null);
        var barcode = string.IsNullOrWhiteSpace(payload.Barcode) ? "NoRead" : payload.Barcode;
        var isSuccess = string.IsNullOrEmpty(payload.RejectReason)
            && !string.Equals(barcode, "NoRead", StringComparison.OrdinalIgnoreCase);
        var manual = !isSuccess || string.Equals(payload.Route, "Manual", StringComparison.OrdinalIgnoreCase);
        short destination = !manual && (payload.DestinationCode == 2 ||
            string.Equals(payload.Route, "Upper", StringComparison.OrdinalIgnoreCase)) ? (short)2 : (short)1;
        var conveyorDevice = new DeviceId(device.Value);

        var previousWriteSucceeded = false;
        async ValueTask<SideEffectDispatchResult?> WriteAsync<T>(DevicePoint<T> point, T value)
        {
            var write = await deviceIo.WriteAsync(conveyorDevice, point, value, context, cancellationToken).ConfigureAwait(false);
            evidence.Observe(write.TransportStatus);
            if (write.TransportStatus == DeviceTransportStatus.ProtocolSucceeded)
            {
                previousWriteSucceeded = true;
                return null;
            }

            var failure = DeviceIoSideEffectDispatcher.FromTransport(dispatch, write.TransportStatus,
                $"复扫结果写入失败（{point.Key.Key}）。请检查设备通信及测点配置。",
                write.ProtocolStatus, write.FaultKind);
            return previousWriteSucceeded ? failure with { Outcome = SideEffectOutcome.DispatchedButUnknown } : failure;
        }

        var failure = await WriteAsync(ConveyorProfile.Station3022.Barcode, barcode).ConfigureAwait(false);
        if (failure is not null)
        {
            return failure;
        }

        if (payload is { BoxLengthMm: > 0, BoxWidthMm: > 0, BoxHeightMm: > 0 })
        {
            failure = await WriteAsync(ConveyorProfile.Recipe.BoxLength, payload.BoxLengthMm.Value).ConfigureAwait(false)
                ?? await WriteAsync(ConveyorProfile.Recipe.BoxWidth, payload.BoxWidthMm.Value).ConfigureAwait(false)
                ?? await WriteAsync(ConveyorProfile.Recipe.BoxHeight, payload.BoxHeightMm.Value).ConfigureAwait(false);
            if (failure is not null)
            {
                return failure;
            }
        }

        failure = await WriteAsync(ConveyorProfile.Station3032.WriteQualityFlag, manual ? (short)2 : (short)1).ConfigureAwait(false)
            ?? await WriteAsync(ConveyorProfile.Station3026.Destination, destination).ConfigureAwait(false);
        logger?.Log(
            conveyorDevice.Value,
            DeviceInteractionType.ConveyorDivert,
            InteractionDirection.Outbound,
            failure is null ? InteractionStatus.Success : InteractionStatus.Failed,
            stationId: "3026",
            correlationId: context.CorrelationId,
            barcode: string.IsNullOrWhiteSpace(barcode) ? null : barcode,
            payloadSummary: JsonSerializer.Serialize(new
            {
                route = manual ? "Manual" : payload.Route,
                destination,
            }, JsonOptions),
            detail: $"3026 分流目的地写入: {destination}");

        if (failure is not null)
        {
            return failure;
        }

        failure = await WriteAsync(ConveyorProfile.Station3022.ScanDone, true).ConfigureAwait(false);
        logger?.Log(
            conveyorDevice.Value,
            DeviceInteractionType.ResultWriteback,
            InteractionDirection.Outbound,
            failure is null ? InteractionStatus.Success : InteractionStatus.Failed,
            stationId: "3022",
            correlationId: context.CorrelationId,
            barcode: string.IsNullOrWhiteSpace(barcode) ? null : barcode,
            payloadSummary: JsonSerializer.Serialize(new
            {
                barcode,
                destination,
                success = isSuccess,
                payload.RejectReason,
            }, JsonOptions),
            detail: failure?.Detail ?? "3022 分流扫码结果写回完成");

        return failure ?? DeviceIoSideEffectDispatcher.Succeeded(dispatch, null, null);
    }

    private sealed record RoutingWriteback(string? Barcode, string? Route, string? RejectReason,
        short? DestinationCode, float? BoxLengthMm, float? BoxWidthMm, float? BoxHeightMm);
}
