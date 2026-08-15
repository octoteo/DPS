using System.Buffers;
using System.Text.Json;
using Domec.DPS.Communication.Runtime.Protocols;

namespace Domec.DPS.Communication.Tcp.Codecs;

/// <summary>
/// 编码后的完整帧（含定界符）：
/// Codec 与 framing 配套（如 LineDelimitedJson ↔ 行分帧），EncodedFrame 的字节可直接发送。
/// </summary>
public readonly record struct EncodedFrame(ReadOnlyMemory<byte> Payload);

/// <summary>
/// 解码结果（文档 #26.2 签名风格）：
/// Command = 帧内命令名（LineDelimitedJson 为 "cmd" 字段，设备推送时即 PointBinding.Source）；
/// CorrelationId = 帧内关联 id（null 表示设备主动推送，不关联任何请求）；
/// Payload = 帧内 payload 的 JSON 值；
/// DecodeError 非空表示帧无法解码（非法 JSON/结构，文档 #52 DecodeError）；
/// DeviceError 非空表示设备端报告的错误（文档 #52 RemoteRejected）。
/// </summary>
public sealed record DecodeResult(
    string? Command,
    long? CorrelationId,
    JsonElement? Payload,
    string? DecodeError = null,
    string? DeviceError = null)
{
    /// <summary>帧是否解码成功（无论设备端是否报告错误）。</summary>
    public bool IsDecoded => DecodeError is null;

    /// <summary>构造解码失败结果。</summary>
    public static DecodeResult Failed(string decodeError) => new(null, null, null, decodeError);
}

/// <summary>
/// Custom TCP Codec 契约（文档 #26.2）：
/// Codec 负责协议语义（命令名、payload 结构、关联字段），不含传输/分帧职责。
/// 实现必须无状态（连接间共享）。
/// </summary>
public interface ICustomTcpCodec
{
    /// <summary>Codec 标识（如 "LineDelimitedJson" / "Cognex.Dmcc"），与 ConnectionProfile ExtraOptions 的 codecId 对应。</summary>
    string CodecId { get; }

    /// <summary>编码操作调用（Invoke，文档 #12）：operation binding 的 command 填命令名，自增 id 填关联字段。</summary>
    /// <exception cref="Communication.Abstractions.Io.DeviceIoException">binding 缺少 command（ConfigurationError）或 request 无法序列化（ProtocolError）。</exception>
    EncodedFrame EncodeOperation(CompiledOperationBinding binding, long correlationId, object? request);

    /// <summary>编码读点请求（Read 语义由 Codec 约定为查询命令，如 cmd="read" + source）。</summary>
    /// <exception cref="Communication.Abstractions.Io.DeviceIoException">binding 缺少 Source（ConfigurationError）。</exception>
    EncodedFrame EncodePointRead(CompiledPointBinding binding, long correlationId);

    /// <summary>编码写点请求（Write = Encode + Send，文档 #12）。</summary>
    /// <exception cref="Communication.Abstractions.Io.DeviceIoException">binding 缺少 Source（ConfigurationError）或 value 无法序列化（ProtocolError）。</exception>
    EncodedFrame EncodePointWrite(CompiledPointBinding binding, long correlationId, object? value);

    /// <summary>解码一帧（已由 FrameBuffer 切割、不含定界符）；解码失败以 <see cref="DecodeResult.DecodeError"/> 表达，不抛异常。</summary>
    DecodeResult Decode(ReadOnlySequence<byte> frame);

    /// <summary>从读应答 payload 中提取点位值（LineDelimitedJson 约定：优先 payload.value 字段，否则整个 payload）。</summary>
    object? ExtractReadValue(JsonElement? payload);
}

// TODO_SITE_CONFIRMATION: Cognex.Dmcc 等厂商 Codec 等待现场选型签署后实现（文档 #10/#26.2）。
