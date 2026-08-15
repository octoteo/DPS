using System.Buffers;
using System.Text;
using System.Text.Json;
using Domec.DPS.Communication.Abstractions.Io;
using Domec.DPS.Communication.Runtime.Protocols;

namespace Domec.DPS.Communication.Tcp.Codecs;

/// <summary>
/// 行分隔 JSON 帧 Codec（内置示例，文档 #10/#26.2）：
/// 帧格式 <c>{"cmd":"...","id":&lt;n&gt;,"payload":{...}}\n</c>（id 可缺省 = 设备主动推送）。
/// 约定：
/// 1) 操作调用（Invoke）：cmd = operation binding 的 Command，payload = request 序列化（null 省略）；
/// 2) 读点（Read）：cmd = "read"，payload = {"source": "&lt;Source&gt;"}；应答 payload = {"value": &lt;读取值&gt;}；
/// 3) 写点（Write）：cmd = "write"，payload = {"source": "&lt;Source&gt;", "value": &lt;写入值&gt;}；
/// 4) 设备主动推送（Observe）：无 id，cmd = PointBinding 的 Source，payload = {"value": ...}（无 value 字段时取整个 payload）；
/// 5) 设备错误应答：帧内顶层 "error" 非空字符串（RemoteRejected，文档 #52）。
/// </summary>
public sealed class LineDelimitedJsonCodec : ICustomTcpCodec
{
    /// <summary>Codec 标识。</summary>
    public const string CodecIdValue = "LineDelimitedJson";

    private const string CommandProperty = "cmd";
    private const string CorrelationProperty = "id";
    private const string PayloadProperty = "payload";
    private const string ErrorProperty = "error";
    private const string SourceProperty = "source";
    private const string ValueProperty = "value";

    /// <summary>读点命令名约定。</summary>
    public const string ReadCommand = "read";

    /// <summary>写点命令名约定。</summary>
    public const string WriteCommand = "write";

    /// <inheritdoc />
    public string CodecId => CodecIdValue;

    /// <inheritdoc />
    public EncodedFrame EncodeOperation(CompiledOperationBinding binding, long correlationId, object? request)
    {
        var command = ResolveCommand(binding);
        return WriteFrame(writer =>
        {
            writer.WriteString(CommandProperty, command);
            writer.WriteNumber(CorrelationProperty, correlationId);
            if (request is not null)
            {
                writer.WritePropertyName(PayloadProperty);
                JsonSerializer.Serialize(writer, request);
            }
        });
    }

    /// <inheritdoc />
    public EncodedFrame EncodePointRead(CompiledPointBinding binding, long correlationId)
    {
        var source = ResolveSource(binding);
        return WriteFrame(writer =>
        {
            writer.WriteString(CommandProperty, ReadCommand);
            writer.WriteNumber(CorrelationProperty, correlationId);
            writer.WritePropertyName(PayloadProperty);
            writer.WriteStartObject();
            writer.WriteString(SourceProperty, source);
            writer.WriteEndObject();
        });
    }

    /// <inheritdoc />
    public EncodedFrame EncodePointWrite(CompiledPointBinding binding, long correlationId, object? value)
    {
        var source = ResolveSource(binding);
        return WriteFrame(writer =>
        {
            writer.WriteString(CommandProperty, WriteCommand);
            writer.WriteNumber(CorrelationProperty, correlationId);
            writer.WritePropertyName(PayloadProperty);
            writer.WriteStartObject();
            writer.WriteString(SourceProperty, source);
            writer.WritePropertyName(ValueProperty);
            JsonSerializer.Serialize(writer, value);
            writer.WriteEndObject();
        });
    }

    /// <inheritdoc />
    public object? ExtractReadValue(JsonElement? payload) => ExtractValue(payload);

    /// <inheritdoc />
    public DecodeResult Decode(ReadOnlySequence<byte> frame)
    {
        try
        {
            var reader = new Utf8JsonReader(frame, isFinalBlock: true, state: default);
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject)
            {
                return DecodeResult.Failed("帧不是 JSON 对象");
            }

            string? command = null;
            long? correlationId = null;
            JsonElement? payload = null;
            string? deviceError = null;

            while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
            {
                var propertyName = reader.GetString();
                if (!reader.Read())
                {
                    return DecodeResult.Failed("JSON 属性缺少值");
                }

                switch (propertyName)
                {
                    case CommandProperty:
                        if (reader.TokenType != JsonTokenType.String)
                        {
                            return DecodeResult.Failed("cmd 字段必须是字符串");
                        }

                        command = reader.GetString();
                        break;
                    case CorrelationProperty:
                        if (reader.TokenType != JsonTokenType.Number || !reader.TryGetInt64(out var id))
                        {
                            return DecodeResult.Failed("id 字段必须是整数");
                        }

                        correlationId = id;
                        break;
                    case PayloadProperty:
                        using (var document = JsonDocument.ParseValue(ref reader))
                        {
                            payload = document.RootElement.Clone();
                        }

                        break;
                    case ErrorProperty:
                        if (reader.TokenType != JsonTokenType.String)
                        {
                            return DecodeResult.Failed("error 字段必须是字符串");
                        }

                        deviceError = reader.GetString();
                        break;
                    default:
                        reader.Skip();
                        break;
                }
            }

            if (string.IsNullOrWhiteSpace(command))
            {
                return DecodeResult.Failed("帧缺少 cmd 字段");
            }

            return new DecodeResult(command, correlationId, payload, null, deviceError);
        }
        catch (JsonException ex)
        {
            return DecodeResult.Failed($"非法 JSON：{ex.Message}");
        }
    }

    private static string ResolveCommand(CompiledOperationBinding binding) =>
        !string.IsNullOrWhiteSpace(binding.Entry.Command)
            ? binding.Entry.Command!
            : throw new DeviceIoException(
                DeviceIoFaultKind.ConfigurationError,
                $"CustomTcp 操作 {binding.OperationKey} 缺少 Codec 命令（Command 为空），无法编码");

    private static string ResolveSource(CompiledPointBinding binding) =>
        !string.IsNullOrWhiteSpace(binding.Entry.Source)
            ? binding.Entry.Source!
            : throw new DeviceIoException(
                DeviceIoFaultKind.ConfigurationError,
                $"CustomTcp 点位 {binding.PointKey} 缺少数据源（Source 为空），无法编码");

    private static EncodedFrame WriteFrame(Action<Utf8JsonWriter> writeProperties)
    {
        var buffer = new ArrayBufferWriter<byte>();
        try
        {
            using var writer = new Utf8JsonWriter(buffer);
            writer.WriteStartObject();
            writeProperties(writer);
            writer.WriteEndObject();
            writer.Flush();
            buffer.Write("\n"u8);
            return new EncodedFrame(buffer.WrittenMemory.ToArray());
        }
        catch (Exception ex) when (ex is not DeviceIoException)
        {
            throw new DeviceIoException(
                DeviceIoFaultKind.ProtocolError,
                "CustomTcp 帧编码失败：请求对象无法序列化",
                innerException: ex);
        }
    }

    /// <summary>提取 payload 约定值：优先 payload.value 字段，否则整个 payload；无 payload 返回 null。</summary>
    internal static JsonElement? ExtractValue(JsonElement? payload)
    {
        if (payload is not { } element)
        {
            return null;
        }

        if (element.ValueKind == JsonValueKind.Object &&
            element.TryGetProperty(ValueProperty, out var value))
        {
            return value.Clone();
        }

        return element.Clone();
    }

    /// <summary>把帧内容解码为 UTF-8 文本（诊断用，截断至 maxLength）。</summary>
    internal static string DescribeFrame(ReadOnlySequence<byte> frame, int maxLength = 64)
    {
        Span<byte> prefix = stackalloc byte[Math.Min((int)frame.Length, maxLength)];
        frame.Slice(0, prefix.Length).CopyTo(prefix);
        var text = Encoding.UTF8.GetString(prefix);
        return frame.Length > maxLength ? text + "…" : text;
    }
}
