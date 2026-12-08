using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Communication.Abstractions.Io;
using Domec.DPS.Domain.Devices;

namespace Domec.DPS.Runtime.Devices.InteractionLogs;

/// <summary>
/// 统一设备 I/O 管道通用遥测拦截装饰器 (IDeviceIo Decorator)：
/// 1. 业务逻辑 0 侵入：所有经由 IDeviceIo 发起的读、写与操作调用透明拦截并自动度量耗时；
/// 2. 智能分类与动作映射：自动识别机器人 (ROBOT-01/02)、输送线分流 (CONVEYOR-01)、托盘工位与扫码称重点位；
/// 3. 高频探针白名单过滤：自动过滤 1Hz 上位机在线心跳看门狗等高频无意义点位，消除日志库膨胀；
/// 4. 零阻塞异步发射：微秒级推入无锁 System.Threading.Channels 有界管道，异常透明重抛，保障生产实时性。
/// </summary>
public sealed class TelemetryDeviceIoDecorator : IDeviceIo
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = false,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };

    private static readonly JsonSerializerOptions RawJsonOptions = new()
    {
        NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals,
    };

    private readonly IDeviceIo _inner;
    private readonly IDeviceInteractionLogger _logger;
    private readonly TraceRegistry? _traceRegistry;

    public TelemetryDeviceIoDecorator(
        IDeviceIo inner,
        IDeviceInteractionLogger logger,
        TraceRegistry? traceRegistry = null)
    {
        _inner = inner ?? throw new ArgumentNullException(nameof(inner));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _traceRegistry = traceRegistry;
    }

    public DeviceValue<T> Read<T>(
        DeviceId device,
        DevicePoint<T> point,
        DeviceIoOptions? options = null,
        CancellationToken cancellationToken = default) =>
        ReadAsync(device, point, options ?? DeviceIoOptions.Default, cancellationToken)
            .AsTask().GetAwaiter().GetResult();

    public ValueTask<DeviceValue<T>> ReadAsync<T>(
        DeviceId device,
        DevicePoint<T> point,
        CancellationToken cancellationToken = default) =>
        ReadAsync(device, point, DeviceIoOptions.Default, cancellationToken);

    public async ValueTask<DeviceValue<T>> ReadAsync<T>(
        DeviceId device,
        DevicePoint<T> point,
        DeviceIoOptions options,
        CancellationToken cancellationToken = default)
    {
        var pointKey = point.Key.Key;
        if (IsHighFrequencyHeartbeat(pointKey))
        {
            return await _inner.ReadAsync(device, point, options, cancellationToken).ConfigureAwait(false);
        }

        var correlationId = options.InteractionTraceId;
        var activeStation = correlationId is null ? null : _traceRegistry?.GetActiveStationId(correlationId);
        if (activeStation is null)
        {
            return await _inner.ReadAsync(device, point, options, cancellationToken).ConfigureAwait(false);
        }

        var start = Stopwatch.GetTimestamp();
        var interType = InferReadInteractionType(device.Value, pointKey);
        var stationId = ResolveStationId(pointKey) ?? activeStation;

        try
        {
            var result = await _inner.ReadAsync(device, point, options, cancellationToken).ConfigureAwait(false);
            var elapsedMs = (int)Stopwatch.GetElapsedTime(start).TotalMilliseconds;

            _logger.Log(
                deviceId: device.Value,
                interactionType: interType,
                direction: InteractionDirection.Inbound,
                status: InteractionStatus.Success,
                durationMs: elapsedMs,
                stationId: stationId,
                correlationId: correlationId,
                payloadSummary: FormatPayloadSummary(result.Value),
                detail: $"读取点位: {pointKey} [Quality={result.Quality}]",
                barcode: result is { Quality: DeviceQuality.Good, Freshness: DeviceFreshness.Fresh }
                    ? GetBarcodeValue(pointKey, result.Value)
                    : null,
                rawData: FormatRawData(pointKey, result));

            return result;
        }
        catch (Exception ex)
        {
            var elapsedMs = (int)Stopwatch.GetElapsedTime(start).TotalMilliseconds;

            _logger.Log(
                deviceId: device.Value,
                interactionType: interType,
                direction: InteractionDirection.Inbound,
                status: InteractionStatus.Failed,
                durationMs: elapsedMs,
                stationId: stationId,
                correlationId: correlationId,
                payloadSummary: null,
                detail: $"读取点位异常: {pointKey} - {ex.Message}");

            throw;
        }
    }

    public DeviceWriteResult Write<T>(
        DeviceId device,
        DevicePoint<T> point,
        T value,
        DeviceIoContext context,
        DeviceIoOptions? options = null,
        CancellationToken cancellationToken = default) =>
        WriteAsync(device, point, value, context, options ?? DeviceIoOptions.Default, cancellationToken)
            .AsTask().GetAwaiter().GetResult();

    public ValueTask<DeviceWriteResult> WriteAsync<T>(
        DeviceId device,
        DevicePoint<T> point,
        T value,
        DeviceIoContext context,
        CancellationToken cancellationToken = default) =>
        WriteAsync(device, point, value, context, DeviceIoOptions.Default, cancellationToken);

    public async ValueTask<DeviceWriteResult> WriteAsync<T>(
        DeviceId device,
        DevicePoint<T> point,
        T value,
        DeviceIoContext context,
        DeviceIoOptions options,
        CancellationToken cancellationToken = default)
    {
        var pointKey = point.Key.Key;

        // 1. 过滤高频看门狗脉冲，杜绝 1Hz 心跳刷爆遥测日志库
        if (IsHighFrequencyHeartbeat(pointKey))
        {
            return await _inner.WriteAsync(device, point, value, context, options, cancellationToken).ConfigureAwait(false);
        }

        var start = Stopwatch.GetTimestamp();
        var interType = InferWriteInteractionType(device.Value, pointKey);
        var correlationId = ResolveCorrelationId(context.CorrelationId, device.Value, pointKey);

        try
        {
            var result = await _inner.WriteAsync(device, point, value, context, options, cancellationToken).ConfigureAwait(false);
            var elapsedMs = (int)Stopwatch.GetElapsedTime(start).TotalMilliseconds;

            var status = result.TransportStatus switch
            {
                DeviceTransportStatus.ProtocolSucceeded => InteractionStatus.Success,
                DeviceTransportStatus.ProtocolRejected => InteractionStatus.Failed,
                DeviceTransportStatus.TimedOut => InteractionStatus.Failed,
                DeviceTransportStatus.ConnectionLost => InteractionStatus.Failed,
                _ => InteractionStatus.Warning,
            };

            _logger.Log(
                deviceId: device.Value,
                interactionType: interType,
                direction: InteractionDirection.Outbound,
                status: status,
                durationMs: elapsedMs,
                stationId: ResolveStationId(pointKey),
                correlationId: correlationId,
                payloadSummary: FormatPayloadSummary(value),
                detail: $"写入点位: {pointKey} [Status={result.TransportStatus}]",
                barcode: GetBarcodeValue(pointKey, value));

            return result;
        }
        catch (Exception ex)
        {
            var elapsedMs = (int)Stopwatch.GetElapsedTime(start).TotalMilliseconds;

            _logger.Log(
                deviceId: device.Value,
                interactionType: interType,
                direction: InteractionDirection.Outbound,
                status: InteractionStatus.Failed,
                durationMs: elapsedMs,
                stationId: ResolveStationId(pointKey),
                correlationId: correlationId,
                payloadSummary: FormatPayloadSummary(value),
                detail: $"写入点位失败: {pointKey} - {ex.Message}");

            throw;
        }
    }

    public DeviceInvokeResult<TResponse> Invoke<TRequest, TResponse>(
        DeviceId device,
        DeviceOperation<TRequest, TResponse> operation,
        TRequest request,
        DeviceIoContext context,
        DeviceIoOptions? options = null,
        CancellationToken cancellationToken = default) =>
        InvokeAsync(device, operation, request, context, options ?? DeviceIoOptions.Default, cancellationToken)
            .AsTask().GetAwaiter().GetResult();

    public ValueTask<DeviceInvokeResult<TResponse>> InvokeAsync<TRequest, TResponse>(
        DeviceId device,
        DeviceOperation<TRequest, TResponse> operation,
        TRequest request,
        DeviceIoContext context,
        CancellationToken cancellationToken = default) =>
        InvokeAsync(device, operation, request, context, DeviceIoOptions.Default, cancellationToken);

    public async ValueTask<DeviceInvokeResult<TResponse>> InvokeAsync<TRequest, TResponse>(
        DeviceId device,
        DeviceOperation<TRequest, TResponse> operation,
        TRequest request,
        DeviceIoContext context,
        DeviceIoOptions options,
        CancellationToken cancellationToken = default)
    {
        var opKey = operation.Key;
        var start = Stopwatch.GetTimestamp();
        var interType = InferInvokeInteractionType(device.Value, opKey);
        var correlationId = ResolveCorrelationId(context.CorrelationId, device.Value, opKey);

        try
        {
            var result = await _inner.InvokeAsync(device, operation, request, context, options, cancellationToken).ConfigureAwait(false);
            var elapsedMs = (int)Stopwatch.GetElapsedTime(start).TotalMilliseconds;

            var status = result.TransportStatus switch
            {
                DeviceTransportStatus.ProtocolSucceeded => InteractionStatus.Success,
                DeviceTransportStatus.ProtocolRejected => InteractionStatus.Failed,
                DeviceTransportStatus.TimedOut => InteractionStatus.Failed,
                DeviceTransportStatus.ConnectionLost => InteractionStatus.Failed,
                _ => InteractionStatus.Warning,
            };

            var payloadSummary = result.Response is not null
                ? FormatPayloadSummary(result.Response)
                : FormatPayloadSummary(request);

            _logger.Log(
                deviceId: device.Value,
                interactionType: interType,
                direction: InteractionDirection.Outbound,
                status: status,
                durationMs: elapsedMs,
                stationId: ResolveStationId(opKey),
                correlationId: correlationId,
                payloadSummary: payloadSummary,
                detail: $"操作调用: {opKey} [Status={result.TransportStatus}]");

            return result;
        }
        catch (Exception ex)
        {
            var elapsedMs = (int)Stopwatch.GetElapsedTime(start).TotalMilliseconds;

            _logger.Log(
                deviceId: device.Value,
                interactionType: interType,
                direction: InteractionDirection.Outbound,
                status: InteractionStatus.Failed,
                durationMs: elapsedMs,
                stationId: ResolveStationId(opKey),
                correlationId: correlationId,
                payloadSummary: FormatPayloadSummary(request),
                detail: $"操作调用失败: {opKey} - {ex.Message}");

            throw;
        }
    }

    public IDisposable Observe(
        DeviceId device,
        IReadOnlyCollection<DevicePointKey> points,
        Action<DeviceChange> callback,
        DeviceIoOptions? options = null,
        CancellationToken cancellationToken = default) =>
        _inner.Observe(device, points, callback, options, cancellationToken);

    public IAsyncEnumerable<DeviceChange> ObserveAsync(
        DeviceId device,
        IReadOnlyCollection<DevicePointKey> points,
        CancellationToken cancellationToken = default) =>
        _inner.ObserveAsync(device, points, cancellationToken);

    public IAsyncEnumerable<DeviceChange> ObserveAsync(
        DeviceId device,
        IReadOnlyCollection<DevicePointKey> points,
        DeviceIoOptions options,
        CancellationToken cancellationToken = default) =>
        _inner.ObserveAsync(device, points, options, cancellationToken);

    private static bool IsHighFrequencyHeartbeat(string pointKey)
    {
        return pointKey.Contains("Heartbeat", StringComparison.OrdinalIgnoreCase) ||
               pointKey.Contains("在线状态", StringComparison.OrdinalIgnoreCase);
    }

    private static DeviceInteractionType InferWriteInteractionType(string deviceId, string pointKey)
    {
        if (deviceId.StartsWith("ROBOT", StringComparison.OrdinalIgnoreCase) || pointKey.Contains("Task.", StringComparison.OrdinalIgnoreCase))
        {
            return DeviceInteractionType.RobotCommand;
        }

        if (pointKey.Contains("Divert", StringComparison.OrdinalIgnoreCase) || pointKey.Contains("摆臂", StringComparison.OrdinalIgnoreCase))
        {
            return DeviceInteractionType.ConveyorDivert;
        }

        if (pointKey.Contains("Pallet", StringComparison.OrdinalIgnoreCase) || pointKey.Contains("托盘", StringComparison.OrdinalIgnoreCase) || pointKey.Contains("清托", StringComparison.OrdinalIgnoreCase))
        {
            return DeviceInteractionType.PalletAction;
        }

        if (pointKey.Contains("ScanDone", StringComparison.OrdinalIgnoreCase) || pointKey.Contains("ScaleDone", StringComparison.OrdinalIgnoreCase) || pointKey.Contains("Done", StringComparison.OrdinalIgnoreCase))
        {
            return DeviceInteractionType.ResultWriteback;
        }

        if (pointKey.Contains("Clear", StringComparison.OrdinalIgnoreCase) || pointKey.Contains("Reset", StringComparison.OrdinalIgnoreCase) || pointKey.Contains("复位", StringComparison.OrdinalIgnoreCase))
        {
            return DeviceInteractionType.HandshakeClear;
        }

        return DeviceInteractionType.IoPointWrite;
    }

    private static DeviceInteractionType InferReadInteractionType(string deviceId, string pointKey)
    {
        if (deviceId.StartsWith("ROBOT", StringComparison.OrdinalIgnoreCase) || pointKey.Contains("Status.A", StringComparison.OrdinalIgnoreCase) || pointKey.Contains("Status.B", StringComparison.OrdinalIgnoreCase))
        {
            return DeviceInteractionType.RobotFeedback;
        }

        if (pointKey.Contains("Pallet", StringComparison.OrdinalIgnoreCase) || pointKey.Contains("托盘感应", StringComparison.OrdinalIgnoreCase))
        {
            return DeviceInteractionType.PalletAction;
        }

        return DeviceInteractionType.IoPointRead;
    }

    private static DeviceInteractionType InferInvokeInteractionType(string deviceId, string opKey)
    {
        if (opKey.Contains("Trigger", StringComparison.OrdinalIgnoreCase) || deviceId.StartsWith("CAM", StringComparison.OrdinalIgnoreCase))
        {
            return DeviceInteractionType.TriggerRead;
        }

        if (opKey.Contains("Scale", StringComparison.OrdinalIgnoreCase) || opKey.Contains("Weight", StringComparison.OrdinalIgnoreCase) || deviceId.StartsWith("SCALE", StringComparison.OrdinalIgnoreCase))
        {
            return DeviceInteractionType.ScaleAcquire;
        }

        if (deviceId.StartsWith("ROBOT", StringComparison.OrdinalIgnoreCase))
        {
            return DeviceInteractionType.RobotCommand;
        }

        return DeviceInteractionType.IoPointWrite;
    }

    private string? ResolveCorrelationId(string? contextCorrelationId, string deviceId, string pointOrOp)
    {
        if (!string.IsNullOrWhiteSpace(contextCorrelationId))
        {
            return contextCorrelationId.Trim();
        }

        if (_traceRegistry is null)
        {
            return null;
        }

        // 若上下文未传，尝试基于操作名解析是否有别名
        var alias = _traceRegistry.GetTraceIdByAlias(pointOrOp);
        if (!string.IsNullOrWhiteSpace(alias))
        {
            return alias;
        }

        return null;
    }

    private static string? ResolveStationId(string pointOrOp)
    {
        if (pointOrOp.Contains("3011")) return "3011";
        if (pointOrOp.Contains("3012")) return "3012";
        if (pointOrOp.Contains("3013")) return "3013";
        if (pointOrOp.Contains("3022")) return "3022";
        if (pointOrOp.Contains("3026")) return "3026";
        if (pointOrOp.Contains("3028")) return "3028";
        if (pointOrOp.Contains("3032")) return "3032";
        if (pointOrOp.Contains(".A.", StringComparison.OrdinalIgnoreCase)) return "ZoneA";
        if (pointOrOp.Contains(".B.", StringComparison.OrdinalIgnoreCase)) return "ZoneB";
        return null;
    }

    internal static string? FormatRawData<T>(string pointKey, DeviceValue<T> result)
    {
        try
        {
            return JsonSerializer.Serialize(new
            {
                pointKey,
                value = result.Value,
                quality = result.Quality.ToString(),
                freshness = result.Freshness.ToString(),
                sourceTimestampUtc = result.SourceTimestamp,
                receivedAtUtc = result.ReceivedAt,
                protocolStatus = result.ProtocolStatus,
            }, RawJsonOptions);
        }
        catch
        {
            return null;
        }
    }

    private static string? GetBarcodeValue<T>(string pointKey, T? value)
    {
        var isBarcodePoint = pointKey.EndsWith(".Barcode", StringComparison.OrdinalIgnoreCase) ||
            pointKey == PlcHandshakeProfile.Inspection.ScaleBarcode.Key.Key ||
            pointKey == PlcHandshakeProfile.Inspection.RoutingBarcode.Key.Key ||
            pointKey == PlcHandshakeProfile.Inspection.PickBarcode.Key.Key;
        return isBarcodePoint && value is string barcode ? barcode : null;
    }

    private static string? FormatPayloadSummary<T>(T? value)
    {
        if (value is null) return null;
        try
        {
            if (value is string s) return s.Length > 200 ? s[..200] : s;
            if (value is ValueType) return value.ToString();
            var json = JsonSerializer.Serialize(value, JsonOptions);
            return json.Length > 256 ? json[..256] : json;
        }
        catch
        {
            return value.ToString();
        }
    }
}
