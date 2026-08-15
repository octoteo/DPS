namespace Domec.DPS.Communication.Modbus.Mbap;

/// <summary>
/// 请求 PDU 构造与响应 PDU 解析（FC 01/02/03/04/05/06/0F/10，文档 #9）。
/// 解析侧统一先识别异常响应（功能码|0x80），再校验回显结构与长度。
/// </summary>
internal static class MbapRequests
{
    /// <summary>构造读线圈请求（FC 01）。</summary>
    public static byte[] BuildReadCoils(ushort startAddress, ushort quantity) =>
        BuildRead(ModbusFunctionCode.ReadCoils, startAddress, quantity, ModbusFunctionCode.MaxReadBitCount);

    /// <summary>构造读离散输入请求（FC 02）。</summary>
    public static byte[] BuildReadDiscreteInputs(ushort startAddress, ushort quantity) =>
        BuildRead(ModbusFunctionCode.ReadDiscreteInputs, startAddress, quantity, ModbusFunctionCode.MaxReadBitCount);

    /// <summary>构造读保持寄存器请求（FC 03）。</summary>
    public static byte[] BuildReadHoldingRegisters(ushort startAddress, ushort quantity) =>
        BuildRead(ModbusFunctionCode.ReadHoldingRegisters, startAddress, quantity, ModbusFunctionCode.MaxReadRegisterCount);

    /// <summary>构造读输入寄存器请求（FC 04）。</summary>
    public static byte[] BuildReadInputRegisters(ushort startAddress, ushort quantity) =>
        BuildRead(ModbusFunctionCode.ReadInputRegisters, startAddress, quantity, ModbusFunctionCode.MaxReadRegisterCount);

    /// <summary>构造写单线圈请求（FC 05）：ON = 0xFF00，OFF = 0x0000。</summary>
    public static byte[] BuildWriteSingleCoil(ushort address, bool value)
    {
        var data = new byte[4];
        WriteUInt16(data, 0, address);
        WriteUInt16(data, 2, value ? (ushort)0xFF00 : (ushort)0x0000);
        return data;
    }

    /// <summary>构造写单寄存器请求（FC 06）。</summary>
    public static byte[] BuildWriteSingleRegister(ushort address, ushort value)
    {
        var data = new byte[4];
        WriteUInt16(data, 0, address);
        WriteUInt16(data, 2, value);
        return data;
    }

    /// <summary>构造写多线圈请求（FC 0F）：位按 LSB-first 打包。</summary>
    public static byte[] BuildWriteMultipleCoils(ushort startAddress, IReadOnlyList<bool> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        if (values.Count is < 1 or > ModbusFunctionCode.MaxWriteCoilCount)
        {
            throw new ArgumentOutOfRangeException(nameof(values), $"写线圈数量必须在 1~{ModbusFunctionCode.MaxWriteCoilCount}，实际 {values.Count}");
        }

        var packed = PackBits(values);
        var data = new byte[5 + packed.Length];
        WriteUInt16(data, 0, startAddress);
        WriteUInt16(data, 2, (ushort)values.Count);
        data[4] = (byte)packed.Length;
        packed.CopyTo(data, 5);
        return data;
    }

    /// <summary>构造写多寄存器请求（FC 10）：words 按大端序展开。</summary>
    public static byte[] BuildWriteMultipleRegisters(ushort startAddress, IReadOnlyList<ushort> words)
    {
        ArgumentNullException.ThrowIfNull(words);
        if (words.Count is < 1 or > ModbusFunctionCode.MaxWriteRegisterCount)
        {
            throw new ArgumentOutOfRangeException(nameof(words), $"写寄存器数量必须在 1~{ModbusFunctionCode.MaxWriteRegisterCount}，实际 {words.Count}");
        }

        var data = new byte[5 + words.Count * 2];
        WriteUInt16(data, 0, startAddress);
        WriteUInt16(data, 2, (ushort)words.Count);
        data[4] = (byte)(words.Count * 2);
        for (var index = 0; index < words.Count; index++)
        {
            WriteUInt16(data, 5 + index * 2, words[index]);
        }

        return data;
    }

    /// <summary>若为异常响应（功能码|0x80）抛 <see cref="ModbusExceptionResponseException"/>；返回 true 表示是本请求的异常。</summary>
    public static bool ThrowIfExceptionResponse(in MbapFrame frame, byte requestFunctionCode)
    {
        if (frame.FunctionCode != (byte)(requestFunctionCode | ModbusFunctionCode.ExceptionMask))
        {
            return false;
        }

        if (frame.Data.Length < 1)
        {
            throw new ModbusResponseFormatException("异常响应缺少异常码字节");
        }

        throw new ModbusExceptionResponseException(frame.Data.Span[0]);
    }

    /// <summary>解析读位响应（FC 01/02）：返回 LSB-first 解包的位数组。</summary>
    public static bool[] ParseReadBitsResponse(in MbapFrame frame, byte requestFunctionCode, ushort expectedCount)
    {
        ValidateReadResponseHeader(frame, requestFunctionCode, expectedCount, expectedBytes: (ushort)((expectedCount + 7) / 8));
        var payload = frame.Data.Span;
        var bits = new bool[expectedCount];
        for (var index = 0; index < expectedCount; index++)
        {
            bits[index] = (payload[1 + (index >> 3)] >> (index & 7) & 1) != 0;
        }

        return bits;
    }

    /// <summary>解析读寄存器响应（FC 03/04）：返回大端序字数组。</summary>
    public static ushort[] ParseReadRegistersResponse(in MbapFrame frame, byte requestFunctionCode, ushort expectedCount)
    {
        ValidateReadResponseHeader(frame, requestFunctionCode, expectedCount, expectedBytes: (ushort)(expectedCount * 2));
        var payload = frame.Data.Span;
        var words = new ushort[expectedCount];
        for (var index = 0; index < expectedCount; index++)
        {
            words[index] = (ushort)((payload[1 + index * 2] << 8) | payload[2 + index * 2]);
        }

        return words;
    }

    /// <summary>解析写单请求响应（FC 05/06）：校验地址与值完整回显，返回写入值。</summary>
    public static ushort ParseWriteSingleResponse(in MbapFrame frame, byte requestFunctionCode, ushort expectedAddress)
    {
        ValidateNonExceptionResponse(frame, requestFunctionCode);
        if (frame.Data.Length != 4)
        {
            throw new ModbusResponseFormatException($"写单响应长度非法：期望 4，实际 {frame.Data.Length}");
        }

        var payload = frame.Data.Span;
        var address = ReadUInt16(payload, 0);
        if (address != expectedAddress)
        {
            throw new ModbusResponseFormatException($"写单响应地址不回显：请求 {expectedAddress}，响应 {address}");
        }

        return ReadUInt16(payload, 2);
    }

    /// <summary>解析写多请求响应（FC 0F/10）：校验起始地址与数量完整回显。</summary>
    public static void ParseWriteMultipleResponse(in MbapFrame frame, byte requestFunctionCode, ushort expectedAddress, ushort expectedCount)
    {
        ValidateNonExceptionResponse(frame, requestFunctionCode);
        if (frame.Data.Length != 4)
        {
            throw new ModbusResponseFormatException($"写多响应长度非法：期望 4，实际 {frame.Data.Length}");
        }

        var payload = frame.Data.Span;
        var address = ReadUInt16(payload, 0);
        var count = ReadUInt16(payload, 2);
        if (address != expectedAddress || count != expectedCount)
        {
            throw new ModbusResponseFormatException($"写多响应不回显：请求 ({expectedAddress},{expectedCount})，响应 ({address},{count})");
        }
    }

    /// <summary>按 LSB-first 打包位数组（写多线圈与测试从站共用）。</summary>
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

    private static byte[] BuildRead(byte functionCode, ushort startAddress, ushort quantity, ushort maxQuantity)
    {
        if (quantity < 1 || quantity > maxQuantity)
        {
            throw new ArgumentOutOfRangeException(nameof(quantity), $"读取数量必须在 1~{maxQuantity}，实际 {quantity}");
        }

        if (startAddress + quantity > 0x10000)
        {
            throw new ArgumentOutOfRangeException(nameof(startAddress), $"读取范围越界：{startAddress}+{quantity} > 65536");
        }

        var data = new byte[4];
        WriteUInt16(data, 0, startAddress);
        WriteUInt16(data, 2, quantity);
        return data;
    }

    private static void ValidateReadResponseHeader(in MbapFrame frame, byte requestFunctionCode, ushort expectedCount, ushort expectedBytes)
    {
        ValidateNonExceptionResponse(frame, requestFunctionCode);
        var payload = frame.Data.Span;
        if (payload.Length < 1)
        {
            throw new ModbusResponseFormatException("读响应缺少 ByteCount 字节");
        }

        var byteCount = payload[0];
        if (byteCount != expectedBytes || payload.Length != 1 + byteCount)
        {
            throw new ModbusResponseFormatException(
                $"读响应数据长度不匹配：期望 {expectedBytes} 字节（{expectedCount} 单位），实际声明 {byteCount}、帧内 {payload.Length - 1}");
        }
    }

    private static void ValidateNonExceptionResponse(in MbapFrame frame, byte requestFunctionCode)
    {
        if (frame.FunctionCode == (byte)(requestFunctionCode | ModbusFunctionCode.ExceptionMask))
        {
            // 调用方未先走 ThrowIfExceptionResponse 的兜底路径。
            throw new ModbusResponseFormatException("异常响应应先经 ThrowIfExceptionResponse 解析");
        }

        if (frame.FunctionCode != requestFunctionCode)
        {
            throw new ModbusResponseFormatException($"响应功能码不匹配：请求 0x{requestFunctionCode:X2}，响应 0x{frame.FunctionCode:X2}");
        }
    }

    private static void WriteUInt16(byte[] buffer, int offset, ushort value)
    {
        buffer[offset] = (byte)(value >> 8);
        buffer[offset + 1] = (byte)value;
    }

    private static ushort ReadUInt16(ReadOnlySpan<byte> buffer, int offset) =>
        (ushort)((buffer[offset] << 8) | buffer[offset + 1]);
}
