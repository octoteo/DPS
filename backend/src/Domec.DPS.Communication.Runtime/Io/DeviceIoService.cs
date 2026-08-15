using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Communication.Abstractions.Io;
using Domec.DPS.Communication.Runtime.Runtime;
using Domec.DPS.Communication.Runtime.State;
using Domec.DPS.Domain.Devices;

namespace Domec.DPS.Communication.Runtime.Io;

/// <summary>
/// IDeviceIo 实现（文档 #11）：DPS Application 只面对此服务，不感知协议细节。
/// - ReadAsync：从 DeviceStateStore 内存快照读取（带 Freshness 判定，文档 #30：不触发设备 I/O）；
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

    /// <inheritdoc />
    public ValueTask<DeviceValue<T>> ReadAsync<T>(
        DeviceId device,
        DevicePoint<T> point,
        CancellationToken cancellationToken = default)
    {
        var runtime = ResolveRuntime(device, point.Key.Key);

        var entry = _store.GetEntry(device, point.Key.Key);
        if (entry is null)
        {
            throw new DeviceIoException(
                DeviceIoFaultKind.Stale,
                $"设备 {device} 点位 {point.Key.Key} 尚无快照（设备可能未完成同步）");
        }

        if (entry.Quality == DeviceQuality.Bad)
        {
            throw new DeviceIoException(
                DeviceIoFaultKind.BadQuality,
                $"设备 {device} 点位 {point.Key.Key} 当前质量 Bad（epoch {entry.ConnectionEpoch}）",
                entry.ProtocolStatus);
        }

        var age = _timeProvider.GetUtcNow() - entry.ReceivedAt;
        if (age.TotalMilliseconds > DefaultStaleAfterMs)
        {
            throw new DeviceIoException(
                DeviceIoFaultKind.Stale,
                $"设备 {device} 点位 {point.Key.Key} 快照已过期（{age.TotalMilliseconds:0}ms 无更新）");
        }

        if (entry.Value is null)
        {
            // null 快照：引用类型语义合法；值类型点位出现 null 视为解码错误，绝不臆造默认值。
            if (typeof(T).IsValueType)
            {
                throw CreateValueMismatch(device, point.Key.Key, "null", typeof(T).Name);
            }
        }
        else if (entry.Value is not T)
        {
            throw CreateValueMismatch(device, point.Key.Key, entry.Value.GetType().Name, typeof(T).Name);
        }

        var typedValue = (T?)entry.Value;

        var freshness = age.TotalMilliseconds > DefaultStaleAfterMs / 2 ? DeviceFreshness.Aging : DeviceFreshness.Fresh;
        return ValueTask.FromResult(new DeviceValue<T>(
            typedValue,
            entry.Quality,
            freshness,
            entry.SourceTimestamp,
            entry.ReceivedAt,
            entry.ConnectionEpoch,
            entry.Version,
            entry.ProtocolStatus));
    }

    /// <inheritdoc />
    public async ValueTask<DeviceWriteResult> WriteAsync<T>(
        DeviceId device,
        DevicePoint<T> point,
        T value,
        DeviceIoContext context,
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
            context.Priority,
            binding,
            operation: null,
            value,
            context.CorrelationId,
            _timeProvider.GetUtcNow(),
            context.User);

        var outcome = await runtime.ExecuteCommandAsync(work, EnqueueWaitTimeout, cancellationToken);
        return new DeviceWriteResult(outcome.Status, outcome.ProtocolStatus ?? outcome.Detail, _timeProvider.GetUtcNow());
    }

    /// <inheritdoc />
    public async ValueTask<DeviceInvokeResult<TResponse>> InvokeAsync<TRequest, TResponse>(
        DeviceId device,
        DeviceOperation<TRequest, TResponse> operation,
        TRequest request,
        DeviceIoContext context,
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
            context.Priority,
            point: null,
            binding,
            request,
            context.CorrelationId,
            _timeProvider.GetUtcNow(),
            context.User);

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
                _timeProvider.GetUtcNow());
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
            _timeProvider.GetUtcNow());
    }

    /// <inheritdoc />
    public async IAsyncEnumerable<DeviceChange> ObserveAsync(
        DeviceId device,
        IReadOnlyCollection<DevicePointKey> points,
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

    /// <summary>入队背压等待时限（队列满时等待该时限后抛 DeviceQueueCapacityExceededException）。</summary>
    private static TimeSpan EnqueueWaitTimeout => TimeSpan.FromMilliseconds(5000);

    private DeviceRuntime ResolveRuntime(DeviceId device, string? pointKey)
    {
        if (!_registry.TryGet(device, out var runtime))
        {
            throw new DeviceIoException(
                DeviceIoFaultKind.ConfigurationError,
                $"未知设备：{device}" +
                (pointKey is null ? string.Empty : $"（点位 {pointKey}）"));
        }

        return runtime;
    }

    private static DeviceIoException UnknownPoint(DeviceId device, string pointKey) => new(
        DeviceIoFaultKind.ConfigurationError,
        $"设备 {device} 未绑定点位 {pointKey}");

    private static DeviceIoException UnknownOperation(DeviceId device, string operationKey) => new(
        DeviceIoFaultKind.ConfigurationError,
        $"设备 {device} 未绑定操作 {operationKey}");

    private static DeviceIoException CreateValueMismatch(DeviceId device, string pointKey, string actual, string expected) => new(
        DeviceIoFaultKind.DecodeError,
        $"设备 {device} 点位 {pointKey} 快照类型 {actual} 与请求类型 {expected} 不匹配");
}
