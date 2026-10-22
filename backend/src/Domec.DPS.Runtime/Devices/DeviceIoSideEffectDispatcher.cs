using System.Text.Json;
using Domec.DPS.Application.Commands;
using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Communication.Abstractions.Io;
using Domec.DPS.Communication.Runtime.Runtime;
using Domec.DPS.Domain.Commands;

namespace Domec.DPS.Runtime.Devices;

/// <summary>
/// 基于统一 IDeviceIo 的设备副作用派发器。仅由 Device Dispatch Worker 在 Single Writer 之外调用。
/// 派发结果必须区分未派发、协议拒绝与派发后未知；写序（数据点 → Seq 提交标记）
/// 一旦开始后发生中断，才保守归类为 DispatchedButUnknown。
/// </summary>
internal sealed class DeviceIoSideEffectDispatcher(IDeviceIo deviceIo) : IDeviceSideEffectDispatcher
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async ValueTask<SideEffectDispatchResult> DispatchAsync(
        DeviceSideEffectDispatch dispatch,
        CancellationToken cancellationToken)
    {
        var evidence = new DispatchEvidence();
        var context = new DeviceIoContext(
            dispatch.CommandId,
            dispatch.DispatchId.ToString("D"),
            "system:side-effect",
            DeviceIoPriority.P1Control);
        try
        {
            var device = new DeviceId(dispatch.DeviceId);
            return dispatch.OperationKey switch
            {
                "CodeReader.V1:Operation.Trigger" => await InvokeTriggerAsync(
                    device, dispatch, context, evidence, cancellationToken).ConfigureAwait(false),
                "Scale.V1:Operation.ReadStable" => await InvokeScaleReadStableAsync(
                    device, dispatch, context, evidence, cancellationToken).ConfigureAwait(false),
                "PlcHandshake.V1:Operation.WriteQrResult" => await WriteQrResultAsync(
                    device, dispatch, context, evidence, cancellationToken).ConfigureAwait(false),
                "PlcHandshake.V1:Operation.WriteWeightResult" => await WriteWeightResultAsync(
                    device, dispatch, context, evidence, cancellationToken).ConfigureAwait(false),
                "PlcHandshake.V1:Operation.WriteRoutingResult" => await WriteRoutingResultAsync(
                    device, dispatch, context, evidence, cancellationToken).ConfigureAwait(false),
                "PlcHandshake.V1:Operation.WritePickTask" or "PalletizerRobot.V1:Operation.WritePickTask" => await WritePickTaskAsync(
                    device, dispatch, context, evidence, cancellationToken).ConfigureAwait(false),
                "PlcHandshake.V1:Operation.WritePlaceTask" or "PalletizerRobot.V1:Operation.WritePlaceTask" => await WritePlaceTaskAsync(
                    device, dispatch, context, evidence, cancellationToken).ConfigureAwait(false),
                _ => NotDispatched(dispatch, $"Unsupported side-effect operation key '{dispatch.OperationKey}'.", "UnsupportedOperationKey"),
            };
        }
        catch (JsonException exception)
        {
            return NotDispatched(dispatch, $"Side-effect payload is not valid JSON: {exception.Message}", "InvalidSideEffectPayload");
        }
        catch (DeviceCommandNotDispatchedException exception)
        {
            return FromPreDispatchFailure(dispatch, evidence, exception.Message, exception.FaultKind.ToString());
        }
        catch (DeviceQueueCapacityExceededException exception)
        {
            return FromPreDispatchFailure(dispatch, evidence, exception.Message, "DeviceQueueCapacityExceeded");
        }
    }

    private async ValueTask<SideEffectDispatchResult> InvokeTriggerAsync(
        DeviceId device,
        DeviceSideEffectDispatch dispatch,
        DeviceIoContext context,
        DispatchEvidence evidence,
        CancellationToken cancellationToken)
    {
        // 触发请求携带期望条码（路由触发 = PLC 路由条码；QR 触发无条码 = 空串），
        // 相机回读该条码用于身份校验；空串时相机按内部节拍产生新码。
        string expectedBarcode = string.Empty;
        using (var document = JsonDocument.Parse(dispatch.PayloadJson))
        {
            foreach (var property in document.RootElement.EnumerateObject())
            {
                if (property.Name.Equals("barcode", StringComparison.OrdinalIgnoreCase) &&
                    property.Value.ValueKind == JsonValueKind.String)
                {
                    expectedBarcode = property.Value.GetString() ?? string.Empty;
                    break;
                }
            }
        }

        var result = await InvokeDeviceAsync(
            device, CodeReaderProfile.Operation.Trigger, expectedBarcode, context, evidence, cancellationToken).ConfigureAwait(false);
        if (result.TransportStatus != DeviceTransportStatus.ProtocolSucceeded)
        {
            return FromTransport(dispatch, result.TransportStatus, $"Device '{device.Value}' operation '{CodeReaderProfile.Operation.Trigger.Key}' ended with transport status {result.TransportStatus}.", result.ProtocolStatus, result.FaultKind);
        }
        return Succeeded(dispatch, result.ProtocolStatus, result.Response);
    }

    private async ValueTask<SideEffectDispatchResult> InvokeAsync<TRequest, TResponse>(
        DeviceId device,
        DeviceOperation<TRequest, TResponse> operation,
        DeviceSideEffectDispatch dispatch,
        DeviceIoContext context,
        TRequest request,
        DispatchEvidence evidence,
        CancellationToken cancellationToken)
    {
        var result = await InvokeDeviceAsync(device, operation, request, context, evidence, cancellationToken).ConfigureAwait(false);
        if (result.TransportStatus != DeviceTransportStatus.ProtocolSucceeded)
        {
            return FromTransport(dispatch, result.TransportStatus, $"Device '{device.Value}' operation '{operation.Key}' ended with transport status {result.TransportStatus}.", result.ProtocolStatus, result.FaultKind);
        }
        return Succeeded(dispatch, result.ProtocolStatus, result.Response);
    }

    private async ValueTask<SideEffectDispatchResult> InvokeScaleReadStableAsync(
        DeviceId device,
        DeviceSideEffectDispatch dispatch,
        DeviceIoContext context,
        DispatchEvidence evidence,
        CancellationToken cancellationToken)
    {
        string barcode = string.Empty;
        using (var document = JsonDocument.Parse(dispatch.PayloadJson))
        {
            foreach (var property in document.RootElement.EnumerateObject())
            {
                if (property.Name.Equals("barcode", StringComparison.OrdinalIgnoreCase) &&
                    property.Value.ValueKind == JsonValueKind.String)
                {
                    barcode = property.Value.GetString() ?? string.Empty;
                    break;
                }
            }
        }

        var result = await InvokeDeviceAsync(device, ScaleProfile.Operation.ReadStable, barcode, context, evidence, cancellationToken).ConfigureAwait(false);
        if (result.TransportStatus != DeviceTransportStatus.ProtocolSucceeded)
        {
            return FromTransport(dispatch, result.TransportStatus, $"Device '{device.Value}' operation '{ScaleProfile.Operation.ReadStable.Key}' ended with transport status {result.TransportStatus}.", result.ProtocolStatus, result.FaultKind);
        }
        // 读数以派发响应为准（观察流可能滞后）；质量证据由编排 Worker 派发成功后的新鲜点读取补齐。
        return Succeeded(dispatch, result.ProtocolStatus, JsonSerializer.Serialize(result.Response, JsonOptions));
    }

    private async ValueTask<SideEffectDispatchResult> WriteQrResultAsync(
        DeviceId device,
        DeviceSideEffectDispatch dispatch,
        DeviceIoContext context,
        DispatchEvidence evidence,
        CancellationToken cancellationToken)
    {
        var payload = JsonSerializer.Deserialize<QrWritebackPayload>(dispatch.PayloadJson, JsonOptions);
        if (payload is null || payload.ResultSeq <= 0)
        {
            return NotDispatched(dispatch, "QR writeback payload is invalid; no PLC write was attempted.", "InvalidSideEffectPayload");
        }
        var barcodeWrite = await WriteDeviceAsync(device, PlcHandshakeProfile.Response.QrBarcode, payload.Barcode ?? string.Empty, context, evidence, cancellationToken).ConfigureAwait(false);
        if (barcodeWrite.TransportStatus != DeviceTransportStatus.ProtocolSucceeded)
        {
            return FromTransport(dispatch, barcodeWrite.TransportStatus, $"QR writeback aborted after barcode write status {barcodeWrite.TransportStatus}.", barcodeWrite.ProtocolStatus, barcodeWrite.FaultKind);
        }
        if (!string.IsNullOrEmpty(payload.RejectReason))
        {
            var reasonWrite = await WriteDeviceAsync(device, PlcHandshakeProfile.Response.QrRejectReason, payload.RejectReason, context, evidence, cancellationToken).ConfigureAwait(false);
            if (reasonWrite.TransportStatus != DeviceTransportStatus.ProtocolSucceeded)
            {
                return FromTransport(dispatch, reasonWrite.TransportStatus, $"QR writeback aborted after reject-reason write status {reasonWrite.TransportStatus}.", reasonWrite.ProtocolStatus, reasonWrite.FaultKind);
            }
        }
        var seqWrite = await WriteDeviceAsync(device, PlcHandshakeProfile.Response.QrResultSeq, payload.ResultSeq, context, evidence, cancellationToken).ConfigureAwait(false);
        return seqWrite.TransportStatus == DeviceTransportStatus.ProtocolSucceeded
            ? Succeeded(dispatch, seqWrite.ProtocolStatus, null)
            : FromTransport(dispatch, seqWrite.TransportStatus, $"QR writeback commit-marker write ended with status {seqWrite.TransportStatus}.", seqWrite.ProtocolStatus, seqWrite.FaultKind);
    }

    private async ValueTask<SideEffectDispatchResult> WriteWeightResultAsync(
        DeviceId device,
        DeviceSideEffectDispatch dispatch,
        DeviceIoContext context,
        DispatchEvidence evidence,
        CancellationToken cancellationToken)
    {
        var payload = JsonSerializer.Deserialize<WeightWritebackPayload>(dispatch.PayloadJson, JsonOptions);
        if (payload is null || payload.ResultSeq <= 0 || string.IsNullOrEmpty(payload.Decision))
        {
            return NotDispatched(dispatch, "Weight writeback payload is invalid; no PLC write was attempted.", "InvalidSideEffectPayload");
        }
        var decisionWrite = await WriteDeviceAsync(device, PlcHandshakeProfile.Response.WeightDecision, payload.Decision, context, evidence, cancellationToken).ConfigureAwait(false);
        if (decisionWrite.TransportStatus != DeviceTransportStatus.ProtocolSucceeded)
        {
            return FromTransport(dispatch, decisionWrite.TransportStatus, $"Weight writeback aborted after decision write status {decisionWrite.TransportStatus}.", decisionWrite.ProtocolStatus, decisionWrite.FaultKind);
        }
        var reasonWrite = await WriteDeviceAsync(device, PlcHandshakeProfile.Response.WeightReason, payload.Reason ?? string.Empty, context, evidence, cancellationToken).ConfigureAwait(false);
        if (reasonWrite.TransportStatus != DeviceTransportStatus.ProtocolSucceeded)
        {
            return FromTransport(dispatch, reasonWrite.TransportStatus, $"Weight writeback aborted after reason write status {reasonWrite.TransportStatus}.", reasonWrite.ProtocolStatus, reasonWrite.FaultKind);
        }
        var seqWrite = await WriteDeviceAsync(device, PlcHandshakeProfile.Response.WeightResultSeq, payload.ResultSeq, context, evidence, cancellationToken).ConfigureAwait(false);
        return seqWrite.TransportStatus == DeviceTransportStatus.ProtocolSucceeded
            ? Succeeded(dispatch, seqWrite.ProtocolStatus, null)
            : FromTransport(dispatch, seqWrite.TransportStatus, $"Weight writeback commit-marker write ended with status {seqWrite.TransportStatus}.", seqWrite.ProtocolStatus, seqWrite.FaultKind);
    }

    private async ValueTask<SideEffectDispatchResult> WriteRoutingResultAsync(
        DeviceId device,
        DeviceSideEffectDispatch dispatch,
        DeviceIoContext context,
        DispatchEvidence evidence,
        CancellationToken cancellationToken)
    {
        var payload = JsonSerializer.Deserialize<RoutingWritebackPayload>(dispatch.PayloadJson, JsonOptions);
        if (payload is null || payload.ResultSeq <= 0)
        {
            return NotDispatched(dispatch, "Routing writeback payload is invalid; no PLC write was attempted.", "InvalidSideEffectPayload");
        }
        var routeWrite = await WriteDeviceAsync(device, PlcHandshakeProfile.Response.RoutingRoute, payload.Route ?? string.Empty, context, evidence, cancellationToken).ConfigureAwait(false);
        if (routeWrite.TransportStatus != DeviceTransportStatus.ProtocolSucceeded)
        {
            return FromTransport(dispatch, routeWrite.TransportStatus, $"Routing writeback aborted after route write status {routeWrite.TransportStatus}.", routeWrite.ProtocolStatus, routeWrite.FaultKind);
        }
        var barcodeWrite = await WriteDeviceAsync(device, PlcHandshakeProfile.Response.RoutingBarcode, payload.Barcode ?? string.Empty, context, evidence, cancellationToken).ConfigureAwait(false);
        if (barcodeWrite.TransportStatus != DeviceTransportStatus.ProtocolSucceeded)
        {
            return FromTransport(dispatch, barcodeWrite.TransportStatus, $"Routing writeback aborted after barcode write status {barcodeWrite.TransportStatus}.", barcodeWrite.ProtocolStatus, barcodeWrite.FaultKind);
        }
        if (!string.IsNullOrEmpty(payload.RejectReason))
        {
            var reasonWrite = await WriteDeviceAsync(device, PlcHandshakeProfile.Response.RoutingRejectReason, payload.RejectReason, context, evidence, cancellationToken).ConfigureAwait(false);
            if (reasonWrite.TransportStatus != DeviceTransportStatus.ProtocolSucceeded)
            {
                return FromTransport(dispatch, reasonWrite.TransportStatus, $"Routing writeback aborted after reject-reason write status {reasonWrite.TransportStatus}.", reasonWrite.ProtocolStatus, reasonWrite.FaultKind);
            }
        }
        var seqWrite = await WriteDeviceAsync(device, PlcHandshakeProfile.Response.RoutingResultSeq, payload.ResultSeq, context, evidence, cancellationToken).ConfigureAwait(false);
        return seqWrite.TransportStatus == DeviceTransportStatus.ProtocolSucceeded
            ? Succeeded(dispatch, seqWrite.ProtocolStatus, null)
            : FromTransport(dispatch, seqWrite.TransportStatus, $"Routing writeback commit-marker write ended with status {seqWrite.TransportStatus}.", seqWrite.ProtocolStatus, seqWrite.FaultKind);
    }

    private static SideEffectDispatchResult Succeeded(
        DeviceSideEffectDispatch dispatch,
        string? protocolStatus,
        object? response) => new(
        Guid.NewGuid(),
        dispatch.DispatchId,
        dispatch.EffectId,
        dispatch.CommandId,
        SideEffectOutcome.Succeeded,
        DateTimeOffset.UtcNow,
        protocolStatus,
        null,
        response as string);

    private static SideEffectDispatchResult FromTransport(
        DeviceSideEffectDispatch dispatch,
        DeviceTransportStatus transportStatus,
        string detail,
        string? protocolCode,
        DeviceIoFaultKind? faultKind) => new(
        Guid.NewGuid(),
        dispatch.DispatchId,
        dispatch.EffectId,
        dispatch.CommandId,
        MapTransportOutcome(transportStatus, faultKind),
        DateTimeOffset.UtcNow,
        protocolCode,
        detail);

    internal static SideEffectOutcome MapTransportOutcome(
        DeviceTransportStatus transportStatus,
        DeviceIoFaultKind? faultKind = null) => transportStatus switch
        {
            DeviceTransportStatus.ProtocolRejected when faultKind == DeviceIoFaultKind.RemoteRejected =>
                SideEffectOutcome.RemoteRejected,
            DeviceTransportStatus.ProtocolRejected when faultKind == DeviceIoFaultKind.RemoteFailed =>
                SideEffectOutcome.RemoteFailed,
            DeviceTransportStatus.ProtocolRejected => SideEffectOutcome.ProtocolRejected,
            DeviceTransportStatus.Queued => SideEffectOutcome.NotDispatched,
            DeviceTransportStatus.Sending or
            DeviceTransportStatus.TimedOut or
            DeviceTransportStatus.ConnectionLost or
            DeviceTransportStatus.Unknown => SideEffectOutcome.DispatchedButUnknown,
            DeviceTransportStatus.ProtocolSucceeded => throw new InvalidOperationException(
                "ProtocolSucceeded must be handled by the success path."),
            _ => throw new ArgumentOutOfRangeException(nameof(transportStatus), transportStatus, null),
        };

    private static SideEffectDispatchResult NotDispatched(
        DeviceSideEffectDispatch dispatch,
        string detail,
        string? protocolCode) => new(
        Guid.NewGuid(),
        dispatch.DispatchId,
        dispatch.EffectId,
        dispatch.CommandId,
        SideEffectOutcome.NotDispatched,
        DateTimeOffset.UtcNow,
        protocolCode,
        detail);

    private static SideEffectDispatchResult FromPreDispatchFailure(
        DeviceSideEffectDispatch dispatch,
        DispatchEvidence evidence,
        string detail,
        string protocolCode) => evidence.HasPhysicalDispatchEvidence
            ? new SideEffectDispatchResult(
                Guid.NewGuid(),
                dispatch.DispatchId,
                dispatch.EffectId,
                dispatch.CommandId,
                SideEffectOutcome.DispatchedButUnknown,
                DateTimeOffset.UtcNow,
                protocolCode,
                $"A preceding device write was dispatched before a later I/O was rejected prior to queue admission: {detail}")
            : NotDispatched(dispatch, detail, protocolCode);

    private async ValueTask<DeviceWriteResult> WriteDeviceAsync<T>(
        DeviceId device,
        DevicePoint<T> point,
        T value,
        DeviceIoContext context,
        DispatchEvidence evidence,
        CancellationToken cancellationToken)
    {
        var result = await deviceIo.WriteAsync(device, point, value, context, cancellationToken).ConfigureAwait(false);
        evidence.Observe(result.TransportStatus);
        return result;
    }

    private async ValueTask<DeviceInvokeResult<TResponse>> InvokeDeviceAsync<TRequest, TResponse>(
        DeviceId device,
        DeviceOperation<TRequest, TResponse> operation,
        TRequest request,
        DeviceIoContext context,
        DispatchEvidence evidence,
        CancellationToken cancellationToken)
    {
        var result = await deviceIo.InvokeAsync(device, operation, request, context, cancellationToken).ConfigureAwait(false);
        evidence.Observe(result.TransportStatus);
        return result;
    }

    private sealed record QrWritebackPayload(long ResultSeq, string? Barcode, string? RejectReason);

    private sealed record WeightWritebackPayload(long ResultSeq, string? Decision, string? Reason);

    private async ValueTask<SideEffectDispatchResult> WritePickTaskAsync(
        DeviceId device,
        DeviceSideEffectDispatch dispatch,
        DeviceIoContext context,
        DispatchEvidence evidence,
        CancellationToken cancellationToken)
    {
        var payload = JsonSerializer.Deserialize<PickTaskWritebackPayload>(dispatch.PayloadJson, JsonOptions);
        if (payload is null || (payload.TaskSeq <= 0 && string.IsNullOrEmpty(payload.RejectReason)))
        {
            return NotDispatched(dispatch, "Pick task writeback payload is invalid; no PLC write was attempted.", "InvalidSideEffectPayload");
        }

        if (!string.IsNullOrEmpty(payload.RejectReason))
        {
            var rejectWrite = await WriteDeviceAsync(device, PlcHandshakeProfile.Response.PickTaskSeq, payload.TaskSeq, context, evidence, cancellationToken).ConfigureAwait(false);
            return rejectWrite.TransportStatus == DeviceTransportStatus.ProtocolSucceeded
                ? Succeeded(dispatch, rejectWrite.ProtocolStatus, null)
                : FromTransport(dispatch, rejectWrite.TransportStatus, $"Pick task reject write ended with status {rejectWrite.TransportStatus}.", rejectWrite.ProtocolStatus, rejectWrite.FaultKind);
        }

        // 写入既有 PLC 握手点位（保证向下兼容）
        await WriteDeviceAsync(device, PlcHandshakeProfile.Response.PickTaskBarcode, payload.Barcode ?? string.Empty, context, evidence, cancellationToken).ConfigureAwait(false);
        await WriteDeviceAsync(device, PlcHandshakeProfile.Response.PickTaskArea, payload.Area ?? string.Empty, context, evidence, cancellationToken).ConfigureAwait(false);
        await WriteDeviceAsync(device, PlcHandshakeProfile.Response.PickTaskSeq, payload.TaskSeq, context, evidence, cancellationToken).ConfigureAwait(false);

        // 写入 PalletizerRobot.V1 专用 494 点位 (TaskA 或 TaskB)
        var isAreaA = string.Equals(payload.Area, "Upper", StringComparison.OrdinalIgnoreCase) ||
                      string.Equals(payload.Area, "A", StringComparison.OrdinalIgnoreCase);

        DeviceWriteResult reqWrite;
        if (isAreaA)
        {
            await WriteDeviceAsync(device, PalletizerRobotProfile.TaskA.CommandId, 5, context, evidence, cancellationToken).ConfigureAwait(false);
            await WriteDeviceAsync(device, PalletizerRobotProfile.TaskA.PickCoordX, (double)payload.PickCoordX, context, evidence, cancellationToken).ConfigureAwait(false);
            await WriteDeviceAsync(device, PalletizerRobotProfile.TaskA.PickCoordY, (double)payload.PickCoordY, context, evidence, cancellationToken).ConfigureAwait(false);
            await WriteDeviceAsync(device, PalletizerRobotProfile.TaskA.PickCoordZ, (double)payload.PickCoordZ, context, evidence, cancellationToken).ConfigureAwait(false);
            await WriteDeviceAsync(device, PalletizerRobotProfile.TaskA.PickCoordR, (double)payload.PickCoordR, context, evidence, cancellationToken).ConfigureAwait(false);
            await WriteDeviceAsync(device, PalletizerRobotProfile.TaskA.BoxCode, payload.Barcode ?? string.Empty, context, evidence, cancellationToken).ConfigureAwait(false);
            await WriteDeviceAsync(device, PalletizerRobotProfile.TaskA.SuctionCups, payload.SuctionCups, context, evidence, cancellationToken).ConfigureAwait(false);
            reqWrite = await WriteDeviceAsync(device, PalletizerRobotProfile.TaskA.Request, true, context, evidence, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            await WriteDeviceAsync(device, PalletizerRobotProfile.TaskB.CommandId, 5, context, evidence, cancellationToken).ConfigureAwait(false);
            await WriteDeviceAsync(device, PalletizerRobotProfile.TaskB.PickCoordX, (double)payload.PickCoordX, context, evidence, cancellationToken).ConfigureAwait(false);
            await WriteDeviceAsync(device, PalletizerRobotProfile.TaskB.PickCoordY, (double)payload.PickCoordY, context, evidence, cancellationToken).ConfigureAwait(false);
            await WriteDeviceAsync(device, PalletizerRobotProfile.TaskB.PickCoordZ, (double)payload.PickCoordZ, context, evidence, cancellationToken).ConfigureAwait(false);
            await WriteDeviceAsync(device, PalletizerRobotProfile.TaskB.PickCoordR, (double)payload.PickCoordR, context, evidence, cancellationToken).ConfigureAwait(false);
            await WriteDeviceAsync(device, PalletizerRobotProfile.TaskB.BoxCode, payload.Barcode ?? string.Empty, context, evidence, cancellationToken).ConfigureAwait(false);
            await WriteDeviceAsync(device, PalletizerRobotProfile.TaskB.SuctionCups, payload.SuctionCups, context, evidence, cancellationToken).ConfigureAwait(false);
            reqWrite = await WriteDeviceAsync(device, PalletizerRobotProfile.TaskB.Request, true, context, evidence, cancellationToken).ConfigureAwait(false);
        }

        return reqWrite.TransportStatus == DeviceTransportStatus.ProtocolSucceeded
            ? Succeeded(dispatch, reqWrite.ProtocolStatus, null)
            : FromTransport(dispatch, reqWrite.TransportStatus, $"Pick task commit-marker write ended with status {reqWrite.TransportStatus}.", reqWrite.ProtocolStatus, reqWrite.FaultKind);
    }

    private async ValueTask<SideEffectDispatchResult> WritePlaceTaskAsync(
        DeviceId device,
        DeviceSideEffectDispatch dispatch,
        DeviceIoContext context,
        DispatchEvidence evidence,
        CancellationToken cancellationToken)
    {
        var payload = JsonSerializer.Deserialize<PlaceTaskWritebackPayload>(dispatch.PayloadJson, JsonOptions);
        if (payload is null || payload.TaskSeq <= 0 || string.IsNullOrEmpty(payload.StationId))
        {
            return NotDispatched(dispatch, "Place task writeback payload is invalid; no PLC write was attempted.", "InvalidSideEffectPayload");
        }

        // 写入既有 PLC 握手点位（保证向下兼容）
        await WriteDeviceAsync(device, PlcHandshakeProfile.Response.PlaceTaskStationId, payload.StationId, context, evidence, cancellationToken).ConfigureAwait(false);
        await WriteDeviceAsync(device, PlcHandshakeProfile.Response.PlaceTaskPlacement, payload.PlacementId ?? string.Empty, context, evidence, cancellationToken).ConfigureAwait(false);
        await WriteDeviceAsync(device, PlcHandshakeProfile.Response.PlaceTaskRoute, payload.Route ?? string.Empty, context, evidence, cancellationToken).ConfigureAwait(false);
        await WriteDeviceAsync(device, PlcHandshakeProfile.Response.PlaceTaskSeq, payload.TaskSeq, context, evidence, cancellationToken).ConfigureAwait(false);

        // 写入 PalletizerRobot.V1 专用 494 点位 (TaskA 或 TaskB)
        var isAreaA = string.Equals(payload.Route, "Upper", StringComparison.OrdinalIgnoreCase) ||
                      string.Equals(payload.Route, "A", StringComparison.OrdinalIgnoreCase);

        var palletCode = payload.PalletCode ?? payload.StationId ?? string.Empty;
        DeviceWriteResult reqWrite;
        if (isAreaA)
        {
            await WriteDeviceAsync(device, PalletizerRobotProfile.TaskA.CommandId, 15, context, evidence, cancellationToken).ConfigureAwait(false);
            await WriteDeviceAsync(device, PalletizerRobotProfile.TaskA.PrePlaceCoordX, (double)payload.PrePlaceCoordX, context, evidence, cancellationToken).ConfigureAwait(false);
            await WriteDeviceAsync(device, PalletizerRobotProfile.TaskA.PrePlaceCoordY, (double)payload.PrePlaceCoordY, context, evidence, cancellationToken).ConfigureAwait(false);
            await WriteDeviceAsync(device, PalletizerRobotProfile.TaskA.PrePlaceCoordZ, (double)payload.PrePlaceCoordZ, context, evidence, cancellationToken).ConfigureAwait(false);
            await WriteDeviceAsync(device, PalletizerRobotProfile.TaskA.PrePlaceCoordR, (double)payload.PrePlaceCoordR, context, evidence, cancellationToken).ConfigureAwait(false);
            await WriteDeviceAsync(device, PalletizerRobotProfile.TaskA.TargetCoordX, (double)payload.TargetCoordX, context, evidence, cancellationToken).ConfigureAwait(false);
            await WriteDeviceAsync(device, PalletizerRobotProfile.TaskA.TargetCoordY, (double)payload.TargetCoordY, context, evidence, cancellationToken).ConfigureAwait(false);
            await WriteDeviceAsync(device, PalletizerRobotProfile.TaskA.TargetCoordZ, (double)payload.TargetCoordZ, context, evidence, cancellationToken).ConfigureAwait(false);
            await WriteDeviceAsync(device, PalletizerRobotProfile.TaskA.TargetCoordR, (double)payload.TargetCoordR, context, evidence, cancellationToken).ConfigureAwait(false);
            await WriteDeviceAsync(device, PalletizerRobotProfile.TaskA.BoxCode, payload.Barcode ?? string.Empty, context, evidence, cancellationToken).ConfigureAwait(false);
            await WriteDeviceAsync(device, PalletizerRobotProfile.TaskA.PalletCode, palletCode, context, evidence, cancellationToken).ConfigureAwait(false);
            await WriteDeviceAsync(device, PalletizerRobotProfile.TaskA.TargetLayer, payload.TargetLayer, context, evidence, cancellationToken).ConfigureAwait(false);
            await WriteDeviceAsync(device, PalletizerRobotProfile.TaskA.TargetBox, payload.TargetBox, context, evidence, cancellationToken).ConfigureAwait(false);
            await WriteDeviceAsync(device, PalletizerRobotProfile.TaskA.TotalLayers, payload.TotalLayers, context, evidence, cancellationToken).ConfigureAwait(false);
            await WriteDeviceAsync(device, PalletizerRobotProfile.TaskA.TotalBoxes, payload.TotalBoxes, context, evidence, cancellationToken).ConfigureAwait(false);
            await WriteDeviceAsync(device, PalletizerRobotProfile.TaskA.SuctionCups, payload.SuctionCups, context, evidence, cancellationToken).ConfigureAwait(false);
            reqWrite = await WriteDeviceAsync(device, PalletizerRobotProfile.TaskA.Request, true, context, evidence, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            await WriteDeviceAsync(device, PalletizerRobotProfile.TaskB.CommandId, 15, context, evidence, cancellationToken).ConfigureAwait(false);
            await WriteDeviceAsync(device, PalletizerRobotProfile.TaskB.PrePlaceCoordX, (double)payload.PrePlaceCoordX, context, evidence, cancellationToken).ConfigureAwait(false);
            await WriteDeviceAsync(device, PalletizerRobotProfile.TaskB.PrePlaceCoordY, (double)payload.PrePlaceCoordY, context, evidence, cancellationToken).ConfigureAwait(false);
            await WriteDeviceAsync(device, PalletizerRobotProfile.TaskB.PrePlaceCoordZ, (double)payload.PrePlaceCoordZ, context, evidence, cancellationToken).ConfigureAwait(false);
            await WriteDeviceAsync(device, PalletizerRobotProfile.TaskB.PrePlaceCoordR, (double)payload.PrePlaceCoordR, context, evidence, cancellationToken).ConfigureAwait(false);
            await WriteDeviceAsync(device, PalletizerRobotProfile.TaskB.TargetCoordX, (double)payload.TargetCoordX, context, evidence, cancellationToken).ConfigureAwait(false);
            await WriteDeviceAsync(device, PalletizerRobotProfile.TaskB.TargetCoordY, (double)payload.TargetCoordY, context, evidence, cancellationToken).ConfigureAwait(false);
            await WriteDeviceAsync(device, PalletizerRobotProfile.TaskB.TargetCoordZ, (double)payload.TargetCoordZ, context, evidence, cancellationToken).ConfigureAwait(false);
            await WriteDeviceAsync(device, PalletizerRobotProfile.TaskB.TargetCoordR, (double)payload.TargetCoordR, context, evidence, cancellationToken).ConfigureAwait(false);
            await WriteDeviceAsync(device, PalletizerRobotProfile.TaskB.BoxCode, payload.Barcode ?? string.Empty, context, evidence, cancellationToken).ConfigureAwait(false);
            await WriteDeviceAsync(device, PalletizerRobotProfile.TaskB.PalletCode, palletCode, context, evidence, cancellationToken).ConfigureAwait(false);
            await WriteDeviceAsync(device, PalletizerRobotProfile.TaskB.TargetLayer, payload.TargetLayer, context, evidence, cancellationToken).ConfigureAwait(false);
            await WriteDeviceAsync(device, PalletizerRobotProfile.TaskB.TargetBox, payload.TargetBox, context, evidence, cancellationToken).ConfigureAwait(false);
            await WriteDeviceAsync(device, PalletizerRobotProfile.TaskB.TotalLayers, payload.TotalLayers, context, evidence, cancellationToken).ConfigureAwait(false);
            await WriteDeviceAsync(device, PalletizerRobotProfile.TaskB.TotalBoxes, payload.TotalBoxes, context, evidence, cancellationToken).ConfigureAwait(false);
            await WriteDeviceAsync(device, PalletizerRobotProfile.TaskB.SuctionCups, payload.SuctionCups, context, evidence, cancellationToken).ConfigureAwait(false);
            reqWrite = await WriteDeviceAsync(device, PalletizerRobotProfile.TaskB.Request, true, context, evidence, cancellationToken).ConfigureAwait(false);
        }

        return reqWrite.TransportStatus == DeviceTransportStatus.ProtocolSucceeded
            ? Succeeded(dispatch, reqWrite.ProtocolStatus, null)
            : FromTransport(dispatch, reqWrite.TransportStatus, $"Place task commit-marker write ended with status {reqWrite.TransportStatus}.", reqWrite.ProtocolStatus, reqWrite.FaultKind);
    }

    private sealed record PickTaskWritebackPayload(
        Guid TaskId,
        long TaskSeq,
        string? Barcode,
        string? Area,
        string? RejectReason,
        decimal PickCoordX = 0m,
        decimal PickCoordY = 0m,
        decimal PickCoordZ = 0m,
        decimal PickCoordR = 0m,
        int SuctionCups = 1);

    private sealed record PlaceTaskWritebackPayload(
        Guid TaskId,
        long TaskSeq,
        string? Barcode,
        string? StationId,
        string? PlacementId,
        string? Route,
        string? PalletCode = null,
        decimal PrePlaceCoordX = 0m,
        decimal PrePlaceCoordY = 0m,
        decimal PrePlaceCoordZ = 0m,
        decimal PrePlaceCoordR = 0m,
        decimal TargetCoordX = 0m,
        decimal TargetCoordY = 0m,
        decimal TargetCoordZ = 0m,
        decimal TargetCoordR = 0m,
        int TargetLayer = 0,
        int TargetBox = 0,
        int TotalLayers = 0,
        int TotalBoxes = 0,
        int SuctionCups = 1);

    private sealed record RoutingWritebackPayload(long ResultSeq, string? Route, string? Barcode, string? RejectReason);

    private sealed class DispatchEvidence
    {
        public bool HasPhysicalDispatchEvidence { get; private set; }

        public void Observe(DeviceTransportStatus transportStatus)
        {
            if (transportStatus != DeviceTransportStatus.Queued)
            {
                HasPhysicalDispatchEvidence = true;
            }
        }
    }
}
