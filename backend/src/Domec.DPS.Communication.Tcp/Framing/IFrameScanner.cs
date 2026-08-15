using System.Buffers;

namespace Domec.DPS.Communication.Tcp.Framing;

/// <summary>
/// 帧扫描器：从字节流缓冲头部识别一帧的边界。
/// 实现必须无状态且线程兼容（FrameBuffer 在单消费循环中调用）。
/// </summary>
public interface IFrameScanner
{
    /// <summary>
    /// 尝试从 <paramref name="buffer"/> 头部扫描一帧。
    /// 返回 true 时：<paramref name="frame"/> 为帧内容（不含定界符），<paramref name="consumed"/> 为该帧总消耗字节数（含定界符）；
    /// 返回 false：缓冲中尚无完整帧（需要更多数据）。
    /// 实现不得修改 <paramref name="buffer"/> 的内容，只可 Slice。
    /// </summary>
    bool TryScanFrame(scoped ref ReadOnlySequence<byte> buffer, out ReadOnlySequence<byte> frame, out long consumed);
}

/// <summary>
/// 行分帧（内置实现）：以 '\n' 为帧边界，去掉帧尾 '\r'（容忍 CRLF）。
/// 帧内容为空（空行）时同样返回 true，由 FrameBuffer 按忽略空帧处理。
/// </summary>
public sealed class LineFrameScanner : IFrameScanner
{
    private const byte LineFeed = (byte)'\n';
    private const byte CarriageReturn = (byte)'\r';

    /// <summary>无状态扫描器共享实例。</summary>
    public static LineFrameScanner Instance { get; } = new();

    /// <inheritdoc />
    public bool TryScanFrame(scoped ref ReadOnlySequence<byte> buffer, out ReadOnlySequence<byte> frame, out long consumed)
    {
        var newline = buffer.PositionOf(LineFeed);
        if (newline is null)
        {
            frame = default;
            consumed = 0;
            return false;
        }

        var line = buffer.Slice(0, newline.Value);
        consumed = line.Length + 1;
        if (!line.IsEmpty && EndsWithCarriageReturn(line))
        {
            line = line.Slice(0, line.Length - 1);
        }

        frame = line;
        return true;
    }

    private static bool EndsWithCarriageReturn(in ReadOnlySequence<byte> line)
    {
        Span<byte> last = stackalloc byte[1];
        line.Slice(line.Length - 1).CopyTo(last);
        return last[0] == CarriageReturn;
    }
}
