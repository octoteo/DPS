namespace Domec.DPS.Communication.Modbus.Mbap;

/// <summary>
/// MBAP 帧（事务号 + 单元号 + PDU）。Data 为 PDU 功能码之后的数据部分（不含功能码字节）。
/// </summary>
internal sealed record MbapFrame(
    ushort TransactionId,
    byte UnitId,
    byte FunctionCode,
    ReadOnlyMemory<byte> Data);

/// <summary>
/// MBAP 帧编解码（文档 #9，自实现协议栈决策：可控请求顺序、事务配对、故障注入可测）。
/// 帧布局：TransactionId(2) + ProtocolId=0(2) + Length(2) + UnitId(1) + FunctionCode(1) + Data；
/// Length = UnitId + FunctionCode + Data 的字节数。
/// </summary>
internal static class MbapCodec
{
    /// <summary>MBAP 头部长度（不含 PDU：TransactionId + ProtocolId + Length + UnitId）。</summary>
    public const int HeaderLength = 7;

    /// <summary>Length 字段下限（UnitId + FunctionCode）。</summary>
    public const int MinLengthField = 2;

    /// <summary>Length 字段上限（UnitId + 最大 253 字节 PDU）。</summary>
    public const int MaxLengthField = 254;

    /// <summary>编码一帧（Data 为 PDU 功能码之后的数据部分）。</summary>
    public static byte[] Encode(in MbapFrame frame)
    {
        var payloadLength = checked(2 + frame.Data.Length); // UnitId + FunctionCode + Data
        var buffer = new byte[HeaderLength - 1 + payloadLength];
        buffer[0] = (byte)(frame.TransactionId >> 8);
        buffer[1] = (byte)frame.TransactionId;
        buffer[2] = 0; // ProtocolId = 0（Modbus 协议）
        buffer[3] = 0;
        buffer[4] = (byte)(payloadLength >> 8);
        buffer[5] = (byte)payloadLength;
        buffer[6] = frame.UnitId;
        buffer[7] = frame.FunctionCode;
        frame.Data.CopyTo(buffer.AsMemory(8));
        return buffer;
    }

    /// <summary>
    /// 粘包安全解码：从 buffer 头部尝试取出一帧，成功则消费（buffer 前移）并返回 true；
    /// 不足一帧返回 false 且不消费任何字节。
    /// ProtocolId 非零或 Length 字段越界视为流损坏，抛 <see cref="InvalidDataException"/>（连接层应断开重建）。
    /// </summary>
    public static bool TryDecode(ref ReadOnlyMemory<byte> buffer, out MbapFrame frame)
    {
        if (buffer.Length < HeaderLength)
        {
            frame = null!;
            return false;
        }

        var header = buffer.Span;
        var protocolId = (ushort)((header[2] << 8) | header[3]);
        if (protocolId != 0)
        {
            throw new InvalidDataException($"MBAP ProtocolId 非法：{protocolId}（Modbus 必须为 0）");
        }

        var length = (ushort)((header[4] << 8) | header[5]);
        if (length is < MinLengthField or > MaxLengthField)
        {
            throw new InvalidDataException($"MBAP Length 字段非法：{length}（合法范围 {MinLengthField}~{MaxLengthField}）");
        }

        var totalLength = HeaderLength - 1 + length;
        if (buffer.Length < totalLength)
        {
            frame = null!;
            return false;
        }

        var transactionId = (ushort)((header[0] << 8) | header[1]);
        var unitId = header[6];
        var functionCode = header[7];
        // PDU 数据必须拷贝：解码缓冲区会被后续接收数据复用。Data 从 FunctionCode 之后开始。
        var data = buffer.Slice(HeaderLength + 1, length - 2).ToArray();
        buffer = buffer.Slice(totalLength);

        frame = new MbapFrame(transactionId, unitId, functionCode, data);
        return true;
    }
}
