using System.Buffers;
using System.Text;
using System.Text.Json;
using Domec.DPS.Communication.Abstractions.Bindings;
using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Communication.Runtime.Protocols;
using Domec.DPS.Communication.Tcp.Codecs;

namespace Domec.DPS.Communication.Tcp.Tests;

/// <summary>LineDelimitedJsonCodec：Encode/Decode 往返、帧格式约定、非法 JSON → DecodeError。</summary>
public sealed class LineDelimitedJsonCodecTests
{
    private readonly LineDelimitedJsonCodec _codec = new();

    private static CompiledPointBinding PointBinding(string source = "speed") => new(
        "Speed",
        new DevicePointDefinition("Speed", DeviceAccess.ReadWrite, typeof(double)),
        PointBindingEntry.CustomTcp(source),
        source);

    private static CompiledOperationBinding OperationBinding(string command = "do.start") => new(
        "Command.Start",
        new DeviceOperationDefinition("Command.Start", typeof(object), typeof(object)),
        OperationBindingEntry.CustomTcpCommand(command),
        command);

    private static DecodeResult Decode(string frame) =>
        new LineDelimitedJsonCodec().Decode(new ReadOnlySequence<byte>(Encoding.UTF8.GetBytes(frame)));

    [Fact]
    public void CodecId_为LineDelimitedJson()
    {
        Assert.Equal("LineDelimitedJson", _codec.CodecId);
        Assert.Equal("LineDelimitedJson", LineDelimitedJsonCodec.CodecIdValue);
    }

    [Fact]
    public void EncodeOperation_command填cmd_id填关联_request填payload()
    {
        var frame = _codec.EncodeOperation(OperationBinding(), correlationId: 42, request: new { value = true });

        var json = JsonDocument.Parse(Encoding.UTF8.GetString(frame.Payload.Span));
        var root = json.RootElement;
        Assert.Equal("do.start", root.GetProperty("cmd").GetString());
        Assert.Equal(42, root.GetProperty("id").GetInt64());
        Assert.True(root.GetProperty("payload").GetProperty("value").GetBoolean());
    }

    [Fact]
    public void EncodeOperation_null请求_省略payload()
    {
        var frame = _codec.EncodeOperation(OperationBinding(), correlationId: 1, request: null);

        var json = JsonDocument.Parse(Encoding.UTF8.GetString(frame.Payload.Span));
        Assert.Equal("do.start", json.RootElement.GetProperty("cmd").GetString());
        Assert.False(json.RootElement.TryGetProperty("payload", out _));
        // 帧含行定界符。
        Assert.Equal((byte)'\n', frame.Payload.Span[^1]);
    }

    [Fact]
    public void EncodePointRead_cmd为read_payload带source()
    {
        var frame = _codec.EncodePointRead(PointBinding(), correlationId: 3);

        var json = JsonDocument.Parse(Encoding.UTF8.GetString(frame.Payload.Span));
        Assert.Equal("read", json.RootElement.GetProperty("cmd").GetString());
        Assert.Equal(3, json.RootElement.GetProperty("id").GetInt64());
        Assert.Equal("speed", json.RootElement.GetProperty("payload").GetProperty("source").GetString());
    }

    [Fact]
    public void EncodePointWrite_cmd为write_payload带source与value()
    {
        var frame = _codec.EncodePointWrite(PointBinding(), correlationId: 5, value: 1.5);

        var json = JsonDocument.Parse(Encoding.UTF8.GetString(frame.Payload.Span));
        Assert.Equal("write", json.RootElement.GetProperty("cmd").GetString());
        Assert.Equal("speed", json.RootElement.GetProperty("payload").GetProperty("source").GetString());
        Assert.Equal(1.5, json.RootElement.GetProperty("payload").GetProperty("value").GetDouble());
    }

    [Fact]
    public void EncodeOperation_缺Command_抛ConfigurationError()
    {
        var binding = new CompiledOperationBinding(
            "Command.Start",
            new DeviceOperationDefinition("Command.Start", typeof(object), typeof(object)),
            OperationBindingEntry.CustomTcpCommand(""),
            null);

        var ex = Assert.Throws<Domec.DPS.Communication.Abstractions.Io.DeviceIoException>(
            () => _codec.EncodeOperation(binding, 1, null));
        Assert.Equal(Domec.DPS.Communication.Abstractions.Io.DeviceIoFaultKind.ConfigurationError, ex.FaultKind);
    }

    [Fact]
    public void EncodePointRead_缺Source_抛ConfigurationError()
    {
        var binding = new CompiledPointBinding(
            "Speed",
            new DevicePointDefinition("Speed", DeviceAccess.ReadWrite, typeof(double)),
            PointBindingEntry.CustomTcp(""),
            null);

        var ex = Assert.Throws<Domec.DPS.Communication.Abstractions.Io.DeviceIoException>(
            () => _codec.EncodePointRead(binding, 1));
        Assert.Equal(Domec.DPS.Communication.Abstractions.Io.DeviceIoFaultKind.ConfigurationError, ex.FaultKind);
    }

    [Fact]
    public void Decode_正常响应帧_解出cmd_id_payload()
    {
        var decoded = Decode("{\"cmd\":\"read\",\"id\":9,\"payload\":{\"value\":12.5}}");

        Assert.True(decoded.IsDecoded);
        Assert.Equal("read", decoded.Command);
        Assert.Equal(9, decoded.CorrelationId);
        Assert.Equal(12.5, decoded.Payload!.Value.GetProperty("value").GetDouble());
        Assert.Null(decoded.DeviceError);
    }

    [Fact]
    public void Decode_无id帧_视为设备主动推送()
    {
        var decoded = Decode("{\"cmd\":\"status.running\",\"payload\":{\"value\":true}}");

        Assert.True(decoded.IsDecoded);
        Assert.Equal("status.running", decoded.Command);
        Assert.Null(decoded.CorrelationId);
    }

    [Fact]
    public void Decode_带error字段_设备错误保留原文()
    {
        var decoded = Decode("{\"cmd\":\"do.start\",\"id\":4,\"error\":\"E01_NOT_READY\"}");

        Assert.True(decoded.IsDecoded);
        Assert.Equal("E01_NOT_READY", decoded.DeviceError);
    }

    [Fact]
    public void Decode_非法JSON_DecodeError()
    {
        var decoded = Decode("not-json-at-all");

        Assert.False(decoded.IsDecoded);
        Assert.Contains("非法 JSON", decoded.DecodeError);
    }

    [Theory]
    [InlineData("[1,2,3]")]
    [InlineData("\"string\"")]
    [InlineData("null")]
    public void Decode_非对象JSON_DecodeError(string frame)
    {
        Assert.False(Decode(frame).IsDecoded);
    }

    [Fact]
    public void Decode_缺少cmd字段_DecodeError()
    {
        Assert.False(Decode("{\"id\":1}").IsDecoded);
    }

    [Fact]
    public void Decode_id非数字_DecodeError()
    {
        Assert.False(Decode("{\"cmd\":\"read\",\"id\":\"abc\"}").IsDecoded);
    }

    [Fact]
    public void EncodeDecode_往返等价()
    {
        var frame = _codec.EncodePointWrite(PointBinding("weight"), correlationId: 77, value: 3.25);
        var body = Encoding.UTF8.GetString(frame.Payload.Span).TrimEnd('\n', '\r');

        var decoded = _codec.Decode(new ReadOnlySequence<byte>(Encoding.UTF8.GetBytes(body)));

        Assert.True(decoded.IsDecoded);
        Assert.Equal("write", decoded.Command);
        Assert.Equal(77, decoded.CorrelationId);
        Assert.Equal("weight", decoded.Payload!.Value.GetProperty("source").GetString());
        Assert.Equal(3.25, decoded.Payload.Value.GetProperty("value").GetDouble());
    }
}
