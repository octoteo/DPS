using System.Buffers;
using System.IO.Pipelines;
using System.Runtime.CompilerServices;
using Domec.DPS.Communication.Abstractions.Io;

namespace Domec.DPS.Communication.Tcp.Framing;

/// <summary>帧事件种类：正常帧 / 超长帧（已被策略处理，仅用于上层记录）。</summary>
public enum FrameEventKind
{
    /// <summary>正常帧。</summary>
    Frame = 0,

    /// <summary>超长帧（DropAndReport 策略下已丢弃，事件仅携带原始数据供诊断）。</summary>
    OversizedFrame = 1,
}

/// <summary>单帧事件。</summary>
public readonly record struct FrameEvent(FrameEventKind Kind, ReadOnlySequence<byte> Frame);

/// <summary>超长帧处理策略。</summary>
public enum OversizedFramePolicy
{
    /// <summary>丢弃超长帧并报告事件，继续扫描后续帧（默认）。</summary>
    DropAndReport = 0,

    /// <summary>抛出 <see cref="DeviceIoException"/>（DecodeError），由上层决定断线。</summary>
    FailFast = 1,
}

/// <summary>帧组装器选项。</summary>
public sealed record FrameBufferOptions
{
    /// <summary>默认单帧上限（1 MiB）。</summary>
    public const long DefaultMaxFrameLength = 1024 * 1024;

    /// <summary>单帧最大长度（含定界符前的内容）；超过按 <see cref="OversizedFramePolicy"/> 处理。</summary>
    public long MaxFrameLength { get; init; } = DefaultMaxFrameLength;

    /// <summary>超长帧策略。</summary>
    public OversizedFramePolicy OversizedFramePolicy { get; init; } = OversizedFramePolicy.DropAndReport;

    /// <summary>是否忽略空帧（如空行）；默认忽略。</summary>
    public bool IgnoreEmptyFrames { get; init; } = true;

    /// <summary>默认选项。</summary>
    public static FrameBufferOptions Default { get; } = new();
}

/// <summary>
/// 基于 PipeReader 的帧组装器（文档 #26 Frame Buffer）：
/// 处理粘包（一次读出多帧）、半包/拆包（一帧分多段到达）、空帧忽略与超长帧拒绝。
/// 非法帧（超长）产生 <see cref="FrameEventKind.OversizedFrame"/> 事件或按 FailFast 抛
/// <see cref="DeviceIoException"/>（DecodeError）；流完成时残缺尾帧直接丢弃。
/// </summary>
public sealed class FrameBuffer
{
    private readonly PipeReader _reader;
    private readonly IFrameScanner _scanner;
    private readonly FrameBufferOptions _options;

    /// <summary>创建帧组装器。</summary>
    public FrameBuffer(PipeReader reader, IFrameScanner scanner, FrameBufferOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(scanner);

        _reader = reader;
        _scanner = scanner;
        _options = options ?? FrameBufferOptions.Default;
        if (_options.MaxFrameLength < 1)
        {
            throw new DeviceIoException(
                DeviceIoFaultKind.ConfigurationError,
                $"MaxFrameLength 必须为正数（当前 {_options.MaxFrameLength}）");
        }
    }

    /// <summary>
    /// 持续读取并产出帧，直到流完成（writer Complete）或取消。
    /// 取消视为正常结束；FailFast 超长帧抛 <see cref="DeviceIoException"/>（DecodeError）。
    /// </summary>
    public async IAsyncEnumerable<FrameEvent> ReadFramesAsync(
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        try
        {
            while (true)
            {
                ReadResult result;
                try
                {
                    result = await _reader.ReadAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    yield break;
                }

                var buffer = result.Buffer;
                while (true)
                {
                    if (!_scanner.TryScanFrame(ref buffer, out var frame, out var consumed))
                    {
                        // 无完整帧：未完成帧已超限时丢弃整个缓冲防内存膨胀
                        //（行类协议将在下一帧边界自然重新同步）。
                        if (buffer.Length > _options.MaxFrameLength)
                        {
                            if (_options.OversizedFramePolicy == OversizedFramePolicy.FailFast)
                            {
                                throw new DeviceIoException(
                                    DeviceIoFaultKind.DecodeError,
                                    $"未完成帧长度 {buffer.Length} 超过上限 {_options.MaxFrameLength}");
                            }

                            yield return new FrameEvent(FrameEventKind.OversizedFrame, buffer);
                            buffer = buffer.Slice(buffer.End);
                        }

                        break;
                    }

                    buffer = buffer.Slice(consumed);
                    if (frame.IsEmpty && _options.IgnoreEmptyFrames)
                    {
                        continue;
                    }

                    if (frame.Length > _options.MaxFrameLength)
                    {
                        if (_options.OversizedFramePolicy == OversizedFramePolicy.FailFast)
                        {
                            throw new DeviceIoException(
                                DeviceIoFaultKind.DecodeError,
                                $"帧长度 {frame.Length} 超过上限 {_options.MaxFrameLength}");
                        }

                        yield return new FrameEvent(FrameEventKind.OversizedFrame, frame);
                        continue;
                    }

                    yield return new FrameEvent(FrameEventKind.Frame, frame);
                }

                _reader.AdvanceTo(buffer.Start, buffer.End);

                if (result.IsCompleted)
                {
                    // 流结束：残缺尾帧（无完整定界）直接丢弃。
                    yield break;
                }
            }
        }
        finally
        {
            await _reader.CompleteAsync().ConfigureAwait(false);
        }
    }
}
