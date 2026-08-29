using System.Text.Json;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Production;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Communication.Abstractions.Io;
using Domec.DPS.Runtime.Commands;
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
    ILogger<InspectionOrchestrationWorker> logger) : BackgroundService, ISideEffectResultObserver
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private long? _pendingQrReqSeq;

    private PendingRoutingRequest? _pendingRoutingRequest;

    private sealed record PendingRoutingRequest(long Seq, string Barcode);

    private IDeviceIo? DeviceIo => provider.GetService<IDeviceIo>();

    private IInspectionRepository? InspectionRepository => provider.GetService<IInspectionRepository>();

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
        var cameraTask = ObserveCameraAsync(deviceIo, stoppingToken);
        try
        {
            await Task.WhenAll(plcTask, cameraTask).ConfigureAwait(false);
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
        if (result.Outcome == SideEffectOutcome.DispatchedButUnknown &&
            (string.Equals(dispatch.OperationKey, "PlcHandshake.V1:Operation.WritePickTask", StringComparison.Ordinal) ||
             string.Equals(dispatch.OperationKey, "PlcHandshake.V1:Operation.WritePlaceTask", StringComparison.Ordinal)))
        {
            // PLZ-008：任务写 PLC 不可证明 → 任务标记 Unknown，等待 R8 对账，不自动重发。
            var unknownPayload = JsonSerializer.Deserialize<RobotTaskPayload>(dispatch.PayloadJson, JsonOptions);
            var inspectionRepository = InspectionRepository;
            if (unknownPayload is { TaskId: not null } && inspectionRepository is not null &&
                await inspectionRepository.MarkRobotTaskUnknownAsync(
                    unknownPayload.TaskId.Value,
                    string.Equals(dispatch.OperationKey, "PlcHandshake.V1:Operation.WritePickTask", StringComparison.Ordinal),
                    result.Detail ?? "dispatch outcome unknown",
                    new RuntimeEventCursor("inspection-direct-writes", 0, 0),
                    CancellationToken.None).ConfigureAwait(false))
            {
                return;
            }
        }
        if (result.Outcome != SideEffectOutcome.Succeeded)
        {
            return;
        }
        try
        {
            if (string.Equals(dispatch.OperationKey, "CodeReader.V1:Operation.Trigger", StringComparison.Ordinal))
            {
                // CAM-01（QR）与 CAM-02（Routing）共用 Trigger 操作，以载荷字段区分归属。
                var payload = JsonSerializer.Deserialize<CameraTriggerPayload>(dispatch.PayloadJson, JsonOptions);
                if (payload is { QrReqSeq: >= 0 })
                {
                    _pendingQrReqSeq = payload.QrReqSeq;
                    return;
                }
                var routingPayload = JsonSerializer.Deserialize<RoutingTriggerPayload>(dispatch.PayloadJson, JsonOptions);
                if (routingPayload is { RoutingReqSeq: >= 0 } && !string.IsNullOrWhiteSpace(routingPayload.Barcode))
                {
                    _pendingRoutingRequest = new PendingRoutingRequest(routingPayload.RoutingReqSeq, routingPayload.Barcode);
                }
                return;
            }
            if (string.Equals(dispatch.OperationKey, "Scale.V1:Operation.ReadStable", StringComparison.Ordinal))
            {
                await SubmitScaleResultFromDeviceAsync(DeviceIo!, dispatch, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (Exception exception)
        {
            RuntimeLog.InspectionOrchestrationRetry(logger, "side-effect-observer", exception);
        }
    }
    /// <summary>启动扫描：把当前 PLC 握手点值作为信号重放，executor 端 Seq 游标负责去重。</summary>
    private async Task RecoverStartupSequencesAsync(IDeviceIo deviceIo, CancellationToken stoppingToken)
    {
        var plc = new DeviceId(options.Value.PlcDeviceId);
        var qrReqSeq = await deviceIo.ReadAsync(plc, PlcHandshakeProfile.Inspection.QrReqSeq, stoppingToken).ConfigureAwait(false);
        if (qrReqSeq.Value is long qrSeq && qrSeq >= 0 && qrReqSeq.Quality is Domain.Devices.DeviceQuality.Good)
        {
            await SubmitSignalAsync(new InspectionSignalIntent(InspectionSignalKinds.QrRequest, qrSeq), stoppingToken).ConfigureAwait(false);
        }

        var scaleReqSeq = await deviceIo.ReadAsync(plc, PlcHandshakeProfile.Inspection.ScaleReqSeq, stoppingToken).ConfigureAwait(false);
        if (scaleReqSeq.Value is long scaleSeq && scaleSeq >= 0 && scaleReqSeq.Quality is Domain.Devices.DeviceQuality.Good)
        {
            await SubmitScaleRequestSignalAsync(deviceIo, plc, scaleSeq, stoppingToken).ConfigureAwait(false);
        }

        var doneSeq = await deviceIo.ReadAsync(plc, PlcHandshakeProfile.Inspection.DoneSeq, stoppingToken).ConfigureAwait(false);
        if (doneSeq.Value is long done && done >= 0 && doneSeq.Quality is Domain.Devices.DeviceQuality.Good)
        {
            await SubmitCompletionEvidenceSignalAsync(deviceIo, plc, done, stoppingToken).ConfigureAwait(false);
        }

        var routingReqSeq = await deviceIo.ReadAsync(plc, PlcHandshakeProfile.Inspection.RoutingReqSeq, stoppingToken).ConfigureAwait(false);
        if (routingReqSeq.Value is long routingSeq && routingSeq >= 0 && routingReqSeq.Quality is Domain.Devices.DeviceQuality.Good)
        {
            await SubmitRoutingRequestSignalAsync(deviceIo, plc, routingSeq, stoppingToken).ConfigureAwait(false);
        }

        var routingDoneSeq = await deviceIo.ReadAsync(plc, PlcHandshakeProfile.Inspection.RoutingDoneSeq, stoppingToken).ConfigureAwait(false);
        if (routingDoneSeq.Value is long routingDone && routingDone >= 0 && routingDoneSeq.Quality is Domain.Devices.DeviceQuality.Good)
        {
            await SubmitRoutingCompletionSignalAsync(deviceIo, plc, routingDone, stoppingToken).ConfigureAwait(false);
        }

        var pickReqSeq = await deviceIo.ReadAsync(plc, PlcHandshakeProfile.Inspection.PickReqSeq, stoppingToken).ConfigureAwait(false);
        if (pickReqSeq.Value is long pickReq && pickReq >= 0 && pickReqSeq.Quality is Domain.Devices.DeviceQuality.Good)
        {
            await SubmitPickRequestSignalAsync(deviceIo, plc, pickReq, stoppingToken).ConfigureAwait(false);
        }

        var pickDoneSeq = await deviceIo.ReadAsync(plc, PlcHandshakeProfile.Inspection.PickDoneSeq, stoppingToken).ConfigureAwait(false);
        if (pickDoneSeq.Value is long pickDone && pickDone >= 0 && pickDoneSeq.Quality is Domain.Devices.DeviceQuality.Good)
        {
            await SubmitRobotDoneSignalAsync(deviceIo, plc, pickDone, InspectionSignalKinds.PickDone, stoppingToken).ConfigureAwait(false);
        }

        var placeDoneSeq = await deviceIo.ReadAsync(plc, PlcHandshakeProfile.Inspection.PlaceDoneSeq, stoppingToken).ConfigureAwait(false);
        if (placeDoneSeq.Value is long placeDone && placeDone >= 0 && placeDoneSeq.Quality is Domain.Devices.DeviceQuality.Good)
        {
            await SubmitRobotDoneSignalAsync(deviceIo, plc, placeDone, InspectionSignalKinds.PlaceDone, stoppingToken).ConfigureAwait(false);
        }
    }

    private async Task ObservePlcAsync(IDeviceIo deviceIo, CancellationToken stoppingToken)
    {
        var plc = new DeviceId(options.Value.PlcDeviceId);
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
        var lastQrSeq = -1L;
        var lastScaleSeq = -1L;
        var lastDoneSeq = -1L;
        var lastRoutingSeq = -1L;
        var lastRoutingDoneSeq = -1L;
        var lastPickReqSeq = -1L;
        var lastPickAcceptedSeq = -1L;
        var lastPickDoneSeq = -1L;
        var lastPlaceAcceptedSeq = -1L;
        var lastPlaceDoneSeq = -1L;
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

    private async Task ObserveCameraAsync(IDeviceIo deviceIo, CancellationToken stoppingToken)
    {
        var tasks = new[]
        {
            ObserveQrCameraAsync(deviceIo, stoppingToken),
            ObserveRoutingCameraAsync(deviceIo, stoppingToken),
        };
        await Task.WhenAll(tasks).ConfigureAwait(false);
    }

    private async Task ObserveQrCameraAsync(IDeviceIo deviceIo, CancellationToken stoppingToken)
    {
        var camera = new DeviceId(options.Value.CameraDeviceId);
        var keys = new[] { CodeReaderProfile.Data.LastCode.Key };
        await foreach (var change in deviceIo.ObserveAsync(camera, keys, stoppingToken).ConfigureAwait(false))
        {
            var pendingSeq = _pendingQrReqSeq;
            if (pendingSeq is null)
            {
                // 无在途触发的读码变化视为孤儿信号，不建立身份。
                continue;
            }
            _pendingQrReqSeq = null;
            var code = change.Value as string;
            await SubmitSignalAsync(new InspectionSignalIntent(
                InspectionSignalKinds.QrResult,
                pendingSeq.Value,
                Code: code,
                Quality: change.Quality.ToString(),
                Freshness: change.Freshness.ToString(),
                SourceTimestamp: change.SourceTimestamp,
                ObservedAt: change.ReceivedAt), stoppingToken).ConfigureAwait(false);
        }
    }

    private async Task ObserveRoutingCameraAsync(IDeviceIo deviceIo, CancellationToken stoppingToken)
    {
        var camera = new DeviceId(options.Value.RoutingCameraDeviceId);
        var keys = new[] { CodeReaderProfile.Data.LastCode.Key };
        await foreach (var change in deviceIo.ObserveAsync(camera, keys, stoppingToken).ConfigureAwait(false))
        {
            var pending = _pendingRoutingRequest;
            if (pending is null)
            {
                // 无在途 S2 触发的读码变化视为孤儿信号，不产生路由事实。
                continue;
            }
            _pendingRoutingRequest = null;
            await SubmitSignalAsync(new InspectionSignalIntent(
                InspectionSignalKinds.RoutingResult,
                pending.Seq,
                Barcode: pending.Barcode,
                Code: change.Value as string,
                Quality: change.Quality.ToString(),
                Freshness: change.Freshness.ToString(),
                SourceTimestamp: change.SourceTimestamp,
                ObservedAt: change.ReceivedAt), stoppingToken).ConfigureAwait(false);
        }
    }

    private async ValueTask SubmitRoutingRequestSignalAsync(
        IDeviceIo deviceIo,
        DeviceId plc,
        long routingReqSeq,
        CancellationToken stoppingToken)
    {
        var barcodeValue = await deviceIo.ReadAsync(plc, PlcHandshakeProfile.Inspection.RoutingBarcode, stoppingToken).ConfigureAwait(false);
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
        var routeValue = await deviceIo.ReadAsync(plc, PlcHandshakeProfile.Inspection.RoutingDoneRoute, stoppingToken).ConfigureAwait(false);
        await SubmitSignalAsync(new InspectionSignalIntent(
            InspectionSignalKinds.RoutingCompletionEvidence,
            routingDoneSeq,
            Decision: routeValue.Quality is Domain.Devices.DeviceQuality.Good ? routeValue.Value : null), stoppingToken).ConfigureAwait(false);
    }

    private async ValueTask SubmitPickRequestSignalAsync(
        IDeviceIo deviceIo,
        DeviceId plc,
        long pickReqSeq,
        CancellationToken stoppingToken)
    {
        var barcodeValue = await deviceIo.ReadAsync(plc, PlcHandshakeProfile.Inspection.PickBarcode, stoppingToken).ConfigureAwait(false);
        var areaValue = await deviceIo.ReadAsync(plc, PlcHandshakeProfile.Inspection.PickArea, stoppingToken).ConfigureAwait(false);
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
        var areaValue = await deviceIo.ReadAsync(plc, areaPoint, stoppingToken).ConfigureAwait(false);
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
        var resultValue = await deviceIo.ReadAsync(plc, PlcHandshakeProfile.Inspection.PickDoneResult, stoppingToken).ConfigureAwait(false);
        var areaValue = await deviceIo.ReadAsync(plc, PlcHandshakeProfile.Inspection.PickArea, stoppingToken).ConfigureAwait(false);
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
        var barcodeValue = await deviceIo.ReadAsync(plc, PlcHandshakeProfile.Inspection.ScaleBarcode, stoppingToken).ConfigureAwait(false);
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
        var decisionValue = await deviceIo.ReadAsync(plc, PlcHandshakeProfile.Inspection.DoneDecision, stoppingToken).ConfigureAwait(false);
        await SubmitSignalAsync(new InspectionSignalIntent(
            InspectionSignalKinds.CompletionEvidence,
            doneSeq,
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
        var weight = await deviceIo.ReadAsync(scale, ScaleProfile.Data.Weight, cancellationToken).ConfigureAwait(false);
        var stable = await deviceIo.ReadAsync(scale, ScaleProfile.Status.Stable, cancellationToken).ConfigureAwait(false);
        var unit = await deviceIo.ReadAsync(scale, ScaleProfile.Data.Unit, cancellationToken).ConfigureAwait(false);
        await SubmitSignalAsync(new InspectionSignalIntent(
            InspectionSignalKinds.ScaleResult,
            payload.ScaleReqSeq,
            Barcode: payload.Barcode,
            WeightKg: weight.Value is > 0 ? Convert.ToDecimal(weight.Value) : null,
            WeightUnit: unit.Value,
            Quality: weight.Quality.ToString(),
            Freshness: weight.Freshness.ToString(),
            Stable: stable.Value == true,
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
}
