using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace Domec.DPS.Communication.Tcp.Tests;

/// <summary>TestTcpDeviceServer 接收到的帧（已按行分帧，去定界符）。</summary>
internal sealed record TestDeviceFrame(TestDeviceSession Session, string Text, long Index)
{
    public long? TryGetId()
    {
        try
        {
            using var document = JsonDocument.Parse(Text);
            return document.RootElement.TryGetProperty("id", out var id) &&
                   id.ValueKind == JsonValueKind.Number &&
                   id.TryGetInt64(out var value)
                ? value
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public string? TryGetCommand()
    {
        try
        {
            using var document = JsonDocument.Parse(Text);
            return document.RootElement.TryGetProperty("cmd", out var cmd) && cmd.ValueKind == JsonValueKind.String
                ? cmd.GetString()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

/// <summary>
/// 可编程的 in-proc 测试设备会话：字节级发送（粘包控制）、主动断连、帧接收统计。
/// </summary>
internal sealed class TestDeviceSession : IDisposable
{
    private readonly TcpClient _client;
    private readonly NetworkStream _stream;
    private readonly SemaphoreSlim _sendLock = new(1, 1);
    private long _framesReceived;
    private long _lastFrameIndex;

    public TestDeviceSession(TcpClient client)
    {
        _client = client;
        _stream = client.GetStream();
    }

    public long FramesReceived => Volatile.Read(ref _framesReceived);

    public bool IsConnected => _client.Connected;

    /// <summary>便捷应答：回显 cmd + id，payload 携带指定 value。</summary>
    public Task ReplyValueAsync(TestDeviceFrame frame, string valueJson, CancellationToken cancellationToken) =>
        SendFrameAsync($"{{\"cmd\":\"{frame.TryGetCommand()}\",\"id\":{frame.TryGetId() ?? 0},\"payload\":{{\"value\":{valueJson}}}}}", cancellationToken);

    /// <summary>按行发送一帧（自动补 '\n'）。</summary>
    public async Task SendFrameAsync(string jsonLine, CancellationToken cancellationToken)
    {
        var payload = Encoding.UTF8.GetBytes(jsonLine + "\n");
        await SendRawAsync(payload, cancellationToken);
    }

    /// <summary>粘包发送：多帧拼接为一次 Write（字节级控制）。</summary>
    public async Task SendFramesAsync(CancellationToken cancellationToken, params string[] jsonLines)
    {
        var payload = Encoding.UTF8.GetBytes(string.Join("\n", jsonLines) + "\n");
        await SendRawAsync(payload, cancellationToken);
    }

    /// <summary>发送任意原始字节（非法帧 / 超长帧 / 无定界前缀等场景）。</summary>
    public async Task SendRawAsync(ReadOnlyMemory<byte> payload, CancellationToken cancellationToken)
    {
        await _sendLock.WaitAsync(cancellationToken);
        try
        {
            await _stream.WriteAsync(payload, cancellationToken);
            await _stream.FlushAsync(cancellationToken);
        }
        finally
        {
            _sendLock.Release();
        }
    }

    /// <summary>主动断连（幂等）。</summary>
    public void Disconnect()
    {
        _client.Close();
    }

    public void Dispose()
    {
        Disconnect();
        _sendLock.Dispose();
    }

    /// <summary>会话接收循环：按行分帧后回调 FrameHandler；默认静默吞帧（不应答脚本）。</summary>
    public async Task RunAsync(
        Func<TestDeviceFrame, CancellationToken, Task>? frameHandler,
        Func<TestDeviceSession, CancellationToken, Task>? connectedHandler,
        CancellationToken cancellationToken)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        try
        {
            if (connectedHandler is not null)
            {
                await connectedHandler(this, linked.Token);
            }

            var lineBuffer = new List<byte>();
            var chunk = new byte[4096];
            while (true)
            {
                var read = await _stream.ReadAsync(chunk, linked.Token);
                if (read == 0)
                {
                    break;
                }

                for (var index = 0; index < read; index++)
                {
                    var b = chunk[index];
                    if (b == (byte)'\n')
                    {
                        if (lineBuffer.Count > 0 && lineBuffer[^1] == (byte)'\r')
                        {
                            lineBuffer.RemoveAt(lineBuffer.Count - 1);
                        }

                        var text = Encoding.UTF8.GetString(lineBuffer.ToArray());
                        lineBuffer.Clear();
                        if (text.Length > 0)
                        {
                            var frame = new TestDeviceFrame(this, text, Interlocked.Increment(ref _lastFrameIndex));
                            Interlocked.Increment(ref _framesReceived);
                            if (frameHandler is not null)
                            {
                                await frameHandler(frame, linked.Token);
                            }
                        }
                    }
                    else
                    {
                        lineBuffer.Add(b);
                    }
                }
            }
        }
        catch (IOException)
        {
            // 对端断开：正常结束。
        }
        catch (SocketException)
        {
            // 对端断开：正常结束。
        }
        catch (OperationCanceledException)
        {
            // 服务器关闭：正常结束。
        }
        catch (ObjectDisposedException)
        {
            // 主动断连：正常结束。
        }
        finally
        {
            Disconnect();
        }
    }
}

/// <summary>
/// in-proc TCP 测试设备服务器（文档 #58.2）：
/// TcpListener + 可编程脚本——正常应答 / 延迟应答 / 不应答 / 错误帧 / 重复响应 / 主动断连 / 粘包发送，
/// 全部经 <see cref="FrameHandler"/>（按帧回调）与 <see cref="ConnectedHandler"/>（连接建立回调）表达。
/// </summary>
internal sealed class TestTcpDeviceServer : IAsyncDisposable
{
    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _cts = new();
    private readonly List<TestDeviceSession> _sessions = [];
    private readonly object _gate = new();
    private Task? _acceptTask;

    private TestTcpDeviceServer()
    {
        _listener = new TcpListener(IPAddress.Loopback, 0);
    }

    /// <summary>帧处理脚本（null = 不应答，即超时脚本）。</summary>
    public Func<TestDeviceFrame, CancellationToken, Task>? FrameHandler { get; set; }

    /// <summary>连接建立脚本（推送 / 连接即断场景）。</summary>
    public Func<TestDeviceSession, CancellationToken, Task>? ConnectedHandler { get; set; }

    public int Port { get; private set; }

    /// <summary>当前已接受的会话快照。</summary>
    public IReadOnlyList<TestDeviceSession> Sessions
    {
        get
        {
            lock (_gate)
            {
                return _sessions.ToArray();
            }
        }
    }

    public static async Task<TestTcpDeviceServer> StartAsync()
    {
        var server = new TestTcpDeviceServer();
        server._listener.Start();
        server.Port = ((IPEndPoint)server._listener.LocalEndpoint).Port;
        server._acceptTask = server.AcceptLoopAsync(server._cts.Token);
        return server;
    }

    /// <summary>等待至少 acceptedCount 个连接建立。</summary>
    public async Task WaitForConnectionAsync(int acceptedCount, CancellationToken cancellationToken = default)
    {
        await TcpTestKit.WaitForAsync(
            () =>
            {
                lock (_gate)
                {
                    return _sessions.Count >= acceptedCount;
                }
            },
            TimeSpan.FromSeconds(10),
            $"等待 {acceptedCount} 个测试设备连接");
        await Task.CompletedTask;
        cancellationToken.ThrowIfCancellationRequested();
    }

    /// <summary>断开全部会话。</summary>
    public void DisconnectAll()
    {
        lock (_gate)
        {
            foreach (var session in _sessions)
            {
                session.Disconnect();
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        _cts.Cancel();
        DisconnectAll();
        _listener.Stop();
        if (_acceptTask is not null)
        {
            try
            {
                await _acceptTask.WaitAsync(TimeSpan.FromSeconds(2));
            }
            catch (TimeoutException)
            {
            }
        }

        _cts.Dispose();
    }

    private async Task AcceptLoopAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var client = await _listener.AcceptTcpClientAsync(cancellationToken);
                var session = new TestDeviceSession(client);
                lock (_gate)
                {
                    _sessions.Add(session);
                }

                _ = session.RunAsync(FrameHandler, ConnectedHandler, cancellationToken);
            }
        }
        catch (SocketException)
        {
            // listener 停止：正常结束。
        }
        catch (OperationCanceledException)
        {
            // 服务器关闭：正常结束。
        }
        catch (ObjectDisposedException)
        {
            // listener 停止：正常结束。
        }
    }
}
