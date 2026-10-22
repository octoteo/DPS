using System.Buffers;
using System.IO.Pipelines;
using System.Net.Sockets;
using System.Text;
using Domec.DPS.Communication.Abstractions.Io;
using Domec.DPS.Communication.Tcp.Framing;
using Domec.DPS.Communication.Tcp.Transport;

namespace Domec.DPS.Communication.Tcp.Tests;

/// <summary>TcpSession：真 Socket 对 TestTcpDeviceServer（本机回环）+ Stream 注入（粘包/半包）。</summary>
public sealed class TcpSessionTests
{
    /// <summary>按脚本分段返回字节的注入 Stream（半包测试）。</summary>
    private sealed class ScriptedStream : Stream
    {
        private readonly byte[][] _chunks;
        private int _chunkIndex;
        private int _offset;

        public ScriptedStream(params byte[][] chunks)
        {
            _chunks = chunks;
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken)
        {
            if (_chunkIndex >= _chunks.Length)
            {
                return ValueTask.FromResult(0);
            }

            var chunk = _chunks[_chunkIndex];
            var remaining = chunk.Length - _offset;
            var toCopy = Math.Min(remaining, buffer.Length);
            chunk.AsSpan(_offset, toCopy).CopyTo(buffer.Span);
            if (toCopy == remaining)
            {
                _chunkIndex++;
                _offset = 0;
            }
            else
            {
                _offset += toCopy;
            }

            return ValueTask.FromResult(toCopy);
        }

        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private static async Task<string> ReadAllFramesAsync(PipeReader reader)
    {
        var buffer = new FrameBuffer(reader, LineFrameScanner.Instance);
        var builder = new StringBuilder();
        await foreach (var frameEvent in buffer.ReadFramesAsync(CancellationToken.None))
        {
            if (frameEvent.Kind == FrameEventKind.Frame)
            {
                builder.Append(Encoding.UTF8.GetString(frameEvent.Frame.ToArray())).Append('|');
            }
        }

        return builder.ToString();
    }

    [Fact]
    public async Task 连接并发送_服务器收到原始字节()
    {
        await using var server = await TestTcpDeviceServer.StartAsync();
        var received = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        server.FrameHandler = (frame, _) =>
        {
            received.TrySetResult(frame.Text);
            return Task.CompletedTask;
        };

        await using var session = new TcpSession();
        await session.ConnectAsync("127.0.0.1", server.Port, TimeSpan.FromSeconds(3), CancellationToken.None);
        Assert.True(session.IsConnected);
        await session.SendAsync(Encoding.UTF8.GetBytes("{\"probe\":1}\n"), CancellationToken.None);

        var text = await received.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("{\"probe\":1}", text);
    }

    [Fact]
    public async Task 接收由ReceiveLoop暴露_Input读到数据并更新Health()
    {
        await using var server = await TestTcpDeviceServer.StartAsync();
        using var receiveStarted = new CancellationTokenSource();
        using var loopDone = new CancellationTokenSource();

        await using var session = new TcpSession();
        await session.ConnectAsync("127.0.0.1", server.Port, TimeSpan.FromSeconds(3), CancellationToken.None);
        var receiveLoop = session.RunReceiveLoopAsync(loopDone.Token);
        var framesTask = ReadAllFramesAsync(session.Input);

        await server.WaitForConnectionAsync(1);
        var clientSession = GetSingleSession(server);
        await clientSession.SendFramesAsync(CancellationToken.None, "{\"a\":1}", "{\"b\":2}");

        await TcpTestKit.WaitForAsync(() => session.Health.ReceivedBytes >= Encoding.UTF8.GetByteCount("{\"a\":1}\n{\"b\":2}\n"), context: "接收字节数");
        Assert.True(session.Health.LastReceivedAt.HasValue);

        loopDone.Cancel();
        var frames = await framesTask;
        Assert.Equal("{\"a\":1}|{\"b\":2}|", frames);
        await receiveLoop;
    }

    [Fact]
    public async Task 服务器主动断连_Events收到通知且状态断开()
    {
        await using var server = await TestTcpDeviceServer.StartAsync();
        server.ConnectedHandler = (session, _) =>
        {
            session.Disconnect();
            return Task.CompletedTask;
        };

        await using var session = new TcpSession();
        await session.ConnectAsync("127.0.0.1", server.Port, TimeSpan.FromSeconds(3), CancellationToken.None);
        using var loopCts = new CancellationTokenSource();
        var receiveLoop = session.RunReceiveLoopAsync(loopCts.Token);

        var sessionEvent = await session.Events.ReadAsync(CancellationToken.None);
        Assert.Contains("对端", sessionEvent.Reason);
        await TcpTestKit.WaitForAsync(() => !session.IsConnected, context: "会话断开");
        Assert.False(session.Health.IsConnected);

        loopCts.Cancel();
        await receiveLoop;
    }

    [Fact]
    public async Task 空闲超时_应用层KeepAlive判定断线()
    {
        await using var server = await TestTcpDeviceServer.StartAsync();

        await using var session = new TcpSession(new TcpSessionOptions { IdleTimeout = TimeSpan.FromMilliseconds(400) });
        await session.ConnectAsync("127.0.0.1", server.Port, TimeSpan.FromSeconds(3), CancellationToken.None);
        var receiveLoop = session.RunReceiveLoopAsync(CancellationToken.None);

        var sessionEvent = await session.Events.ReadAsync(CancellationToken.None);
        Assert.Contains("空闲超时", sessionEvent.Reason);
        Assert.False(session.IsConnected);

        await receiveLoop.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task 连接被拒绝_抛ConnectionFailed()
    {
        // 保留独占绑定但不监听，防止并行测试复用已释放端口。
        using var probe = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        probe.ExclusiveAddressUse = true;
        probe.Bind(new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, 0));
        var port = Assert.IsType<System.Net.IPEndPoint>(probe.LocalEndPoint).Port;

        await using var session = new TcpSession();
        var ex = await Assert.ThrowsAsync<DeviceIoException>(
            () => session.ConnectAsync("127.0.0.1", port, TimeSpan.FromSeconds(3), CancellationToken.None).AsTask());
        Assert.Equal(DeviceIoFaultKind.ConnectionFailed, ex.FaultKind);

        // 失败后会话可重试建连（状态回到 Created）。
        Assert.False(session.IsConnected);
    }

    [Fact]
    public async Task 断开后发送_抛Disconnected()
    {
        await using var server = await TestTcpDeviceServer.StartAsync();
        server.ConnectedHandler = (session, _) =>
        {
            session.Disconnect();
            return Task.CompletedTask;
        };

        await using var session = new TcpSession();
        await session.ConnectAsync("127.0.0.1", server.Port, TimeSpan.FromSeconds(3), CancellationToken.None);
        using var loopCts = new CancellationTokenSource();
        var receiveLoop = session.RunReceiveLoopAsync(loopCts.Token);
        await session.Events.ReadAsync(CancellationToken.None);

        var ex = await Assert.ThrowsAsync<DeviceIoException>(
            () => session.SendAsync(Encoding.UTF8.GetBytes("x\n"), CancellationToken.None).AsTask());
        Assert.Equal(DeviceIoFaultKind.Disconnected, ex.FaultKind);
        loopCts.Cancel();
        await receiveLoop;
    }

    [Fact]
    public async Task 注入Stream_粘包半包经ReceiveLoop进入PipeReader()
    {
        var frame = "{\"cmd\":\"read\",\"id\":1,\"payload\":{\"value\":42}}\n"u8.ToArray();
        var third = frame.Length / 3;
        await using var session = new TcpSession(new ScriptedStream(
            [.. frame.Take(third).ToArray()],
            [.. frame.Skip(third).Take(third).ToArray()],
            [.. frame.Skip(2 * third).ToArray()],
            Encoding.UTF8.GetBytes("{\"a\":1}\n{\"a\":2}\n")));
        using var loopCts = new CancellationTokenSource();
        var receiveLoop = session.RunReceiveLoopAsync(loopCts.Token);
        var framesTask = ReadAllFramesAsync(session.Input);

        // EOF（脚本读完）后 ReceiveLoop 通知断线并完成 writer，帧读取随之结束。
        var frames = await framesTask;
        Assert.Equal("{\"cmd\":\"read\",\"id\":1,\"payload\":{\"value\":42}}|{\"a\":1}|{\"a\":2}|", frames);
        await receiveLoop.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task 重复启动接收循环_抛ProtocolError()
    {
        await using var server = await TestTcpDeviceServer.StartAsync();
        await using var session = new TcpSession();
        await session.ConnectAsync("127.0.0.1", server.Port, TimeSpan.FromSeconds(3), CancellationToken.None);
        using var loopCts = new CancellationTokenSource();
        var receiveLoop = session.RunReceiveLoopAsync(loopCts.Token);

        var ex = await Assert.ThrowsAsync<DeviceIoException>(() => session.RunReceiveLoopAsync(CancellationToken.None));
        Assert.Equal(DeviceIoFaultKind.ProtocolError, ex.FaultKind);
        loopCts.Cancel();
        await receiveLoop;
    }

    private static TestDeviceSession GetSingleSession(TestTcpDeviceServer server) =>
        server.Sessions.Count == 1
            ? server.Sessions[0]
            : throw new InvalidOperationException($"期望恰好 1 个会话，实际 {server.Sessions.Count}");
}
