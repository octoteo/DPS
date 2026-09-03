using System.Buffers;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading.Channels;
using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Communication.Abstractions.Io;
using Domec.DPS.Communication.Runtime.Protocols;
using Domec.DPS.Communication.Tcp.Codecs;
using Domec.DPS.Communication.Tcp.Framing;
using Domec.DPS.Communication.Tcp.Transport;
using Domec.DPS.Domain.Devices;
using Microsoft.Extensions.Logging;

namespace Domec.DPS.Communication.Tcp;

/// <summary>CustomTcpConnection 构造参数。</summary>
internal sealed record CustomTcpConnectionOptions(
    string DeviceId,
    long Epoch,
    int RequestTimeoutMs,
    FrameBufferOptions FrameOptions)
{
    /// <summary>默认请求超时（文档 #26 Timeout）。</summary>
    public const int DefaultRequestTimeoutMs = 3000;
}

/// <summary>
/// Custom TCP 协议连接（文档 #26）：
/// TcpSession（传输）+ FrameBuffer（分帧）+ Codec（语义）+ Request Correlation（自增 id 配对）+ Timeout。
/// 发送串行化由 TcpSession 内部信号量保证；接收循环解码后按帧内 id 配对挂起请求——
/// 超时返回 TimedOut、迟到/重复响应孤儿丢弃、无 id 帧按设备主动推送匹配 PointBinding.Source 分发。
/// 断线经 <see cref="ConnectionEvents"/> 通知；重连由 Runtime 驱动（Connection 只报告，文档 #26.1）。
/// </summary>
internal sealed class CustomTcpConnection : IProtocolConnection
{
    private readonly TcpSession _session;
    private readonly ICustomTcpCodec _codec;
    private readonly CustomTcpConnectionOptions _options;
    private readonly ILogger _logger;
    private readonly Channel<ProtocolConnectionEvent> _events = Channel.CreateUnbounded<ProtocolConnectionEvent>();
    private readonly object _gate = new();
    private readonly Dictionary<long, TaskCompletionSource<ProtocolOperationResult>> _pending = new();
    private readonly List<ObservationSubscription> _subscriptions = new();
    private readonly CancellationTokenSource _lifetimeCts = new();
    private readonly Task _receiveLoop;
    private readonly Task _sessionEventPump;
    private int _state = (int)ProtocolConnectionState.Connected;
    private long _nextCorrelationId;

    internal CustomTcpConnection(TcpSession session, ICustomTcpCodec codec, CustomTcpConnectionOptions options, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(codec);
        ArgumentNullException.ThrowIfNull(options);

        _session = session;
        _codec = codec;
        _options = options;
        _logger = logger;
        CurrentEpoch = options.Epoch;

        // 传输层接收循环（网络 → Pipe）与协议层接收循环（Pipe → 帧）并发启动。
        var sessionReceiveLoop = session.RunReceiveLoopAsync(_lifetimeCts.Token);
        var protocolReceiveLoop = Task.Run(() => ReceiveLoopAsync(_lifetimeCts.Token));
        _receiveLoop = Task.WhenAll(sessionReceiveLoop, protocolReceiveLoop);
        _sessionEventPump = Task.Run(() => SessionEventPumpAsync(_lifetimeCts.Token));
    }

    /// <inheritdoc />
    public ProtocolConnectionState State => (ProtocolConnectionState)Volatile.Read(ref _state);

    /// <inheritdoc />
    public long CurrentEpoch { get; }

    /// <inheritdoc />
    public ChannelReader<ProtocolConnectionEvent> ConnectionEvents => _events.Reader;

    /// <inheritdoc />
    public async ValueTask<ProtocolOperationResult> ReadPointAsync(
        CompiledPointBinding binding,
        CancellationToken cancellationToken)
    {
        var result = await RequestAsync(
            correlationId => _codec.EncodePointRead(binding, correlationId),
            cancellationToken).ConfigureAwait(false);
        if (result.TransportStatus != DeviceTransportStatus.ProtocolSucceeded)
        {
            return result;
        }

        try
        {
            // 值提取约定由 Codec 提供（LineDelimitedJson：payload.value），再转换为点位逻辑类型。
            var rawValue = _codec.ExtractReadValue(result.Value as JsonElement?);
            return result with { Value = ConvertValue(rawValue, binding.Definition.Type) };
        }
        catch (JsonException ex)
        {
            throw new DeviceIoException(
                DeviceIoFaultKind.DecodeError,
                $"设备 {_options.DeviceId} 点位 {binding.PointKey} 读取值无法转换为 {binding.Definition.Type.Name}",
                rawProtocolError: (result.Value as JsonElement?)?.GetRawText(),
                innerException: ex);
        }
    }

    /// <inheritdoc />
    public async ValueTask<ProtocolOperationResult> WritePointAsync(
        CompiledPointBinding binding,
        object? value,
        CancellationToken cancellationToken)
    {
        var result = await RequestAsync(
            correlationId => _codec.EncodePointWrite(binding, correlationId, value),
            cancellationToken).ConfigureAwait(false);

        // 写成功（ProtocolSucceeded）不等于机械动作完成（文档 #33）：返回请求值回显。
        return result.TransportStatus == DeviceTransportStatus.ProtocolSucceeded
            ? result with { Value = value }
            : result;
    }

    /// <inheritdoc />
    public async ValueTask<ProtocolOperationResult> InvokeOperationAsync(
        CompiledOperationBinding binding,
        object? request,
        CancellationToken cancellationToken)
    {
        var result = await RequestAsync(
            correlationId => _codec.EncodeOperation(binding, correlationId, request),
            cancellationToken).ConfigureAwait(false);
        if (result.TransportStatus != DeviceTransportStatus.ProtocolSucceeded)
        {
            return result;
        }

        // 与 ReadPointAsync 同一约定（文档 #12 Invoke）：应答 payload.value 转换为操作定义的响应类型；
        // Unit 响应（应用不关心返回负载）与 null payload 一律置 null，避免上层类型断言误判 DecodeError。
        var responseType = binding.Definition.ResponseType;
        if (responseType == typeof(Unit) || responseType == typeof(object))
        {
            return result with { Value = null };
        }

        try
        {
            var rawValue = _codec.ExtractReadValue(result.Value as JsonElement?);
            return result with { Value = ConvertValue(rawValue, responseType) };
        }
        catch (JsonException ex)
        {
            throw new DeviceIoException(
                DeviceIoFaultKind.DecodeError,
                $"设备 {_options.DeviceId} 操作 {binding.OperationKey} 应答值无法转换为 {responseType.Name}",
                rawProtocolError: (result.Value as JsonElement?)?.GetRawText(),
                innerException: ex);
        }
    }

    /// <inheritdoc />
    public async IAsyncEnumerable<ProtocolNotification> StartObservationAsync(
        IReadOnlyCollection<CompiledPointBinding> bindings,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(bindings);

        var subscription = new ObservationSubscription(bindings);
        lock (_gate)
        {
            if (State == ProtocolConnectionState.Connected)
            {
                _subscriptions.Add(subscription);
                subscription.MarkRegistered();
            }
        }

        if (!subscription.IsRegistered)
        {
            // 契约：连接丢失时观察流直接结束。
            yield break;
        }

        try
        {
            await foreach (var notification in subscription.Channel.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
            {
                yield return notification;
            }
        }
        finally
        {
            lock (_gate)
            {
                _subscriptions.Remove(subscription);
            }

            subscription.Channel.Writer.TryComplete();
        }
    }

    /// <inheritdoc />
    public ValueTask CloseAsync(CancellationToken cancellationToken)
    {
        Interlocked.CompareExchange(ref _state, (int)ProtocolConnectionState.Closed, (int)ProtocolConnectionState.Connected);
        Interlocked.CompareExchange(ref _state, (int)ProtocolConnectionState.Closed, (int)ProtocolConnectionState.Disconnected);
        OnLinkLost("连接关闭（CloseAsync）");
        return _session.DisconnectAsync(cancellationToken);
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await CloseAsync(CancellationToken.None).ConfigureAwait(false);
        await _session.DisposeAsync().ConfigureAwait(false);
        try
        {
            await Task.WhenAll(_receiveLoop, _sessionEventPump).WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is TimeoutException or ObjectDisposedException)
        {
            // 循环未及时退出（对取消不响应的注入传输等路径）或释放竞态：不阻塞释放流程。
        }

        if (_receiveLoop.IsCompleted && _sessionEventPump.IsCompleted)
        {
            _lifetimeCts.Dispose();
        }
    }

    private async ValueTask<ProtocolOperationResult> RequestAsync(
        Func<long, EncodedFrame> encode,
        CancellationToken cancellationToken)
    {
        long correlationId;
        TaskCompletionSource<ProtocolOperationResult> completion;
        lock (_gate)
        {
            if (State != ProtocolConnectionState.Connected)
            {
                return ConnectionLostResult("连接未建立或已断开");
            }

            correlationId = Interlocked.Increment(ref _nextCorrelationId);
            completion = new TaskCompletionSource<ProtocolOperationResult>(TaskCreationOptions.RunContinuationsAsynchronously);
            _pending[correlationId] = completion;
        }

        EncodedFrame frame;
        try
        {
            frame = encode(correlationId);
        }
        catch
        {
            RemovePending(correlationId);
            throw;
        }

        try
        {
            // 发送串行化由 TcpSession 内部信号量保证（文档 #26.1 Send）。
            await _session.SendAsync(frame.Payload, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException ||
                                   ex is DeviceIoException { FaultKind: DeviceIoFaultKind.Disconnected })
        {
            RemovePending(correlationId);
            return ConnectionLostResult($"发送失败：{ex.Message}");
        }

        try
        {
            return await completion.Task.WaitAsync(
                TimeSpan.FromMilliseconds(_options.RequestTimeoutMs),
                cancellationToken).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            // 超时即解除登记：迟到响应按孤儿丢弃（见 ProcessFrame，文档 #58.2）。
            RemovePending(correlationId);
            TcpCommunicationLog.RequestTimedOut(_logger, _options.DeviceId, correlationId, _options.RequestTimeoutMs);
            return new ProtocolOperationResult(
                DeviceTransportStatus.TimedOut,
                ProtocolStatus: $"请求超时（{_options.RequestTimeoutMs}ms，id {correlationId}）");
        }
        catch (OperationCanceledException)
        {
            RemovePending(correlationId);
            throw;
        }
    }

    private async Task ReceiveLoopAsync(CancellationToken cancellationToken)
    {
        var frameBuffer = new FrameBuffer(_session.Input, LineFrameScanner.Instance, _options.FrameOptions);
        try
        {
            await foreach (var frameEvent in frameBuffer.ReadFramesAsync(cancellationToken).ConfigureAwait(false))
            {
                if (frameEvent.Kind == FrameEventKind.OversizedFrame)
                {
                    TcpCommunicationLog.OversizedFrameDropped(_logger, _options.DeviceId, frameEvent.Frame.Length, _options.FrameOptions.MaxFrameLength);
                    continue;
                }

                ProcessFrame(frameEvent.Frame);
            }
        }
        catch (DeviceIoException ex)
        {
            // FailFast 超长帧策略等：按链路故障处理。
            OnLinkLost($"帧组装失败：{ex.Message}");
        }
        catch (OperationCanceledException)
        {
            // 连接关闭/断线：事件已由 SessionEventPump 或 CloseAsync 处理。
        }
        catch (Exception ex)
        {
            OnLinkLost($"接收循环异常：{ex.GetType().Name} {ex.Message}");
        }
    }

    private async Task SessionEventPumpAsync(CancellationToken cancellationToken)
    {
        try
        {
            await foreach (var sessionEvent in _session.Events.ReadAllAsync(cancellationToken).ConfigureAwait(false))
            {
                OnLinkLost(sessionEvent.Reason);
                break;
            }
        }
        catch (OperationCanceledException)
        {
            // 连接关闭：CloseAsync 已处理状态与事件。
        }
    }

    private void ProcessFrame(ReadOnlySequence<byte> frame)
    {
        var decoded = _codec.Decode(frame);
        if (!decoded.IsDecoded)
        {
            TcpCommunicationLog.FrameDecodeFailed(_logger, _options.DeviceId, decoded.DecodeError ?? "未知解码错误", LineDelimitedJsonCodec.DescribeFrame(frame));
            return;
        }

        if (decoded.CorrelationId is { } correlationId)
        {
            TaskCompletionSource<ProtocolOperationResult>? completion;
            lock (_gate)
            {
                _pending.Remove(correlationId, out completion);
            }

            if (completion is null)
            {
                // 超时后的迟到响应 / 重复响应：孤儿丢弃（文档 #58.2）。
                TcpCommunicationLog.OrphanResponseDropped(_logger, _options.DeviceId, correlationId, decoded.Command);
                return;
            }

            if (decoded.DeviceError is { } deviceError)
            {
                TcpCommunicationLog.DeviceErrorReceived(_logger, _options.DeviceId, correlationId, decoded.Command, deviceError);
                completion.TrySetResult(new ProtocolOperationResult(
                    DeviceTransportStatus.ProtocolRejected,
                    decoded.Payload,
                    ProtocolStatus: deviceError,
                    FaultKind: DeviceIoFaultKind.RemoteRejected));
                return;
            }

            completion.TrySetResult(new ProtocolOperationResult(
                DeviceTransportStatus.ProtocolSucceeded,
                decoded.Payload,
                Quality: DeviceQuality.Good));
            return;
        }

        // 无关联 id：设备主动推送（文档 #12 Observe：Push）。
        DispatchNotification(decoded);
    }

    private void DispatchNotification(DecodeResult decoded)
    {
        ObservationSubscription[] matched;
        lock (_gate)
        {
            if (State == ProtocolConnectionState.Closed)
            {
                return;
            }

            matched = _subscriptions
                .Where(subscription => subscription.TryGetTarget(decoded.Command, out _, out _))
                .ToArray();
        }

        if (matched.Length == 0)
        {
            TcpCommunicationLog.PushWithoutSubscriberDropped(_logger, _options.DeviceId, decoded.Command);
            return;
        }

        TcpCommunicationLog.PushNotificationReceived(_logger, _options.DeviceId, decoded.Command, matched.Length);
        var value = LineDelimitedJsonCodec.ExtractValue(decoded.Payload);
        var receivedAt = DateTimeOffset.UtcNow;
        foreach (var subscription in matched)
        {
            if (!subscription.TryGetTarget(decoded.Command, out var pointKey, out var targetType))
            {
                continue;
            }

            // 推送值与读应答同一物化约定：转换为点位逻辑类型，快照不得停留 JsonElement（文档 #28）。
            object? typedValue;
            try
            {
                typedValue = ConvertValue(value, targetType);
            }
            catch (JsonException ex)
            {
                // 单点解码失败仅丢弃该次推送（故障隔离，文档 #54），不影响链路与其他订阅者。
                TcpCommunicationLog.FrameDecodeFailed(
                    _logger,
                    _options.DeviceId,
                    $"推送 {pointKey} 值无法转换为 {targetType.Name}：{ex.Message}",
                    string.Empty);
                continue;
            }

            subscription.Channel.Writer.TryWrite(new ProtocolNotification(
                pointKey,
                typedValue,
                DeviceQuality.Good,
                CurrentEpoch,
                SourceTimestamp: null,
                receivedAt));
        }
    }

    private void OnLinkLost(string reason)
    {
        TaskCompletionSource<ProtocolOperationResult>[] pendingToFail;
        ObservationSubscription[] subscriptionsToComplete;
        lock (_gate)
        {
            Interlocked.CompareExchange(
                ref _state,
                (int)ProtocolConnectionState.Disconnected,
                (int)ProtocolConnectionState.Connected);
            pendingToFail = _pending.Values.ToArray();
            _pending.Clear();
            subscriptionsToComplete = _subscriptions.ToArray();
            _subscriptions.Clear();
        }

        foreach (var completion in pendingToFail)
        {
            completion.TrySetResult(ConnectionLostResult(reason));
        }

        foreach (var subscription in subscriptionsToComplete)
        {
            subscription.Channel.Writer.TryComplete();
        }

        // 事件幂等：通道 Complete 后 TryWrite 返回 false。
        _events.Writer.TryWrite(new ProtocolConnectionEvent(DateTimeOffset.UtcNow, $"连接丢失：{reason}"));
        _events.Writer.TryComplete();
        _lifetimeCts.Cancel();
    }

    private void RemovePending(long correlationId)
    {
        lock (_gate)
        {
            _pending.Remove(correlationId);
        }
    }

    private static ProtocolOperationResult ConnectionLostResult(string reason) => new(
        DeviceTransportStatus.ConnectionLost,
        ProtocolStatus: reason);

    private static object? ConvertValue(object? raw, Type targetType)
    {
        if (raw is not JsonElement element)
        {
            return raw;
        }

        if (targetType == typeof(object))
        {
            return element;
        }

        return JsonSerializer.Deserialize(element, targetType);
    }

    /// <summary>单次 StartObservationAsync 的订阅：Source → PointKey/逻辑类型 映射 + 通知通道。</summary>
    private sealed class ObservationSubscription
    {
        private readonly Dictionary<string, (string PointKey, Type TargetType)> _sources;

        public ObservationSubscription(IReadOnlyCollection<CompiledPointBinding> bindings)
        {
            _sources = new Dictionary<string, (string, Type)>(StringComparer.Ordinal);
            foreach (var binding in bindings)
            {
                if (!string.IsNullOrWhiteSpace(binding.Entry.Source))
                {
                    _sources[binding.Entry.Source!] = (binding.PointKey, binding.Definition.Type);
                }
            }
        }

        public System.Threading.Channels.Channel<ProtocolNotification> Channel { get; } =
            System.Threading.Channels.Channel.CreateUnbounded<ProtocolNotification>();

        public bool IsRegistered { get; private set; }

        public void MarkRegistered() => IsRegistered = true;

        public bool TryGetTarget(string? source, out string pointKey, out Type targetType)
        {
            pointKey = string.Empty;
            targetType = typeof(object);
            if (source is null || !_sources.TryGetValue(source, out var target))
            {
                return false;
            }

            pointKey = target.PointKey;
            targetType = target.TargetType;
            return true;
        }
    }
}
