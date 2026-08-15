using System.Buffers;
using System.IO.Pipelines;
using System.Text;
using Domec.DPS.Communication.Abstractions.Io;
using Domec.DPS.Communication.Tcp.Framing;

namespace Domec.DPS.Communication.Tcp.Tests;

/// <summary>FrameBuffer + LineFrameScanner：粘包 / 半包 / 空帧 / 超长帧（文档 #58.2）。</summary>
public sealed class FrameBufferTests
{
    private static async Task<string[]> CollectFramesAsync(
        Pipe pipe,
        FrameBufferOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var buffer = new FrameBuffer(pipe.Reader, LineFrameScanner.Instance, options);
        var frames = new List<string>();
        await foreach (var frameEvent in buffer.ReadFramesAsync(cancellationToken))
        {
            if (frameEvent.Kind == FrameEventKind.Frame)
            {
                frames.Add(Encoding.UTF8.GetString(frameEvent.Frame.ToArray()));
            }
            else
            {
                frames.Add($"<oversized:{frameEvent.Frame.Length}>");
            }
        }

        return frames.ToArray();
    }

    [Fact]
    public async Task 粘包_两帧一读_全部产出()
    {
        var pipe = new Pipe();
        var collectTask = CollectFramesAsync(pipe);

        var twoFrames = Encoding.UTF8.GetBytes("{\"a\":1}\n{\"b\":2}\n");
        await pipe.Writer.WriteAsync(twoFrames);
        await pipe.Writer.CompleteAsync();

        var frames = await collectTask;
        Assert.Equal(["{\"a\":1}", "{\"b\":2}"], frames);
    }

    [Fact]
    public async Task 半包_一帧分三段到达_组装完整帧()
    {
        var pipe = new Pipe();
        var collectTask = CollectFramesAsync(pipe);

        var payload = Encoding.UTF8.GetBytes("{\"cmd\":\"read\",\"id\":7,\"payload\":{\"value\":42}}\n");
        var third = payload.Length / 3;
        await pipe.Writer.WriteAsync(payload.AsMemory(0, third));
        await pipe.Writer.FlushAsync();
        await pipe.Writer.WriteAsync(payload.AsMemory(third, third));
        await pipe.Writer.FlushAsync();
        await pipe.Writer.WriteAsync(payload.AsMemory(2 * third));
        await pipe.Writer.CompleteAsync();

        var frames = await collectTask;
        Assert.Equal(["{\"cmd\":\"read\",\"id\":7,\"payload\":{\"value\":42}}"], frames);
    }

    [Fact]
    public async Task 空帧_默认忽略_不影响后续帧()
    {
        var pipe = new Pipe();
        var collectTask = CollectFramesAsync(pipe);

        await pipe.Writer.WriteAsync(Encoding.UTF8.GetBytes("\n\r\n\n{\"cmd\":\"ping\"}\n\n"));
        await pipe.Writer.CompleteAsync();

        var frames = await collectTask;
        Assert.Equal(["{\"cmd\":\"ping\"}"], frames);
    }

    [Fact]
    public async Task 超长完整帧_DropAndReport_丢弃并继续后续帧()
    {
        var pipe = new Pipe();
        var collectTask = CollectFramesAsync(pipe, new FrameBufferOptions { MaxFrameLength = 8 });

        var oversized = Encoding.UTF8.GetBytes(new string('x', 20) + "\n");
        await pipe.Writer.WriteAsync(oversized);
        await pipe.Writer.WriteAsync(Encoding.UTF8.GetBytes("{\"ok\":1}\n"));
        await pipe.Writer.CompleteAsync();

        var frames = await collectTask;
        Assert.Equal(["<oversized:20>", "{\"ok\":1}"], frames);
    }

    [Fact]
    public async Task 超长未完成帧_丢弃缓冲防膨胀()
    {
        // pauseWriterThreshold 强制 reader 先消费第一批（未完成超长残留）再放行后续写入，保证时序确定。
        var pipe = new Pipe(new PipeOptions(pauseWriterThreshold: 16, resumeWriterThreshold: 8));
        var collectTask = CollectFramesAsync(pipe, new FrameBufferOptions { MaxFrameLength = 8 });

        // 无换行的超长残留：触发缓冲丢弃。
        await pipe.Writer.WriteAsync(Encoding.UTF8.GetBytes(new string('y', 30)));
        // 之后正常帧到达（带换行）应被恢复处理。
        await pipe.Writer.WriteAsync(Encoding.UTF8.GetBytes("{\"ok\":1}\n"));
        await pipe.Writer.CompleteAsync();

        var frames = await collectTask;
        Assert.Contains("<oversized:30>", frames);
        Assert.Equal("{\"ok\":1}", frames[^1]);
    }

    [Fact]
    public async Task 超长帧_FailFast_抛DecodeError()
    {
        var pipe = new Pipe();
        var buffer = new FrameBuffer(pipe.Reader, LineFrameScanner.Instance, new FrameBufferOptions
        {
            MaxFrameLength = 8,
            OversizedFramePolicy = OversizedFramePolicy.FailFast,
        });

        await pipe.Writer.WriteAsync(Encoding.UTF8.GetBytes(new string('x', 20) + "\n"));
        await pipe.Writer.FlushAsync();

        var ex = await Assert.ThrowsAsync<DeviceIoException>(async () =>
        {
            await foreach (var _ in buffer.ReadFramesAsync(CancellationToken.None))
            {
            }
        });
        Assert.Equal(DeviceIoFaultKind.DecodeError, ex.FaultKind);
        await pipe.Writer.CompleteAsync();
    }

    [Fact]
    public async Task 流关闭_残缺尾帧丢弃_不产出()
    {
        var pipe = new Pipe();
        var collectTask = CollectFramesAsync(pipe);

        await pipe.Writer.WriteAsync(Encoding.UTF8.GetBytes("{\"complete\":1}\n{\"partial\":"));
        await pipe.Writer.CompleteAsync();

        var frames = await collectTask;
        Assert.Equal(["{\"complete\":1}"], frames);
    }

    [Fact]
    public async Task 取消_正常结束枚举()
    {
        var pipe = new Pipe();
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(200));
        var buffer = new FrameBuffer(pipe.Reader, LineFrameScanner.Instance);

        // 不写数据也不关闭：枚举挂起直到取消。
        var frames = new List<string>();
        await foreach (var frameEvent in buffer.ReadFramesAsync(cts.Token))
        {
            frames.Add(Encoding.UTF8.GetString(frameEvent.Frame.ToArray()));
        }

        Assert.Empty(frames);
        await pipe.Writer.CompleteAsync();
    }

    [Fact]
    public void LineFrameScanner_CRLF容错_去尾部回车()
    {
        var sequence = new ReadOnlySequence<byte>(Encoding.UTF8.GetBytes("frame\r\nnext"));
        Assert.True(LineFrameScanner.Instance.TryScanFrame(ref sequence, out var frame, out var consumed));
        Assert.Equal("frame", Encoding.UTF8.GetString(frame.ToArray()));
        Assert.Equal(7, consumed);
    }

    [Fact]
    public void LineFrameScanner_无换行_需要更多数据()
    {
        var sequence = new ReadOnlySequence<byte>(Encoding.UTF8.GetBytes("incomplete"));
        Assert.False(LineFrameScanner.Instance.TryScanFrame(ref sequence, out var frame, out _));
        Assert.True(frame.IsEmpty);
    }
}
