using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Devices;
using Domec.DPS.Application.Production;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Communication.Abstractions.Io;
using Domec.DPS.Domain.Common;
using Domec.DPS.Domain.Devices;
using Domec.DPS.Domain.Production;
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

    private Guid? _pendingQrCycleId;


    private volatile PendingRoutingRequest? _pendingRoutingRequest;

    /// <summary>在途 QR 触发的起拍时刻（15 秒读不到结果即放弃，fail-closed）。</summary>
    private readonly System.Collections.Concurrent.ConcurrentDictionary<Guid, DateTimeOffset> _pollStartedAt = new();

    /// <summary>
    /// 人工核实重新采集产生的到位周期（按工位号 3028/3032 记录）：
    /// 设备副作用观察者与订阅对账运行在不同任务上，需要一个线程安全通道把新周期号传回观察循环，
    /// 否则旧已结案周期仍被内存字典绑定，后续取料请求会查不到新周期数据。
    /// </summary>
    private readonly ConcurrentDictionary<string, PendingPickRecollection> _recollectedArrivalCycles = new(StringComparer.Ordinal);

    private sealed record PendingPickRecollection(Guid NewCycleId, Guid SupersededCycleId);

    /// <summary>信号路径读取选项：强制 Fresh Read（CacheOnly 会读到订阅缓存的上一箱旧值）。</summary>
    private static readonly DeviceIoOptions FreshReadOptions = new() { ReadMode = ReadMode.RequireFresh };

    private sealed record PendingRoutingRequest(Guid CycleId, string? Barcode, string? BaselineCode, DateTimeOffset StartedAt);

    private IDeviceIo? DeviceIo => provider.GetService<IDeviceIo>();

    private IInspectionRepository? InspectionRepository => provider.GetService<IInspectionRepository>();

    private IPeripheralObservabilityService? Observability => provider.GetService<IPeripheralObservabilityService>();

    private ISystemConfigReader? ConfigReader => provider.GetService<ISystemConfigReader>();

    private IDeviceInteractionLogger? InteractionLogger => provider.GetService<IDeviceInteractionLogger>();

    private TraceRegistry Traces => provider.GetService<TraceRegistry>() ?? _fallbackTraceRegistry;

    private readonly TraceRegistry _fallbackTraceRegistry = new();

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await RunAsync(stoppingToken).ConfigureAwait(false);
        }
        finally
        {
            foreach (var arrival in _plcArrivals.Values)
            {
                await ClosePlcArrivalAsync(arrival).ConfigureAwait(false);
            }
            _plcArrivals.Clear();
        }
    }

    private async Task RunAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.OrchestrationEnabled || DeviceIo is not { } deviceIo)
        {
            return;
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

    /// <summary>
    /// 机器人取/放料指令派发结果未知时立即建立恢复工单（与启动对账共用同一去重规则）。
    /// 只登记待核实事实并给出中文处置指引，禁止自动重发任何机器人动作。
    /// </summary>
    private async ValueTask EnsureRuntimeRecoveryCaseAsync(
        Guid taskId,
        bool isPickTask,
        string? dispatchDetail)
    {
        // 恢复工单必须完整落库：观察者回调使用宿主生命周期令牌会在停机时中断写入并遗留未完成的
        // SQLite 连接；这里与既有 MarkRobotTaskUnknownAsync 一致，使用 None 完成一次短事务。
        var cancellationToken = CancellationToken.None;
        var recoveryRepository = provider.GetService<IRecoveryRepository>();
        var inspectionRepository = InspectionRepository;
        if (recoveryRepository is null || inspectionRepository is null)
        {
            return;
        }
        string? barcode;
        if (isPickTask)
        {
            var task = await inspectionRepository.FindPickTaskAsync(taskId, cancellationToken).ConfigureAwait(false);
            barcode = task?.Barcode;
        }
        else
        {
            var task = await inspectionRepository.FindPlaceTaskAsync(taskId, cancellationToken).ConfigureAwait(false);
            barcode = task?.Barcode;
        }
        var target = string.IsNullOrWhiteSpace(barcode) ? "现场纸箱" : $"纸箱「{barcode}」";
        var detail = isPickTask
            ? $"取料指令「{taskId}」派发结果未知，无法证明机械手是否已经开始取料。请核对{target}是否仍在抓取位、机械手是否已动作后人工处置。"
            : $"放料指令「{taskId}」派发结果未知，无法证明{target}是否已经放下。请核对实物与机械手状态后人工处置。";
        if (!string.IsNullOrWhiteSpace(dispatchDetail))
        {
            detail = $"{detail}（派发详情：{dispatchDetail}）";
        }
        var versionClock = provider.GetService<IRuntimeVersionClock>();
        RuntimeEventCursor cursor;
        if (versionClock is null)
        {
            cursor = new RuntimeEventCursor("runtime-recovery-case", 0, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        }
        else
        {
            var (snapshotVersion, streamSequence) = versionClock.Advance();
            cursor = new RuntimeEventCursor(versionClock.ServerEpoch, snapshotVersion, streamSequence);
        }
        await RuntimeRecoveryCases.EnsureOpenCaseAsync(
            recoveryRepository,
            isPickTask ? RecoveryTargetKind.PickTask : RecoveryTargetKind.PlaceTask,
            taskId.ToString("D"),
            barcode,
            RecoveryReason.RobotTaskUnknown,
            detail,
            cursor,
            cancellationToken).ConfigureAwait(false);
    }

    public async ValueTask OnSideEffectCompletedAsync(
        DeviceSideEffectDispatch dispatch,
        SideEffectDispatchResult result,
        CancellationToken cancellationToken)
    {
        if (DeviceIo is null || (result.Outcome == SideEffectOutcome.NotDispatched &&
            !SideEffectOutcomeExtensions.IsDeterministicPreDispatchRejection(result)))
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
                // 运行期进入结果未知必须立刻建恢复工单，否则操作员没有入口，只能重启服务才能触发启动对账。
                await EnsureRuntimeRecoveryCaseAsync(
                    unknownPayload.TaskId.Value, isPickTask, result.Detail).ConfigureAwait(false);
                return;
            }
        }
        var pickHandshakeCompleted =
            string.Equals(dispatch.OperationKey, "Conveyor.V1:Operation.StationPickDoneWriteback", StringComparison.Ordinal) ||
            string.Equals(dispatch.OperationKey, "Conveyor.V1:Operation.PickChannelAdmission", StringComparison.Ordinal);
        if (pickHandshakeCompleted)
        {
            // 取料握手收尾成功：续派本箱已提交的放料任务。
            // 机械手状态 10 只带任务与区域，PickDone 回写是唯一可恢复的衔接点。
            // 衔接信号必须绑定具体取料任务与到位周期：只带区域会让同区第二箱命中第一箱的幂等记录。
            using var pickDone = JsonDocument.Parse(dispatch.PayloadJson);
            var root = pickDone.RootElement;
            var pickArea = root.TryGetProperty("area", out var areaElement) ? areaElement.GetString() : null;
            var pickBarcode = root.TryGetProperty("barcode", out var barcodeElement) ? barcodeElement.GetString() : null;
            var pickCycle = root.TryGetProperty("cycleId", out var cycleElement) && cycleElement.TryGetGuid(out var parsedCycle)
                ? parsedCycle
                : (Guid?)null;
            var pickTaskId = root.TryGetProperty("taskId", out var taskElement) && taskElement.TryGetGuid(out var parsedTask)
                ? parsedTask
                : (Guid?)null;
            // 恢复通道准入成功：续派信号必须携带本次恢复命令身份与放料任务，
            // 否则会命中历史正常续派命令的幂等记录而无法下发命令 15。
            var recoveryCommandId = root.TryGetProperty("recoveryCommandId", out var recoveryElement) &&
                recoveryElement.TryGetGuid(out var parsedRecovery)
                ? parsedRecovery
                : (Guid?)null;
            var placeTaskId = root.TryGetProperty("placeTaskId", out var placeElement) &&
                placeElement.TryGetGuid(out var parsedPlace)
                ? parsedPlace
                : (Guid?)null;
            await SubmitSignalAsync(new InspectionSignalIntent(
                result.Outcome == SideEffectOutcome.Succeeded
                    ? InspectionSignalKinds.PickWritebackCompleted
                    : InspectionSignalKinds.PickHandshakeFailed,
                Barcode: pickBarcode,
                Area: pickArea,
                RobotTaskId: pickTaskId,
                CycleId: pickCycle,
                RecoveryCommandId: recoveryCommandId,
                PlaceTaskId: placeTaskId), cancellationToken).ConfigureAwait(false);
        }

        if (string.Equals(dispatch.OperationKey, "CodeReader.V1:Operation.Trigger", StringComparison.Ordinal))
        {
            try
            {
                // CAM-01（QR）与 CAM-02（Routing）共用 Trigger 操作，以载荷字段
                // 区分归属：必须按"属性是否存在"判别——反序列化后 QrReqSeq 缺省
                // 为 0，`>= 0` 判别会把路由触发误判为 QR 触发（seq 0）。
                using var document = JsonDocument.Parse(dispatch.PayloadJson);
                if (document.RootElement.TryGetProperty("qrCycleId", out _))
                {
                    var qrPayload = JsonSerializer.Deserialize<CameraTriggerPayload>(dispatch.PayloadJson, JsonOptions);
                    var cycleId = qrPayload?.QrCycleId ?? Guid.NewGuid();
                    if (result.Outcome != SideEffectOutcome.Succeeded)
                    {
                        var traceId3011 = TraceRegistry.FormatTraceId("3011", cycleId);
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
                            0,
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
                            Code: null,
                            Quality: DeviceQuality.Bad.ToString(),
                            Freshness: DeviceFreshness.Fresh.ToString(),
                            SourceTimestamp: now,
                            ObservedAt: now,
                            CycleId: cycleId), cancellationToken).ConfigureAwait(false);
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

                        var traceId3011 = TraceRegistry.FormatTraceId("3011", cycleId);
                        if (!isNoRead)
                        {
                            var parsedQr = Domec.DPS.Domain.Production.QrCodePayloadParser.Parse(directCode);
                            var aliasBarcode = !string.IsNullOrWhiteSpace(parsedQr.Barcode) ? parsedQr.Barcode.Trim() : directCode;
                            Traces.BindAlias(traceId3011, aliasBarcode);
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
                            0,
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
                            Code: isNoRead ? null : directCode,
                            Quality: quality.ToString(),
                            Freshness: freshness.ToString(),
                            SourceTimestamp: now,
                            ObservedAt: now,
                            CycleId: cycleId), cancellationToken).ConfigureAwait(false);
                        return;
                    }

                    _pollStartedAt[cycleId] = DateTimeOffset.UtcNow;
                    _pendingQrCycleId = cycleId;
                    return;
                }
                if (document.RootElement.TryGetProperty("routingCycleId", out _))
                {
                    var routingPayload = JsonSerializer.Deserialize<RoutingTriggerPayload>(dispatch.PayloadJson, JsonOptions);
                    if (routingPayload is not null)
                    {
                        var cycleId = routingPayload.RoutingCycleId ?? Guid.NewGuid();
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
                                correlationId: TraceRegistry.FormatTraceId("3022", cycleId),
                                barcode: code is null ? routingPayload.Barcode : Domec.DPS.Domain.Production.QrCodePayloadParser.Parse(code).Barcode,
                                detail: code is null ? "3022 本轮复扫未取得有效条码" : "3022 本轮复扫取码成功");
                            Observability?.RecordObservation(new PeripheralRecord(
                                0, dispatch.DeviceId, now, code, null, null, null,
                                quality.ToString(), DeviceFreshness.Fresh.ToString(),
                                code is null ? "S2 复扫未读出" : "S2 复扫读取成功"));
                            await SubmitSignalAsync(new InspectionSignalIntent(
                                InspectionSignalKinds.RoutingResult,
                                Barcode: routingPayload.Barcode,
                                Code: code,
                                Quality: quality.ToString(),
                                Freshness: DeviceFreshness.Fresh.ToString(),
                                SourceTimestamp: now,
                                ObservedAt: now,
                                CycleId: cycleId), cancellationToken).ConfigureAwait(false);
                            return;
                        }

                        var baselineCode = result.ResponseJson is { } response
                            ? JsonSerializer.Deserialize<string>(response, JsonOptions)
                            : null;
                        _pendingRoutingRequest = new PendingRoutingRequest(cycleId,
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
            if (!options.Value.OrchestrationEnabled)
            {
                return;
            }
            try
            {
                if (result.Outcome != SideEffectOutcome.Succeeded)
                {
                    var scalePayload = JsonSerializer.Deserialize<ScaleReadPayload>(dispatch.PayloadJson, JsonOptions);
                    if (scalePayload is not null)
                    {
                        InteractionLogger?.Log(
                            options.Value.ScaleDeviceId,
                            DeviceInteractionType.ScaleAcquire,
                            InteractionDirection.Inbound,
                            InteractionStatus.Failed,
                            stationId: "3012",
                            correlationId: TraceRegistry.FormatTraceId("3012", scalePayload.CycleId ?? Guid.Empty),
                            barcode: scalePayload.Barcode,
                            payloadSummary: $"{{\"outcome\":\"{result.Outcome}\"}}",
                            detail: $"3012 称重派发失败 ({result.Outcome}): {result.Detail}");
                        await SubmitUnavailableScaleResultAsync(scalePayload, cancellationToken).ConfigureAwait(false);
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
        if (string.Equals(dispatch.OperationKey, "Conveyor.V1:Operation.RecollectPickArrival", StringComparison.Ordinal))
        {
            if (result.Outcome != SideEffectOutcome.Succeeded || string.IsNullOrWhiteSpace(result.ResponseJson))
            {
                return;
            }
            try
            {
                var request = JsonSerializer.Deserialize<PickRecollectPayload>(dispatch.PayloadJson, JsonOptions);
                var reading = JsonSerializer.Deserialize<PickArrivalRecollectReading>(result.ResponseJson!, JsonOptions);
                if (request?.NewCycleId is not Guid newCycleId ||
                    request.SupersedesCycleId is not Guid supersededId ||
                    reading is null || string.IsNullOrWhiteSpace(reading.Barcode))
                {
                    return;
                }
                var station = !string.IsNullOrWhiteSpace(request.StationPoint) &&
                    request.StationPoint.Contains("3032", StringComparison.Ordinal) ? "3032" : "3028";
                if (string.Equals(request.Area, "Lower", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(request.Area, "B", StringComparison.OrdinalIgnoreCase))
                {
                    station = "3032";
                }
                // 先登记新周期号，再提交信号：订阅对账 tick 即使抢先从数据库查到新周期，
                // 也不会再把内存周期指针退回旧已结案周期。
                _recollectedArrivalCycles[station] = new PendingPickRecollection(newCycleId, supersededId);
                await SubmitSignalAsync(new InspectionSignalIntent(
                    InspectionSignalKinds.PickArrivalData,
                    Barcode: reading.Barcode,
                    Area: request.Area,
                    GrossWeightKg: reading.GrossWeightKg,
                    NetWeightKg: reading.NetWeightKg,
                    BoxLengthMm: reading.BoxLengthMm,
                    BoxWidthMm: reading.BoxWidthMm,
                    BoxHeightMm: reading.BoxHeightMm,
                    ConveyorPoint: request.StationPoint,
                    CycleId: newCycleId,
                    ArrivalQualityFlag: reading.ArrivalQualityFlag,
                    SupersedesCycleId: supersededId), cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                RuntimeLog.InspectionOrchestrationRetry(logger, "recollect-observer", exception);
            }
            return;
        }
        if (result.Outcome != SideEffectOutcome.Succeeded)
        {
            return;
        }
    }
    private sealed record PlcArrival(string Station, string TraceId, string Kind, CommandSubmission Command)
    {
        public (CancellationTokenSource Cancellation, Task<bool> Submission)? Pending { get; set; }
        public bool Submitted { get; set; }
    }

    private readonly Dictionary<string, PlcArrival> _plcArrivals = new(StringComparer.Ordinal);

    private void ResumePlcArrival(PlcArrival arrival, CancellationToken stoppingToken)
    {
        if (arrival.Submitted || arrival.Pending is not null)
        {
            return;
        }

        var cancellation = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        arrival.Pending = (cancellation, SubmitPendingPlcArrivalAsync(arrival, cancellation.Token));
    }

    private static async Task PausePlcArrivalAsync(PlcArrival arrival)
    {
        if (arrival.Pending is not { } pending)
        {
            return;
        }

        using (pending.Cancellation)
        {
            await pending.Cancellation.CancelAsync().ConfigureAwait(false);
            arrival.Submitted = await pending.Submission.ConfigureAwait(false);
        }
        arrival.Pending = null;
    }

    private async Task ClosePlcArrivalAsync(PlcArrival arrival)
    {
        await PausePlcArrivalAsync(arrival).ConfigureAwait(false);
        Traces.Close(arrival.Station, arrival.TraceId);
    }

    private async Task<bool> SubmitPendingPlcArrivalAsync(PlcArrival arrival, CancellationToken cancellationToken)
    {
        try
        {
            await SubmitSignalAsync(arrival.Command, arrival.Kind, cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return false;
        }
    }

    private async ValueTask BeginPlcArrivalAsync(IDeviceIo io, DeviceChange change, CancellationToken cancellationToken)
    {
        var point = change.Point.Key;
        if (_plcArrivals.ContainsKey(point))
        {
            return;
        }

        var (station, kind) = point switch
        {
            "Inspection.QrRequest" => ("3011", InspectionSignalKinds.QrRequest),
            "Inspection.ScaleRequest" => ("3012", InspectionSignalKinds.ScaleRequest),
            "Inspection.RoutingRequest" => ("3022", InspectionSignalKinds.RoutingRequest),
            "Inspection.PickRequest" => ("Pick", InspectionSignalKinds.PickRequest),
            _ => throw new ArgumentOutOfRangeException(nameof(change)),
        };
        // 区域读值决定工位。登记追踪号后补记本次读取的原始快照。
        var areaPoint = PlcHandshakeProfile.Inspection.PickArea;
        var areaRead = kind == InspectionSignalKinds.PickRequest
            ? await io.ReadAsync(change.DeviceId, areaPoint, FreshReadOptions, cancellationToken).ConfigureAwait(false)
            : null;
        var area = areaRead?.Quality == DeviceQuality.Good ? areaRead.Value : null;
        if (string.Equals(area, "Upper", StringComparison.OrdinalIgnoreCase)) station = "3028";
        if (string.Equals(area, "Lower", StringComparison.OrdinalIgnoreCase)) station = "3032";

        var cycleId = Guid.NewGuid();
        var traceId = RegisterArrival(change, station, cycleId);
        try
        {
            if (areaRead is not null)
            {
                InteractionLogger?.Log(change.DeviceId.Value, DeviceInteractionType.IoPointRead,
                    InteractionDirection.Inbound, InteractionStatus.Success, stationId: station, correlationId: traceId,
                    rawData: TelemetryDeviceIoDecorator.FormatRawData(areaPoint.Key.Key, areaRead));
            }

            var readOptions = FreshReadOptions with { InteractionTraceId = traceId };
            string? barcode = null;
            var barcodePoint = kind switch
            {
                InspectionSignalKinds.ScaleRequest => PlcHandshakeProfile.Inspection.ScaleBarcode,
                InspectionSignalKinds.RoutingRequest => PlcHandshakeProfile.Inspection.RoutingBarcode,
                InspectionSignalKinds.PickRequest => PlcHandshakeProfile.Inspection.PickBarcode,
                _ => null,
            };
            if (barcodePoint is not null)
            {
                var read = await io.ReadAsync(change.DeviceId, barcodePoint, readOptions, cancellationToken).ConfigureAwait(false);
                barcode = read.Quality == DeviceQuality.Good ? read.Value : null;
            }
            var intent = new InspectionSignalIntent(kind, Barcode: barcode, Area: area, CycleId: cycleId);
            var command = CreateSignalSubmission(intent) with { CancelBeforeAcceptance = true };
            var arrival = new PlcArrival(station, traceId, kind, command);
            _plcArrivals.Add(point, arrival);
            ResumePlcArrival(arrival, cancellationToken);
        }
        catch
        {
            Traces.Close(station, traceId);
            throw;
        }
    }

    private async Task ScanIndependentPlcAsync(IDeviceIo deviceIo, DeviceId plc, CancellationToken stoppingToken)
    {
        var points = new[]
        {
            PlcHandshakeProfile.Inspection.QrRequest,
            PlcHandshakeProfile.Inspection.ScaleRequest,
            PlcHandshakeProfile.Inspection.Done,
            PlcHandshakeProfile.Inspection.RoutingRequest,
            PlcHandshakeProfile.Inspection.RoutingDone,
            PlcHandshakeProfile.Inspection.PickRequest,
            PlcHandshakeProfile.Inspection.PickDone,
            PlcHandshakeProfile.Inspection.PlaceDone,
        };

        // 新鲜读取由 DeviceRuntime 发布到同一观察流。扫描只读取，电平由订阅统一消费。
        foreach (var point in points)
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await deviceIo.ReadAsync(plc, point, FreshReadOptions, stoppingToken).ConfigureAwait(false);
                    break;
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    RuntimeLog.InspectionOrchestrationRetry(logger, "startup-recovery", exception);
                    await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken).ConfigureAwait(false);
                }
            }
        }
    }

    private async Task ObservePlcAsync(IDeviceIo deviceIo, CancellationToken stoppingToken)
    {
        var plc = new DeviceId(options.Value.PlcDeviceId);
        if (string.Equals(plc.Value, options.Value.ConveyorDeviceId, StringComparison.OrdinalIgnoreCase))
        {
            // 真实输送线模式由 ObserveConveyorAsync 负责监听。
            return;
        }
        var keys = new[]
        {
            PlcHandshakeProfile.Inspection.QrRequest.Key,
            PlcHandshakeProfile.Inspection.ScaleRequest.Key,
            PlcHandshakeProfile.Inspection.Done.Key,
            PlcHandshakeProfile.Inspection.RoutingRequest.Key,
            PlcHandshakeProfile.Inspection.RoutingDone.Key,
            PlcHandshakeProfile.Inspection.PickRequest.Key,
            PlcHandshakeProfile.Inspection.PickAccepted.Key,
            PlcHandshakeProfile.Inspection.PickDone.Key,
            PlcHandshakeProfile.Inspection.PlaceAccepted.Key,
            PlcHandshakeProfile.Inspection.PlaceDone.Key,
        };
        var highPoints = new HashSet<string>(StringComparer.Ordinal);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ObserveIndependentPlcSessionAsync(deviceIo, plc, keys, highPoints, stoppingToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                RuntimeLog.InspectionOrchestrationRetry(logger, "plc-observe", exception);
            }
            await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken).ConfigureAwait(false);
        }
    }

    private async Task ObserveIndependentPlcSessionAsync(
        IDeviceIo deviceIo, DeviceId plc, DevicePointKey[] keys, HashSet<string> highPoints, CancellationToken stoppingToken)
    {
        using var scanCancellation = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        await using var changes = deviceIo.ObserveAsync(plc, keys, stoppingToken).GetAsyncEnumerator(stoppingToken);
        // 先开始消费，底层在等待首个样本前就登记订阅。扫描结果和实时变更进入同一队列。
        var next = changes.MoveNextAsync().AsTask();
        if (next.IsCompleted && !await next.ConfigureAwait(false))
        {
            return;
        }
        var scan = ScanIndependentPlcAsync(deviceIo, plc, scanCancellation.Token);
        try
        {
            while (await next.ConfigureAwait(false))
            {
                await HandleIndependentPlcChangeAsync(deviceIo, changes.Current, highPoints, stoppingToken).ConfigureAwait(false);
                next = changes.MoveNextAsync().AsTask();
            }
        }
        finally
        {
            // 会话失去观察覆盖时立即暂停所有待受理提交，下一次可信电平再决定是否恢复。
            await Task.WhenAll(_plcArrivals.Values.Select(PausePlcArrivalAsync)).ConfigureAwait(false);
            await scanCancellation.CancelAsync().ConfigureAwait(false);
            try
            {
                await scan.ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (scanCancellation.IsCancellationRequested)
            {
            }
        }
    }

    private async ValueTask HandleIndependentPlcChangeAsync(
        IDeviceIo deviceIo, DeviceChange change, HashSet<string> highPoints, CancellationToken stoppingToken)
    {
        var plc = change.DeviceId;
        if (change.Value is not bool isHigh || change.Quality != DeviceQuality.Good || change.Freshness != DeviceFreshness.Fresh)
        {
            return;
        }
        var pointKey = change.Point.Key;
        var wasHigh = highPoints.Contains(pointKey);
        if (isHigh == wasHigh)
        {
            if (isHigh && _plcArrivals.TryGetValue(pointKey, out var held))
            {
                ResumePlcArrival(held, stoppingToken);
            }
            return;
        }
        if (!isHigh)
        {
            highPoints.Remove(pointKey);
            if (_plcArrivals.Remove(pointKey, out var closed))
            {
                await ClosePlcArrivalAsync(closed).ConfigureAwait(false);
            }
            return;
        }
        switch (pointKey)
        {
            case "Inspection.QrRequest":
            case "Inspection.ScaleRequest":
            case "Inspection.RoutingRequest":
            case "Inspection.PickRequest":
                await BeginPlcArrivalAsync(deviceIo, change, stoppingToken).ConfigureAwait(false);
                break;
            case "Inspection.Done":
                await SubmitCompletionEvidenceSignalAsync(deviceIo, plc, stoppingToken).ConfigureAwait(false);
                break;
            case "Inspection.RoutingDone":
                await SubmitRoutingCompletionSignalAsync(deviceIo, plc, stoppingToken).ConfigureAwait(false);
                break;
            case "Inspection.PickAccepted":
                await SubmitAreaSignalAsync(deviceIo, plc, InspectionSignalKinds.PickAccepted, PlcHandshakeProfile.Inspection.PickArea, stoppingToken).ConfigureAwait(false);
                break;
            case "Inspection.PickDone":
                await SubmitRobotDoneSignalAsync(deviceIo, plc, InspectionSignalKinds.PickDone, stoppingToken).ConfigureAwait(false);
                break;
            case "Inspection.PlaceAccepted":
                await SubmitAreaSignalAsync(deviceIo, plc, InspectionSignalKinds.PlaceAccepted, PlcHandshakeProfile.Inspection.PickArea, stoppingToken).ConfigureAwait(false);
                break;
            case "Inspection.PlaceDone":
                await SubmitRobotDoneSignalAsync(deviceIo, plc, InspectionSignalKinds.PlaceDone, stoppingToken).ConfigureAwait(false);
                break;
        }
        highPoints.Add(pointKey);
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
            var pendingCycle = _pendingQrCycleId;
            if (pendingCycle is null)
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
                    _pendingQrCycleId = null;
                    _pollStartedAt.TryRemove(pendingCycle.Value, out _);
                    var traceId3011 = TraceRegistry.FormatTraceId("3011", pendingCycle.Value);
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
                        Code: null,
                        Quality: DeviceQuality.Bad.ToString(),
                        Freshness: read.Freshness.ToString(),
                        SourceTimestamp: read.SourceTimestamp,
                        ObservedAt: read.ReceivedAt,
                        CycleId: pendingCycle.Value), stoppingToken).ConfigureAwait(false);
                    continue;
                }

                // 2. 读到有效条码文本，正常提交 QrResult 意图
                if (!string.IsNullOrWhiteSpace(code))
                {
                    _pendingQrCycleId = null;
                    _pollStartedAt.TryRemove(pendingCycle.Value, out _);
                    var traceId3011 = TraceRegistry.FormatTraceId("3011", pendingCycle.Value);
                    if (Traces.IsActive(traceId3011))
                    {
                        var parsedQr = Domec.DPS.Domain.Production.QrCodePayloadParser.Parse(code);
                        var aliasBarcode = !string.IsNullOrWhiteSpace(parsedQr.Barcode) ? parsedQr.Barcode.Trim() : code.Trim();
                        Traces.BindAlias(traceId3011, aliasBarcode);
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
                        0,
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
                        Code: code,
                        Quality: read.Quality.ToString(),
                        Freshness: read.Freshness.ToString(),
                        SourceTimestamp: read.SourceTimestamp,
                        ObservedAt: read.ReceivedAt,
                        CycleId: pendingCycle.Value), stoppingToken).ConfigureAwait(false);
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
                    correlationId: TraceRegistry.FormatTraceId("3011", pendingCycle.Value),
                    detail: $"3011 相机轮询异常: {exception.Message}");
                RuntimeLog.InspectionOrchestrationRetry(logger, $"qr-poll cycle {pendingCycle.Value}", exception);
            }
            // 3. 15s 轮询超时保底：绝不静默丢弃，向 Single Writer 提交 Bad 质量结果驱动 PLC 回写抬起气缸
            if (_pendingQrCycleId == pendingCycle && _pollStartedAt.TryGetValue(pendingCycle.Value, out var started) &&
                DateTimeOffset.UtcNow - started > TimeSpan.FromSeconds(15))
            {
                _pollStartedAt.TryRemove(pendingCycle.Value, out _);
                _pendingQrCycleId = null;
                var traceId3011 = TraceRegistry.FormatTraceId("3011", pendingCycle.Value);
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
                    Code: null,
                    Quality: DeviceQuality.Bad.ToString(),
                    Freshness: DeviceFreshness.Fresh.ToString(),
                    SourceTimestamp: DateTimeOffset.UtcNow,
                    ObservedAt: DateTimeOffset.UtcNow,
                    CycleId: pendingCycle.Value), stoppingToken).ConfigureAwait(false);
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
                        correlationId: TraceRegistry.FormatTraceId("3022", pending.CycleId),
                        barcode: pending.Barcode,
                        payloadSummary: "{\"reason\":\"PollTimeout5s\"}",
                        detail: $"CAM-02 读码超时 (5s 内未获新条码)，兜底按 NoRead 放行");

                    var timeoutNow = DateTimeOffset.UtcNow;
                    await SubmitSignalAsync(new InspectionSignalIntent(
                        InspectionSignalKinds.RoutingResult,
                        Barcode: pending.Barcode,
                        Code: null,
                        Quality: DeviceQuality.Bad.ToString(),
                        Freshness: DeviceFreshness.Fresh.ToString(),
                        SourceTimestamp: timeoutNow,
                        ObservedAt: timeoutNow,
                        CycleId: pending.CycleId), stoppingToken).ConfigureAwait(false);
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
                        correlationId: TraceRegistry.FormatTraceId("3022", pending.CycleId),
                        barcode: finalCode ?? pending.Barcode,
                        payloadSummary: JsonSerializer.Serialize(new
                        {
                            raw = rawCode,
                            barcode = finalCode ?? "NoRead",
                        }, JsonOptions),
                        detail: isOpticalNoRead
                            ? $"CAM-02 光学未读出 ({rawCode})，触发 S2 旁路放行"
                            : $"CAM-02 二次读码成功: {finalCode}");

                    Observability?.RecordObservation(new PeripheralRecord(
                        0,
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
                        Barcode: pending.Barcode,
                        Code: finalCode,
                        Quality: quality.ToString(),
                        Freshness: read.Freshness.ToString(),
                        SourceTimestamp: read.SourceTimestamp,
                        ObservedAt: read.ReceivedAt,
                        CycleId: pending.CycleId), stoppingToken).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                RuntimeLog.InspectionOrchestrationRetry(logger, $"routing-poll cycle {pending.CycleId}", exception);
            }
            await Task.Delay(200, stoppingToken).ConfigureAwait(false);
        }
    }

    private async ValueTask SubmitRoutingCompletionSignalAsync(
        IDeviceIo deviceIo,
        DeviceId plc,
        CancellationToken stoppingToken)
    {
        var routeValue = await deviceIo.ReadAsync(plc, PlcHandshakeProfile.Inspection.RoutingDoneRoute, FreshReadOptions, stoppingToken).ConfigureAwait(false);
        var barcodeValue = await deviceIo.ReadAsync(plc, PlcHandshakeProfile.Inspection.RoutingBarcode, FreshReadOptions, stoppingToken).ConfigureAwait(false);
        await SubmitSignalAsync(new InspectionSignalIntent(
            InspectionSignalKinds.RoutingCompletionEvidence,
            Barcode: barcodeValue.Quality is Domain.Devices.DeviceQuality.Good && !string.IsNullOrWhiteSpace(barcodeValue.Value) ? barcodeValue.Value.Trim() : null,
            Decision: routeValue.Quality is Domain.Devices.DeviceQuality.Good ? routeValue.Value : null,
            CycleId: Guid.NewGuid()), stoppingToken).ConfigureAwait(false);
    }

    private async ValueTask SubmitAreaSignalAsync(
        IDeviceIo deviceIo,
        DeviceId plc,
        string kind,
        DevicePoint<string> areaPoint,
        CancellationToken stoppingToken)
    {
        var areaValue = await deviceIo.ReadAsync(plc, areaPoint, FreshReadOptions, stoppingToken).ConfigureAwait(false);
        await SubmitSignalAsync(new InspectionSignalIntent(
            kind,
            Area: areaValue.Quality is Domain.Devices.DeviceQuality.Good ? areaValue.Value : null,
            CycleId: Guid.NewGuid()), stoppingToken).ConfigureAwait(false);
    }

    private async ValueTask SubmitRobotDoneSignalAsync(
        IDeviceIo deviceIo,
        DeviceId plc,
        string kind,
        CancellationToken stoppingToken)
    {
        var resultValue = await deviceIo.ReadAsync(plc, PlcHandshakeProfile.Inspection.PickDoneResult, FreshReadOptions, stoppingToken).ConfigureAwait(false);
        var areaValue = await deviceIo.ReadAsync(plc, PlcHandshakeProfile.Inspection.PickArea, FreshReadOptions, stoppingToken).ConfigureAwait(false);
        await SubmitSignalAsync(new InspectionSignalIntent(
            kind,
            Area: areaValue.Quality is Domain.Devices.DeviceQuality.Good ? areaValue.Value : null,
            Decision: resultValue.Quality is Domain.Devices.DeviceQuality.Good ? resultValue.Value : null,
            CycleId: Guid.NewGuid()), stoppingToken).ConfigureAwait(false);
    }

    private async ValueTask SubmitCompletionEvidenceSignalAsync(
        IDeviceIo deviceIo,
        DeviceId plc,
        CancellationToken stoppingToken)
    {
        var decisionValue = await deviceIo.ReadAsync(plc, PlcHandshakeProfile.Inspection.DoneDecision, FreshReadOptions, stoppingToken).ConfigureAwait(false);
        var barcodeValue = await deviceIo.ReadAsync(plc, PlcHandshakeProfile.Inspection.ScaleBarcode, FreshReadOptions, stoppingToken).ConfigureAwait(false);
        await SubmitSignalAsync(new InspectionSignalIntent(
            InspectionSignalKinds.CompletionEvidence,
            Barcode: barcodeValue.Quality is Domain.Devices.DeviceQuality.Good && !string.IsNullOrWhiteSpace(barcodeValue.Value) ? barcodeValue.Value.Trim() : null,
            Decision: decisionValue.Quality is Domain.Devices.DeviceQuality.Good ? decisionValue.Value : null,
            CycleId: Guid.NewGuid()), stoppingToken).ConfigureAwait(false);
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
        DeviceValue<double> weight;
        try
        {
            weight = await deviceIo.ReadAsync(scale, ScaleProfile.Data.Weight, FreshReadOptions, cancellationToken).ConfigureAwait(false);
        }
        catch (DeviceIoException exception)
        {
            RuntimeLog.InspectionOrchestrationRetry(logger, "station3012-read-weight", exception);
            await SubmitUnavailableScaleResultAsync(payload, cancellationToken).ConfigureAwait(false);
            return;
        }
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
                correlationId: TraceRegistry.FormatTraceId("3012", payload.CycleId ?? Guid.Empty),
                barcode: payload.Barcode,
                payloadSummary: $"{{\"weight\":{weight.Value},\"weightKg\":{weightVal?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "null"},\"quality\":\"{weight.Quality}\"}}",
                detail: $"3012 称重采样无效或未稳定: raw={weight.Value}, weightKg={weightVal}, Quality={weight.Quality}, Freshness={weight.Freshness}");
        }

        Observability?.RecordObservation(new PeripheralRecord(
            0,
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
            Barcode: payload.Barcode,
            WeightKg: weightVal is not null ? Convert.ToDecimal(weightVal.Value, System.Globalization.CultureInfo.InvariantCulture) : null,
            WeightUnit: unitValue,
            Quality: weight.Quality.ToString(),
            Freshness: weight.Freshness.ToString(),
            Stable: isStable,
            ObservedAt: weight.ReceivedAt,
            CycleId: payload.CycleId), cancellationToken).ConfigureAwait(false);
    }

    private ValueTask SubmitUnavailableScaleResultAsync(ScaleReadPayload payload, CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        return SubmitSignalAsync(new InspectionSignalIntent(
            InspectionSignalKinds.ScaleResult,
            Barcode: payload.Barcode,
            WeightUnit: "kg",
            Quality: DeviceQuality.Bad.ToString(),
            Freshness: DeviceFreshness.Unknown.ToString(),
            Stable: false,
            SourceTimestamp: now,
            ObservedAt: now,
            CycleId: payload.CycleId), cancellationToken);
    }

    private static CommandSubmission CreateSignalSubmission(InspectionSignalIntent intent) =>
        new(
            InspectionSignalIdentity.CommandId("system:inspection", intent),
            CommandTypes.InspectionProcessSignal,
            null,
            $"S1 inspection signal {intent.Kind}",
            DateTimeOffset.UtcNow,
            JsonSerializer.Serialize(intent, JsonOptions),
            "system:inspection",
            Guid.NewGuid().ToString("N"));

    private ValueTask SubmitSignalAsync(InspectionSignalIntent intent, CancellationToken cancellationToken) =>
        SubmitSignalAsync(CreateSignalSubmission(intent), intent.Kind, cancellationToken, intent.ConveyorPoint is not null);

    private async ValueTask SubmitSignalAsync(
        CommandSubmission submission, string kind, CancellationToken cancellationToken, bool conveyorSignal = false)
    {
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                await coordinator.SubmitAsync(submission, cancellationToken).ConfigureAwait(false);
                return;
            }
            catch (Domec.DPS.Application.Common.QueueCapacityExceededException)
            {
                await Task.Delay(100, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is not OperationCanceledException && !conveyorSignal)
            {
                RuntimeLog.InspectionSignalSubmitFailed(logger, kind, 0, exception);
                if (!submission.CancelBeforeAcceptance)
                {
                    return;
                }
                await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// 恢复两路信号之间重启时仍然等待取料的本轮周期。
    /// 输送线确认接收后可先撤销 DataReady 再发 PickRequest；若此时重启，两路电平都为低，
    /// 只恢复高电平检查点会丢掉该周期，稍后的 PickRequest 将生成新 GUID 无法对上本箱数据。
    /// </summary>
    private async ValueTask RestoreOpenPickStationCyclesAsync(
        Dictionary<string, Guid> pickStationCycles,
        CancellationToken cancellationToken)
    {
        if (InspectionRepository is null)
        {
            return;
        }
        foreach (var station in new[] { "3028", "3032" })
        {
            if (pickStationCycles.ContainsKey(station))
            {
                continue;
            }
            var cycle = await InspectionRepository
                .FindOpenArrivalCycleAsync($"Station{station}.Arrival", cancellationToken)
                .ConfigureAwait(false);
            if (cycle is null ||
                cycle.Status is Domec.DPS.Domain.Production.ArrivalCycleStatus.Closed
                    or Domec.DPS.Domain.Production.ArrivalCycleStatus.Blocked
                    or Domec.DPS.Domain.Production.ArrivalCycleStatus.PickDone
                    or Domec.DPS.Domain.Production.ArrivalCycleStatus.PickChannelReleased)
            {
                continue;
            }
            pickStationCycles[station] = cycle.CycleId;
        }
    }

    /// <summary>
    /// 周期性重试仍等待取料的本轮周期。
    /// PLC 保持请求高电平期间不会再产生边沿通知，机械手忙碌被拒与「请求先于数据」两种场景
    /// 都只能靠这里重新触发；重试序号让命令身份区别于首次，避免被幂等去重。
    /// </summary>
    private async ValueTask ReconcilePendingPickRequestsAsync(
        IDeviceIo deviceIo,
        DeviceId conveyor,
        Dictionary<string, Guid> activeRequests,
        Dictionary<string, Guid> pickStationCycles,
        Dictionary<string, int> retryAttempts,
        Dictionary<string, int> requestRounds,
        Dictionary<string, ConveyorCheckpoint> restoredCheckpoints,
        Dictionary<string, int> handshakeRecoveryAttempts,
        Dictionary<string, DateTimeOffset> handshakeRecoveryDue,
        CancellationToken cancellationToken)
    {
        if (InspectionRepository is not { } repository)
        {
            return;
        }
        foreach (var station in new[] { "3028", "3032" })
        {
            try
            {
                var isAreaB = station == "3032";
                var area = isAreaB ? "Lower" : "Upper";
                var dataReady = isAreaB ? ConveyorProfile.Station3032.DataReady : ConveyorProfile.Station3028.DataReady;
                var dataAck = isAreaB ? ConveyorProfile.Station3032.DataAck : ConveyorProfile.Station3028.DataAck;
                var pickRequest = isAreaB ? ConveyorProfile.Station3032.PickRequest : ConveyorProfile.Station3028.PickRequest;
                var pickDone = isAreaB ? ConveyorProfile.Station3032.PickDone : ConveyorProfile.Station3028.PickDone;
                var checkpointCycleId = FindRestoredCycleId(
                    restoredCheckpoints, dataReady.Key.Key, pickRequest.Key.Key);
                var cycleId = pickStationCycles.TryGetValue(station, out var trackedCycle)
                    ? trackedCycle
                    : checkpointCycleId;
                var awaitingRecollectedCycle = _recollectedArrivalCycles.TryGetValue(station, out var pendingRecollection);
                if (pendingRecollection is not null)
                {
                    cycleId = pendingRecollection.NewCycleId;
                    pickStationCycles[station] = pendingRecollection.NewCycleId;
                    retryAttempts.Remove(station);
                    requestRounds[station] = 0;
                }
                var cycle = cycleId is Guid resolvedCycleId
                    ? await repository.FindArrivalCycleAsync(
                        pickRequest.Key.Key, resolvedCycleId, cancellationToken).ConfigureAwait(false)
                    : null;
                if (cycle is not null && pendingRecollection is not null)
                {
                    // 新周期已落库：此时才消费重采待确认关联，避免信号尚未入库的空窗内丢失 Supersedes 关系。
                    _recollectedArrivalCycles.TryRemove(station, out _);
                }

                // 数据确认与握手复位补写：旧计划在重启时被隔离后，PLC 保持电平不会产生新边沿，
                // 必须按已保存的到位周期与现场电平重新生成确认/复位指令。
                await ReconcilePickStationHandshakeAsync(
                    deviceIo, conveyor, area, station, cycle, cycleId ?? checkpointCycleId,
                    dataReady, dataAck, pickRequest, pickDone,
                    handshakeRecoveryAttempts, handshakeRecoveryDue, cancellationToken).ConfigureAwait(false);

                if (cycle is null)
                {
                    // 人工重采的 PickArrivalData 信号可能仍在命令队列中未落库：
                    // 此空窗内不得按普通待读周期再触发一次采集，避免生成无旧周期替换关系的重复信号。
                    if (awaitingRecollectedCycle)
                    {
                        if (pendingRecollection is not null &&
                            activeRequests.ContainsKey(dataReady.Key.Key) &&
                            await ReadConveyorHighAsync(deviceIo, conveyor, dataReady, cancellationToken).ConfigureAwait(false))
                        {
                            await HandleArrivalDataReadyAsync(deviceIo, conveyor, dataReady.Key.Key,
                                area, station, null, pendingRecollection.NewCycleId,
                                pendingRecollection.SupersededCycleId, cancellationToken).ConfigureAwait(false);
                        }
                        continue;
                    }
                    // 本轮数据尚未保存（读取曾被拒/失鲜）：PLC 保持 DataReady 高电平时按已恢复的周期继续读取并提交。
                    if (cycleId is Guid pendingCycleId &&
                        activeRequests.ContainsKey(dataReady.Key.Key) &&
                        await ReadConveyorHighAsync(deviceIo, conveyor, dataReady, cancellationToken).ConfigureAwait(false))
                    {
                        await HandleArrivalDataReadyAsync(deviceIo, conveyor, dataReady.Key.Key,
                            area, station, null, pendingCycleId, null, cancellationToken).ConfigureAwait(false);
                    }
                    continue;
                }
                if (cycle.Status is Domec.DPS.Domain.Production.ArrivalCycleStatus.Closed
                    or Domec.DPS.Domain.Production.ArrivalCycleStatus.Blocked
                    or Domec.DPS.Domain.Production.ArrivalCycleStatus.PickDispatched
                    or Domec.DPS.Domain.Production.ArrivalCycleStatus.PickDone
                    or Domec.DPS.Domain.Production.ArrivalCycleStatus.PickChannelReleased)
                {
                    continue;
                }

                if (cycle.HasData != true)
                {
                    if (activeRequests.ContainsKey(dataReady.Key.Key) &&
                        await ReadConveyorHighAsync(deviceIo, conveyor, dataReady, cancellationToken).ConfigureAwait(false))
                    {
                        await HandleArrivalDataReadyAsync(deviceIo, conveyor, dataReady.Key.Key,
                            area, station, null, cycle.CycleId, null, cancellationToken).ConfigureAwait(false);
                    }
                    continue;
                }

                if (!activeRequests.ContainsKey(pickRequest.Key.Key) ||
                    await repository.IsRobotOccupiedAsync(
                        isAreaB ? "Robot2" : "Robot1",
                        isAreaB ? Domec.DPS.Domain.Production.PalletRoute.Lower : Domec.DPS.Domain.Production.PalletRoute.Upper,
                        cancellationToken).ConfigureAwait(false) ||
                    !await ReadConveyorHighAsync(deviceIo, conveyor, pickRequest, cancellationToken).ConfigureAwait(false))
                {
                    continue;
                }

                var barcodePoint = isAreaB ? ConveyorProfile.Station3032.Barcode : ConveyorProfile.Station3028.Barcode;
                var barcode = await ReadPickStationBarcodeAsync(deviceIo, conveyor, barcodePoint, null, cancellationToken).ConfigureAwait(false);
                if (barcode is null)
                {
                    continue;
                }
                var attempt = retryAttempts.GetValueOrDefault(station) + 1;
                retryAttempts[station] = attempt;
                await SubmitSignalAsync(new InspectionSignalIntent(
                    InspectionSignalKinds.PickRequest,
                    Barcode: barcode,
                    Area: area,
                    ObservedAt: DateTimeOffset.UtcNow,
                    ConveyorPoint: pickRequest.Key.Key,
                    CycleId: cycle.CycleId,
                    RetryAttempt: attempt), cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                RuntimeLog.InspectionOrchestrationRetry(logger, $"station{station}-reconcile", ex);
            }
        }
    }

    /// <summary>
    /// 读取本轮到为周期的检查点周期标识：高电平点位可直接携带；低电平点位同样保留周期，
    /// 用于在重启后为残留的 DataAck/PickDone 补写复位指令。
    /// </summary>
    private static Guid? FindRestoredCycleId(
        Dictionary<string, ConveyorCheckpoint> restoredCheckpoints, params string[] points)
    {
        foreach (var point in points)
        {
            if (restoredCheckpoints.TryGetValue(point, out var checkpoint) && checkpoint.CycleId is { } cycleId)
            {
                return cycleId;
            }
        }
        return null;
    }

    /// <summary>
    /// 重启/重连后的抓取位握手对账：
    /// 1. 数据已保存但 DataAck 未落设备 → 重新生成确认写入（不重新提交数据事实）；
    /// 2. 请求电平已撤销但 DataAck/PickDone 仍残留 → 重新生成复位写入。
    /// 每个点位有固定重试预算，避免持续写失败刷出大量命令；历史旧指令不直接重放。
    /// </summary>
    private async ValueTask ReconcilePickStationHandshakeAsync(
        IDeviceIo deviceIo,
        DeviceId conveyor,
        string area,
        string station,
        ConveyorArrivalCycle? cycle,
        Guid? fallbackCycleId,
        DevicePoint<bool> dataReady,
        DevicePoint<bool> dataAck,
        DevicePoint<bool> pickRequest,
        DevicePoint<bool> pickDone,
        Dictionary<string, int> attempts,
        Dictionary<string, DateTimeOffset> due,
        CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        var configuredRetryInterval = options.Value.HandshakeRetryInterval;
        var retryInterval = configuredRetryInterval > TimeSpan.Zero ? configuredRetryInterval : TimeSpan.FromSeconds(5);
        const int maxAttempts = 3;
        // 补偿预算按「工位 + 到位周期 + 握手类型」隔离：同一个工位连续跑多箱时，
        // 上一箱的失败不得吃掉下一箱的预算，否则工位跑一段时间后会永久失去补偿能力。
        var cycleKey = (cycle?.CycleId ?? fallbackCycleId)?.ToString("N") ?? "no-cycle";
        var ackKey = $"{station}.{cycleKey}.ack";
        var resetDataKey = $"{station}.{cycleKey}.reset-data";
        var resetPickKey = $"{station}.{cycleKey}.reset-pick";        // 输入侧（DataReady / PickRequest）必须严格可读：读不到就不动作，让 PLC 保持请求。
        var readyLevel = await ReadConveyorLevelAsync(deviceIo, conveyor, dataReady, cancellationToken).ConfigureAwait(false);
        var requestLevel = await ReadConveyorLevelAsync(deviceIo, conveyor, pickRequest, cancellationToken).ConfigureAwait(false);
        // 输出侧（DataAck / PickDone）在设备台账中被声明为只写。现场 OPC UA 服务器可能对
        // 这类握手标志返回 BadUserAccessDenied，绝不能因此阻断补写：读取失败按「未知」处理，
        // 依据可读的输入侧电平与已保存事实决定是否补写；写入本身是幂等的置位/复位。
        var ackLevel = await TryReadWriteOnlyLevelAsync(deviceIo, conveyor, dataAck, cancellationToken).ConfigureAwait(false);
        var doneLevel = await TryReadWriteOnlyLevelAsync(deviceIo, conveyor, pickDone, cancellationToken).ConfigureAwait(false);
        var pickCompleted = cycle?.Status is Domec.DPS.Domain.Production.ArrivalCycleStatus.PickDone
            or Domec.DPS.Domain.Production.ArrivalCycleStatus.PickChannelReleased;
        // 已结案但物理输出尚未复位的周期也必须补写：结案与复位是两个事实，
        // 若在「已落库 Closed、复位指令尚未派发」之间重启，旧 Pending 会被隔离，
        // 而 PLC 的 PickDone 仍为高。仅在复位从未成功派发时才纳入，已派发过的绝不重放。
        if (!pickCompleted && cycle is not null &&
            cycle.Status is Domec.DPS.Domain.Production.ArrivalCycleStatus.Closed &&
            cycle.PickDoneAt is not null &&
            await ArrivalResetStillPendingAsync(cycle, cancellationToken).ConfigureAwait(false))
        {
            pickCompleted = true;
        }

        // 1. DataAck 补写：数据已保存、DataReady 仍高、确认位未被证明为高。
        if (cycle is { HasData: true } &&
            cycle.Status is not (Domec.DPS.Domain.Production.ArrivalCycleStatus.Closed
                or Domec.DPS.Domain.Production.ArrivalCycleStatus.Blocked
                or Domec.DPS.Domain.Production.ArrivalCycleStatus.PickDone
                or Domec.DPS.Domain.Production.ArrivalCycleStatus.PickChannelReleased) &&
            readyLevel == true && ackLevel != true &&
            await ArrivalDataStillOwnedByCycleAsync(deviceIo, conveyor, area, station, cycle, cancellationToken).ConfigureAwait(false) &&
            TryBeginHandshakeRecovery(ackKey, maxAttempts, retryInterval, due, attempts, now))
        {
            await SubmitSignalAsync(new InspectionSignalIntent(
                InspectionSignalKinds.PickArrivalAck,
                Area: area,
                ObservedAt: now,
                ConveyorPoint: dataReady.Key.Key,
                CycleId: cycle.CycleId,
                RetryAttempt: attempts[ackKey]), cancellationToken).ConfigureAwait(false);
        }
        else if (cycle is { HasData: true } &&
            cycle.Status is not (Domec.DPS.Domain.Production.ArrivalCycleStatus.Closed
                or Domec.DPS.Domain.Production.ArrivalCycleStatus.Blocked
                or Domec.DPS.Domain.Production.ArrivalCycleStatus.PickDone
                or Domec.DPS.Domain.Production.ArrivalCycleStatus.PickChannelReleased) &&
            readyLevel == true && ackLevel != true &&
            // 取料请求待处理时身份判定归取料路径：那里会用最新条码重试，
            // 并在核对不符时以 PickBarcodeMismatch 阻断。此处抢先把周期阻断，
            // 会让「机械手忙后重试取料」这条正常路径彻底停摆。
            requestLevel == false &&
            await ArrivalBarcodeConflictsAsync(deviceIo, conveyor, area, cycle, cancellationToken).ConfigureAwait(false))
        {
            // 仅剩数据确认、且明确箱号冲突：本周期记录的是 A 箱，现场已是 B 箱。
            // 既不能补写确认（会误确认 B 箱数据未保存），也不能静默跳过——那样
            // B 箱没有新的上升沿，操作员也无从得知。这里阻断周期并给出中文处置指引，
            // 复用已有的阻断展示通道，人工核实后由新一轮上升沿重建周期。
            await BlockArrivalForIdentityConflictAsync(cycle, cancellationToken).ConfigureAwait(false);
        }

        var resetCycleId = fallbackCycleId ?? cycle?.CycleId;
        if (resetCycleId is not Guid closingCycleId)
        {
            return;
        }
        // 2. DataAck 复位：DataReady 已撤销但确认位未被证明为低。
        if (readyLevel == false && ackLevel != false &&
            TryBeginHandshakeRecovery(resetDataKey, maxAttempts, retryInterval, due, attempts, now))
        {
            await SubmitSignalAsync(new InspectionSignalIntent(
                InspectionSignalKinds.ConveyorReset,
                Code: "DataReady",
                Area: area,
                ObservedAt: now,
                ConveyorPoint: dataReady.Key.Key,
                CycleId: closingCycleId,
                RetryAttempt: attempts[resetDataKey]), cancellationToken).ConfigureAwait(false);
        }
        // 3. PickDone 复位：仅在“本轮已确证完成取料”且请求已撤销时才补写复位。
        // PickDone 是只写点位，读取被拒时 doneLevel 为 null（电平未知）。若此处仍按
        // “未证明为低”补写，会在取料请求尚未到来时发出 PickRequest 复位指令，
        // 而该指令会尝试结案周期，直接造成正常纸箱无法取料。因此必须先用
        // 已保存的业务状态（PickDone / PickChannelReleased）作为确证前提。
        if (pickCompleted && requestLevel == false && doneLevel != false &&
            TryBeginHandshakeRecovery(resetPickKey, maxAttempts, retryInterval, due, attempts, now))
        {
            await SubmitSignalAsync(new InspectionSignalIntent(
                InspectionSignalKinds.ConveyorReset,
                Code: "PickRequest",
                Area: area,
                ObservedAt: now,
                ConveyorPoint: pickRequest.Key.Key,
                CycleId: closingCycleId,
                RetryAttempt: attempts[resetPickKey]), cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// 现场条码是否与本周期记录「明确不同」。
    /// 只有读到新鲜、质量良好的条码且与记录不一致时才算冲突；
    /// 读不到或质量不佳时返回 false，交由补写路径按幂等置位处理。
    /// </summary>
    private static async ValueTask<bool> ArrivalBarcodeConflictsAsync(
        IDeviceIo deviceIo,
        DeviceId conveyor,
        string area,
        ConveyorArrivalCycle cycle,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(cycle.Barcode))
        {
            return false;
        }
        var isAreaB = string.Equals(area, "Lower", StringComparison.OrdinalIgnoreCase);
        var barcodePoint = isAreaB ? ConveyorProfile.Station3032.Barcode : ConveyorProfile.Station3028.Barcode;
        var live = await ReadPickStationBarcodeAsync(deviceIo, conveyor, barcodePoint, null, cancellationToken)
            .ConfigureAwait(false);
        return live is not null && !string.Equals(live, cycle.Barcode, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 把身份冲突的到位周期置为 Blocked 并记录中文处置依据。
    /// 复用既有阻断展示通道（前端 PickStationBlockDetail），不新增恢复工单实体；
    /// 重复检测时保持幂等，不重复写库。
    /// </summary>
    private async ValueTask BlockArrivalForIdentityConflictAsync(
        ConveyorArrivalCycle cycle,
        CancellationToken cancellationToken)
    {
        if (InspectionRepository is not { } repository ||
            cycle.Status is not (Domec.DPS.Domain.Production.ArrivalCycleStatus.AwaitingData
                or Domec.DPS.Domain.Production.ArrivalCycleStatus.AwaitingPick))
        {
            // 只有尚未越过数据接收阶段的有效周期才允许被身份冲突阻断；
            // 已进入规划/已派发/已持箱/已结案的周期不得被迟到的条码核对改写状态。
            return;
        }
        var expected = cycle.Version;
        cycle.Block(
            "PickArrivalIdentityConflict",
            $"抓取位「{cycle.StationId}」本轮数据属于纸箱「{cycle.Barcode}」，但现场读到的箱号不同。" +
            "已停止数据接收确认，避免把新箱数据误判为已接收。请核对现场实物、输送线数据与纸箱标签，" +
            "确认后使用「重新采集当前到位数据」完成人工核实恢复。",
            DateTimeOffset.UtcNow);
        try
        {
            await repository.UpdateArrivalCycleAsync(cycle, expected, cancellationToken).ConfigureAwait(false);
        }
        catch (DomainRuleException)
        {
            // 并发推进（例如操作员已人工处置）：保持原状，下一轮对账重新判定。
        }
    }

    /// <summary>
    /// 已结案周期的复位是否仍需补写。先按取料完成时刻之后的最近派发记录分类：
    /// 成功/派发中不重放；未派发或明确失败允许在归属复核通过后补偿；结果未知必须严格证明现场仍是原箱。
    /// 条码明确指向另一箱时一律不补写，避免旧复位影响新周期。
    /// </summary>
    private async ValueTask<bool> ArrivalResetStillPendingAsync(
        ConveyorArrivalCycle cycle,
        CancellationToken cancellationToken)
    {
        if (InspectionRepository is not { } repository)
        {
            return false;
        }
        var resetState = await repository
            .GetArrivalHandshakeResetStateAsync(cycle.CycleId, cycle.PickDoneAt, "PickRequest", cancellationToken)
            .ConfigureAwait(false);
        bool requiresStrictOwnership;
        switch (resetState)
        {
            case ArrivalHandshakeResetState.Succeeded:
            case ArrivalHandshakeResetState.InFlight:
                return false;
            case ArrivalHandshakeResetState.NotDispatched:
            case ArrivalHandshakeResetState.Failed:
                requiresStrictOwnership = false;
                break;
            case ArrivalHandshakeResetState.Unknown:
                // 结果未知时不能盲目重放：必须现场读到新鲜可读且与原周期一致的条码，严格证明仍在本箱握手内。
                requiresStrictOwnership = true;
                break;
            default:
                return false;
        }
        var deviceIo = DeviceIo;
        if (deviceIo is null || string.IsNullOrWhiteSpace(cycle.Barcode))
        {
            return !requiresStrictOwnership;
        }
        var isAreaB = cycle.Area == Domec.DPS.Domain.Production.PalletRoute.Lower;
        var conveyor = new DeviceId(options.Value.ConveyorDeviceId);
        var barcodePoint = isAreaB ? ConveyorProfile.Station3032.Barcode : ConveyorProfile.Station3028.Barcode;
        var live = await ReadPickStationBarcodeAsync(deviceIo, conveyor, barcodePoint, null, cancellationToken)
            .ConfigureAwait(false);
        if (live is null)
        {
            // 未派发/明确失败：读不到条码时无法证伪，按仍需补写处理（复位幂等）；
            // 结果未知：无法证明仍属于原箱，不得重放。
            return !requiresStrictOwnership;
        }
        return string.Equals(live, cycle.Barcode, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 解析 DataReady 上升沿应归属的到位周期。
    /// <para>
    /// 若工位已有关联周期，先核对库中状态与现场条码：
    /// 周期已结案、或条码与库中记录不一致（说明实物已换箱）时释放陈旧关联并新建；
    /// 否则复用原周期，保证同一箱重发的数据请求不会生成第二个周期。
    /// </para>
    /// </summary>
    private async ValueTask<Guid> ResolveOrCreateArrivalCycleAsync(
        string station,
        string? liveBarcode,
        Dictionary<string, Guid> pickStationCycles,
        Dictionary<string, int> pickRetryAttempts,
        Dictionary<string, int> handshakeAttempts,
        Dictionary<string, DateTimeOffset> handshakeDue,
        CancellationToken cancellationToken)
    {
        if (!pickStationCycles.TryGetValue(station, out var tracked))
        {
            var created = Guid.NewGuid();
            pickStationCycles[station] = created;
            return created;
        }
        if (InspectionRepository is { } repository)
        {
            var cycle = await repository.FindArrivalCycleAsync($"Station{station}.Arrival", tracked, cancellationToken)
                .ConfigureAwait(false);
            // 只有「读到周期且已结案」或「读到周期且箱号明确不同」才算陈旧关联。
            // 查不到周期说明本轮数据尚未写入（或测试/历史协议未带周期），此时必须复用原周期，
            // 否则会把同一箱的整箱数据拆到两个周期，取料时查不到数据而卡住。
            var stale = cycle is not null &&
                (cycle.Status is Domec.DPS.Domain.Production.ArrivalCycleStatus.Closed
                    or Domec.DPS.Domain.Production.ArrivalCycleStatus.Blocked
                 || (!string.IsNullOrWhiteSpace(cycle.Barcode) && !string.IsNullOrWhiteSpace(liveBarcode) &&
                     !string.Equals(cycle.Barcode, liveBarcode, StringComparison.OrdinalIgnoreCase)));
            if (!stale)
            {
                return tracked;
            }
        }
        else
        {
            return tracked;
        }
        // 陈旧关联：释放后按新箱建立周期。
        pickStationCycles.Remove(station);
        pickRetryAttempts.Remove(station);
        ReleaseHandshakeBudget(station, handshakeAttempts, handshakeDue);
        var fresh = Guid.NewGuid();
        pickStationCycles[station] = fresh;
        return fresh;
    }

    /// <summary>
    /// 取料请求撤销后决定是否释放工位的运行时周期关联。
    /// <para>
    /// 只有数据库中本轮周期确实已结案（Closed / Blocked）才释放。仍处于等待取料、
    /// 已派发或已完成的周期必须保留关联：PLC 可能只是撤销了本次电平（机械手忙被拒），
    /// 随后会在同一周期内重发请求；此时若丢弃关联，下次请求会生成新周期，
    /// 取料处理器查不到已保存的整箱数据，纸箱会退化为「等待数据」而永久卡住。
    /// </para>
    /// </summary>
    private async ValueTask ReleasePickStationCycleIfClosedAsync(
        string station,
        Guid? cycleId,
        Dictionary<string, Guid> pickStationCycles,
        Dictionary<string, int> pickRetryAttempts,
        Dictionary<string, int> handshakeAttempts,
        Dictionary<string, DateTimeOffset> handshakeDue,
        CancellationToken cancellationToken)
    {
        if (InspectionRepository is not { } repository)
        {
            // 无仓储（最小容器/测试替身）：保持原行为，避免内存关联泄漏。
            pickStationCycles.Remove(station);
            pickRetryAttempts.Remove(station);
            ReleaseHandshakeBudget(station, handshakeAttempts, handshakeDue);
            return;
        }
        var cycle = cycleId is Guid resolved
            ? await repository.FindArrivalCycleAsync($"Station{station}.Arrival", resolved, cancellationToken)
                .ConfigureAwait(false)
            : null;
        if (cycle is null)
        {
            // 查不到周期不能当作已结案：可能是本轮的写入尚未可见，或周期号来自历史协议。
            // 误删关联会让随后同一周期的请求换号，风险远大于多保留一个未使用的 GUID。
            return;
        }
        if (cycle.Status is not (Domec.DPS.Domain.Production.ArrivalCycleStatus.Closed
                or Domec.DPS.Domain.Production.ArrivalCycleStatus.Blocked))
        {
            // 周期仍未结案：保留关联与预算，等待同一周期的后续请求。
            return;
        }
        pickStationCycles.Remove(station);
        pickRetryAttempts.Remove(station);
        ReleaseHandshakeBudget(station, handshakeAttempts, handshakeDue);
    }

    /// <summary>
    /// 释放某工位全部握手补偿预算（键形如 <c>{station}.{cycle}.{handshake}</c>）。
    /// 周期结案后必须调用，否则同一工位连续生产会共用一份预算并很快耗尽。
    /// </summary>
    private static void ReleaseHandshakeBudget(
        string station,
        Dictionary<string, int> attempts,
        Dictionary<string, DateTimeOffset> due)
    {
        var prefix = $"{station}.";
        foreach (var key in attempts.Keys.Where(key => key.StartsWith(prefix, StringComparison.Ordinal)).ToArray())
        {
            attempts.Remove(key);
        }
        foreach (var key in due.Keys.Where(key => key.StartsWith(prefix, StringComparison.Ordinal)).ToArray())
        {
            due.Remove(key);
        }
    }

    private static bool TryBeginHandshakeRecovery(
        string key,
        int maxAttempts,
        TimeSpan retryInterval,
        Dictionary<string, DateTimeOffset> due,
        Dictionary<string, int> attempts,
        DateTimeOffset now)
    {
        var used = attempts.GetValueOrDefault(key);
        if (used >= maxAttempts)
        {
            return false;
        }
        if (due.TryGetValue(key, out var nextDue) && now < nextDue)
        {
            return false;
        }
        attempts[key] = used + 1;
        due[key] = now + retryInterval;
        return true;
    }

    /// <summary>
    /// 补写数据接收确认前核对「当前到位箱」是否仍是本周期记录的那一箱。
    /// 补写按已保存的历史周期执行，而断线/重启期间现场可能已经换箱：
    /// 此时写入 DataAck 会让 PLC 误认为新箱数据已被接收，而新箱数据尚未保存。
    /// 条码读取失败或与周期记录不一致时一律不补写。
    /// </summary>
    private static async ValueTask<bool> ArrivalDataStillOwnedByCycleAsync(
        IDeviceIo deviceIo,
        DeviceId conveyor,
        string area,
        string station,
        ConveyorArrivalCycle cycle,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(cycle.Barcode))
        {
            return false;
        }
        var isAreaB = string.Equals(station, "3032", StringComparison.Ordinal);
        var barcodePoint = isAreaB ? ConveyorProfile.Station3032.Barcode : ConveyorProfile.Station3028.Barcode;
        var live = await ReadPickStationBarcodeAsync(deviceIo, conveyor, barcodePoint, null, cancellationToken)
            .ConfigureAwait(false);
        return live is not null && string.Equals(live, cycle.Barcode, StringComparison.OrdinalIgnoreCase);
    }

    private static async ValueTask<bool?> ReadConveyorLevelAsync(
        IDeviceIo deviceIo, DeviceId conveyor, DevicePoint<bool> point, CancellationToken cancellationToken)
    {
        var read = await deviceIo.ReadAsync(conveyor, point, FreshReadOptions, cancellationToken).ConfigureAwait(false);
        return read is { Quality: DeviceQuality.Good, Freshness: DeviceFreshness.Fresh } ? read.Value : null;
    }

    /// <summary>
    /// 读取设备台账声明为只写的握手标志（DataAck / PickDone）。
    /// 现场 OPC UA 服务器可能拒绝对这类标志的读取（BadUserAccessDenied），此时不得抛错中断
    /// 整个抓取位对账：返回 null 表示「电平未知」，调用方按保守方向补写幂等的置位/复位。
    /// </summary>
    private static async ValueTask<bool?> TryReadWriteOnlyLevelAsync(
        IDeviceIo deviceIo, DeviceId conveyor, DevicePoint<bool> point, CancellationToken cancellationToken)
    {
        try
        {
            return await ReadConveyorLevelAsync(deviceIo, conveyor, point, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (DeviceIoException)
        {
            return null;
        }
    }

    private static async ValueTask<bool> ReadConveyorHighAsync(
        IDeviceIo deviceIo, DeviceId conveyor, DevicePoint<bool> point, CancellationToken cancellationToken) =>
        await deviceIo.ReadAsync(conveyor, point, FreshReadOptions, cancellationToken).ConfigureAwait(false)
            is { Quality: DeviceQuality.Good, Freshness: DeviceFreshness.Fresh, Value: true };

    private static async ValueTask<string?> ReadPickStationBarcodeAsync(
        IDeviceIo deviceIo, DeviceId conveyor, DevicePoint<string> point, string? trace, CancellationToken cancellationToken)
    {
        var read = await deviceIo.ReadAsync(conveyor, point,
            FreshReadOptions with { InteractionTraceId = trace }, cancellationToken).ConfigureAwait(false);
        return read is { Quality: DeviceQuality.Good, Freshness: DeviceFreshness.Fresh, Value: string value }
            && !string.IsNullOrWhiteSpace(value) ? value.Trim() : null;
    }

    /// <summary>
    /// 让握手边沿和重试 tick 串行进入同一个循环，共享工位周期而无需并发修改。
    /// 调度公平性：已就绪的订阅事件优先于周期重试；积压的 tick 合并为一次重试，
    /// 避免慢设备读取导致定时器持续抢占边沿处理，影响 3011/3012/3022 等其他工位。
    /// </summary>
    internal static async IAsyncEnumerable<DeviceChange?> ObserveWithPickRetryTicksAsync(
        IAsyncEnumerable<DeviceChange> source,
        TimeSpan? retryInterval = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        using var timer = new PeriodicTimer(retryInterval ?? TimeSpan.FromSeconds(1));
        var servedEvent = false;
        await using var changes = source.GetAsyncEnumerator(stop.Token);
        Task<bool>? nextChange = null;
        var tick = timer.WaitForNextTickAsync(stop.Token).AsTask();
        try
        {
            while (!stop.IsCancellationRequested)
            {
                nextChange ??= changes.MoveNextAsync().AsTask();
                // 1. 已就绪的订阅事件优先处理：周期重试不得饿死输送线边沿。
                if (nextChange.IsCompleted && (!servedEvent || !tick.IsCompleted))
                {
                    if (!await nextChange.ConfigureAwait(false))
                    {
                        yield break;
                    }
                    nextChange = null;
                    servedEvent = tick.IsCompleted;
                    yield return changes.Current;
                    continue;
                }

                // 2. 事件未就绪、tick 未到期：等待任一完成，再按优先级重新判定。
                if (!tick.IsCompleted)
                {
                    await Task.WhenAny(nextChange, tick).ConfigureAwait(false);
                    continue;
                }

                // 3. tick 已到期：合并所有积压 tick，每次只执行一次重试，避免连续补跑。
                do
                {
                    if (!await tick.ConfigureAwait(false))
                    {
                        yield break;
                    }
                    tick = timer.WaitForNextTickAsync(stop.Token).AsTask();
                } while (tick.IsCompleted);
                servedEvent = false;
                yield return null;
            }
        }
        finally
        {
            await stop.CancelAsync().ConfigureAwait(false);
            if (nextChange is not null && !nextChange.IsCompleted)
            {
                try { await nextChange.ConfigureAwait(false); }
                catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
            }
        }
    }

    private sealed record CameraTriggerPayload(Guid? QrCycleId);

    private sealed record RoutingTriggerPayload(Guid? RoutingCycleId, string? Barcode);

    private sealed record RobotTaskPayload(Guid? TaskId);

    private sealed record ScaleReadPayload(string? Barcode, Guid? CycleId);

    private sealed record PickRecollectPayload(
        string? Barcode,
        string? Area,
        Guid? NewCycleId,
        Guid? SupersedesCycleId,
        string? StationPoint);

    private sealed record PickArrivalRecollectReading(
        string Barcode,
        decimal GrossWeightKg,
        decimal NetWeightKg,
        decimal BoxLengthMm,
        decimal BoxWidthMm,
        decimal BoxHeightMm,
        short? ArrivalQualityFlag);

    private string RegisterArrival(DeviceChange change, string station, Guid cycleId)
    {
        var traceId = Traces.CreateTraceId(station, cycleId);
        InteractionLogger?.Log(change.DeviceId.Value, DeviceInteractionType.ArrivalRequest,
            InteractionDirection.Inbound, InteractionStatus.Success, stationId: station,
            correlationId: traceId, rawData: JsonSerializer.Serialize(new
            {
                pointKey = change.Point.Key,
                value = change.Value,
                quality = change.Quality.ToString(),
                freshness = change.Freshness.ToString(),
                sourceTimestampUtc = change.SourceTimestamp,
                receivedAtUtc = change.ReceivedAt,
            }, JsonOptions));
        return traceId;
    }

    private async Task ObserveConveyorAsync(IDeviceIo deviceIo, CancellationToken stoppingToken)
    {
        var conveyor = new DeviceId(options.Value.ConveyorDeviceId);
        var keys = new[]
        {
            ConveyorProfile.Station3011.ScanRequest.Key,
            ConveyorProfile.Station3012.ScaleRequest.Key,
            ConveyorProfile.Station3022.ScanRequest.Key,
            // 抓取位：DataReady 负责数据接收，PickRequest 负责取料触发；两者按同一到位周期汇合。
            ConveyorProfile.Station3028.DataReady.Key,
            ConveyorProfile.Station3028.PickRequest.Key,
            ConveyorProfile.Station3032.DataReady.Key,
            ConveyorProfile.Station3032.PickRequest.Key,
        };

        var activeRequests = new Dictionary<string, Guid>(StringComparer.Ordinal);
        // 工位级到位周期：同一抓取位的 DataReady 与 PickRequest 必须共用同一个周期标识，
        // 分别按各自信号点位建周期会让两路信号永远无法汇合。
        var pickStationCycles = new Dictionary<string, Guid>(StringComparer.Ordinal);
        // 同一周期的取料重试计数：PLC 保持高电平期间不会再有边沿通知，
        // 机械手忙碌或数据后到必须能发出可区分的重试信号。
        var pickRetryAttempts = new Dictionary<string, int>(StringComparer.Ordinal);
        // 同一到位周期内 PLC 取料请求的握手轮次：请求撤销后重新升高属于新轮次，
        // 必须生成可区分的命令身份，否则会被幂等去重丢弃。
        var pickRequestRounds = new Dictionary<string, int>(StringComparer.Ordinal);
        var checkpoints = provider.GetService<IConveyorCheckpointReader>();
        // 重启/重连后保留全部检查点（含低电平）：低电平检查点携带本轮到为周期，
        // 用于补写被旧服务器周期隔离的 DataAck/PickDone 复位指令。
        var restoredCheckpoints = new Dictionary<string, ConveyorCheckpoint>(StringComparer.Ordinal);
        // 握手补写重试预算：每个点位最多重试固定次数，避免持续写失败时刷出大量命令。
        var handshakeRecoveryAttempts = new Dictionary<string, int>(StringComparer.Ordinal);
        var handshakeRecoveryDue = new Dictionary<string, DateTimeOffset>(StringComparer.Ordinal);

        var traces = new Dictionary<string, (string Station, string TraceId)>(StringComparer.Ordinal);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (checkpoints is not null)
                {
                    var restored = await checkpoints.ReadAsync(stoppingToken).ConfigureAwait(false);
                    foreach (var previous in traces.Values)
                    {
                        Traces.Close(previous.Station, previous.TraceId);
                    }
                    traces.Clear();
                    activeRequests.Clear();
                    pickStationCycles.Clear();
                    pickRetryAttempts.Clear();
                    pickRequestRounds.Clear();
                    restoredCheckpoints.Clear();
                    handshakeRecoveryAttempts.Clear();
                    handshakeRecoveryDue.Clear();
                    foreach (var checkpoint in restored)
                    {
                        if (!keys.Any(key => key.Key == checkpoint.Point))
                        {
                            continue;
                        }
                        restoredCheckpoints[checkpoint.Point] = checkpoint;
                        if (!checkpoint.High)
                        {
                            continue;
                        }
                        var cycleId = checkpoint.CycleId ?? Guid.NewGuid();
                        var station = checkpoint.Point["Station".Length..checkpoint.Point.IndexOf('.')];
                        activeRequests[checkpoint.Point] = cycleId;
                        traces[checkpoint.Point] = (station, Traces.CreateTraceId(station, cycleId));
                        // 恢复后同一工位的两路高电平必须收敛到同一个到位周期。
                        if (station is "3028" or "3032")
                        {
                            pickStationCycles[station] = cycleId;
                        }
                    }

                    // 两路信号之间重启时可能全部为低电平，但库中仍有等待取料的本轮周期。
                    // 只恢复高电平检查点会丢掉该周期，稍后的 PickRequest 将生成新 GUID 无法对上本箱数据。
                    await RestoreOpenPickStationCyclesAsync(pickStationCycles, stoppingToken).ConfigureAwait(false);
                }

                var changes = deviceIo.ObserveAsync(conveyor, keys, stoppingToken);
                if (checkpoints is not null)
                {
                    changes = ConveyorHandshake.ConfirmResetsAsync(changes, activeRequests, checkpoints, stoppingToken);
                }
                await foreach (var observation in ObserveWithPickRetryTicksAsync(
                    changes,
                    retryInterval: options.Value.PickRetryTickInterval > TimeSpan.Zero
                        ? options.Value.PickRetryTickInterval
                        : TimeSpan.FromSeconds(1),
                    cancellationToken: stoppingToken).ConfigureAwait(false))
                {
                    if (observation is not { } change)
                    {
                        await ReconcilePendingPickRequestsAsync(deviceIo, conveyor,
                            activeRequests, pickStationCycles, pickRetryAttempts, pickRequestRounds,
                            restoredCheckpoints, handshakeRecoveryAttempts, handshakeRecoveryDue,
                            stoppingToken).ConfigureAwait(false);
                        continue;
                    }
                    if (change.Value is not bool isTriggered || change.Quality != DeviceQuality.Good ||
                        change.Freshness != DeviceFreshness.Fresh)
                    {
                        continue;
                    }

                    // 订阅循环串行消费，重订阅沿用各工位最后一次可信电平。
                    var point = change.Point.Key;
                    if (!keys.Contains(change.Point)) continue;
                    var wasHigh = activeRequests.TryGetValue(point, out var currentCycleId);
                    if (isTriggered == wasHigh)
                    {
                        continue;
                    }
                    if (isTriggered)
                    {
                        currentCycleId = Guid.NewGuid();
                        activeRequests[point] = currentCycleId;
                    }

                    if (isTriggered)
                    {
                        var station = point["Station".Length..point.IndexOf('.')];
                        traces[point] = (station, RegisterArrival(change, station, currentCycleId));
                    }

                    var trace = traces.GetValueOrDefault(point).TraceId;
                    switch (change.Point.Key)
                    {
                        case "Station3011.ScanRequest":
                            if (isTriggered)
                            {
                                // 检测到 3011 请求上升沿后立即清空：应答标志、条码缓冲区（按台账动态长度写空格刷清 S7 STRING 残留）以及毛重/净重
                                try
                                {
                                    var preCtx = new DeviceIoContext(Guid.NewGuid(), trace, "orchestration:station3011-pre-clear");
                                    await deviceIo.WriteAsync(conveyor, ConveyorProfile.Station3011.ScanDone, false, preCtx, stoppingToken).ConfigureAwait(false);
                                    await deviceIo.WriteAsync(conveyor, ConveyorProfile.Station3011.ScanFailed, false, preCtx, stoppingToken).ConfigureAwait(false);

                                    await ClearPlcStringBufferAsync(deviceIo, conveyor, ConveyorProfile.Station3011.Barcode, 40, preCtx, stoppingToken).ConfigureAwait(false);
                                    await deviceIo.WriteAsync(conveyor, ConveyorProfile.Station3012.GrossWeight, 0.0f, preCtx, stoppingToken).ConfigureAwait(false);
                                    await deviceIo.WriteAsync(conveyor, ConveyorProfile.Station3012.NetWeight, 0.0f, preCtx, stoppingToken).ConfigureAwait(false);
                                }
                                catch (Exception ex) when (ex is not OperationCanceledException)
                                {
                                    InteractionLogger?.Log("CONVEYOR-01", DeviceInteractionType.HandshakeClear, InteractionDirection.Outbound, InteractionStatus.Failed, stationId: "3011", correlationId: trace, detail: $"3011 到位预清零失败: {ex.Message}");
                                    RuntimeLog.InspectionOrchestrationRetry(logger, "station3011-pre-clear", ex);
                                }

                                await SubmitSignalAsync(
                                    new InspectionSignalIntent(InspectionSignalKinds.QrRequest, ConveyorPoint: point, CycleId: currentCycleId),
                                    stoppingToken).ConfigureAwait(false);
                            }
                            else
                            {
                                // 下降沿：PLC 确认并复位请求，上位机执行四步握手自愈，复位 ScanDone 与 ScanFailed 为 false
                                var traceId = trace;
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
                            if (isTriggered)
                            {
                                // 检测到 3012 请求上升沿后立即清空称重完成标志与品质标志（不触碰 3011 写入的毛重/净重）
                                try
                                {
                                    var preCtx = new DeviceIoContext(Guid.NewGuid(), trace, "orchestration:station3012-pre-clear");
                                    await deviceIo.WriteAsync(conveyor, ConveyorProfile.Station3012.ScaleDone, false, preCtx, stoppingToken).ConfigureAwait(false);
                                    await deviceIo.WriteAsync(conveyor, ConveyorProfile.Station3012.QualityFlag, (short)0, preCtx, stoppingToken).ConfigureAwait(false);
                                }
                                catch (Exception ex) when (ex is not OperationCanceledException)
                                {
                                    InteractionLogger?.Log("CONVEYOR-01", DeviceInteractionType.HandshakeClear, InteractionDirection.Outbound, InteractionStatus.Failed, stationId: "3012", correlationId: trace, detail: $"3012 到位预清零失败: {ex.Message}");
                                    RuntimeLog.InspectionOrchestrationRetry(logger, "station3012-pre-clear", ex);
                                }

                                // 读取 PLC_TO.3012条码 并随 ScaleRequest 提交，实现 3012 精准按条码匹配（不再 FIFO 盲捞）
                                string? scaleBarcode = null;
                                try
                                {
                                    var bcRead = await deviceIo.ReadAsync(conveyor, ConveyorProfile.Station3012.Barcode, FreshReadOptions with { InteractionTraceId = trace }, stoppingToken).ConfigureAwait(false);
                                    if (bcRead is { Quality: DeviceQuality.Good, Freshness: DeviceFreshness.Fresh, Value: string rawBc }
                                        && !string.IsNullOrWhiteSpace(rawBc))
                                    {
                                        scaleBarcode = rawBc.Trim();
                                        if (trace is not null) Traces.BindAlias(trace, scaleBarcode);
                                    }
                                    else
                                    {
                                        InteractionLogger?.Log("CONVEYOR-01", DeviceInteractionType.ArrivalRequest, InteractionDirection.Inbound, InteractionStatus.Warning, stationId: "3012", correlationId: trace, detail: $"3012 到位读取条码为空 (Quality={bcRead.Quality})");
                                    }
                                }
                                catch (Exception ex) when (ex is not OperationCanceledException)
                                {
                                    InteractionLogger?.Log("CONVEYOR-01", DeviceInteractionType.ArrivalRequest, InteractionDirection.Inbound, InteractionStatus.Failed, stationId: "3012", correlationId: trace, detail: $"3012 到位读取条码异常: {ex.Message}");
                                    RuntimeLog.InspectionOrchestrationRetry(logger, "station3012-read-barcode", ex);
                                }

                                await SubmitSignalAsync(
                                    new InspectionSignalIntent(InspectionSignalKinds.ScaleRequest, Barcode: scaleBarcode, ConveyorPoint: point, CycleId: currentCycleId),
                                    stoppingToken).ConfigureAwait(false);
                            }
                            else
                            {
                                // 下降沿：PLC 撤销请求，先复位完成信号，再清理品质标志和重量数据。
                                var traceId = trace;
                                try
                                {
                                    var resetCtx = new DeviceIoContext(Guid.NewGuid(), traceId ?? "system:inspection", "orchestration:station3012-clear");
                                    var done = await deviceIo.WriteAsync(conveyor, ConveyorProfile.Station3012.ScaleDone, false, resetCtx, stoppingToken).ConfigureAwait(false);
                                    var quality = await deviceIo.WriteAsync(conveyor, ConveyorProfile.Station3012.QualityFlag, (short)0, resetCtx, stoppingToken).ConfigureAwait(false);
                                    var gross = await deviceIo.WriteAsync(conveyor, ConveyorProfile.Station3012.GrossWeight, 0.0f, resetCtx, stoppingToken).ConfigureAwait(false);
                                    var net = await deviceIo.WriteAsync(conveyor, ConveyorProfile.Station3012.NetWeight, 0.0f, resetCtx, stoppingToken).ConfigureAwait(false);
                                    var cleared = done.TransportStatus == DeviceTransportStatus.ProtocolSucceeded
                                        && quality.TransportStatus == DeviceTransportStatus.ProtocolSucceeded
                                        && gross.TransportStatus == DeviceTransportStatus.ProtocolSucceeded
                                        && net.TransportStatus == DeviceTransportStatus.ProtocolSucceeded;
                                    InteractionLogger?.Log("CONVEYOR-01", DeviceInteractionType.HandshakeClear, InteractionDirection.Outbound,
                                        cleared ? InteractionStatus.Success : InteractionStatus.Failed, stationId: "3012", correlationId: traceId,
                                        detail: cleared
                                            ? "3012 称重完成、不良品标识、毛重和净重已复位"
                                            : "3012 称重复位未全部成功，请检查各点位写入记录");
                                }
                                catch (Exception ex) when (ex is not OperationCanceledException)
                                {
                                    InteractionLogger?.Log("CONVEYOR-01", DeviceInteractionType.HandshakeClear, InteractionDirection.Outbound, InteractionStatus.Failed, stationId: "3012", correlationId: traceId, detail: $"3012 称重复位失败: {ex.Message}");
                                    RuntimeLog.InspectionOrchestrationRetry(logger, "station3012-clear", ex);
                                }
                            }
                            break;

                        case "Station3022.ScanRequest":
                            if (isTriggered)
                            {


                                // 到位只清完成位，3022 条码由本轮复扫结果写回。
                                try
                                {
                                    var preCtx = new DeviceIoContext(Guid.NewGuid(), trace, "orchestration:station3022-pre-clear");
                                    await deviceIo.WriteAsync(conveyor, ConveyorProfile.Station3022.ScanDone, false, preCtx, stoppingToken).ConfigureAwait(false);
                                }
                                catch (Exception ex) when (ex is not OperationCanceledException)
                                {
                                    InteractionLogger?.Log("CONVEYOR-01", DeviceInteractionType.HandshakeClear, InteractionDirection.Outbound, InteractionStatus.Failed, stationId: "3022", correlationId: trace, detail: $"3022 到位预清零失败: {ex.Message}");
                                    RuntimeLog.InspectionOrchestrationRetry(logger, "station3022-pre-clear", ex);
                                }

                                await SubmitSignalAsync(
                                    new InspectionSignalIntent(InspectionSignalKinds.RoutingRequest, ConveyorPoint: point, CycleId: currentCycleId),
                                    stoppingToken).ConfigureAwait(false);
                            }
                            else
                            {
                                var traceId = trace;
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

                        case "Station3028.DataReady":
                        case "Station3032.DataReady":
                        {
                            // DataReady 与 PickRequest 共享同一工位级到位周期：
                            // 分别按各自点位建周期会让两路信号永远无法汇合。
                            var station = point["Station".Length..point.IndexOf('.')];
                            var isAreaB = point.StartsWith("Station3032", StringComparison.Ordinal);
                            if (isTriggered)
                            {
                                // 保留的周期可能属于上一箱（上一轮未结案但实物已换）。
                                // 先核对现场条码：一致视为同箱重试复用，不一致则释放陈旧关联。
                                // 人工确认重采刚完成而新周期信号尚未落库时，同样先切到新周期号，
                                // 避免把仍保持高电平的旧 DataReady 边沿继续挂在已关闭周期上。
                                var pendingForData = _recollectedArrivalCycles.TryGetValue(station, out var recollectionForData)
                                    ? recollectionForData
                                    : null;
                                if (pendingForData is not null)
                                {
                                    pickStationCycles[station] = pendingForData.NewCycleId;
                                    pickRetryAttempts.Remove(station);
                                    pickRequestRounds[station] = 0;
                                }
                                var barcodePointForData = isAreaB
                                    ? ConveyorProfile.Station3032.Barcode
                                    : ConveyorProfile.Station3028.Barcode;
                                var liveBarcode = await ReadPickStationBarcodeAsync(
                                    deviceIo, conveyor, barcodePointForData, trace, stoppingToken).ConfigureAwait(false);
                                var arrivalCycle = await ResolveOrCreateArrivalCycleAsync(
                                    station, liveBarcode, pickStationCycles, pickRetryAttempts,
                                    handshakeRecoveryAttempts, handshakeRecoveryDue, stoppingToken)
                                    .ConfigureAwait(false);
                                await HandleArrivalDataReadyAsync(
                                    deviceIo, conveyor, point, isAreaB ? "Lower" : "Upper",
                                    isAreaB ? "3032" : "3028", trace, arrivalCycle,
                                    pendingForData?.SupersededCycleId, stoppingToken).ConfigureAwait(false);
                            }
                            else
                            {
                                // 数据握手单独收尾：只解除 DataAck，不结案本轮周期，
                                // 否则输送线确认接收后立刻撤销 DataReady，取料将查到已关闭的周期。
                                await SubmitSignalAsync(
                                    new InspectionSignalIntent(
                                        InspectionSignalKinds.ConveyorReset,
                                        Code: "DataReady",
                                        ConveyorPoint: point,
                                        CycleId: pickStationCycles.TryGetValue(station, out var openCycle) ? openCycle : null),
                                    stoppingToken).ConfigureAwait(false);
                            }
                            break;
                        }

                        case "Station3028.PickRequest":
                        case "Station3032.PickRequest":
                        {
                            var station = point["Station".Length..point.IndexOf('.')];
                            var isAreaB = point.StartsWith("Station3032", StringComparison.Ordinal);
                            if (isTriggered)
                            {
                                // 人工确认重新采集成功时，观察者已登记新周期号；先同步内存绑定，
                                // 确保同一高电平持续期间的取料请求关联到新周期而不是旧已结案周期。
                                if (_recollectedArrivalCycles.TryGetValue(station, out var recollectionForPick))
                                {
                                    pickStationCycles[station] = recollectionForPick.NewCycleId;
                                    pickRetryAttempts.Remove(station);
                                    pickRequestRounds[station] = 0;
                                }
                                if (!pickStationCycles.TryGetValue(station, out var arrivalCycle))
                                {
                                    arrivalCycle = Guid.NewGuid();
                                    pickStationCycles[station] = arrivalCycle;
                                    pickRequestRounds[station] = 1;
                                }
                                else
                                {
                                    // 同一周期内 PLC 撤销后重新升高：递增握手轮次以区分命令身份。
                                    pickRequestRounds[station] = pickRequestRounds.GetValueOrDefault(station) + 1;
                                }
                                var barcodePoint = isAreaB ? ConveyorProfile.Station3032.Barcode : ConveyorProfile.Station3028.Barcode;
                                var barcode = await ReadPickStationBarcodeAsync(
                                    deviceIo, conveyor, barcodePoint, trace, stoppingToken).ConfigureAwait(false);
                                if (barcode is not null)
                                {
                                    await SubmitSignalAsync(new InspectionSignalIntent(
                                        InspectionSignalKinds.PickRequest,
                                        Barcode: barcode,
                                        Area: isAreaB ? "Lower" : "Upper",
                                        ConveyorPoint: point,
                                        CycleId: arrivalCycle,
                                        RequestRound: pickRequestRounds[station]), stoppingToken).ConfigureAwait(false);
                                }
                            }
                            else
                            {
                                // 取料握手收尾后本轮周期才结案；下一箱必须关联新周期。
                                var closingCycleId = pickStationCycles.TryGetValue(station, out var closingCycle)
                                    ? closingCycle
                                    : (Guid?)null;
                                await SubmitSignalAsync(
                                    new InspectionSignalIntent(
                                        InspectionSignalKinds.ConveyorReset,
                                        Code: "PickRequest",
                                        ConveyorPoint: point,
                                        CycleId: closingCycleId),
                                    stoppingToken).ConfigureAwait(false);
                                // 请求撤销只代表本次电平结束，不代表本轮业务已结案：
                                // 机械手忙被拒后 PLC 撤销请求时，周期仍停在等待取料并持有整箱数据。
                                // 此时丢弃内存关联会让下一次请求生成新周期，纸箱因「查不到已有数据」
                                // 退化为等待数据而永久卡住。必须按库中真实状态决定是否释放。
                                await ReleasePickStationCycleIfClosedAsync(
                                    station, closingCycleId, pickStationCycles, pickRetryAttempts,
                                    handshakeRecoveryAttempts, handshakeRecoveryDue, stoppingToken)
                                    .ConfigureAwait(false);
                                if (!pickStationCycles.ContainsKey(station))
                                {
                                    pickRequestRounds.Remove(station);
                                }
                            }
                            break;
                        }
                    }
                    if (!isTriggered)
                    {
                        if (traces.Remove(point, out var closed))
                        {
                            Traces.Close(closed.Station, closed.TraceId);
                        }

                        // 抓取位两路信号已在上面按各自握手分别收尾，此处不得重复结案整个周期。
                        if (!point.Contains("3028", StringComparison.Ordinal) && !point.Contains("3032", StringComparison.Ordinal))
                        {
                            await SubmitSignalAsync(new InspectionSignalIntent(
                                InspectionSignalKinds.ConveyorReset, ConveyorPoint: point, CycleId: currentCycleId), stoppingToken).ConfigureAwait(false);
                        }
                        activeRequests.Remove(point);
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
    /// 抓取位 DataReady 上升沿：读取本轮箱号、长宽高、毛净重与已定义质量字段，
    /// 保存并关联 S2 分配，随后由 <see cref="InspectionSignalKinds.PickArrivalData"/> 提交并写 DataAck。
    /// 读取失败不写 DataAck，PLC 可重发本轮数据。
    /// </summary>
    private async Task HandleArrivalDataReadyAsync(
        IDeviceIo deviceIo,
        DeviceId conveyor,
        string point,
        string area,
        string stationId,
        string? trace,
        Guid cycleId,
        Guid? supersedesCycleId,
        CancellationToken stoppingToken)
    {
        var isAreaB = string.Equals(area, "Lower", StringComparison.OrdinalIgnoreCase);
        var barcodePoint = isAreaB ? ConveyorProfile.Station3032.Barcode : ConveyorProfile.Station3028.Barcode;
        var grossPoint = isAreaB ? ConveyorProfile.Station3032.GrossWeight : ConveyorProfile.Station3028.GrossWeight;
        var netPoint = isAreaB ? ConveyorProfile.Station3032.NetWeight : ConveyorProfile.Station3028.NetWeight;
        var lengthPoint = isAreaB ? ConveyorProfile.Station3032.BoxLength : ConveyorProfile.Station3028.BoxLength;
        var widthPoint = isAreaB ? ConveyorProfile.Station3032.BoxWidth : ConveyorProfile.Station3028.BoxWidth;
        var heightPoint = isAreaB ? ConveyorProfile.Station3032.BoxHeight : ConveyorProfile.Station3028.BoxHeight;

        string? barcode = null;
        decimal? gross = null;
        decimal? net = null;
        decimal? length = null;
        decimal? width = null;
        decimal? height = null;
        short? qualityFlag = null;

        try
        {
            barcode = await ReadPickStationBarcodeAsync(deviceIo, conveyor, barcodePoint, trace, stoppingToken).ConfigureAwait(false);
            if (barcode is not null && trace is not null)
            {
                Traces.BindAlias(trace, barcode);
            }

            gross = await ReadWeightAsync(deviceIo, conveyor, grossPoint, trace, stoppingToken).ConfigureAwait(false);
            net = await ReadWeightAsync(deviceIo, conveyor, netPoint, trace, stoppingToken).ConfigureAwait(false);
            length = await ReadWeightAsync(deviceIo, conveyor, lengthPoint, trace, stoppingToken).ConfigureAwait(false);
            width = await ReadWeightAsync(deviceIo, conveyor, widthPoint, trace, stoppingToken).ConfigureAwait(false);
            height = await ReadWeightAsync(deviceIo, conveyor, heightPoint, trace, stoppingToken).ConfigureAwait(false);
            if (isAreaB)
            {
                var quality = await deviceIo.ReadAsync(conveyor, ConveyorProfile.Station3032.QualityFlag,
                    FreshReadOptions with { InteractionTraceId = trace }, stoppingToken).ConfigureAwait(false);
                if (quality is { Quality: DeviceQuality.Good, Freshness: DeviceFreshness.Fresh })
                {
                    qualityFlag = quality.Value;
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // 读取失败不确认接收：保留 PLC 侧高电平，允许下一轮重发。
            InteractionLogger?.Log("CONVEYOR-01", DeviceInteractionType.ArrivalRequest, InteractionDirection.Inbound,
                InteractionStatus.Failed, stationId: stationId, correlationId: trace,
                detail: $"{stationId} 数据就绪读取失败，未写 DataAck: {ex.Message}");
            RuntimeLog.InspectionOrchestrationRetry(logger, $"station{stationId}-data-ready-read", ex);
            return;
        }

        if (barcode is null || gross is not > 0 || net is not >= 0 ||
            length is not > 0 || width is not > 0 || height is not > 0 ||
            (isAreaB && qualityFlag is not (1 or 2)))
        {
            // 不确认缺失或失鲜的资料。DataReady 仍为高电平时，由定时重试重新读取本轮数据。
            return;
        }

        await SubmitSignalAsync(
            new InspectionSignalIntent(
                InspectionSignalKinds.PickArrivalData,
                Barcode: barcode,
                Area: area,
                GrossWeightKg: gross,
                NetWeightKg: net,
                WeightKg: null,
                ConveyorPoint: point,
                CycleId: cycleId,
                BoxLengthMm: length,
                BoxWidthMm: width,
                BoxHeightMm: height,
                ArrivalQualityFlag: qualityFlag,
                SupersedesCycleId: supersedesCycleId),
            stoppingToken).ConfigureAwait(false);
    }

    private static async Task<decimal?> ReadWeightAsync(
        IDeviceIo deviceIo,
        DeviceId conveyor,
        DevicePoint<float> point,
        string? trace,
        CancellationToken stoppingToken)
    {
        var read = await deviceIo.ReadAsync(conveyor, point, FreshReadOptions with { InteractionTraceId = trace }, stoppingToken).ConfigureAwait(false);
        return read is { Quality: DeviceQuality.Good, Freshness: DeviceFreshness.Fresh, Value: float value }
            && float.IsFinite(value)
            ? (decimal)value
            : null;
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
