namespace Domec.DPS.Simulation.Mbap;

/// <summary>
/// MBAP 帧（事务号 + 单元号 + PDU）。Data 为 PDU 功能码之后的数据部分（不含功能码字节）。
/// 自 Communication.Modbus 的 MbapCodec 复制提升（工程规则：Simulation 不引用协议 Driver 项目，
/// 测试项目保留自己的 Fakes，互不共享）。
/// </summary>
public sealed record MbapFrame(
    ushort TransactionId,
    byte UnitId,
    byte FunctionCode,
    ReadOnlyMemory<byte> Data);

/// <summary>MBAP 帧编解码（从站侧子集：编码响应 + 粘包安全解码 + 位打包）。</summary>
public static class SimulationMbapCodec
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
    /// 不足一帧返回 false 且不消费任何字节。ProtocolId 非零或 Length 字段越界视为流损坏抛
    /// <see cref="InvalidDataException"/>（模拟器断开该连接，模拟真实网关行为）。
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
        // PDU 数据必须拷贝：解码缓冲区会被后续接收数据复用。
        var data = buffer.Slice(HeaderLength + 1, length - 2).ToArray();
        buffer = buffer.Slice(totalLength);

        frame = new MbapFrame(transactionId, unitId, functionCode, data);
        return true;
    }

    /// <summary>按 LSB-first 打包位数组（读位响应与写多线圈共用）。</summary>
    public static byte[] PackBits(IReadOnlyList<bool> bits)
    {
        var packed = new byte[(bits.Count + 7) / 8];
        for (var index = 0; index < bits.Count; index++)
        {
            if (bits[index])
            {
                packed[index >> 3] |= (byte)(1 << (index & 7));
            }
        }

        return packed;
    }
}

/// <summary>模拟器支持的功能码与数量上限（与 Modbus Driver 支持子集一致，文档 #9）。</summary>
public static class SimulationModbusFunctionCode
{
    public const byte ReadCoils = 0x01;
    public const byte ReadDiscreteInputs = 0x02;
    public const byte ReadHoldingRegisters = 0x03;
    public const byte ReadInputRegisters = 0x04;
    public const byte WriteSingleCoil = 0x05;
    public const byte WriteSingleRegister = 0x06;
    public const byte WriteMultipleCoils = 0x0F;
    public const byte WriteMultipleRegisters = 0x10;

    /// <summary>异常响应功能码掩码（请求功能码 | 0x80）。</summary>
    public const byte ExceptionMask = 0x80;

    /// <summary>读寄存器单请求最大数量（125 × 2 字节 = 250 字节数据）。</summary>
    public const ushort MaxReadRegisterCount = 125;

    /// <summary>读线圈/离散输入单请求最大数量（2000 位 = 250 字节数据）。</summary>
    public const ushort MaxReadBitCount = 2000;

    /// <summary>写多寄存器单请求最大数量。</summary>
    public const ushort MaxWriteRegisterCount = 123;

    /// <summary>写多线圈单请求最大数量。</summary>
    public const ushort MaxWriteCoilCount = 1968;
}

/// <summary>Modbus 异常码（规范定义子集，供故障注入引用）。</summary>
public static class SimulationModbusExceptionCode
{
    public const byte IllegalFunction = 0x01;
    public const byte IllegalDataAddress = 0x02;
    public const byte IllegalDataValue = 0x03;
    public const byte ServerDeviceFailure = 0x04;
    public const byte Acknowledge = 0x05;
    public const byte ServerDeviceBusy = 0x06;
    public const byte MemoryParityError = 0x08;
    public const byte GatewayPathUnavailable = 0x0A;
    public const byte GatewayTargetFailedToRespond = 0x0B;
}
