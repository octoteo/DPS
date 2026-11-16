using System.Globalization;
using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Communication.Abstractions.Io;
using Domec.DPS.Communication.Runtime.Runtime;
using Domec.DPS.Communication.Runtime.State;
using Domec.DPS.Domain.Devices;

namespace Domec.DPS.Communication.Runtime.Io;

/// <summary>
/// IDeviceIo 实现（文档 #11）：DPS Application 只面对此服务，不感知协议细节。
/// - ReadAsync：CacheOnly/PreferCache 使用 DeviceStateStore，RequireFresh 进入同一 Runtime/Scheduler；
/// - WriteAsync/InvokeAsync：进入对应设备 Runtime 的有界优先级队列等待结果；
/// - ObserveAsync：委托 DeviceStateStore 订阅（慢消费者丢最旧保最新）；
/// - 未知设备/点位 → DeviceIoException（ConfigurationError）。
/// </summary>
internal sealed class DeviceIoService : IDeviceIo
{
    /// <summary>快照新鲜度判定阈值（超过视为 Stale，文档 #52 Stale 分类）。</summary>
    private const int DefaultStaleAfterMs = 10_000;

    private readonly DeviceRuntimeRegistry _registry;
    private readonly DeviceStateStore _store;
    private readonly TimeProvider _timeProvider;

    public DeviceIoService(
        DeviceRuntimeRegistry registry,
        DeviceStateStore store,
        TimeProvider timeProvider)
    {
        _registry = registry;
        _store = store;
        _timeProvider = timeProvider;
    }

    public DeviceValue<T> Read<T>(
        DeviceId device,
        DevicePoint<T> point,
        DeviceIoOptions? options = null,
        CancellationToken cancellationToken = default) =>
        ReadAsync(device, point, options ?? DeviceIoOptions.Default, cancellationToken)
            .AsTask().GetAwaiter().GetResult();

    /// <inheritdoc />
    public ValueTask<DeviceValue<T>> ReadAsync<T>(
        DeviceId device,
        DevicePoint<T> point,
        CancellationToken cancellationToken = default) =>
        ReadAsync(device, point, DeviceIoOptions.Default, cancellationToken);

    /// <inheritdoc />
    public async ValueTask<DeviceValue<T>> ReadAsync<T>(
        DeviceId device,
        DevicePoint<T> point,
        DeviceIoOptions options,
        CancellationToken cancellationToken = default)
    {
        var runtime = ResolveRuntime(device, point.Key.Key);

        if (options.ReadMode != ReadMode.RequireFresh)
        {
            try
            {
                return ReadFromCache(device, point, options);
            }
            catch (DeviceIoException exception) when (
                options.ReadMode == ReadMode.PreferCache &&
                exception.FaultKind is DeviceIoFaultKind.Stale or DeviceIoFaultKind.BadQuality)
            {
                // PreferCache 仅在缓存不满足质量/年龄时进入同一 Runtime 的 Fresh Read。
            }
        }

        if (!runtime.Bindings.Points.TryGetValue(point.Key.Key, out var binding))
        {
            throw UnknownPoint(device, point.Key.Key);
        }

        var fresh = await runtime.ExecuteFreshReadAsync(binding, options, cancellationToken);
        ValidateQuality(device, point.Key.Key, fresh.Quality, options.MinimumQuality, fresh.ProtocolStatus);
        var typedValue = ConvertValue<T>(device, point.Key.Key, fresh.Value);
        return new DeviceValue<T>(
            typedValue,
            fresh.Quality,
            DeviceFreshness.Fresh,
            fresh.SourceTimestamp,
            fresh.ReceivedAt,
            fresh.ConnectionEpoch,
            fresh.Version,
            fresh.ProtocolStatus);
    }

    private DeviceValue<T> ReadFromCache<T>(DeviceId device, DevicePoint<T> point, DeviceIoOptions options)
    {
        _ = ResolveRuntime(device, point.Key.Key);

        var entry = _store.GetEntry(device, point.Key.Key);
        if (entry is null)
        {
            throw new DeviceIoException(
                DeviceIoFaultKind.Stale,
                $"设备 {device} 点位 {point.Key.Key} 尚无快照（设备可能未完成同步）");
        }

        if (entry.Freshness == DeviceFreshness.Stale)
        {
            throw new DeviceIoException(
                DeviceIoFaultKind.Stale,
                $"设备 {device} 点位 {point.Key.Key} 处于失鲜状态（设备故障或断线重连中）");
        }

        ValidateQuality(device, point.Key.Key, entry.Quality, options.MinimumQuality, entry.ProtocolStatus);

        var age = _timeProvider.GetUtcNow() - entry.ReceivedAt;
        var maxDataAge = options.MaxDataAge ?? TimeSpan.FromMilliseconds(DefaultStaleAfterMs);
        if (age > maxDataAge)
        {
            throw new DeviceIoException(
                DeviceIoFaultKind.Stale,
                $"设备 {device} 点位 {point.Key.Key} 快照已过期（{age.TotalMilliseconds:0}ms 无更新）");
        }

        var typedValue = ConvertValue<T>(device, point.Key.Key, entry.Value);

        var freshness = entry.Freshness == DeviceFreshness.Aging || age.TotalMilliseconds > DefaultStaleAfterMs / 2 ? DeviceFreshness.Aging : DeviceFreshness.Fresh;
        return new DeviceValue<T>(
            typedValue,
            entry.Quality,
            freshness,
            entry.SourceTimestamp,
            entry.ReceivedAt,
            entry.ConnectionEpoch,
            entry.Version,
            entry.ProtocolStatus);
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

    /// <inheritdoc />
    public async ValueTask<DeviceWriteResult> WriteAsync<T>(
        DeviceId device,
        DevicePoint<T> point,
        T value,
        DeviceIoContext context,
        CancellationToken cancellationToken = default) =>
        await WriteAsync(device, point, value, context, DeviceIoOptions.Default, cancellationToken);

    /// <inheritdoc />
    public async ValueTask<DeviceWriteResult> WriteAsync<T>(
        DeviceId device,
        DevicePoint<T> point,
        T value,
        DeviceIoContext context,
        DeviceIoOptions options,
        CancellationToken cancellationToken = default)
    {
        var runtime = ResolveRuntime(device, point.Key.Key);
        if (!runtime.Bindings.Points.TryGetValue(point.Key.Key, out var binding))
        {
            throw UnknownPoint(device, point.Key.Key);
        }

        var work = new DeviceCommandWork(
            context.CommandId ?? Guid.NewGuid(),
            DeviceCommandKind.Write,
            ResolvePriority(options.RequestClass, context.Priority),
            binding,
            operation: null,
            value,
            context.CorrelationId,
            _timeProvider.GetUtcNow(),
            context.User,
            options.Timeout,
            options.RequestClass);

        var outcome = await runtime.ExecuteCommandAsync(work, EnqueueWaitTimeout, cancellationToken);
        return new DeviceWriteResult(
            outcome.Status,
            outcome.ProtocolStatus ?? outcome.Detail,
            _timeProvider.GetUtcNow(),
            outcome.FaultKind);
    }

    /// <inheritdoc />
    public async ValueTask<DeviceInvokeResult<TResponse>> InvokeAsync<TRequest, TResponse>(
        DeviceId device,
        DeviceOperation<TRequest, TResponse> operation,
        TRequest request,
        DeviceIoContext context,
        CancellationToken cancellationToken = default) =>
        await InvokeAsync(device, operation, request, context, DeviceIoOptions.Default, cancellationToken);

    public DeviceInvokeResult<TResponse> Invoke<TRequest, TResponse>(
        DeviceId device,
        DeviceOperation<TRequest, TResponse> operation,
        TRequest request,
        DeviceIoContext context,
        DeviceIoOptions? options = null,
        CancellationToken cancellationToken = default) =>
        InvokeAsync(device, operation, request, context, options ?? DeviceIoOptions.Default, cancellationToken)
            .AsTask().GetAwaiter().GetResult();

    /// <inheritdoc />
    public async ValueTask<DeviceInvokeResult<TResponse>> InvokeAsync<TRequest, TResponse>(
        DeviceId device,
        DeviceOperation<TRequest, TResponse> operation,
        TRequest request,
        DeviceIoContext context,
        DeviceIoOptions options,
        CancellationToken cancellationToken = default)
    {
        var runtime = ResolveRuntime(device, operation.Key);
        if (!runtime.Bindings.Operations.TryGetValue(operation.Key, out var binding))
        {
            throw UnknownOperation(device, operation.Key);
        }

        var work = new DeviceCommandWork(
            context.CommandId ?? Guid.NewGuid(),
            DeviceCommandKind.Invoke,
            ResolvePriority(options.RequestClass, context.Priority),
            point: null,
            binding,
            request,
            context.CorrelationId,
            _timeProvider.GetUtcNow(),
            context.User,
            options.Timeout,
            options.RequestClass);

        var outcome = await runtime.ExecuteCommandAsync(work, EnqueueWaitTimeout, cancellationToken);

        TResponse? response = default;
        if (typeof(TResponse) == typeof(Unit))
        {
            // Unit 响应 = 应用不关心协议返回负载（Trigger/Start/Reset 等，文档 #12）：
            // 忽略驱动的应答值（如 CodeReader Trigger 回读码、Method Output），不得误判 DecodeError。
            return new DeviceInvokeResult<TResponse>(
                outcome.Status,
                response,
                outcome.ProtocolStatus ?? outcome.Detail,
                _timeProvider.GetUtcNow(),
                outcome.FaultKind);
        }

        if (outcome.Value is not null && outcome.Value is not TResponse typed)
        {
            throw new DeviceIoException(
                DeviceIoFaultKind.DecodeError,
                $"设备 {device} 操作 {operation.Key} 响应类型 {outcome.Value.GetType().Name} 与请求类型 {typeof(TResponse).Name} 不匹配");
        }

        if (outcome.Value is TResponse responseValue)
        {
            response = responseValue;
        }

        return new DeviceInvokeResult<TResponse>(
            outcome.Status,
            response,
            outcome.ProtocolStatus ?? outcome.Detail,
            _timeProvider.GetUtcNow(),
            outcome.FaultKind);
    }

    /// <inheritdoc />
    public async IAsyncEnumerable<DeviceChange> ObserveAsync(
        DeviceId device,
        IReadOnlyCollection<DevicePointKey> points,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await foreach (var change in ObserveAsync(device, points, DeviceIoOptions.Default, cancellationToken))
        {
            yield return change;
        }
    }

    /// <inheritdoc />
    public async IAsyncEnumerable<DeviceChange> ObserveAsync(
        DeviceId device,
        IReadOnlyCollection<DevicePointKey> points,
        DeviceIoOptions options,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var runtime = ResolveRuntime(device, null);
        var pointKeys = points.Select(key => key.Key).ToArray();
        foreach (var key in pointKeys)
        {
            if (!runtime.Bindings.Points.ContainsKey(key))
            {
                throw UnknownPoint(device, key);
            }
        }

        using var subscription = _store.Subscribe(device, pointKeys);
        await foreach (var change in subscription.Reader.ReadAllAsync(cancellationToken))
        {
            yield return change;
        }
    }

    /// <inheritdoc />
    public IDisposable Observe(
        DeviceId device,
        IReadOnlyCollection<DevicePointKey> points,
        Action<DeviceChange> callback,
        DeviceIoOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(callback);
        var subscription = new CallbackObservationSubscription(cancellationToken);
        subscription.Start(Task.Run(async () =>
        {
            try
            {
                await foreach (var change in ObserveAsync(
                    device,
                    points,
                    options ?? DeviceIoOptions.Default,
                    subscription.Token))
                {
                    callback(change);
                }
            }
            catch (OperationCanceledException) when (subscription.Token.IsCancellationRequested)
            {
                // 订阅释放。
            }
        }, CancellationToken.None));
        return subscription;
    }

    /// <summary>入队背压等待时限（队列满时等待该时限后抛 DeviceQueueCapacityExceededException）。</summary>
    private static TimeSpan EnqueueWaitTimeout => TimeSpan.FromMilliseconds(5000);

    private static DeviceIoPriority ResolvePriority(
        DeviceIoRequestClass? requestClass,
        DeviceIoPriority fallback) => requestClass switch
        {
            DeviceIoRequestClass.Recovery => DeviceIoPriority.P0System,
            DeviceIoRequestClass.FreshRead => DeviceIoPriority.P2ConfirmRead,
            DeviceIoRequestClass.Observation => DeviceIoPriority.P3Observation,
            DeviceIoRequestClass.ProductionCommand => DeviceIoPriority.P1Control,
            _ => fallback,
        };

    private DeviceRuntime ResolveRuntime(DeviceId device, string? pointKey)
    {
        if (!_registry.TryGet(device, out var runtime))
        {
            throw new DeviceCommandNotDispatchedException(
                DeviceIoFaultKind.ConfigurationError,
                $"未知设备：{device}" +
                (pointKey is null ? string.Empty : $"（点位 {pointKey}）"));
        }

        return runtime;
    }

    private static DeviceCommandNotDispatchedException UnknownPoint(DeviceId device, string pointKey) => new(
        DeviceIoFaultKind.ConfigurationError,
        $"设备 {device} 未绑定点位 {pointKey}");

    private static DeviceCommandNotDispatchedException UnknownOperation(DeviceId device, string operationKey) => new(
        DeviceIoFaultKind.ConfigurationError,
        $"设备 {device} 未绑定操作 {operationKey}");

    private static DeviceIoException CreateValueMismatch(DeviceId device, string pointKey, string actual, string expected) => new(
        DeviceIoFaultKind.DecodeError,
        $"设备 {device} 点位 {pointKey} 快照类型 {actual} 与请求类型 {expected} 不匹配");

    private static T? ConvertValue<T>(DeviceId device, string pointKey, object? value)
    {
        if (value is null)
        {
            if (typeof(T).IsValueType)
            {
                throw CreateValueMismatch(device, pointKey, "null", typeof(T).Name);
            }

            return default;
        }

        if (value is T typed)
        {
            return typed;
        }

        try
        {
            if (typeof(T) == typeof(string))
            {
                return (T)(object)value.ToString()!;
            }

            if (typeof(T) == typeof(double) && value is IConvertible)
            {
                return (T)(object)Convert.ToDouble(value, CultureInfo.InvariantCulture);
            }

            if (typeof(T) == typeof(float) && value is IConvertible)
            {
                return (T)(object)Convert.ToSingle(value, CultureInfo.InvariantCulture);
            }

            if (typeof(T) == typeof(int) && value is IConvertible)
            {
                return (T)(object)Convert.ToInt32(value, CultureInfo.InvariantCulture);
            }

            if (typeof(T) == typeof(long) && value is IConvertible)
            {
                return (T)(object)Convert.ToInt64(value, CultureInfo.InvariantCulture);
            }

            if (typeof(T) == typeof(bool) && value is IConvertible)
            {
                return (T)(object)(Convert.ToInt64(value, CultureInfo.InvariantCulture) != 0);
            }

            return (T)Convert.ChangeType(value, typeof(T), CultureInfo.InvariantCulture);
        }
        catch
        {
            throw CreateValueMismatch(device, pointKey, value.GetType().Name, typeof(T).Name);
        }
    }

    private static void ValidateQuality(
        DeviceId device,
        string pointKey,
        DeviceQuality actual,
        DeviceQuality minimum,
        string? protocolStatus)
    {
        var acceptable = minimum switch
        {
            DeviceQuality.Good => actual == DeviceQuality.Good,
            DeviceQuality.Uncertain => actual is DeviceQuality.Good or DeviceQuality.Uncertain,
            _ => actual is not DeviceQuality.Bad and not DeviceQuality.Stale and not DeviceQuality.Unknown,
        };
        if (!acceptable)
        {
            throw new DeviceIoException(
                DeviceIoFaultKind.BadQuality,
                $"设备 {device} 点位 {pointKey} 当前质量 {actual}，不满足最低质量 {minimum}",
                protocolStatus);
        }
    }

    private sealed class CallbackObservationSubscription(CancellationToken cancellationToken) : IDisposable
    {
        private readonly CancellationTokenSource _source =
            CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        private Task? _task;

        public CancellationToken Token => _source.Token;

        public void Start(Task task) => _task = task;

        public void Dispose()
        {
            _source.Cancel();
            _ = _task;
            _source.Dispose();
        }
    }
}
