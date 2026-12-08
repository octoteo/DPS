using System.Diagnostics;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Domec.DPS.Application.Commands;
using Domec.DPS.Communication.Abstractions.Bindings;
using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Communication.Abstractions.Io;
using Domec.DPS.Communication.Runtime.Catalog;
using Domec.DPS.Communication.Runtime.Runtime;
using Domec.DPS.Domain.Commands;
using Domec.DPS.Domain.Devices;
using Domec.DPS.Domain.Production;
using Domec.DPS.Runtime.Devices.Camera;
using Domec.DPS.Runtime.Devices.InteractionLogs;
using Domec.DPS.Runtime.Devices.StationHandlers;

namespace Domec.DPS.Runtime.Devices;

/// <summary>
/// 基于统一 IDeviceIo 的设备副作用派发器。仅由 Device Dispatch Worker 在 Single Writer 之外调用。
/// 支持工位复合操作处理器 (IStationOperationHandler) 与专属读码相机驱动 (ICameraDriver)。
/// </summary>
internal sealed class DeviceIoSideEffectDispatcher : IDeviceSideEffectDispatcher
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly IDeviceIo _deviceIo;
    private readonly ICameraDriver? _cameraDriver;
    private readonly Dictionary<string, IStationOperationHandler> _stationHandlers;
    private readonly IDeviceInteractionLogger? _interactionLogger;
    private readonly DeviceCatalog? _deviceCatalog;
    private readonly Func<DeviceCatalog?>? _activeCatalog;

    public DeviceIoSideEffectDispatcher(
        IDeviceIo deviceIo,
        ICameraDriver? cameraDriver = null,
        IEnumerable<IStationOperationHandler>? stationHandlers = null,
        IDeviceInteractionLogger? interactionLogger = null,
        DeviceCatalog? deviceCatalog = null,
        Func<DeviceCatalog?>? activeCatalog = null)
    {
        _deviceIo = deviceIo;
        _cameraDriver = cameraDriver;
        _stationHandlers = stationHandlers?.ToDictionary(h => h.OperationKey, StringComparer.Ordinal)
            ?? new Dictionary<string, IStationOperationHandler>(StringComparer.Ordinal);
        _interactionLogger = interactionLogger;
        _deviceCatalog = deviceCatalog;
        _activeCatalog = activeCatalog;
    }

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

            var writebackStation = dispatch.OperationKey switch
            {
                "PlcHandshake.V1:Operation.WriteQrResult" or "Conveyor.V1:Operation.Station3011WriteScanResult" => "3011",
                "PlcHandshake.V1:Operation.WriteWeightResult" or "Conveyor.V1:Operation.Station3012WriteScaleResult" or "Scale.V1:Operation.ReadStable" => "3012",
                "PlcHandshake.V1:Operation.WriteRoutingResult" or "Conveyor.V1:Operation.Station3022WriteRoutingResult" => "3022",
                _ => null,
            };
            if (writebackStation is not null)
            {
                using var payload = JsonDocument.Parse(dispatch.PayloadJson);
                var cycle = payload.RootElement.ValueKind == JsonValueKind.Object &&
                    payload.RootElement.TryGetProperty("cycleId", out var value) ? value : default;
                context = context with { CorrelationId = GetInteractionTraceId(writebackStation, cycle) };
            }

            // 1. 优先查表派发注册的工位特定策略 Handler
            if (_stationHandlers.TryGetValue(dispatch.OperationKey, out var handler))
            {
                return await handler.HandleAsync(device, dispatch, context, evidence, _deviceIo, cancellationToken).ConfigureAwait(false);
            }

            // 2. 其余操作走内置标准派发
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
        using var document = JsonDocument.Parse(dispatch.PayloadJson);
        var payload = document.RootElement;
        var expectedBarcode = payload.TryGetProperty("barcode", out var barcodeProperty)
            && barcodeProperty.ValueKind == JsonValueKind.String
            ? barcodeProperty.GetString() ?? string.Empty
            : string.Empty;
        var isRouting = payload.TryGetProperty("routingCycleId", out var routingCycle);
        var stationId = isRouting ? "3022" : "3011";
        var traceId = GetInteractionTraceId(stationId, isRouting ? routingCycle :
            payload.TryGetProperty("qrCycleId", out var qrCycle) ? qrCycle : default);
        var catalog = _activeCatalog?.Invoke() ?? _deviceCatalog;
        var camera = catalog is not null && catalog.Devices.TryGetValue(device, out var entry) ? entry : null;
        var connection = camera?.ConnectionOptions.ConnectionProfile;

        if (_cameraDriver is not null && connection?.Host is { Length: > 0 } host
            && string.Equals(camera?.Bindings?.ProtocolId ?? connection.Protocol,
                _cameraDriver.DriverProtocol, StringComparison.OrdinalIgnoreCase)
            && (isRouting || string.Equals(device.Value, "CAM-01", StringComparison.OrdinalIgnoreCase)))
        {
            var unitId = connection.ExtraOptions is not null
                && connection.ExtraOptions.TryGetValue("unitId", out var configuredUnit)
                && byte.TryParse(configuredUnit, out var parsedUnit)
                    ? parsedUnit
                    : 1;
            var isLocalSimulation = string.Equals(host, "127.0.0.1", StringComparison.OrdinalIgnoreCase)
                || string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase);
            if (!isLocalSimulation)
            {
                return await TriggerAndReadCameraAsync(device, stationId, traceId, dispatch, host, unitId, cancellationToken)
                    .ConfigureAwait(false);
            }
            if (!isRouting)
            {
                var simBarcode = !string.IsNullOrWhiteSpace(expectedBarcode)
                    ? expectedBarcode
                    : $"DPS{DateTime.UtcNow:yyyyMMddHHmmss}";

                _interactionLogger?.Log(
                    "CAM-01",
                    DeviceInteractionType.TriggerRead,
                    InteractionDirection.Outbound,
                    InteractionStatus.Success,
                    durationMs: 1,
                    stationId: "3011",
                    correlationId: traceId,
                    barcode: simBarcode,
                    payloadSummary: $"{{\"barcode\":\"{simBarcode}\",\"mode\":\"simulation-bypass\"}}",
                    detail: "本地 EdgeLink 仿真直通（免 2001 端口拍照触发）");

                return Succeeded(dispatch, "Success", simBarcode);
            }
        }

        string? routingBaselineResponse = null;
        if (isRouting)
        {
            var baseline = await _deviceIo.ReadAsync(device, CodeReaderProfile.Data.LastCode,
                new DeviceIoOptions { ReadMode = ReadMode.RequireFresh }, cancellationToken).ConfigureAwait(false);
            if (baseline.Quality != DeviceQuality.Good || baseline.Freshness != DeviceFreshness.Fresh)
            {
                return NotDispatched(dispatch, "复扫相机当前读码缓冲区不可读取，请检查相机通信。",
                    "RoutingCameraBaselineUnavailable");
            }

            routingBaselineResponse = JsonSerializer.Serialize(baseline.Value?.Trim(), JsonOptions);
            if (camera is not null && UsesModbusTriggerEdge(camera))
            {
                var reset = await InvokeDeviceAsync(device, CodeReaderProfile.Operation.Reset, new Unit(),
                    context, evidence, cancellationToken).ConfigureAwait(false);
                if (reset.TransportStatus != DeviceTransportStatus.ProtocolSucceeded)
                {
                    return FromTransport(dispatch, reset.TransportStatus, "复扫相机触发复位失败，请检查相机通信。",
                        reset.ProtocolStatus, reset.FaultKind);
                }
            }
        }

        // 按台账操作绑定触发相机。复扫基线必须在触发之前读取。
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var result = await InvokeDeviceAsync(
            device, CodeReaderProfile.Operation.Trigger, expectedBarcode, context, evidence, cancellationToken).ConfigureAwait(false);
        sw.Stop();

        _interactionLogger?.Log(
            device.Value,
            DeviceInteractionType.TriggerRead,
            InteractionDirection.Outbound,
            result.TransportStatus == DeviceTransportStatus.ProtocolSucceeded ? InteractionStatus.Success : InteractionStatus.Failed,
            durationMs: (int)sw.ElapsedMilliseconds,
            stationId: stationId,
            correlationId: traceId,
            barcode: expectedBarcode,
            payloadSummary: $"{{\"mode\":\"operation-trigger\",\"status\":\"{result.TransportStatus}\"}}",
            detail: $"触发读码器拍照指令 ({result.TransportStatus}, 耗时 {sw.ElapsedMilliseconds}ms)");

        if (result.TransportStatus != DeviceTransportStatus.ProtocolSucceeded)
        {
            return FromTransport(dispatch, result.TransportStatus, $"Device '{device.Value}' operation '{CodeReaderProfile.Operation.Trigger.Key}' ended with transport status {result.TransportStatus}.", result.ProtocolStatus, result.FaultKind);
        }

        return Succeeded(dispatch, result.ProtocolStatus, routingBaselineResponse);
    }

    private static string GetInteractionTraceId(string stationId, JsonElement cycle) =>
        TraceRegistry.FormatTraceId(stationId, cycle.ValueKind == JsonValueKind.String &&
            cycle.TryGetGuid(out var cycleId) ? cycleId : Guid.Empty);

    private async ValueTask<SideEffectDispatchResult> TriggerAndReadCameraAsync(
        DeviceId device,
        string stationId,
        string traceId,
        DeviceSideEffectDispatch dispatch,
        string host,
        int unitId,
        CancellationToken cancellationToken)
    {
        var camResult = await _cameraDriver!.TriggerAndReadAsync(device, host, unitId, cancellationToken).ConfigureAwait(false);
        var barcode = camResult.Barcode ?? "NoRead";
        var transportStatus = camResult.Status switch
        {
            CameraExecutionStatus.Success or CameraExecutionStatus.OpticalNoRead => DeviceTransportStatus.ProtocolSucceeded,
            CameraExecutionStatus.TriggerTimeout => DeviceTransportStatus.TimedOut,
            CameraExecutionStatus.HardwareDisconnected => DeviceTransportStatus.ConnectionLost,
            _ => DeviceTransportStatus.ProtocolRejected
        };

        var interStatus = camResult.Status switch
        {
            CameraExecutionStatus.Success => InteractionStatus.Success,
            CameraExecutionStatus.OpticalNoRead => InteractionStatus.Warning,
            _ => InteractionStatus.Failed
        };
        _interactionLogger?.Log(
            device.Value,
            DeviceInteractionType.TriggerRead,
            InteractionDirection.Outbound,
            interStatus,
            (int)camResult.LatencyMs,
            stationId: stationId,
            correlationId: traceId,
            barcode: camResult.Status == CameraExecutionStatus.Success ? QrCodePayloadParser.Parse(barcode).Barcode : null,
            payloadSummary: JsonSerializer.Serialize(new { raw = barcode }, JsonOptions),
            detail: camResult.Detail);

        if (transportStatus != DeviceTransportStatus.ProtocolSucceeded)
        {
            return FromTransport(
                dispatch,
                transportStatus,
                $"{device.Value} 拍照读码失败，请检查相机连接与触发配置（耗时 {camResult.LatencyMs} ms）。",
                camResult.Status.ToString(),
                camResult.Status == CameraExecutionStatus.HardwareDisconnected ? DeviceIoFaultKind.RemoteFailed : DeviceIoFaultKind.RemoteRejected);
        }

        return Succeeded(dispatch, camResult.Status.ToString(), barcode);
    }

    private static bool UsesModbusTriggerEdge(DeviceCatalogEntry camera)
    {
        var operations = camera.Bindings.Operations;
        return string.Equals(camera.Bindings.ProtocolId, "ModbusTcp", StringComparison.OrdinalIgnoreCase)
            && operations.TryGetValue(CodeReaderProfile.Operation.Trigger.Key, out var trigger)
            && operations.TryGetValue(CodeReaderProfile.Operation.Reset.Key, out var reset)
            && trigger.Entry is { WriteSequence: [var triggerAddress], WriteValues: [1] }
            && reset.Entry is { WriteSequence: [var resetAddress], WriteValues: [0] }
            && triggerAddress == resetAddress;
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

        var sw = System.Diagnostics.Stopwatch.StartNew();

        // 直接复用与工程诊断（TriggerPeripheralAsync）相同的底层读取路径：
        // 新鲜读取 ScaleProfile.Data.Weight，避免对只读 Modbus 称重仪表寄存器 0 发送 FC06 写入指令触发 ModbusException。
        try
        {
            var freshRead = new DeviceIoOptions { ReadMode = ReadMode.RequireFresh };
            var weightRead = await _deviceIo.ReadAsync(device, ScaleProfile.Data.Weight, freshRead, cancellationToken).ConfigureAwait(false);
            evidence.Observe(weightRead.Quality == DeviceQuality.Good ? DeviceTransportStatus.ProtocolSucceeded : DeviceTransportStatus.Unknown);
            sw.Stop();

            var readSucceeded = weightRead.Quality == DeviceQuality.Good;
            _interactionLogger?.Log(
                device.Value,
                DeviceInteractionType.ScaleAcquire,
                InteractionDirection.Outbound,
                readSucceeded ? InteractionStatus.Success : InteractionStatus.Failed,
                durationMs: (int)sw.ElapsedMilliseconds,
                stationId: "3012",
                correlationId: context.CorrelationId,
                barcode: barcode,
                payloadSummary: $"{{\"weight\":{weightRead.Value}}}",
                detail: $"称重采集结果 (Data.Weight直读): {weightRead.Quality} (耗时 {sw.ElapsedMilliseconds}ms)");

            if (!readSucceeded)
            {
                return FromTransport(
                    dispatch,
                    DeviceTransportStatus.Unknown,
                    $"Device '{device.Value}' weight read returned quality {weightRead.Quality}.",
                    weightRead.ProtocolStatus,
                    DeviceIoFaultKind.RemoteFailed);
            }

            return Succeeded(dispatch, weightRead.ProtocolStatus, JsonSerializer.Serialize(weightRead.Value, JsonOptions));
        }
        catch (NotSupportedException)
        {
            // 测试替身未实现 ReadAsync 时回退到 Operation.ReadStable 调用
        }

        var result = await InvokeDeviceAsync(device, ScaleProfile.Operation.ReadStable, barcode, context, evidence, cancellationToken).ConfigureAwait(false);
        sw.Stop();
        _interactionLogger?.Log(
            device.Value,
            DeviceInteractionType.ScaleAcquire,
            InteractionDirection.Outbound,
            result.TransportStatus == DeviceTransportStatus.ProtocolSucceeded ? InteractionStatus.Success : InteractionStatus.Failed,
            durationMs: (int)sw.ElapsedMilliseconds,
            stationId: "3012",
            correlationId: context.CorrelationId,
            barcode: barcode,
            payloadSummary: $"{{\"weight\":{result.Response}}}",
            detail: $"称重采集结果: {result.TransportStatus} (耗时 {sw.ElapsedMilliseconds}ms)");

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
        if (payload is null)
        {
            return NotDispatched(dispatch, "QR writeback payload is invalid; no PLC write was attempted.", "InvalidSideEffectPayload");
        }

        var barcode = payload.Barcode ?? string.Empty;
        var isSuccess = payload.Success ?? (string.IsNullOrEmpty(payload.RejectReason) && !string.IsNullOrEmpty(barcode) && !string.Equals(barcode, "NoRead", StringComparison.OrdinalIgnoreCase));

        // 1. 若目标设备为真实输送线 CONVEYOR-01 或明确为输送线 3011 操作，执行工位策略处理器回写
        if (string.Equals(device.Value, "CONVEYOR-01", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(dispatch.OperationKey, "Conveyor.V1:Operation.Station3011WriteScanResult", StringComparison.Ordinal))
        {
            if (_stationHandlers.TryGetValue("Conveyor.V1:Operation.Station3011WriteScanResult", out var stationHandler))
            {
                return await stationHandler.HandleAsync(device, dispatch, context, evidence, _deviceIo, cancellationToken).ConfigureAwait(false);
            }
            await WriteDeviceAsync(device, ConveyorProfile.Station3011.Barcode, isSuccess ? barcode : "NoRead", context, evidence, cancellationToken).ConfigureAwait(false);
            DeviceWriteResult flagWrite = isSuccess
                ? await WriteDeviceAsync(device, ConveyorProfile.Station3011.ScanDone, true, context, evidence, cancellationToken).ConfigureAwait(false)
                : await WriteDeviceAsync(device, ConveyorProfile.Station3011.ScanFailed, true, context, evidence, cancellationToken).ConfigureAwait(false);

            return flagWrite.TransportStatus == DeviceTransportStatus.ProtocolSucceeded
                ? Succeeded(dispatch, flagWrite.ProtocolStatus, null)
                : FromTransport(dispatch, flagWrite.TransportStatus, $"Station3011 write ended with status {flagWrite.TransportStatus}.", flagWrite.ProtocolStatus, flagWrite.FaultKind);
        }

        // 2. 否则按单设备单一写序回写虚拟 PLC-01 握手点位（保持向后兼容）
        var barcodeWrite = await WriteDeviceAsync(device, PlcHandshakeProfile.Response.QrBarcode, barcode, context, evidence, cancellationToken).ConfigureAwait(false);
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
        var qrFlagWrite = isSuccess
            ? await WriteDeviceAsync(device, PlcHandshakeProfile.Response.QrDone, true, context, evidence, cancellationToken).ConfigureAwait(false)
            : await WriteDeviceAsync(device, PlcHandshakeProfile.Response.QrFailed, true, context, evidence, cancellationToken).ConfigureAwait(false);
        return qrFlagWrite.TransportStatus == DeviceTransportStatus.ProtocolSucceeded
            ? Succeeded(dispatch, qrFlagWrite.ProtocolStatus, null)
            : FromTransport(dispatch, qrFlagWrite.TransportStatus, $"QR writeback flag write ended with status {qrFlagWrite.TransportStatus}.", qrFlagWrite.ProtocolStatus, qrFlagWrite.FaultKind);
    }

    private async ValueTask<SideEffectDispatchResult> WriteWeightResultAsync(
        DeviceId device,
        DeviceSideEffectDispatch dispatch,
        DeviceIoContext context,
        DispatchEvidence evidence,
        CancellationToken cancellationToken)
    {
        var payload = JsonSerializer.Deserialize<WeightWritebackPayload>(dispatch.PayloadJson, JsonOptions);
        if (payload is null || string.IsNullOrEmpty(payload.Decision))
        {
            return NotDispatched(dispatch, "Weight writeback payload is invalid; no PLC write was attempted.", "InvalidSideEffectPayload");
        }

        // 1. 若目标设备为真实输送线 CONVEYOR-01 或明确为输送线 3012 操作，执行工位策略处理器回写
        if (string.Equals(device.Value, "CONVEYOR-01", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(dispatch.OperationKey, "Conveyor.V1:Operation.Station3012WriteScaleResult", StringComparison.Ordinal))
        {
            if (_stationHandlers.TryGetValue("Conveyor.V1:Operation.Station3012WriteScaleResult", out var stationHandler))
            {
                return await stationHandler.HandleAsync(device, dispatch, context, evidence, _deviceIo, cancellationToken).ConfigureAwait(false);
            }

            var isOk = string.Equals(payload.Decision, "Continue", StringComparison.OrdinalIgnoreCase);
            short qualityFlag = isOk ? (short)1 : (short)2;
            var correlationId = string.IsNullOrWhiteSpace(payload.Barcode) ? null : payload.Barcode.Trim();

            var flagWrite = await WriteDeviceAsync(device, ConveyorProfile.Station3012.QualityFlag, qualityFlag, context, evidence, cancellationToken).ConfigureAwait(false);
            var doneWrite = await WriteDeviceAsync(device, ConveyorProfile.Station3012.ScaleDone, true, context, evidence, cancellationToken).ConfigureAwait(false);
            var allSucceeded = flagWrite.TransportStatus == DeviceTransportStatus.ProtocolSucceeded
                && doneWrite.TransportStatus == DeviceTransportStatus.ProtocolSucceeded;

            _interactionLogger?.Log(
                device.Value,
                DeviceInteractionType.ResultWriteback,
                InteractionDirection.Outbound,
                allSucceeded ? InteractionStatus.Success : InteractionStatus.Failed,
                stationId: "3012",
                correlationId: context.CorrelationId,
                barcode: correlationId,
                payloadSummary: $"{{\"flag\":{qualityFlag}}}",
                detail: allSucceeded
                    ? $"3012 称重结果写回 [flag={qualityFlag}] ({doneWrite.TransportStatus})"
                    : $"3012 称重结果写回失败: QualityFlag={flagWrite.TransportStatus}, ScaleDone={doneWrite.TransportStatus}");

            if (flagWrite.TransportStatus != DeviceTransportStatus.ProtocolSucceeded)
            {
                return FromTransport(dispatch, flagWrite.TransportStatus, $"Station3012 QualityFlag write ended with status {flagWrite.TransportStatus}.", flagWrite.ProtocolStatus, flagWrite.FaultKind);
            }

            return doneWrite.TransportStatus == DeviceTransportStatus.ProtocolSucceeded
                ? Succeeded(dispatch, doneWrite.ProtocolStatus, null)
                : FromTransport(dispatch, doneWrite.TransportStatus, $"Station3012 write ended with status {doneWrite.TransportStatus}.", doneWrite.ProtocolStatus, doneWrite.FaultKind);
        }

        // 2. 否则按单设备单一写序回写虚拟 PLC-01 握手点位（保持向后兼容）
        var decisionWrite = await WriteDeviceAsync(device, PlcHandshakeProfile.Response.WeightDecision, payload.Decision ?? string.Empty, context, evidence, cancellationToken).ConfigureAwait(false);
        if (decisionWrite.TransportStatus != DeviceTransportStatus.ProtocolSucceeded)
        {
            return FromTransport(dispatch, decisionWrite.TransportStatus, $"Weight writeback aborted after decision write status {decisionWrite.TransportStatus}.", decisionWrite.ProtocolStatus, decisionWrite.FaultKind);
        }
        var reasonWrite = await WriteDeviceAsync(device, PlcHandshakeProfile.Response.WeightReason, payload.Reason ?? string.Empty, context, evidence, cancellationToken).ConfigureAwait(false);
        if (reasonWrite.TransportStatus != DeviceTransportStatus.ProtocolSucceeded)
        {
            return FromTransport(dispatch, reasonWrite.TransportStatus, $"Weight writeback aborted after reason write status {reasonWrite.TransportStatus}.", reasonWrite.ProtocolStatus, reasonWrite.FaultKind);
        }
        var weightDoneWrite = await WriteDeviceAsync(device, PlcHandshakeProfile.Response.WeightDone, true, context, evidence, cancellationToken).ConfigureAwait(false);
        return weightDoneWrite.TransportStatus == DeviceTransportStatus.ProtocolSucceeded
            ? Succeeded(dispatch, weightDoneWrite.ProtocolStatus, null)
            : FromTransport(dispatch, weightDoneWrite.TransportStatus, $"Weight writeback done-flag write ended with status {weightDoneWrite.TransportStatus}.", weightDoneWrite.ProtocolStatus, weightDoneWrite.FaultKind);
    }

    private async ValueTask<SideEffectDispatchResult> ClearStation3011HandshakeAsync(
        DeviceId device,
        DeviceSideEffectDispatch dispatch,
        DeviceIoContext context,
        DispatchEvidence evidence,
        CancellationToken cancellationToken)
    {
        var conveyorDevice = string.Equals(device.Value, "CONVEYOR-01", StringComparison.OrdinalIgnoreCase)
            ? device
            : new DeviceId("CONVEYOR-01");
        await WriteDeviceAsync(conveyorDevice, ConveyorProfile.Station3011.ScanDone, false, context, evidence, cancellationToken).ConfigureAwait(false);
        var failedWrite = await WriteDeviceAsync(conveyorDevice, ConveyorProfile.Station3011.ScanFailed, false, context, evidence, cancellationToken).ConfigureAwait(false);
        return Succeeded(dispatch, failedWrite.ProtocolStatus, null);
    }

    private async ValueTask<SideEffectDispatchResult> ClearStation3012HandshakeAsync(
        DeviceId device,
        DeviceSideEffectDispatch dispatch,
        DeviceIoContext context,
        DispatchEvidence evidence,
        CancellationToken cancellationToken)
    {
        var conveyorDevice = string.Equals(device.Value, "CONVEYOR-01", StringComparison.OrdinalIgnoreCase)
            ? device
            : new DeviceId("CONVEYOR-01");
        var doneWrite = await WriteDeviceAsync(conveyorDevice, ConveyorProfile.Station3012.ScaleDone, false, context, evidence, cancellationToken).ConfigureAwait(false);
        await WriteDeviceAsync(conveyorDevice, ConveyorProfile.Station3012.QualityFlag, (short)0, context, evidence, cancellationToken).ConfigureAwait(false);
        await WriteDeviceAsync(conveyorDevice, ConveyorProfile.Station3012.GrossWeight, 0.0f, context, evidence, cancellationToken).ConfigureAwait(false);
        await WriteDeviceAsync(conveyorDevice, ConveyorProfile.Station3012.NetWeight, 0.0f, context, evidence, cancellationToken).ConfigureAwait(false);
        return Succeeded(dispatch, doneWrite.ProtocolStatus, null);
    }

    private async ValueTask<SideEffectDispatchResult> WriteRoutingResultAsync(
        DeviceId device,
        DeviceSideEffectDispatch dispatch,
        DeviceIoContext context,
        DispatchEvidence evidence,
        CancellationToken cancellationToken)
    {
        if (string.Equals(device.Value, "CONVEYOR-01", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(dispatch.OperationKey, "Conveyor.V1:Operation.Station3022WriteRoutingResult", StringComparison.Ordinal) ||
            (_deviceCatalog is not null &&
             _deviceCatalog.Devices.TryGetValue(device, out var catalogEntry) &&
             catalogEntry.Bindings.Points.ContainsKey(ConveyorProfile.Station3022.ScanDone.Key.Key)))
        {
            if (_stationHandlers.TryGetValue("Conveyor.V1:Operation.Station3022WriteRoutingResult", out var handler))
            {
                return await handler.HandleAsync(device, dispatch, context, evidence, _deviceIo, cancellationToken).ConfigureAwait(false);
            }
            return await new StationHandlers.Station3022WriteRoutingResultHandler(_interactionLogger)
                .HandleAsync(device, dispatch, context, evidence, _deviceIo, cancellationToken).ConfigureAwait(false);
        }

        var payload = JsonSerializer.Deserialize<RoutingWritebackPayload>(dispatch.PayloadJson, JsonOptions);
        if (payload is null)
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
        var doneWrite = await WriteDeviceAsync(device, PlcHandshakeProfile.Response.RoutingDone, true, context, evidence, cancellationToken).ConfigureAwait(false);
        return doneWrite.TransportStatus == DeviceTransportStatus.ProtocolSucceeded
            ? Succeeded(dispatch, doneWrite.ProtocolStatus, null)
            : FromTransport(dispatch, doneWrite.TransportStatus, $"Routing writeback done-flag write ended with status {doneWrite.TransportStatus}.", doneWrite.ProtocolStatus, doneWrite.FaultKind);
    }

    internal static SideEffectDispatchResult Succeeded(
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

    internal static SideEffectDispatchResult FromTransport(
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
        var result = await _deviceIo.WriteAsync(device, point, value, context, cancellationToken).ConfigureAwait(false);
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
        var result = await _deviceIo.InvokeAsync(device, operation, request, context, cancellationToken).ConfigureAwait(false);
        evidence.Observe(result.TransportStatus);
        return result;
    }

    private sealed record QrWritebackPayload(long ResultSeq, string? Barcode, string? RejectReason, bool? Success = null);

    private sealed record WeightWritebackPayload(long ResultSeq, string? Decision, string? Reason, double? GrossWeight = null, double? NetWeight = null, string? Barcode = null);

    private async ValueTask<SideEffectDispatchResult> WritePickTaskAsync(
        DeviceId device,
        DeviceSideEffectDispatch dispatch,
        DeviceIoContext context,
        DispatchEvidence evidence,
        CancellationToken cancellationToken)
    {
        var payload = JsonSerializer.Deserialize<PickTaskWritebackPayload>(dispatch.PayloadJson, JsonOptions);
        if (payload is null)
        {
            return NotDispatched(dispatch, "Pick task writeback payload is invalid; no PLC write was attempted.", "InvalidSideEffectPayload");
        }

        if (!string.IsNullOrEmpty(payload.RejectReason))
        {
            var rejectWrite = await WriteDeviceAsync(device, PlcHandshakeProfile.Response.PickTaskReady, true, context, evidence, cancellationToken).ConfigureAwait(false);
            return rejectWrite.TransportStatus == DeviceTransportStatus.ProtocolSucceeded
                ? Succeeded(dispatch, rejectWrite.ProtocolStatus, null)
                : FromTransport(dispatch, rejectWrite.TransportStatus, $"Pick task reject write ended with status {rejectWrite.TransportStatus}.", rejectWrite.ProtocolStatus, rejectWrite.FaultKind);
        }

        // 写入既有 PLC 握手点位（保证向下兼容）
        await WriteDeviceAsync(device, PlcHandshakeProfile.Response.PickTaskBarcode, payload.Barcode ?? string.Empty, context, evidence, cancellationToken).ConfigureAwait(false);
        await WriteDeviceAsync(device, PlcHandshakeProfile.Response.PickTaskArea, payload.Area ?? string.Empty, context, evidence, cancellationToken).ConfigureAwait(false);
        await WriteDeviceAsync(device, PlcHandshakeProfile.Response.PickTaskReady, true, context, evidence, cancellationToken).ConfigureAwait(false);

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
        if (payload is null || string.IsNullOrEmpty(payload.StationId))
        {
            return NotDispatched(dispatch, "Place task writeback payload is invalid; no PLC write was attempted.", "InvalidSideEffectPayload");
        }

        // 写入既有 PLC 握手点位（保证向下兼容）
        await WriteDeviceAsync(device, PlcHandshakeProfile.Response.PlaceTaskStationId, payload.StationId, context, evidence, cancellationToken).ConfigureAwait(false);
        await WriteDeviceAsync(device, PlcHandshakeProfile.Response.PlaceTaskPlacement, payload.PlacementId ?? string.Empty, context, evidence, cancellationToken).ConfigureAwait(false);
        await WriteDeviceAsync(device, PlcHandshakeProfile.Response.PlaceTaskRoute, payload.Route ?? string.Empty, context, evidence, cancellationToken).ConfigureAwait(false);
        await WriteDeviceAsync(device, PlcHandshakeProfile.Response.PlaceTaskReady, true, context, evidence, cancellationToken).ConfigureAwait(false);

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
}
