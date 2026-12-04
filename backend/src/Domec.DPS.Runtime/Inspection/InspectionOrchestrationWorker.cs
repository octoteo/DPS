using System.Text.Json;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Devices;
using Domec.DPS.Application.Production;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Communication.Abstractions.Io;
using Domec.DPS.Domain.Devices;
using Domec.DPS.Runtime.Commands;
using Domec.DPS.Runtime.Devices.Camera;
using Domec.DPS.Runtime.Devices.InteractionLogs;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Domec.DPS.Runtime.Inspection;

/// <summary>
/// S1 检测编排 Worker：把 PLC 握手点与相机读码观察转换为 Inspection.ProcessSignal 系统意图。
/// 它只提交意图与读取设备缓存/新鲜点，绝不直接提交业务事实；业务事实一律经 Production Single Writer。
/// 启动时执行一次恢复扫描：未过游标的 Seq 会被重新提交，executor 端 Seq 幂等保证不重复触发设备（INS-001/012）。
/// 宿主未注册统一设备 I/O 时（如最小 Runtime 容器）保持停用。
/// </summary>
internal sealed class InspectionOrchestrationWorker(
    IServiceProvider provider,
    IProductionCoordinator coordinator,
    IOptions<InspectionRuntimeOptions> options,
    IOptions<InspectionHardwareOptions>? hardwareOptions,
    ILogger<InspectionOrchestrationWorker> logger) : BackgroundService, ISideEffectResultObserver
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private long? _pendingQrReqSeq;

    private volatile string? _active3011TraceId;

    private volatile PendingRoutingRequest? _pendingRoutingRequest;

    /// <summary>在途 QR 触发的起拍时刻（15 秒读不到结果即放弃，fail-closed）。</summary>
    private readonly System.Collections.Concurrent.ConcurrentDictionary<long, DateTimeOffset> _pollStartedAt = new();

    /// <summary>信号路径读取选项：强制 Fresh Read（CacheOnly 会读到订阅缓存的上一箱旧值）。</summary>
    private static readonly DeviceIoOptions FreshReadOptions = new() { ReadMode = ReadMode.RequireFresh };

    private sealed record PendingRoutingRequest(long Seq, string? Barcode, string? BaselineCode, DateTimeOffset StartedAt);

    private IDeviceIo? DeviceIo => provider.GetService<IDeviceIo>();

    private IInspectionRepository? InspectionRepository => provider.GetService<IInspectionRepository>();

    private IPeripheralObservabilityService? Observability => provider.GetService<IPeripheralObservabilityService>();

    private ISystemConfigReader? ConfigReader => provider.GetService<ISystemConfigReader>();

    private IDeviceInteractionLogger? InteractionLogger => provider.GetService<IDeviceInteractionLogger>();

    private TraceRegistry TraceRegistry => provider.GetService<TraceRegistry>() ?? _fallbackTraceRegistry;

    private readonly TraceRegistry _fallbackTraceRegistry = new();

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.OrchestrationEnabled || DeviceIo is not { } deviceIo)
        {
            return;
        }
        // 恢复扫描与观察订阅都允许反复重试：设备台账/连接尚未就绪时保持等待。
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RecoverStartupSequencesAsync(deviceIo, stoppingToken).ConfigureAwait(false);
                break;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                RuntimeLog.InspectionOrchestrationRetry(logger, "startup-recovery", exception);
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken).ConfigureAwait(false);
            }
        }

        var plcTask = ObservePlcAsync(deviceIo, stoppingToken);
        var conveyorTask = ObserveConveyorAsync(deviceIo, stoppingToken);
        var qrPollTask = PollQrCameraAsync(deviceIo, stoppingToken);
        var routingPollTask = PollRoutingCameraAsync(deviceIo, stoppingToken);
        var watchdogTask = WatchdogAuditAsync(deviceIo, stoppingToken);
        try
        {
            await Task.WhenAll(plcTask, conveyorTask, qrPollTask, routingPollTask, watchdogTask).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // 停机：观察循环随令牌结束。
        }
    }

    public async ValueTask OnSideEffectCompletedAsync(
        DeviceSideEffectDispatch dispatch,
        SideEffectDispatchResult result,
        CancellationToken cancellationToken)
    {
        if (DeviceIo is null)
        {
            return;
        }
        var isPickTask = string.Equals(dispatch.OperationKey, "PlcHandshake.V1:Operation.WritePickTask", StringComparison.Ordinal) ||
                         string.Equals(dispatch.OperationKey, "PalletizerRobot.V1:Operation.WritePickTask", StringComparison.Ordinal);
        var isPlaceTask = string.Equals(dispatch.OperationKey, "PlcHandshake.V1:Operation.WritePlaceTask", StringComparison.Ordinal) ||
                          string.Equals(dispatch.OperationKey, "PalletizerRobot.V1:Operation.WritePlaceTask", StringComparison.Ordinal);

        if (result.Outcome == SideEffectOutcome.DispatchedButUnknown && (isPickTask || isPlaceTask))
        {
            // PLZ-008：任务写 PLC 不可证明 → 任务标记 Unknown，等待 R8 对账，不自动重发。
            var unknownPayload = JsonSerializer.Deserialize<RobotTaskPayload>(dispatch.PayloadJson, JsonOptions);
            var inspectionRepository = InspectionRepository;
            if (unknownPayload is { TaskId: not null } && inspectionRepository is not null &&
                await inspectionRepository.MarkRobotTaskUnknownAsync(
                    unknownPayload.TaskId.Value,
                    isPickTask,
                    result.Detail ?? "dispatch outcome unknown",
                    new RuntimeEventCursor("inspection-direct-writes", 0, 0),
                    CancellationToken.None).ConfigureAwait(false))
            {
                return;
            }
        }
        if (string.Equals(dispatch.OperationKey, "CodeReader.V1:Operation.Trigger", StringComparison.Ordinal))
        {
            try
            {
                // CAM-01（QR）与 CAM-02（Routing）共用 Trigger 操作，以载荷字段
                // 区分归属：必须按"属性是否存在"判别——反序列化后 QrReqSeq 缺省
                // 为 0，`>= 0` 判别会把路由触发误判为 QR 触发（seq 0）。
                using var document = JsonDocument.Parse(dispatch.PayloadJson);
                if (document.RootElement.TryGetProperty("qrReqSeq", out _))
                {
                    var qrPayload = JsonSerializer.Deserialize<CameraTriggerPayload>(dispatch.PayloadJson, JsonOptions);
                    if (qrPayload is { QrReqSeq: >= 0 })
                    {
                        if (result.Outcome != SideEffectOutcome.Succeeded)
                        {
                            var traceId3011 = Interlocked.Exchange(ref _active3011TraceId, null);
                            InteractionLogger?.Log(
                                options.Value.CameraDeviceId,
                                DeviceInteractionType.TriggerRead,
                                InteractionDirection.Inbound,
                                InteractionStatus.Failed,
                                stationId: "3011",
                                correlationId: traceId3011,
                                payloadSummary: JsonSerializer.Serialize(new { outcome = result.Outcome.ToString() }, JsonOptions),
                                detail: $"3011 扫码触发派发失败 ({result.Outcome}): {result.Detail}");
                            var now = DateTimeOffset.UtcNow;
                            Observability?.RecordObservation(new PeripheralRecord(
                                qrPayload.QrReqSeq,
                                options.Value.CameraDeviceId,
                                now,
                                null,
                                null,
                                null,
                                null,
                                DeviceQuality.Bad.ToString(),
                                DeviceFreshness.Fresh.ToString(),
                                $"S1 扫码触发失败 ({result.Outcome}): {result.Detail}"));

                            await SubmitSignalAsync(new InspectionSignalIntent(
                                InspectionSignalKinds.QrResult,
                                qrPayload.QrReqSeq,
                                Code: null,
                                Quality: DeviceQuality.Bad.ToString(),
                                Freshness: DeviceFreshness.Fresh.ToString(),
                                SourceTimestamp: now,
                                ObservedAt: now), cancellationToken).ConfigureAwait(false);
                            return;
                        }

                        var directCode = result.ResponseJson?.Trim();
                        if (!string.IsNullOrWhiteSpace(directCode))
                        {
                            var camera = new DeviceId(options.Value.CameraDeviceId);
                            var isNoRead = IsOpticalNoRead(directCode);

                            var quality = isNoRead ? DeviceQuality.Bad : DeviceQuality.Good;
                            var freshness = DeviceFreshness.Fresh;
                            var now = DateTimeOffset.UtcNow;

                            var traceId3011 = Interlocked.Exchange(ref _active3011TraceId, null);
                            if (!isNoRead && traceId3011 is not null)
                            {
                                var parsedQr = Domec.DPS.Domain.Production.QrCodePayloadParser.Parse(directCode);
                                var aliasBarcode = !string.IsNullOrWhiteSpace(parsedQr.Barcode) ? parsedQr.Barcode.Trim() : directCode;
                                TraceRegistry.BindAlias(traceId3011, aliasBarcode);
                            }
                            else if (isNoRead)
                            {
                                InteractionLogger?.Log(
                                    camera.Value,
                                    DeviceInteractionType.TriggerRead,
                                    InteractionDirection.Inbound,
                                    InteractionStatus.Warning,
                                    stationId: "3011",
                                    correlationId: traceId3011,
                                    payloadSummary: JsonSerializer.Serialize(new { raw = directCode }, JsonOptions),
                                    detail: $"3011 扫码直通返回未识读 ({directCode})");
                            }

                            Observability?.RecordObservation(new PeripheralRecord(
                                qrPayload.QrReqSeq,
                                camera.Value,
                                now,
                                isNoRead ? null : directCode,
                                null,
                                null,
                                null,
                                quality.ToString(),
                                freshness.ToString(),
                                isNoRead ? "S1 扫码失败 (NoRead/Timeout)" : "S1 扫码直通读取成功"));

                            await SubmitSignalAsync(new InspectionSignalIntent(
                                InspectionSignalKinds.QrResult,
                                qrPayload.QrReqSeq,
                                Code: isNoRead ? null : directCode,
                                Quality: quality.ToString(),
                                Freshness: freshness.ToString(),
                                SourceTimestamp: now,
                                ObservedAt: now), cancellationToken).ConfigureAwait(false);
                            return;
                        }

                        _pollStartedAt[qrPayload.QrReqSeq] = DateTimeOffset.UtcNow;
                        _pendingQrReqSeq = qrPayload.QrReqSeq;
                    }
                    return;
                }
                if (document.RootElement.TryGetProperty("routingReqSeq", out _))
                {
                    var routingPayload = JsonSerializer.Deserialize<RoutingTriggerPayload>(dispatch.PayloadJson, JsonOptions);
                    if (routingPayload is { RoutingReqSeq: >= 0 })
                    {
                        var isDirectResult = result.ProtocolCode is
                            nameof(CameraExecutionStatus.Success) or nameof(CameraExecutionStatus.OpticalNoRead);
                        if (result.Outcome != SideEffectOutcome.Succeeded || isDirectResult)
                        {
                            var raw = result.ResponseJson?.Trim();
                            var code = result.Outcome == SideEffectOutcome.Succeeded &&
                                result.ProtocolCode == nameof(CameraExecutionStatus.Success) &&
                                !string.IsNullOrWhiteSpace(raw) && !IsOpticalNoRead(raw) ? raw : null;
                            var now = DateTimeOffset.UtcNow;
                            var quality = code is null ? DeviceQuality.Bad : DeviceQuality.Good;
                            InteractionLogger?.Log(
                                dispatch.DeviceId,
                                DeviceInteractionType.TriggerRead,
                                InteractionDirection.Inbound,
                                code is null ? InteractionStatus.Warning : InteractionStatus.Success,
                                stationId: "3022",
                                correlationId: routingPayload.Barcode,
                                detail: code is null ? "3022 本轮复扫未取得有效条码" : "3022 本轮复扫取码成功");
                            Observability?.RecordObservation(new PeripheralRecord(
                                routingPayload.RoutingReqSeq, dispatch.DeviceId, now, code, null, null, null,
                                quality.ToString(), DeviceFreshness.Fresh.ToString(),
                                code is null ? "S2 复扫未读出" : "S2 复扫读取成功"));
                            await SubmitSignalAsync(new InspectionSignalIntent(
                                InspectionSignalKinds.RoutingResult,
                                routingPayload.RoutingReqSeq,
                                Barcode: routingPayload.Barcode,
                                Code: code,
                                Quality: quality.ToString(),
                                Freshness: DeviceFreshness.Fresh.ToString(),
                                SourceTimestamp: now,
                                ObservedAt: now), cancellationToken).ConfigureAwait(false);
                            return;
                        }

                        var baselineCode = result.ResponseJson is { } response
                            ? JsonSerializer.Deserialize<string>(response, JsonOptions)
                            : null;
                        _pendingRoutingRequest = new PendingRoutingRequest(routingPayload.RoutingReqSeq,
                            routingPayload.Barcode, baselineCode, DateTimeOffset.UtcNow);
                    }
                }
            }
            catch (Exception exception)
            {
                RuntimeLog.InspectionOrchestrationRetry(logger, "side-effect-observer", exception);
            }
            return;
        }
        if (string.Equals(dispatch.OperationKey, "Scale.V1:Operation.ReadStable", StringComparison.Ordinal))
        {
            try
            {
                if (result.Outcome != SideEffectOutcome.Succeeded)
                {
                    var scalePayload = JsonSerializer.Deserialize<ScaleReadPayload>(dispatch.PayloadJson, JsonOptions);
                    if (scalePayload is { ScaleReqSeq: >= 0 })
                    {
                        InteractionLogger?.Log(
                            options.Value.ScaleDeviceId,
                            DeviceInteractionType.ScaleAcquire,
                            InteractionDirection.Inbound,
                            InteractionStatus.Failed,
                            stationId: "3012",
                            correlationId: string.IsNullOrWhiteSpace(scalePayload.Barcode) ? null : scalePayload.Barcode,
                            payloadSummary: $"{{\"outcome\":\"{result.Outcome}\"}}",
                            detail: $"3012 称重派发失败 ({result.Outcome}): {result.Detail}");
                        var now = DateTimeOffset.UtcNow;
                        await SubmitSignalAsync(new InspectionSignalIntent(
                            InspectionSignalKinds.ScaleResult,
                            scalePayload.ScaleReqSeq,
                            Barcode: scalePayload.Barcode,
                            WeightKg: null,
                            WeightUnit: "kg",
                            Quality: DeviceQuality.Bad.ToString(),
                            Freshness: DeviceFreshness.Fresh.ToString(),
                            Stable: false,
                            SourceTimestamp: now,
                            ObservedAt: now), cancellationToken).ConfigureAwait(false);
                    }
                    return;
                }
                await SubmitScaleResultFromDeviceAsync(DeviceIo!, dispatch, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                RuntimeLog.InspectionOrchestrationRetry(logger, "side-effect-observer", exception);
            }
            return;
        }
        if (result.Outcome != SideEffectOutcome.Succeeded)
        {
            return;
        }
    }
    /// <summary>启动扫描：把当前 PLC 握手点值作为信号重放，executor 端 Seq 游标负责去重。</summary>
    private async Task RecoverStartupSequencesAsync(IDeviceIo deviceIo, CancellationToken stoppingToken)
    {
        var plc = new DeviceId(options.Value.PlcDeviceId);
        if (string.Equals(plc.Value, options.Value.ConveyorDeviceId, StringComparison.OrdinalIgnoreCase))
        {
            // 真实输送线模式：不依赖虚拟 PlcHandshake 游标，工位事件由 ObserveConveyorAsync 实时驱动
            return;
        }
        var qrReqSeq = await deviceIo.ReadAsync(plc, PlcHandshakeProfile.Inspection.QrReqSeq, FreshReadOptions, stoppingToken).ConfigureAwait(false);
        if (qrReqSeq.Value is long qrSeq && qrSeq >= 0 && qrReqSeq.Quality is Domain.Devices.DeviceQuality.Good)
        {
            await SubmitSignalAsync(new InspectionSignalIntent(InspectionSignalKinds.QrRequest, qrSeq), stoppingToken).ConfigureAwait(false);
        }

        var scaleReqSeq = await deviceIo.ReadAsync(plc, PlcHandshakeProfile.Inspection.ScaleReqSeq, FreshReadOptions, stoppingToken).ConfigureAwait(false);
        if (scaleReqSeq.Value is long scaleSeq && scaleSeq >= 0 && scaleReqSeq.Quality is Domain.Devices.DeviceQuality.Good)
        {
            await SubmitScaleRequestSignalAsync(deviceIo, plc, scaleSeq, stoppingToken).ConfigureAwait(false);
        }

        var doneSeq = await deviceIo.ReadAsync(plc, PlcHandshakeProfile.Inspection.DoneSeq, FreshReadOptions, stoppingToken).ConfigureAwait(false);
        if (doneSeq.Value is long done && done >= 0 && doneSeq.Quality is Domain.Devices.DeviceQuality.Good)
        {
            await SubmitCompletionEvidenceSignalAsync(deviceIo, plc, done, stoppingToken).ConfigureAwait(false);
        }

        var routingReqSeq = await deviceIo.ReadAsync(plc, PlcHandshakeProfile.Inspection.RoutingReqSeq, FreshReadOptions, stoppingToken).ConfigureAwait(false);
        if (routingReqSeq.Value is long routingSeq && routingSeq >= 0 && routingReqSeq.Quality is Domain.Devices.DeviceQuality.Good)
        {
            await SubmitRoutingRequestSignalAsync(deviceIo, plc, routingSeq, stoppingToken).ConfigureAwait(false);
        }

        var routingDoneSeq = await deviceIo.ReadAsync(plc, PlcHandshakeProfile.Inspection.RoutingDoneSeq, FreshReadOptions, stoppingToken).ConfigureAwait(false);
        if (routingDoneSeq.Value is long routingDone && routingDone >= 0 && routingDoneSeq.Quality is Domain.Devices.DeviceQuality.Good)
        {
            await SubmitRoutingCompletionSignalAsync(deviceIo, plc, routingDone, stoppingToken).ConfigureAwait(false);
        }

        var pickReqSeq = await deviceIo.ReadAsync(plc, PlcHandshakeProfile.Inspection.PickReqSeq, FreshReadOptions, stoppingToken).ConfigureAwait(false);
        if (pickReqSeq.Value is long pickReq && pickReq >= 0 && pickReqSeq.Quality is Domain.Devices.DeviceQuality.Good)
        {
            await SubmitPickRequestSignalAsync(deviceIo, plc, pickReq, stoppingToken).ConfigureAwait(false);
        }

        var pickDoneSeq = await deviceIo.ReadAsync(plc, PlcHandshakeProfile.Inspection.PickDoneSeq, FreshReadOptions, stoppingToken).ConfigureAwait(false);
        if (pickDoneSeq.Value is long pickDone && pickDone >= 0 && pickDoneSeq.Quality is Domain.Devices.DeviceQuality.Good)
        {
            await SubmitRobotDoneSignalAsync(deviceIo, plc, pickDone, InspectionSignalKinds.PickDone, stoppingToken).ConfigureAwait(false);
        }

        var placeDoneSeq = await deviceIo.ReadAsync(plc, PlcHandshakeProfile.Inspection.PlaceDoneSeq, FreshReadOptions, stoppingToken).ConfigureAwait(false);
        if (placeDoneSeq.Value is long placeDone && placeDone >= 0 && placeDoneSeq.Quality is Domain.Devices.DeviceQuality.Good)
        {
            await SubmitRobotDoneSignalAsync(deviceIo, plc, placeDone, InspectionSignalKinds.PlaceDone, stoppingToken).ConfigureAwait(false);
        }
    }

    private async Task ObservePlcAsync(IDeviceIo deviceIo, CancellationToken stoppingToken)
    {
        var plc = new DeviceId(options.Value.PlcDeviceId);
        if (string.Equals(plc.Value, options.Value.ConveyorDeviceId, StringComparison.OrdinalIgnoreCase))
        {
            // 真实输送线模式由 ObserveConveyorAsync 负责监听
            return;
        }
        var keys = new[]
        {
            PlcHandshakeProfile.Inspection.QrReqSeq.Key,
            PlcHandshakeProfile.Inspection.ScaleReqSeq.Key,
            PlcHandshakeProfile.Inspection.DoneSeq.Key,
            PlcHandshakeProfile.Inspection.RoutingReqSeq.Key,
            PlcHandshakeProfile.Inspection.RoutingDoneSeq.Key,
            PlcHandshakeProfile.Inspection.PickReqSeq.Key,
            PlcHandshakeProfile.Inspection.PickAcceptedSeq.Key,
            PlcHandshakeProfile.Inspection.PickDoneSeq.Key,
            PlcHandshakeProfile.Inspection.PlaceAcceptedSeq.Key,
            PlcHandshakeProfile.Inspection.PlaceDoneSeq.Key,
        };
        var lastQrSeq = 0L;
        var lastScaleSeq = 0L;
        var lastDoneSeq = 0L;
        var lastRoutingSeq = 0L;
        var lastRoutingDoneSeq = 0L;
        var lastPickReqSeq = 0L;
        var lastPickAcceptedSeq = 0L;
        var lastPickDoneSeq = 0L;
        var lastPlaceAcceptedSeq = 0L;
        var lastPlaceDoneSeq = 0L;
        await foreach (var change in deviceIo.ObserveAsync(plc, keys, stoppingToken).ConfigureAwait(false))
        {
            var value = ToLong(change.Value);
            if (value is null)
            {
                continue;
            }
            switch (change.Point.Key)
            {
                case "Inspection.QrReqSeq" when value.Value > lastQrSeq:
                    lastQrSeq = value.Value;
                    await SubmitSignalAsync(
                        new InspectionSignalIntent(InspectionSignalKinds.QrRequest, value.Value),
                        stoppingToken).ConfigureAwait(false);
                    break;
                case "Inspection.ScaleReqSeq" when value.Value > lastScaleSeq:
                    lastScaleSeq = value.Value;
                    await SubmitScaleRequestSignalAsync(deviceIo, plc, value.Value, stoppingToken).ConfigureAwait(false);
                    break;
                case "Inspection.DoneSeq" when value.Value > lastDoneSeq:
                    lastDoneSeq = value.Value;
                    await SubmitCompletionEvidenceSignalAsync(deviceIo, plc, value.Value, stoppingToken).ConfigureAwait(false);
                    break;
                case "Inspection.RoutingReqSeq" when value.Value > lastRoutingSeq:
                    lastRoutingSeq = value.Value;
                    await SubmitRoutingRequestSignalAsync(deviceIo, plc, value.Value, stoppingToken).ConfigureAwait(false);
                    break;
                case "Inspection.RoutingDoneSeq" when value.Value > lastRoutingDoneSeq:
                    lastRoutingDoneSeq = value.Value;
                    await SubmitRoutingCompletionSignalAsync(deviceIo, plc, value.Value, stoppingToken).ConfigureAwait(false);
                    break;
                case "Inspection.PickReqSeq" when value.Value > lastPickReqSeq:
                    lastPickReqSeq = value.Value;
                    await SubmitPickRequestSignalAsync(deviceIo, plc, value.Value, stoppingToken).ConfigureAwait(false);
                    break;
                case "Inspection.PickAcceptedSeq" when value.Value > lastPickAcceptedSeq:
                    lastPickAcceptedSeq = value.Value;
                    await SubmitAreaSignalAsync(deviceIo, plc, value.Value, InspectionSignalKinds.PickAccepted, PlcHandshakeProfile.Inspection.PickArea, stoppingToken).ConfigureAwait(false);
                    break;
                case "Inspection.PickDoneSeq" when value.Value > lastPickDoneSeq:
                    lastPickDoneSeq = value.Value;
                    await SubmitRobotDoneSignalAsync(deviceIo, plc, value.Value, InspectionSignalKinds.PickDone, stoppingToken).ConfigureAwait(false);
                    break;
                case "Inspection.PlaceAcceptedSeq" when value.Value > lastPlaceAcceptedSeq:
                    lastPlaceAcceptedSeq = value.Value;
                    await SubmitAreaSignalAsync(deviceIo, plc, value.Value, InspectionSignalKinds.PlaceAccepted, PlcHandshakeProfile.Inspection.PickArea, stoppingToken).ConfigureAwait(false);
                    break;
                case "Inspection.PlaceDoneSeq" when value.Value > lastPlaceDoneSeq:
                    lastPlaceDoneSeq = value.Value;
                    await SubmitRobotDoneSignalAsync(deviceIo, plc, value.Value, InspectionSignalKinds.PlaceDone, stoppingToken).ConfigureAwait(false);
                    break;
            }
        }
    }

    /// <summary>
    /// 读码结果主动轮询：触发派发成功后主动读取 CAM-01 的 Data.LastCode
    /// （请求-响应语义，等同真实相机取结果），不依赖订阅推送——推送在
    /// 会话重连窗口会丢帧，导致身份链断裂。读到非空码即提交 QrResult；
    /// 15 秒未读到放弃在途触发（fail-closed，等待下一次触发）。
    /// </summary>
    private async Task PollQrCameraAsync(IDeviceIo deviceIo, CancellationToken stoppingToken)
    {
        var camera = new DeviceId(options.Value.CameraDeviceId);
        while (!stoppingToken.IsCancellationRequested)
        {
            var pendingSeq = _pendingQrReqSeq;
            if (pendingSeq is null)
            {
                await Task.Delay(150, stoppingToken).ConfigureAwait(false);
                continue;
            }
            try
            {
                var read = await deviceIo.ReadAsync(camera, CodeReaderProfile.Data.LastCode, FreshReadOptions, stoppingToken).ConfigureAwait(false);
                var code = read.Value as string;

                // 1. 若相机明确返回 Bad 质量或无读码标记，立即提交失败信号，无需死等
                if (read.Quality == DeviceQuality.Bad ||
                    string.Equals(code, "NOREAD", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(code, "ERROR", StringComparison.OrdinalIgnoreCase))
                {
                    _pendingQrReqSeq = null;
                    _pollStartedAt.TryRemove(pendingSeq.Value, out _);
                    var traceId3011 = Interlocked.Exchange(ref _active3011TraceId, null);
                    InteractionLogger?.Log(
                        camera.Value,
                        DeviceInteractionType.TriggerRead,
                        InteractionDirection.Inbound,
                        InteractionStatus.Warning,
                        stationId: "3011",
                        correlationId: traceId3011,
                        payloadSummary: JsonSerializer.Serialize(new { raw = code, quality = read.Quality.ToString() }, JsonOptions),
                        detail: $"3011 相机轮询未识读 (raw={code ?? "null"}, Quality={read.Quality})");
                    await SubmitSignalAsync(new InspectionSignalIntent(
                        InspectionSignalKinds.QrResult,
                        pendingSeq.Value,
                        Code: null,
                        Quality: DeviceQuality.Bad.ToString(),
                        Freshness: read.Freshness.ToString(),
                        SourceTimestamp: read.SourceTimestamp,
                        ObservedAt: read.ReceivedAt), stoppingToken).ConfigureAwait(false);
                    continue;
                }

                // 2. 读到有效条码文本，正常提交 QrResult 意图
                if (!string.IsNullOrWhiteSpace(code))
                {
                    _pendingQrReqSeq = null;
                    _pollStartedAt.TryRemove(pendingSeq.Value, out _);
                    var traceId3011 = Interlocked.Exchange(ref _active3011TraceId, null);
                    if (traceId3011 is not null)
                    {
                        var parsedQr = Domec.DPS.Domain.Production.QrCodePayloadParser.Parse(code);
                        var aliasBarcode = !string.IsNullOrWhiteSpace(parsedQr.Barcode) ? parsedQr.Barcode.Trim() : code.Trim();
                        TraceRegistry.BindAlias(traceId3011, aliasBarcode);
                    }
                    InteractionLogger?.Log(
                        camera.Value,
                        DeviceInteractionType.TriggerRead,
                        InteractionDirection.Inbound,
                        InteractionStatus.Success,
                        stationId: "3011",
                        correlationId: traceId3011,
                        payloadSummary: $"{{\"length\":{code.Length}}}",
                        detail: "3011 相机轮询读码成功");
                    Observability?.RecordObservation(new PeripheralRecord(
                        pendingSeq.Value,
                        camera.Value,
                        read.ReceivedAt,
                        code,
                        null,
                        null,
                        null,
                        read.Quality.ToString(),
                        read.Freshness.ToString(),
                        "S1 扫码生产触发"));
                    await SubmitSignalAsync(new InspectionSignalIntent(
                        InspectionSignalKinds.QrResult,
                        pendingSeq.Value,
                        Code: code,
                        Quality: read.Quality.ToString(),
                        Freshness: read.Freshness.ToString(),
                        SourceTimestamp: read.SourceTimestamp,
                        ObservedAt: read.ReceivedAt), stoppingToken).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                InteractionLogger?.Log(
                    camera.Value,
                    DeviceInteractionType.TriggerRead,
                    InteractionDirection.Inbound,
                    InteractionStatus.Failed,
                    stationId: "3011",
                    correlationId: _active3011TraceId,
                    detail: $"3011 相机轮询异常 (seq={pendingSeq.Value}): {exception.Message}");
                RuntimeLog.InspectionOrchestrationRetry(logger, $"qr-poll seq {pendingSeq.Value}", exception);
            }
            // 3. 15s 轮询超时保底：绝不静默丢弃，向 Single Writer 提交 Bad 质量结果驱动 PLC 回写抬起气缸
            if (_pendingQrReqSeq == pendingSeq && _pollStartedAt.TryGetValue(pendingSeq.Value, out var started) &&
                DateTimeOffset.UtcNow - started > TimeSpan.FromSeconds(15))
            {
                _pollStartedAt.TryRemove(pendingSeq.Value, out _);
                _pendingQrReqSeq = null;
                var traceId3011 = Interlocked.Exchange(ref _active3011TraceId, null);
                InteractionLogger?.Log(
                    camera.Value,
                    DeviceInteractionType.TriggerRead,
                    InteractionDirection.Inbound,
                    InteractionStatus.Failed,
                    durationMs: 15000,
                    stationId: "3011",
                    correlationId: traceId3011,
                    payloadSummary: "{\"reason\":\"PollTimeout15s\"}",
                    detail: "3011 相机读码超时 (15s 内未获结果)，按 NoRead 放行抬起气缸");

                await SubmitSignalAsync(new InspectionSignalIntent(
                    InspectionSignalKinds.QrResult,
                    pendingSeq.Value,
                    Code: null,
                    Quality: DeviceQuality.Bad.ToString(),
                    Freshness: DeviceFreshness.Fresh.ToString(),
                    SourceTimestamp: DateTimeOffset.UtcNow,
                    ObservedAt: DateTimeOffset.UtcNow), stoppingToken).ConfigureAwait(false);
            }
            await Task.Delay(200, stoppingToken).ConfigureAwait(false);
        }
    }

    private static bool IsOpticalNoRead(string code) =>
        string.Equals(code, "NoRead", StringComparison.OrdinalIgnoreCase)
        || string.Equals(code, "oNeRda", StringComparison.OrdinalIgnoreCase)
        || string.Equals(code, "ERROR", StringComparison.OrdinalIgnoreCase);

    /// <summary>S2 读码结果轮询：与 QR 同型，读到码即提交 RoutingResult（Seq 幂等）。</summary>
    private async Task PollRoutingCameraAsync(IDeviceIo deviceIo, CancellationToken stoppingToken)
    {
        var camera = new DeviceId(options.Value.RoutingCameraDeviceId);
        while (!stoppingToken.IsCancellationRequested)
        {
            var pending = _pendingRoutingRequest;
            if (pending is null)
            {
                await Task.Delay(150, stoppingToken).ConfigureAwait(false);
                continue;
            }
            try
            {
                var elapsed = DateTimeOffset.UtcNow - pending.StartedAt;
                if (elapsed >= TimeSpan.FromSeconds(5))
                {
                    _pendingRoutingRequest = null;
                    InteractionLogger?.Log(
                        camera.Value,
                        DeviceInteractionType.TriggerRead,
                        InteractionDirection.Inbound,
                        InteractionStatus.Warning,
                        durationMs: (int)elapsed.TotalMilliseconds,
                        stationId: "3022",
                        correlationId: pending.Barcode,
                        payloadSummary: "{\"reason\":\"PollTimeout5s\"}",
                        detail: $"CAM-02 读码超时 (5s 内未获新条码)，兜底按 NoRead 放行");

                    var timeoutNow = DateTimeOffset.UtcNow;
                    await SubmitSignalAsync(new InspectionSignalIntent(
                        InspectionSignalKinds.RoutingResult,
                        pending.Seq,
                        Barcode: pending.Barcode,
                        Code: null,
                        Quality: DeviceQuality.Bad.ToString(),
                        Freshness: DeviceFreshness.Fresh.ToString(),
                        SourceTimestamp: timeoutNow,
                        ObservedAt: timeoutNow), stoppingToken).ConfigureAwait(false);
                    continue;
                }

                var read = await deviceIo.ReadAsync(camera, CodeReaderProfile.Data.LastCode, FreshReadOptions, stoppingToken).ConfigureAwait(false);
                var rawCode = (read.Value as string)?.Trim();
                if (read is { Quality: DeviceQuality.Good, Freshness: DeviceFreshness.Fresh }
                    && !string.IsNullOrWhiteSpace(rawCode)
                    && !string.Equals(rawCode, pending.BaselineCode, StringComparison.Ordinal))
                {
                    var isOpticalNoRead = IsOpticalNoRead(rawCode);

                    var parsed = !isOpticalNoRead ? Domec.DPS.Domain.Production.QrCodePayloadParser.Parse(rawCode) : null;
                    var extractedCode = parsed is not null && !string.IsNullOrWhiteSpace(parsed.Barcode)
                        ? parsed.Barcode.Trim()
                        : rawCode;

                    _pendingRoutingRequest = null;
                    var quality = isOpticalNoRead ? DeviceQuality.Bad : read.Quality;
                    var finalCode = isOpticalNoRead ? null : extractedCode;

                    InteractionLogger?.Log(
                        camera.Value,
                        DeviceInteractionType.TriggerRead,
                        InteractionDirection.Inbound,
                        isOpticalNoRead ? InteractionStatus.Warning : InteractionStatus.Success,
                        durationMs: (int)elapsed.TotalMilliseconds,
                        stationId: "3022",
                        correlationId: finalCode ?? pending.Barcode,
                        payloadSummary: JsonSerializer.Serialize(new
                        {
                            raw = rawCode,
                            barcode = finalCode ?? "NoRead",
                        }, JsonOptions),
                        detail: isOpticalNoRead
                            ? $"CAM-02 光学未读出 ({rawCode})，触发 S2 旁路放行"
                            : $"CAM-02 二次读码成功: {finalCode}");

                    Observability?.RecordObservation(new PeripheralRecord(
                        pending.Seq,
                        camera.Value,
                        read.ReceivedAt,
                        finalCode,
                        null,
                        null,
                        null,
                        quality.ToString(),
                        read.Freshness.ToString(),
                        isOpticalNoRead ? "S2 分流二次扫码失败 (NoRead)" : "S2 分流二次扫码"));

                    await SubmitSignalAsync(new InspectionSignalIntent(
                        InspectionSignalKinds.RoutingResult,
                        pending.Seq,
                        Barcode: pending.Barcode,
                        Code: finalCode,
                        Quality: quality.ToString(),
                        Freshness: read.Freshness.ToString(),
                        SourceTimestamp: read.SourceTimestamp,
                        ObservedAt: read.ReceivedAt), stoppingToken).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                RuntimeLog.InspectionOrchestrationRetry(logger, $"routing-poll seq {pending.Seq}", exception);
            }
            await Task.Delay(200, stoppingToken).ConfigureAwait(false);
        }
    }

    private async ValueTask SubmitRoutingRequestSignalAsync(
        IDeviceIo deviceIo,
        DeviceId plc,
        long routingReqSeq,
        CancellationToken stoppingToken)
    {
        var barcodeValue = await deviceIo.ReadAsync(plc, PlcHandshakeProfile.Inspection.RoutingBarcode, FreshReadOptions, stoppingToken).ConfigureAwait(false);
        var barcode = barcodeValue.Quality is Domain.Devices.DeviceQuality.Good ? barcodeValue.Value : null;
        await SubmitSignalAsync(new InspectionSignalIntent(
            InspectionSignalKinds.RoutingRequest,
            routingReqSeq,
            Barcode: barcode), stoppingToken).ConfigureAwait(false);
    }

    private async ValueTask SubmitRoutingCompletionSignalAsync(
        IDeviceIo deviceIo,
        DeviceId plc,
        long routingDoneSeq,
        CancellationToken stoppingToken)
    {
        var routeValue = await deviceIo.ReadAsync(plc, PlcHandshakeProfile.Inspection.RoutingDoneRoute, FreshReadOptions, stoppingToken).ConfigureAwait(false);
        var barcodeValue = await deviceIo.ReadAsync(plc, PlcHandshakeProfile.Inspection.RoutingBarcode, FreshReadOptions, stoppingToken).ConfigureAwait(false);
        await SubmitSignalAsync(new InspectionSignalIntent(
            InspectionSignalKinds.RoutingCompletionEvidence,
            routingDoneSeq,
            Barcode: barcodeValue.Quality is Domain.Devices.DeviceQuality.Good && !string.IsNullOrWhiteSpace(barcodeValue.Value) ? barcodeValue.Value.Trim() : null,
            Decision: routeValue.Quality is Domain.Devices.DeviceQuality.Good ? routeValue.Value : null), stoppingToken).ConfigureAwait(false);
    }

    private async ValueTask SubmitPickRequestSignalAsync(
        IDeviceIo deviceIo,
        DeviceId plc,
        long pickReqSeq,
        CancellationToken stoppingToken)
    {
        var barcodeValue = await deviceIo.ReadAsync(plc, PlcHandshakeProfile.Inspection.PickBarcode, FreshReadOptions, stoppingToken).ConfigureAwait(false);
        var areaValue = await deviceIo.ReadAsync(plc, PlcHandshakeProfile.Inspection.PickArea, FreshReadOptions, stoppingToken).ConfigureAwait(false);
        await SubmitSignalAsync(new InspectionSignalIntent(
            InspectionSignalKinds.PickRequest,
            pickReqSeq,
            Barcode: barcodeValue.Quality is Domain.Devices.DeviceQuality.Good ? barcodeValue.Value : null,
            Area: areaValue.Quality is Domain.Devices.DeviceQuality.Good ? areaValue.Value : null), stoppingToken).ConfigureAwait(false);
    }

    private async ValueTask SubmitAreaSignalAsync(
        IDeviceIo deviceIo,
        DeviceId plc,
        long seq,
        string kind,
        DevicePoint<string> areaPoint,
        CancellationToken stoppingToken)
    {
        var areaValue = await deviceIo.ReadAsync(plc, areaPoint, FreshReadOptions, stoppingToken).ConfigureAwait(false);
        await SubmitSignalAsync(new InspectionSignalIntent(
            kind,
            seq,
            Area: areaValue.Quality is Domain.Devices.DeviceQuality.Good ? areaValue.Value : null), stoppingToken).ConfigureAwait(false);
    }

    private async ValueTask SubmitRobotDoneSignalAsync(
        IDeviceIo deviceIo,
        DeviceId plc,
        long seq,
        string kind,
        CancellationToken stoppingToken)
    {
        var resultValue = await deviceIo.ReadAsync(plc, PlcHandshakeProfile.Inspection.PickDoneResult, FreshReadOptions, stoppingToken).ConfigureAwait(false);
        var areaValue = await deviceIo.ReadAsync(plc, PlcHandshakeProfile.Inspection.PickArea, FreshReadOptions, stoppingToken).ConfigureAwait(false);
        await SubmitSignalAsync(new InspectionSignalIntent(
            kind,
            seq,
            Area: areaValue.Quality is Domain.Devices.DeviceQuality.Good ? areaValue.Value : null,
            Decision: resultValue.Quality is Domain.Devices.DeviceQuality.Good ? resultValue.Value : null), stoppingToken).ConfigureAwait(false);
    }

    private async ValueTask SubmitScaleRequestSignalAsync(
        IDeviceIo deviceIo,
        DeviceId plc,
        long scaleReqSeq,
        CancellationToken stoppingToken)
    {
        var barcodeValue = await deviceIo.ReadAsync(plc, PlcHandshakeProfile.Inspection.ScaleBarcode, FreshReadOptions, stoppingToken).ConfigureAwait(false);
        var barcode = barcodeValue.Quality is Domain.Devices.DeviceQuality.Good ? barcodeValue.Value : null;
        await SubmitSignalAsync(new InspectionSignalIntent(
            InspectionSignalKinds.ScaleRequest,
            scaleReqSeq,
            Barcode: barcode), stoppingToken).ConfigureAwait(false);
    }

    private async ValueTask SubmitCompletionEvidenceSignalAsync(
        IDeviceIo deviceIo,
        DeviceId plc,
        long doneSeq,
        CancellationToken stoppingToken)
    {
        var decisionValue = await deviceIo.ReadAsync(plc, PlcHandshakeProfile.Inspection.DoneDecision, FreshReadOptions, stoppingToken).ConfigureAwait(false);
        var barcodeValue = await deviceIo.ReadAsync(plc, PlcHandshakeProfile.Inspection.ScaleBarcode, FreshReadOptions, stoppingToken).ConfigureAwait(false);
        await SubmitSignalAsync(new InspectionSignalIntent(
            InspectionSignalKinds.CompletionEvidence,
            doneSeq,
            Barcode: barcodeValue.Quality is Domain.Devices.DeviceQuality.Good && !string.IsNullOrWhiteSpace(barcodeValue.Value) ? barcodeValue.Value.Trim() : null,
            Decision: decisionValue.Quality is Domain.Devices.DeviceQuality.Good ? decisionValue.Value : null), stoppingToken).ConfigureAwait(false);
    }

    /// <summary>称重派发成功后读取秤的稳定读数与质量证据，派生 ScaleResult 信号。</summary>
    private async ValueTask SubmitScaleResultFromDeviceAsync(
        IDeviceIo deviceIo,
        DeviceSideEffectDispatch dispatch,
        CancellationToken cancellationToken)
    {
        var payload = JsonSerializer.Deserialize<ScaleReadPayload>(dispatch.PayloadJson, JsonOptions);
        if (payload is null || string.IsNullOrWhiteSpace(payload.Barcode))
        {
            return;
        }
        var scale = new DeviceId(options.Value.ScaleDeviceId);
        var weight = await deviceIo.ReadAsync(scale, ScaleProfile.Data.Weight, FreshReadOptions, cancellationToken).ConfigureAwait(false);
        var unitValue = "kg";
        try
        {
            var unit = await deviceIo.ReadAsync(scale, ScaleProfile.Data.Unit, FreshReadOptions, cancellationToken).ConfigureAwait(false);
            if (unit.Quality == DeviceQuality.Good && !string.IsNullOrWhiteSpace(unit.Value))
            {
                unitValue = unit.Value.Trim();
            }
        }
        catch (DeviceIoException)
        {
            // 现场称重仪未提供单位寄存器或读取异常时安全回退默认 kg
        }

        var decimals = 2;
        if (ConfigReader is not null)
        {
            var configuredDecimals = await ConfigReader.GetValueAsync<int>("process.scale.decimals", cancellationToken).ConfigureAwait(false);
            if (configuredDecimals.HasValue)
            {
                decimals = Math.Clamp(configuredDecimals.Value, 0, 4);
            }
        }
        var scaleFactor = Math.Pow(10, -decimals) * (double)(options.Value.ScaleWeightFactor > 0 && options.Value.ScaleWeightFactor != 1.0m ? options.Value.ScaleWeightFactor : 1.0m);

        var weightVal = weight.Value is > 0
            ? Convert.ToDouble(weight.Value, System.Globalization.CultureInfo.InvariantCulture) * scaleFactor
            : (double?)null;

        // 现场动态称重机无独立稳定标志寄存器：PLC 3012 到位请求时已完成称重采样保持，
        // 只要 Data.Weight 具备 Good + Fresh 且读数为正值即认定稳定有效。
        var isStable = weight.Quality == DeviceQuality.Good
            && weight.Freshness == DeviceFreshness.Fresh
            && weightVal is > 0;

        if (!isStable)
        {
            InteractionLogger?.Log(
                scale.Value,
                DeviceInteractionType.ScaleAcquire,
                InteractionDirection.Inbound,
                InteractionStatus.Warning,
                stationId: "3012",
                correlationId: payload.Barcode,
                payloadSummary: $"{{\"weight\":{weight.Value},\"weightKg\":{weightVal?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "null"},\"quality\":\"{weight.Quality}\"}}",
                detail: $"3012 称重采样无效或未稳定: raw={weight.Value}, weightKg={weightVal}, Quality={weight.Quality}, Freshness={weight.Freshness}");
        }

        Observability?.RecordObservation(new PeripheralRecord(
            payload.ScaleReqSeq,
            scale.Value,
            weight.ReceivedAt,
            payload.Barcode,
            weightVal,
            unitValue,
            isStable,
            weight.Quality.ToString(),
            weight.Freshness.ToString(),
            "S1 称重生产触发"));

        await SubmitSignalAsync(new InspectionSignalIntent(
            InspectionSignalKinds.ScaleResult,
            payload.ScaleReqSeq,
            Barcode: payload.Barcode,
            WeightKg: weightVal is not null ? Convert.ToDecimal(weightVal.Value, System.Globalization.CultureInfo.InvariantCulture) : null,
            WeightUnit: unitValue,
            Quality: weight.Quality.ToString(),
            Freshness: weight.Freshness.ToString(),
            Stable: isStable,
            ObservedAt: weight.ReceivedAt), cancellationToken).ConfigureAwait(false);
    }

    private async ValueTask SubmitSignalAsync(InspectionSignalIntent intent, CancellationToken cancellationToken)
    {
        try
        {
            await coordinator.SubmitAsync(
                new CommandSubmission(
                    Guid.NewGuid(),
                    CommandTypes.InspectionProcessSignal,
                    null,
                    $"S1 inspection signal {intent.Kind} seq {intent.Seq}",
                    DateTimeOffset.UtcNow,
                    JsonSerializer.Serialize(intent, JsonOptions),
                    "system:inspection",
                    Guid.NewGuid().ToString("N")),
                cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            // 提交失败不推进任何游标：启动扫描与观察重放会再次尝试。
            RuntimeLog.InspectionSignalSubmitFailed(logger, intent.Kind, intent.Seq, exception);
        }
    }

    private static long? ToLong(object? value) => value switch
    {
        null => null,
        long number => number,
        int number => number,
        short number => number,
        byte number => number,
        string text when long.TryParse(text, out var parsed) => parsed,
        _ => Convert.ToInt64(value, System.Globalization.CultureInfo.InvariantCulture),
    };

    private sealed record CameraTriggerPayload(long QrReqSeq);

    private sealed record RoutingTriggerPayload(long RoutingReqSeq, string? Barcode);

    private sealed record RobotTaskPayload(Guid? TaskId);

    private sealed record ScaleReadPayload(string? Barcode, long ScaleReqSeq);

    private async Task ObserveConveyorAsync(IDeviceIo deviceIo, CancellationToken stoppingToken)
    {
        var conveyor = new DeviceId(options.Value.ConveyorDeviceId);
        var keys = new[]
        {
            ConveyorProfile.Station3011.ScanRequest.Key,
            ConveyorProfile.Station3012.ScaleRequest.Key,
            ConveyorProfile.Station3022.ScanRequest.Key,
            ConveyorProfile.Station3028.PickRequest.Key,
            ConveyorProfile.Station3032.PickRequest.Key,
        };

        long syntheticSeq = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        bool last3011ScanRequest = false;
        bool last3012ScaleRequest = false;
        bool last3022ScanRequest = false;
        bool last3028PickRequest = false;
        bool last3032PickRequest = false;

        string? current3011TraceId = null;
        string? current3012TraceId = null;
        string? current3022TraceId = null;

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                // 每次建立订阅或断线重连时复位软件边沿缓存；
                // OPC UA DataChangeNotification 仅在值变化时推送单次通知，PLC DB 握手请求位已由 PLC 锁存，
                // 因此直接基于边沿变化触发，不使用需要二次同值采样的 SignalDebounceFilter。
                last3011ScanRequest = false;
                last3012ScaleRequest = false;
                last3022ScanRequest = false;

                await foreach (var change in deviceIo.ObserveAsync(conveyor, keys, stoppingToken).ConfigureAwait(false))
                {
                    var isTriggered = change.Value is bool b && b;

                    switch (change.Point.Key)
                    {
                        case "Station3011.ScanRequest":
                            if (isTriggered && !last3011ScanRequest)
                            {
                                // 上升沿：触发 3011 扫码请求，生成全局唯一工位周期追踪号 (TraceId)
                                last3011ScanRequest = true;
                                current3011TraceId = TraceRegistry.CreateTraceId("3011");
                                _active3011TraceId = current3011TraceId;
                                InteractionLogger?.Log("CONVEYOR-01", DeviceInteractionType.ArrivalRequest, InteractionDirection.Inbound, InteractionStatus.Success, stationId: "3011", correlationId: current3011TraceId, detail: "3011 扫码工位纸箱到位请求上升沿到达");

                                // 检测到 3011 请求上升沿后立即清空：应答标志、条码缓冲区（按台账动态长度写空格刷清 S7 STRING 残留）以及毛重/净重
                                try
                                {
                                    var preCtx = new DeviceIoContext(Guid.NewGuid(), current3011TraceId, "orchestration:station3011-pre-clear");
                                    await deviceIo.WriteAsync(conveyor, ConveyorProfile.Station3011.ScanDone, false, preCtx, stoppingToken).ConfigureAwait(false);
                                    await deviceIo.WriteAsync(conveyor, ConveyorProfile.Station3011.ScanFailed, false, preCtx, stoppingToken).ConfigureAwait(false);

                                    await ClearPlcStringBufferAsync(deviceIo, conveyor, ConveyorProfile.Station3011.Barcode, 40, preCtx, stoppingToken).ConfigureAwait(false);
                                    await deviceIo.WriteAsync(conveyor, ConveyorProfile.Station3012.GrossWeight, 0.0f, preCtx, stoppingToken).ConfigureAwait(false);
                                    await deviceIo.WriteAsync(conveyor, ConveyorProfile.Station3012.NetWeight, 0.0f, preCtx, stoppingToken).ConfigureAwait(false);
                                }
                                catch (Exception ex) when (ex is not OperationCanceledException)
                                {
                                    InteractionLogger?.Log("CONVEYOR-01", DeviceInteractionType.HandshakeClear, InteractionDirection.Outbound, InteractionStatus.Failed, stationId: "3011", correlationId: current3011TraceId, detail: $"3011 到位预清零失败: {ex.Message}");
                                    RuntimeLog.InspectionOrchestrationRetry(logger, "station3011-pre-clear", ex);
                                }

                                var currentSeq = Interlocked.Increment(ref syntheticSeq);
                                await SubmitSignalAsync(
                                    new InspectionSignalIntent(InspectionSignalKinds.QrRequest, currentSeq),
                                    stoppingToken).ConfigureAwait(false);
                            }
                            else if (!isTriggered && last3011ScanRequest)
                            {
                                // 下降沿：PLC 确认并复位请求，上位机执行四步握手自愈，复位 ScanDone 与 ScanFailed 为 false
                                last3011ScanRequest = false;
                                var traceId = current3011TraceId;
                                InteractionLogger?.Log("CONVEYOR-01", DeviceInteractionType.HandshakeClear, InteractionDirection.Internal, InteractionStatus.Success, stationId: "3011", correlationId: traceId, detail: "3011 扫码完成标志清零复位");
                                try
                                {
                                    var resetCtx = new DeviceIoContext(Guid.NewGuid(), traceId ?? "system:inspection", "orchestration:station3011-clear");
                                    await deviceIo.WriteAsync(conveyor, ConveyorProfile.Station3011.ScanDone, false, resetCtx, stoppingToken).ConfigureAwait(false);
                                    await deviceIo.WriteAsync(conveyor, ConveyorProfile.Station3011.ScanFailed, false, resetCtx, stoppingToken).ConfigureAwait(false);
                                }
                                catch (Exception ex) when (ex is not OperationCanceledException)
                                {
                                    InteractionLogger?.Log("CONVEYOR-01", DeviceInteractionType.HandshakeClear, InteractionDirection.Outbound, InteractionStatus.Failed, stationId: "3011", correlationId: traceId, detail: $"3011 扫码完成标志清零失败: {ex.Message}");
                                    RuntimeLog.InspectionOrchestrationRetry(logger, "station3011-clear", ex);
                                }
                            }
                            break;

                        case "Station3012.ScaleRequest":
                            if (isTriggered && !last3012ScaleRequest)
                            {
                                // 上升沿：触发 3012 称重请求，生成工位周期追踪号 (TraceId)
                                last3012ScaleRequest = true;
                                current3012TraceId = TraceRegistry.CreateTraceId("3012");
                                InteractionLogger?.Log("CONVEYOR-01", DeviceInteractionType.ArrivalRequest, InteractionDirection.Inbound, InteractionStatus.Success, stationId: "3012", correlationId: current3012TraceId, detail: "3012 称重工位纸箱到位请求上升沿到达");

                                // 检测到 3012 请求上升沿后立即清空称重完成标志与品质标志（不触碰 3011 写入的毛重/净重）
                                try
                                {
                                    var preCtx = new DeviceIoContext(Guid.NewGuid(), current3012TraceId, "orchestration:station3012-pre-clear");
                                    await deviceIo.WriteAsync(conveyor, ConveyorProfile.Station3012.ScaleDone, false, preCtx, stoppingToken).ConfigureAwait(false);
                                    await deviceIo.WriteAsync(conveyor, ConveyorProfile.Station3012.QualityFlag, (short)0, preCtx, stoppingToken).ConfigureAwait(false);
                                }
                                catch (Exception ex) when (ex is not OperationCanceledException)
                                {
                                    InteractionLogger?.Log("CONVEYOR-01", DeviceInteractionType.HandshakeClear, InteractionDirection.Outbound, InteractionStatus.Failed, stationId: "3012", correlationId: current3012TraceId, detail: $"3012 到位预清零失败: {ex.Message}");
                                    RuntimeLog.InspectionOrchestrationRetry(logger, "station3012-pre-clear", ex);
                                }

                                // 读取 PLC_TO.3012条码 并随 ScaleRequest 提交，实现 3012 精准按条码匹配（不再 FIFO 盲捞）
                                string? scaleBarcode = null;
                                try
                                {
                                    var bcRead = await deviceIo.ReadAsync(conveyor, ConveyorProfile.Station3012.Barcode, FreshReadOptions, stoppingToken).ConfigureAwait(false);
                                    if (bcRead is { Quality: DeviceQuality.Good, Freshness: DeviceFreshness.Fresh, Value: string rawBc }
                                        && !string.IsNullOrWhiteSpace(rawBc))
                                    {
                                        scaleBarcode = rawBc.Trim();
                                        TraceRegistry.BindAlias(current3012TraceId, scaleBarcode);
                                    }
                                    else
                                    {
                                        InteractionLogger?.Log("CONVEYOR-01", DeviceInteractionType.ArrivalRequest, InteractionDirection.Inbound, InteractionStatus.Warning, stationId: "3012", correlationId: current3012TraceId, detail: $"3012 到位读取条码为空 (Quality={bcRead.Quality})");
                                    }
                                }
                                catch (Exception ex) when (ex is not OperationCanceledException)
                                {
                                    InteractionLogger?.Log("CONVEYOR-01", DeviceInteractionType.ArrivalRequest, InteractionDirection.Inbound, InteractionStatus.Failed, stationId: "3012", correlationId: current3012TraceId, detail: $"3012 到位读取条码异常: {ex.Message}");
                                    RuntimeLog.InspectionOrchestrationRetry(logger, "station3012-read-barcode", ex);
                                }

                                var currentSeq = Interlocked.Increment(ref syntheticSeq);
                                await SubmitSignalAsync(
                                    new InspectionSignalIntent(InspectionSignalKinds.ScaleRequest, currentSeq, Barcode: scaleBarcode),
                                    stoppingToken).ConfigureAwait(false);
                            }
                            else if (!isTriggered && last3012ScaleRequest)
                            {
                                // 下降沿：PLC 确认并复位请求，上位机执行四步握手自愈，复位 ScaleDone 为 false
                                last3012ScaleRequest = false;
                                var traceId = current3012TraceId;
                                InteractionLogger?.Log("CONVEYOR-01", DeviceInteractionType.HandshakeClear, InteractionDirection.Internal, InteractionStatus.Success, stationId: "3012", correlationId: traceId, detail: "3012 称重完成标志清零复位");
                                try
                                {
                                    var resetCtx = new DeviceIoContext(Guid.NewGuid(), traceId ?? "system:inspection", "orchestration:station3012-clear");
                                    await deviceIo.WriteAsync(conveyor, ConveyorProfile.Station3012.ScaleDone, false, resetCtx, stoppingToken).ConfigureAwait(false);
                                }
                                catch (Exception ex) when (ex is not OperationCanceledException)
                                {
                                    InteractionLogger?.Log("CONVEYOR-01", DeviceInteractionType.HandshakeClear, InteractionDirection.Outbound, InteractionStatus.Failed, stationId: "3012", correlationId: traceId, detail: $"3012 称重完成标志清零失败: {ex.Message}");
                                    RuntimeLog.InspectionOrchestrationRetry(logger, "station3012-clear", ex);
                                }
                            }
                            break;

                        case "Station3022.ScanRequest":
                            if (isTriggered && !last3022ScanRequest)
                            {
                                last3022ScanRequest = true;
                                current3022TraceId = TraceRegistry.CreateTraceId("3022");
                                InteractionLogger?.Log("CONVEYOR-01", DeviceInteractionType.ArrivalRequest, InteractionDirection.Inbound, InteractionStatus.Success, stationId: "3022", correlationId: current3022TraceId, detail: "3022 分流扫码工位纸箱到位请求上升沿到达");

                                // 上升沿只清完成位，保留 PLC 随请求提供的条码直到结果写回。
                                try
                                {
                                    var preCtx = new DeviceIoContext(Guid.NewGuid(), current3022TraceId, "orchestration:station3022-pre-clear");
                                    await deviceIo.WriteAsync(conveyor, ConveyorProfile.Station3022.ScanDone, false, preCtx, stoppingToken).ConfigureAwait(false);
                                }
                                catch (Exception ex) when (ex is not OperationCanceledException)
                                {
                                    InteractionLogger?.Log("CONVEYOR-01", DeviceInteractionType.HandshakeClear, InteractionDirection.Outbound, InteractionStatus.Failed, stationId: "3022", correlationId: current3022TraceId, detail: $"3022 到位预清零失败: {ex.Message}");
                                    RuntimeLog.InspectionOrchestrationRetry(logger, "station3022-pre-clear", ex);
                                }

                                // 读取 PLC 写入的 TO_PLC."3022条码" 并随 RoutingRequest 提交，实现精准按条码匹配
                                string? routingBarcode = null;
                                try
                                {
                                    var bcRead = await deviceIo.ReadAsync(conveyor, ConveyorProfile.Station3022.Barcode, FreshReadOptions, stoppingToken).ConfigureAwait(false);
                                    if (bcRead is { Quality: DeviceQuality.Good, Freshness: DeviceFreshness.Fresh, Value: string rawBc }
                                        && !string.IsNullOrWhiteSpace(rawBc))
                                    {
                                        var trimmed = rawBc.Trim();
                                        if (!string.Equals(trimmed, "NoRead", StringComparison.OrdinalIgnoreCase))
                                        {
                                            routingBarcode = trimmed;
                                            TraceRegistry.BindAlias(current3022TraceId, routingBarcode);
                                        }
                                        else
                                        {
                                            InteractionLogger?.Log("CONVEYOR-01", DeviceInteractionType.ArrivalRequest, InteractionDirection.Inbound, InteractionStatus.Warning, stationId: "3022", correlationId: current3022TraceId, detail: "3022 到位条码为 NoRead，等待复扫确认箱号");
                                        }
                                    }
                                    else
                                    {
                                        InteractionLogger?.Log("CONVEYOR-01", DeviceInteractionType.ArrivalRequest, InteractionDirection.Inbound, InteractionStatus.Warning, stationId: "3022", correlationId: current3022TraceId, detail: $"3022 到位读取条码为空 (Quality={bcRead.Quality})");
                                    }
                                }
                                catch (Exception ex) when (ex is not OperationCanceledException)
                                {
                                    InteractionLogger?.Log("CONVEYOR-01", DeviceInteractionType.ArrivalRequest, InteractionDirection.Inbound, InteractionStatus.Failed, stationId: "3022", correlationId: current3022TraceId, detail: $"3022 到位读取条码异常: {ex.Message}");
                                    RuntimeLog.InspectionOrchestrationRetry(logger, "station3022-read-barcode", ex);
                                }

                                var currentSeq = Interlocked.Increment(ref syntheticSeq);
                                await SubmitSignalAsync(
                                    new InspectionSignalIntent(InspectionSignalKinds.RoutingRequest, currentSeq, Barcode: routingBarcode),
                                    stoppingToken).ConfigureAwait(false);
                            }
                            else if (!isTriggered && last3022ScanRequest)
                            {
                                last3022ScanRequest = false;
                                var traceId = current3022TraceId;
                                InteractionLogger?.Log("CONVEYOR-01", DeviceInteractionType.HandshakeClear, InteractionDirection.Internal, InteractionStatus.Success, stationId: "3022", correlationId: traceId, detail: "3022 扫码完成标志清零复位");
                                try
                                {
                                    var resetCtx = new DeviceIoContext(Guid.NewGuid(), traceId ?? "system:inspection", "orchestration:station3022-clear");
                                    await deviceIo.WriteAsync(conveyor, ConveyorProfile.Station3022.ScanDone, false, resetCtx, stoppingToken).ConfigureAwait(false);
                                }
                                catch (Exception ex) when (ex is not OperationCanceledException)
                                {
                                    InteractionLogger?.Log("CONVEYOR-01", DeviceInteractionType.HandshakeClear, InteractionDirection.Outbound, InteractionStatus.Failed, stationId: "3022", correlationId: traceId, detail: $"3022 扫码完成标志清零失败: {ex.Message}");
                                    RuntimeLog.InspectionOrchestrationRetry(logger, "station3022-clear", ex);
                                }
                            }
                            break;

                        case "Station3028.PickRequest":
                            if (isTriggered && !last3028PickRequest)
                            {
                                last3028PickRequest = true;
                                var currentSeq = Interlocked.Increment(ref syntheticSeq);
                                var box3028 = await deviceIo.ReadAsync(conveyor, ConveyorProfile.Station3028.Barcode, FreshReadOptions, stoppingToken).ConfigureAwait(false);
                                var barcode3028 = box3028.Quality is Domain.Devices.DeviceQuality.Good ? box3028.Value : null;
                                await SubmitSignalAsync(
                                    new InspectionSignalIntent(InspectionSignalKinds.PickRequest, currentSeq, Barcode: barcode3028, Area: "Upper"),
                                    stoppingToken).ConfigureAwait(false);
                            }
                            else if (!isTriggered)
                            {
                                last3028PickRequest = false;
                            }
                            break;

                        case "Station3032.PickRequest":
                            if (isTriggered && !last3032PickRequest)
                            {
                                last3032PickRequest = true;
                                var currentSeq = Interlocked.Increment(ref syntheticSeq);
                                var box3032 = await deviceIo.ReadAsync(conveyor, ConveyorProfile.Station3032.Barcode, FreshReadOptions, stoppingToken).ConfigureAwait(false);
                                var barcode3032 = box3032.Quality is Domain.Devices.DeviceQuality.Good ? box3032.Value : null;
                                await SubmitSignalAsync(
                                    new InspectionSignalIntent(InspectionSignalKinds.PickRequest, currentSeq, Barcode: barcode3032, Area: "Lower"),
                                    stoppingToken).ConfigureAwait(false);
                            }
                            else if (!isTriggered)
                            {
                                last3032PickRequest = false;
                            }
                            break;
                    }
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                RuntimeLog.InspectionOrchestrationRetry(logger, "conveyor-observe", ex);
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// 四步握手看门狗自愈卫兵：
    /// 解决工业现场因网络抖动或 OPC UA 断线重连导致下降沿事件丢失的边缘死锁风险。
    /// 当检测到 PLC 请求已为 false，而上位机完成标志仍残留为 true 超过超时阈值时，自动兜底清零。
    /// </summary>
    private async Task WatchdogAuditAsync(IDeviceIo deviceIo, CancellationToken stoppingToken)
    {
        var watchdogOpts = hardwareOptions?.Value.Handshake ?? new HandshakeWatchdogOptions();
        if (!watchdogOpts.Enabled)
        {
            return;
        }

        var conveyor = new DeviceId(options.Value.ConveyorDeviceId);
        var timeout = TimeSpan.FromMilliseconds(watchdogOpts.AutoClearTimeoutMs);
        var interval = TimeSpan.FromMilliseconds(watchdogOpts.CheckIntervalMs);

        DateTimeOffset? scanDoneTrueSince = null;
        DateTimeOffset? scaleDoneTrueSince = null;
        DateTimeOffset? scanDoneCooldownUntil = null;
        DateTimeOffset? scaleDoneCooldownUntil = null;

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(interval, stoppingToken).ConfigureAwait(false);

                // 1. 巡检 3011 扫码工位完成信号残留
                var req3011 = await deviceIo.ReadAsync(conveyor, ConveyorProfile.Station3011.ScanRequest, FreshReadOptions, stoppingToken).ConfigureAwait(false);
                var done3011 = await deviceIo.ReadAsync(conveyor, ConveyorProfile.Station3011.ScanDone, FreshReadOptions, stoppingToken).ConfigureAwait(false);
                var failed3011 = await deviceIo.ReadAsync(conveyor, ConveyorProfile.Station3011.ScanFailed, FreshReadOptions, stoppingToken).ConfigureAwait(false);

                bool isReq3011 = req3011.Value is bool rb && rb;
                bool isDone3011 = (done3011.Value is bool db && db) || (failed3011.Value is bool fb && fb);

                if (!isReq3011 && isDone3011)
                {
                    scanDoneTrueSince ??= DateTimeOffset.UtcNow;
                    var now = DateTimeOffset.UtcNow;
                    if (now - scanDoneTrueSince.Value > timeout && (scanDoneCooldownUntil is null || now >= scanDoneCooldownUntil.Value))
                    {
                        try
                        {
                            RuntimeLog.WatchdogScanDoneCleared(logger, timeout.TotalMilliseconds);
                            InteractionLogger?.Log("CONVEYOR-01", DeviceInteractionType.WatchdogRescue, InteractionDirection.Internal, InteractionStatus.Rescued, durationMs: (int)timeout.TotalMilliseconds, stationId: "3011", detail: "3011 工位残留完成标志超过阈值，看门狗强制清零自愈");
                            var resetCtx = new DeviceIoContext(Guid.NewGuid(), "watchdog:station3011-clear", "system:inspection");
                            await deviceIo.WriteAsync(conveyor, ConveyorProfile.Station3011.ScanDone, false, resetCtx, stoppingToken).ConfigureAwait(false);
                            await deviceIo.WriteAsync(conveyor, ConveyorProfile.Station3011.ScanFailed, false, resetCtx, stoppingToken).ConfigureAwait(false);
                        }
                        catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
                        {
                            RuntimeLog.WatchdogCheckDebug(logger, ex);
                            // 发生通信异常时施加 5 秒自愈冷却，避免 500ms 极短周期内疯狂重试与刷库
                            scanDoneCooldownUntil = DateTimeOffset.UtcNow.AddSeconds(5);
                        }
                        finally
                        {
                            // 无论写入成功与否，清空本次超期计时基准，杜绝遗留时间戳引发死循环
                            scanDoneTrueSince = null;
                        }
                    }
                }
                else
                {
                    scanDoneTrueSince = null;
                    scanDoneCooldownUntil = null;
                }

                // 2. 巡检 3012 称重工位完成信号残留
                var req3012 = await deviceIo.ReadAsync(conveyor, ConveyorProfile.Station3012.ScaleRequest, FreshReadOptions, stoppingToken).ConfigureAwait(false);
                var done3012 = await deviceIo.ReadAsync(conveyor, ConveyorProfile.Station3012.ScaleDone, FreshReadOptions, stoppingToken).ConfigureAwait(false);

                bool isReq3012 = req3012.Value is bool r12 && r12;
                bool isDone3012 = done3012.Value is bool d12 && d12;

                if (!isReq3012 && isDone3012)
                {
                    scaleDoneTrueSince ??= DateTimeOffset.UtcNow;
                    var now = DateTimeOffset.UtcNow;
                    if (now - scaleDoneTrueSince.Value > timeout && (scaleDoneCooldownUntil is null || now >= scaleDoneCooldownUntil.Value))
                    {
                        try
                        {
                            RuntimeLog.WatchdogScaleDoneCleared(logger, timeout.TotalMilliseconds);
                            InteractionLogger?.Log("CONVEYOR-01", DeviceInteractionType.WatchdogRescue, InteractionDirection.Internal, InteractionStatus.Rescued, durationMs: (int)timeout.TotalMilliseconds, stationId: "3012", detail: "3012 工位残留称重完成标志超过阈值，看门狗强制清零自愈");
                            var resetCtx = new DeviceIoContext(Guid.NewGuid(), "watchdog:station3012-clear", "system:inspection");
                            await deviceIo.WriteAsync(conveyor, ConveyorProfile.Station3012.ScaleDone, false, resetCtx, stoppingToken).ConfigureAwait(false);
                        }
                        catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
                        {
                            RuntimeLog.WatchdogCheckDebug(logger, ex);
                            // 发生通信异常时施加 5 秒自愈冷却，避免 500ms 极短周期内疯狂重试与刷库
                            scaleDoneCooldownUntil = DateTimeOffset.UtcNow.AddSeconds(5);
                        }
                        finally
                        {
                            // 无论写入成功与否，清空本次超期计时基准，杜绝遗留时间戳引发死循环
                            scaleDoneTrueSince = null;
                        }
                    }
                }
                else
                {
                    scaleDoneTrueSince = null;
                    scaleDoneCooldownUntil = null;
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                RuntimeLog.WatchdogCheckDebug(logger, ex);
            }
        }
    }

    /// <summary>
    /// 西门子 S7 STRING 缓冲区两步清零：先写等长空格物理覆写旧字符字节，再写空串 "" 将当前长度字节归零。
    /// </summary>
    private async ValueTask ClearPlcStringBufferAsync(
        IDeviceIo deviceIo,
        DeviceId deviceId,
        DevicePoint<string> point,
        int fallbackLength,
        DeviceIoContext context,
        CancellationToken cancellationToken)
    {
        var strLen = await ResolveDeviceStringLengthAsync(deviceId, point.Key.Key, fallbackLength, cancellationToken).ConfigureAwait(false);
        await deviceIo.WriteAsync(deviceId, point, new string(' ', strLen), context, cancellationToken).ConfigureAwait(false);
        await deviceIo.WriteAsync(deviceId, point, string.Empty, context, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 从设备台账（device_ledger.binding_profile）动态读取字符串点位长度；未配置时安全回退默认值。
    /// </summary>
    internal async ValueTask<int> ResolveDeviceStringLengthAsync(
        DeviceId deviceId,
        string pointKey,
        int fallbackLength,
        CancellationToken cancellationToken)
    {
        try
        {
            IDeviceLedgerRepository? ledgerRepo = null;
            IServiceScope? scope = null;
            try
            {
                var scopeFactory = provider.GetService<IServiceScopeFactory>();
                if (scopeFactory is not null)
                {
                    scope = scopeFactory.CreateScope();
                    ledgerRepo = scope.ServiceProvider.GetService<IDeviceLedgerRepository>();
                }
                else
                {
                    ledgerRepo = provider.GetService<IDeviceLedgerRepository>();
                }

                if (ledgerRepo is not null)
                {
                    var draft = await ledgerRepo.FindAsync(deviceId.Value, cancellationToken).ConfigureAwait(false);
                    var configured = TryExtractStringLength(draft?.BindingProfileJson, pointKey);
                    if (configured is > 0)
                    {
                        return configured.Value;
                    }
                }
            }
            finally
            {
                scope?.Dispose();
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            RuntimeLog.InspectionOrchestrationRetry(logger, $"resolve-string-length:{deviceId.Value}:{pointKey}", ex);
        }

        return fallbackLength;
    }

    private static int? TryExtractStringLength(string? bindingProfileJson, string pointKey)
    {
        if (string.IsNullOrWhiteSpace(bindingProfileJson))
        {
            return null;
        }
        using var doc = JsonDocument.Parse(bindingProfileJson);
        if (doc.RootElement.TryGetProperty("points", out var points) &&
            points.ValueKind == JsonValueKind.Object &&
            points.TryGetProperty(pointKey, out var point) &&
            point.ValueKind == JsonValueKind.Object &&
            point.TryGetProperty("stringLength", out var lenProp) &&
            lenProp.TryGetInt32(out var length) &&
            length > 0)
        {
            return length;
        }
        return null;
    }
}
