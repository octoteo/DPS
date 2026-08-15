using Domec.DPS.Communication.Abstractions.Io;

namespace Domec.DPS.Communication.Tcp.Codecs;

/// <summary>
/// Codec Registry（文档 #17 d 类）：CustomTcp CodecId 的注册与解析。
/// 解析失败抛 <see cref="DeviceIoException"/>（ConfigurationError），对应 Binding 编译校验的"Codec 不存在"。
/// </summary>
public sealed class CodecRegistry
{
    private readonly Dictionary<string, ICustomTcpCodec> _codecs = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>已注册的 Codec 标识。</summary>
    public IReadOnlyCollection<string> RegisteredCodecIds => _codecs.Keys.ToArray();

    /// <summary>注册 Codec；CodecId 重复抛 <see cref="ArgumentException"/>。</summary>
    public CodecRegistry Register(ICustomTcpCodec codec)
    {
        ArgumentNullException.ThrowIfNull(codec);

        if (!_codecs.TryAdd(codec.CodecId, codec))
        {
            throw new ArgumentException($"CodecId 重复注册：{codec.CodecId}", nameof(codec));
        }

        return this;
    }

    /// <summary>解析 Codec；未注册抛 <see cref="DeviceIoException"/>（ConfigurationError，文档 #17 d 类）。</summary>
    public ICustomTcpCodec Resolve(string codecId) =>
        TryResolve(codecId, out var codec)
            ? codec
            : throw new DeviceIoException(
                DeviceIoFaultKind.ConfigurationError,
                $"未注册的 CustomTcp Codec：{codecId}（已注册：{string.Join(", ", _codecs.Keys.Order())}）");

    /// <summary>尝试解析 Codec。</summary>
    public bool TryResolve(string codecId, out ICustomTcpCodec codec) =>
        _codecs.TryGetValue(codecId, out codec!);

    /// <summary>创建含内置 LineDelimitedJson Codec 的默认注册表。</summary>
    public static CodecRegistry CreateDefault() => new CodecRegistry().Register(new LineDelimitedJsonCodec());
}
