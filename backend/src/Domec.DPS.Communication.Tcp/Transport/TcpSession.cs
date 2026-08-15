using System.IO.Pipelines;
using System.Net.Sockets;
using System.Threading.Channels;
using Domec.DPS.Communication.Abstractions.Io;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Domec.DPS.Communication.Tcp.Transport;

/// <summary>
/// 可复用 TCP 传输会话（文档 #26.1）：只负责 Connect/Disconnect/Send/Receive/KeepAlive/SocketHealth，
/// 不负责任何协议语义（二维码解析、Trigger、Tare 等属于 Codec/Connection 层）。
/// 接收侧由 <see cref="RunReceiveLoopAsync"/> 驱动：从网络流读入内部 Pipe，
/// 上层帧组装器消费 <see cref="Input"/>（PipeReader）。
/// 发送侧经内部信号量串行化，保证并发 SendAsync 不交错。
/// 单测可经 <see cref="TcpSession(Stream, TcpSessionOptions?, ILogger?)"/> 注入 Stream 而非真 Socket。
/// </summary>
public sealed class TcpSession : IAsyncDisposable
{
    private const int StateCreated = 0;
    private const int StateConnected = 1;
    private const int StateDisconnected = 2;
    private const int StateConnecting = 3;

    private readonly TcpSessionOptions _options;
    private readonly ILogger _logger;
    private readonly Channel<TcpSessionEvent> _events = Channel.CreateUnbounded<TcpSessionEvent>();
    private readonly Pipe _pipe = new();
    private readonly SemaphoreSlim _sendLock = new(1, 1);
    private readonly CancellationTokenSource _lifetimeCts = new();

    private Stream? _stream;
    private string _endpoint = "<unconnected>";
    private int _state;
    private int _receiveLoopStarted;
    private int _eventsCompleted;
    private Task? _receiveLoopTask;
    private long _receivedBytes;
    private long _sentBytes;
    private long _lastReceivedTicks;
    private long _lastSentTicks;
    private long _connectedTicks;
    private int _idleTripped;

    /// <summary>创建未连接会话；随后经 <see cref="ConnectAsync"/> 建连。</summary>
    public TcpSession(TcpSessionOptions? options = null, ILogger? logger = null)
    {
        _options = options ?? TcpSessionOptions.Default;
        _logger = logger ?? NullLogger.Instance;
    }

    /// <summary>创建基于注入 Stream 的会话（单测粘包/半包注入路径）；假定 Stream 已处于可读状态。</summary>
    public TcpSession(Stream connectedStream, TcpSessionOptions? options = null, ILogger? logger = null)
        : this(options, logger)
    {
        ArgumentNullException.ThrowIfNull(connectedStream);

        _stream = connectedStream;
        _endpoint = connectedStream.GetType().Name;
        _connectedTicks = DateTimeOffset.UtcNow.UtcTicks;
        Volatile.Write(ref _state, StateConnected);
    }

    /// <summary>当前连接状态（Socket Health 的标志位）。</summary>
    public bool IsConnected => Volatile.Read(ref _state) == StateConnected;

    /// <summary>接收侧 PipeReader（由 ReceiveLoop 填充）。</summary>
    public PipeReader Input => _pipe.Reader;

    /// <summary>会话事件流（断线通知等）；会话终结时通道 Complete。</summary>
    public ChannelReader<TcpSessionEvent> Events => _events.Reader;

    /// <summary>Socket Health 快照。</summary>
    public TcpSessionHealth Health => new(
        IsConnected,
        ToTimestamp(Volatile.Read(ref _lastReceivedTicks)),
        ToTimestamp(Volatile.Read(ref _lastSentTicks)),
        Volatile.Read(ref _receivedBytes),
        Volatile.Read(ref _sentBytes));

    /// <summary>建立 TCP 连接；host/port 无效抛 <see cref="DeviceIoException"/>（ConfigurationError），
    /// 超时抛 Timeout，连接被拒/失败抛 ConnectionFailed，调用方取消传播 OperationCanceledException。</summary>
    public async ValueTask ConnectAsync(string host, int port, TimeSpan? timeout, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(host);
        ArgumentOutOfRangeException.ThrowIfGreaterThan((uint)port, 65535u, nameof(port));

        if (Interlocked.CompareExchange(ref _state, StateConnecting, StateCreated) != StateCreated)
        {
            throw new DeviceIoException(
                DeviceIoFaultKind.ProtocolError,
                $"TCP 会话状态非法：当前 {(Volatile.Read(ref _state) == StateConnected ? "已连接" : "已断开")}，无法重复建连");
        }

        var effectiveTimeout = timeout ?? _options.ConnectTimeout ?? TcpSessionOptions.DefaultConnectTimeout;
        using var connectCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        connectCts.CancelAfter(effectiveTimeout);

        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp);
        try
        {
            socket.NoDelay = true;
            await socket.ConnectAsync(host, port, connectCts.Token).ConfigureAwait(false);
            ApplyTcpKeepAlive(socket);

            _stream = new NetworkStream(socket, ownsSocket: true);
            _endpoint = $"{host}:{port}";
            _connectedTicks = DateTimeOffset.UtcNow.UtcTicks;
            Volatile.Write(ref _state, StateConnected);
            return;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            socket.Dispose();
            Volatile.Write(ref _state, StateCreated);
            throw new DeviceIoException(
                DeviceIoFaultKind.Timeout,
                $"连接 {host}:{port} 超时（{effectiveTimeout.TotalMilliseconds:0}ms）");
        }
        catch (Exception ex) when (ex is SocketException or IOException)
        {
            socket.Dispose();
            Volatile.Write(ref _state, StateCreated);
            throw new DeviceIoException(
                DeviceIoFaultKind.ConnectionFailed,
                $"连接 {host}:{port} 失败：{ex.Message}",
                innerException: ex);
        }
        catch
        {
            socket.Dispose();
            Volatile.Write(ref _state, StateCreated);
            throw;
        }
    }

    /// <summary>串行发送一段字节（信号量保证并发调用不交错）；断线后抛 <see cref="DeviceIoException"/>（Disconnected）。</summary>
    public async ValueTask SendAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken)
    {
        var stream = _stream;
        if (stream is null || !IsConnected)
        {
            throw new DeviceIoException(DeviceIoFaultKind.Disconnected, $"TCP 会话 {_endpoint} 已断开，无法发送");
        }

        await _sendLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!IsConnected)
            {
                throw new DeviceIoException(DeviceIoFaultKind.Disconnected, $"TCP 会话 {_endpoint} 已断开，无法发送");
            }

            await stream.WriteAsync(buffer, cancellationToken).ConfigureAwait(false);
            await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
            Volatile.Write(ref _lastSentTicks, DateTimeOffset.UtcNow.UtcTicks);
            Interlocked.Add(ref _sentBytes, buffer.Length);
            TcpCommunicationLog.SessionSentBytes(_logger, _endpoint, buffer.Length);
        }
        finally
        {
            _sendLock.Release();
        }
    }

    /// <summary>
    /// 启动接收循环（幂等保护：仅可启动一次）：
    /// 从网络流持续读入内部 Pipe，供 <see cref="Input"/> 消费；
    /// 循环退出（对端关闭/SocketError/取消/空闲超时）时写断线事件并 Complete Pipe writer。
    /// 若配置了 <see cref="TcpSessionOptions.IdleTimeout"/>，同时启动应用层空闲看门狗。
    /// </summary>
    public Task RunReceiveLoopAsync(CancellationToken cancellationToken)
    {
        if (Interlocked.CompareExchange(ref _receiveLoopStarted, 1, 0) != 0)
        {
            throw new DeviceIoException(DeviceIoFaultKind.ProtocolError, "TCP 会话接收循环已启动");
        }

        var tasks = new List<Task> { ReceiveLoopAsync(cancellationToken) };
        if (_options.IdleTimeout is { } idleTimeout)
        {
            tasks.Add(IdleWatchdogAsync(idleTimeout, cancellationToken));
        }

        _receiveLoopTask = Task.WhenAll(tasks);
        return _receiveLoopTask;
    }

    /// <summary>主动断开（幂等）：关闭流、取消生命周期、Complete 事件通道；不产生断线事件。</summary>
    public ValueTask DisconnectAsync(CancellationToken cancellationToken)
    {
        Volatile.Write(ref _state, StateDisconnected);
        CancelLifetime();
        _stream?.Close();
        CompleteEventsOnce();
        return ValueTask.CompletedTask;
    }

    /// <summary>释放会话资源（含主动断开语义）；先等接收循环退出再释放同步原语，避免竞态。</summary>
    public async ValueTask DisposeAsync()
    {
        await DisconnectAsync(CancellationToken.None).ConfigureAwait(false);
        if (_receiveLoopTask is { } loopTask)
        {
            try
            {
                await loopTask.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                // 对取消不响应的注入传输：不阻塞释放流程。
            }
        }

        _sendLock.Dispose();
        await _pipe.Writer.CompleteAsync().ConfigureAwait(false);
        await _pipe.Reader.CompleteAsync().ConfigureAwait(false);
        _lifetimeCts.Dispose();
    }

    private async Task ReceiveLoopAsync(CancellationToken externalToken)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(externalToken, _lifetimeCts.Token);
        var token = linked.Token;
        var writer = _pipe.Writer;
        try
        {
            while (true)
            {
                var memory = writer.GetMemory(_options.ReceiveBufferSize);
                var read = await _stream!.ReadAsync(memory, token).ConfigureAwait(false);
                if (read == 0)
                {
                    NotifyDisconnected("对端关闭连接");
                    break;
                }

                writer.Advance(read);
                Interlocked.Add(ref _receivedBytes, read);
                Volatile.Write(ref _lastReceivedTicks, DateTimeOffset.UtcNow.UtcTicks);
                var flushResult = await writer.FlushAsync(token).ConfigureAwait(false);
                if (flushResult.IsCompleted)
                {
                    NotifyDisconnected("下游停止读取");
                    break;
                }
            }
        }
        catch (SocketException ex)
        {
            NotifyDisconnected($"SocketError {ex.SocketErrorCode}");
        }
        catch (IOException ex)
        {
            NotifyDisconnected($"IO 异常：{ex.Message}");
        }
        catch (ObjectDisposedException)
        {
            NotifyDisconnected("连接已释放");
        }
        catch (OperationCanceledException)
        {
            // 主动关闭（外部取消/DisconnectAsync）或空闲看门狗触发；后者已在看门狗内通知。
        }
        catch (Exception ex)
        {
            NotifyDisconnected($"接收异常：{ex.GetType().Name} {ex.Message}");
        }
        finally
        {
            await writer.CompleteAsync().ConfigureAwait(false);
            CompleteEventsOnce();
        }
    }

    private async Task IdleWatchdogAsync(TimeSpan idleTimeout, CancellationToken externalToken)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(externalToken, _lifetimeCts.Token);
        using var timer = new PeriodicTimer(ComputeIdleCheckInterval(idleTimeout));
        try
        {
            while (await timer.WaitForNextTickAsync(linked.Token).ConfigureAwait(false))
            {
                var lastReceived = ToTimestamp(Volatile.Read(ref _lastReceivedTicks))
                    ?? ToTimestamp(Volatile.Read(ref _connectedTicks));
                if (lastReceived is not { } last)
                {
                    continue;
                }

                var idle = DateTimeOffset.UtcNow - last;
                if (idle >= idleTimeout)
                {
                    Interlocked.Exchange(ref _idleTripped, 1);
                    TcpCommunicationLog.SessionIdleTimedOut(_logger, _endpoint, idle.TotalSeconds);
                    NotifyDisconnected($"空闲超时：{idle.TotalSeconds:0.#}s 未收到任何数据（应用层 KeepAlive）");
                    return;
                }
            }
        }
        catch (OperationCanceledException)
        {
            // 会话终结，看门狗随之退出。
        }
    }

    private static TimeSpan ComputeIdleCheckInterval(TimeSpan idleTimeout) =>
        TimeSpan.FromMilliseconds(Math.Clamp(idleTimeout.TotalMilliseconds / 4, 100, 1000));

    private void ApplyTcpKeepAlive(Socket socket)
    {
        try
        {
            socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, _options.TcpKeepAliveEnabled);
            if (_options.TcpKeepAliveEnabled)
            {
                socket.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveTime, _options.KeepAliveTimeSeconds);
                socket.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveInterval, _options.KeepAliveIntervalSeconds);
            }
        }
        catch (SocketException ex)
        {
            // KeepAlive 为 best-effort：平台不支持时降级为无 KeepAlive，不阻断建连。
            TcpCommunicationLog.SessionKeepAliveUnavailable(_logger, _endpoint, ex.SocketErrorCode.ToString());
        }
    }

    private void NotifyDisconnected(string reason)
    {
        if (Interlocked.CompareExchange(ref _state, StateDisconnected, StateConnected) == StateConnected)
        {
            TcpCommunicationLog.SessionDisconnected(_logger, _endpoint, reason);
            _events.Writer.TryWrite(new TcpSessionEvent(DateTimeOffset.UtcNow, reason));
        }

        // 唤醒挂起的接收/发送路径（会话可能已开始释放，防御已释放的 CTS）。
        CancelLifetime();
        CompleteEventsOnce();
    }

    private void CancelLifetime()
    {
        try
        {
            _lifetimeCts.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // 会话已释放：无需再唤醒任何挂起路径。
        }
    }

    private void CompleteEventsOnce()
    {
        if (Interlocked.CompareExchange(ref _eventsCompleted, 1, 0) == 0)
        {
            _events.Writer.TryComplete();
        }
    }

    private static DateTimeOffset? ToTimestamp(long ticks) =>
        ticks == 0 ? null : new DateTimeOffset(ticks, TimeSpan.Zero);
}
