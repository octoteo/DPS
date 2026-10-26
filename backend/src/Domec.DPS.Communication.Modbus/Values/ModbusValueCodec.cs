using System.Globalization;

namespace Domec.DPS.Communication.Modbus.Values;

/// <summary>
/// Modbus 点值类型（与 Binding DataType 名对齐；Bool 仅用于 Coil/DiscreteInput 位区）。
/// </summary>
internal enum ModbusValueType
{
    Bool,
    UInt16,
    Int16,
    UInt32,
    Int32,
    Float32,
    Float64,
    String,
}

/// <summary>
/// 多寄存器值的字序（寄存器内部恒为大端序）：
/// HighLow = 高字在前（默认）；LowHigh = 字交换（低字在前）。
/// </summary>
internal enum ModbusWordOrder
{
    HighLow,
    LowHigh,
}

/// <summary>
/// Modbus 值编解码（独立可单测，文档 #9/#17）：
/// Bool 位提取 / UInt16 / Int16 / UInt32 / Int32 / Float32 / Float64(IEEE754，4 寄存器)；
/// 类型与 RegisterCount 兼容性由 Compile 校验（Bool 不占寄存器、16 位 1 寄存器、32 位 2 寄存器、64 位 4 寄存器）。
/// </summary>
internal static class ModbusValueCodec
{
    /// <summary>默认字序名（未配置 wordOrder 时按 HighLow 处理）。</summary>
    public const string DefaultWordOrderName = "HighLow";

    /// <summary>解析 DataType 名（大小写敏感，与 BindingProfile 注册名一致）。</summary>
    public static bool TryParseType(string? dataType, out ModbusValueType type)
    {
        switch (dataType)
        {
            case "Bool":
                type = ModbusValueType.Bool;
                return true;
            case "UInt16":
                type = ModbusValueType.UInt16;
                return true;
            case "Int16":
                type = ModbusValueType.Int16;
                return true;
            case "UInt32":
                type = ModbusValueType.UInt32;
                return true;
            case "Int32":
                type = ModbusValueType.Int32;
                return true;
            case "Float32":
                type = ModbusValueType.Float32;
                return true;
            case "Float64":
                type = ModbusValueType.Float64;
                return true;
            case "String":
                type = ModbusValueType.String;
                return true;
            default:
                type = default;
                return false;
        }
    }

    /// <summary>解析字序名；null/空白按默认 HighLow。</summary>
    public static bool TryParseWordOrder(string? wordOrder, out ModbusWordOrder order)
    {
        switch (wordOrder)
        {
            case null or "":
                order = ModbusWordOrder.HighLow;
                return true;
            case "HighLow":
                order = ModbusWordOrder.HighLow;
                return true;
            case "LowHigh":
                order = ModbusWordOrder.LowHigh;
                return true;
            default:
                order = default;
                return false;
        }
    }

    /// <summary>类型占用寄存器数：Bool 不占寄存器（位区访问）；16 位 1 寄存器；32 位 2 寄存器；64 位 4 寄存器；String 默认 20 寄存器。</summary>
    public static ushort RegisterCount(ModbusValueType type) => type switch
    {
        ModbusValueType.Bool => 0,
        ModbusValueType.UInt16 or ModbusValueType.Int16 => 1,
        ModbusValueType.UInt32 or ModbusValueType.Int32 or ModbusValueType.Float32 => 2,
        ModbusValueType.Float64 => 4,
        ModbusValueType.String => 20,
        _ => throw new ArgumentOutOfRangeException(nameof(type), $"未知 Modbus 值类型：{type}"),
    };

    /// <summary>按类型编码为寄存器字节序列（大端寄存器 + 字序规则）。</summary>
    public static byte[] Encode(object? value, ModbusValueType type, ModbusWordOrder order)
    {
        ArgumentNullException.ThrowIfNull(value);

        var raw = type switch
        {
            ModbusValueType.UInt16 => UInt16Bytes(Convert.ToUInt16(value, CultureInfo.InvariantCulture)),
            ModbusValueType.Int16 => UInt16Bytes(unchecked((ushort)Convert.ToInt16(value, CultureInfo.InvariantCulture))),
            ModbusValueType.UInt32 => UInt32Bytes(Convert.ToUInt32(value, CultureInfo.InvariantCulture)),
            ModbusValueType.Int32 => UInt32Bytes(unchecked((uint)Convert.ToInt32(value, CultureInfo.InvariantCulture))),
            ModbusValueType.Float32 => UInt32Bytes(BitConverter.SingleToUInt32Bits(Convert.ToSingle(value, CultureInfo.InvariantCulture))),
            ModbusValueType.Float64 => UInt64Bytes(BitConverter.DoubleToUInt64Bits(Convert.ToDouble(value, CultureInfo.InvariantCulture))),
            ModbusValueType.String => StringBytes(Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty, 20),
            ModbusValueType.Bool => throw new ArgumentException("Bool 值以位访问，不经过寄存器编解码", nameof(type)),
            _ => throw new ArgumentOutOfRangeException(nameof(type), $"未知 Modbus 值类型：{type}"),
        };

        return ApplyWordOrder(raw, order);
    }

    /// <summary>按类型编码为寄存器字数组（Invoke 写序列等按字写入的场景）。</summary>
    public static ushort[] EncodeWords(object? value, ModbusValueType type, ModbusWordOrder order)
    {
        var bytes = Encode(value, type, order);
        var words = new ushort[bytes.Length / 2];
        for (var index = 0; index < words.Length; index++)
        {
            words[index] = (ushort)((bytes[index * 2] << 8) | bytes[index * 2 + 1]);
        }

        return words;
    }

    /// <summary>从寄存器字节序列解码值（大端寄存器 + 字序规则）。</summary>
    public static object Decode(ReadOnlySpan<byte> bytes, ModbusValueType type, ModbusWordOrder order)
    {
        var raw = ApplyWordOrder(bytes.ToArray(), order);
        switch (type)
        {
            case ModbusValueType.UInt16:
                return (ushort)((raw[0] << 8) | raw[1]);
            case ModbusValueType.Int16:
                return (short)((raw[0] << 8) | raw[1]);
            case ModbusValueType.UInt32:
                return (uint)((raw[0] << 24) | (raw[1] << 16) | (raw[2] << 8) | raw[3]);
            case ModbusValueType.Int32:
                return (int)((raw[0] << 24) | (raw[1] << 16) | (raw[2] << 8) | raw[3]);
            case ModbusValueType.Float32:
                return BitConverter.UInt32BitsToSingle((uint)((raw[0] << 24) | (raw[1] << 16) | (raw[2] << 8) | raw[3]));
            case ModbusValueType.Float64:
                return BitConverter.UInt64BitsToDouble(
                    ((ulong)raw[0] << 56) | ((ulong)raw[1] << 48) | ((ulong)raw[2] << 40) | ((ulong)raw[3] << 32) |
                    ((ulong)raw[4] << 24) | ((ulong)raw[5] << 16) | ((ulong)raw[6] << 8) | raw[7]);
            case ModbusValueType.String:
                var nullIdx = raw.IndexOf((byte)0);
                var validLength = nullIdx >= 0 ? nullIdx : raw.Length;
                return System.Text.Encoding.ASCII.GetString(raw[..validLength]).TrimEnd();
            case ModbusValueType.Bool:
                throw new ArgumentException("Bool 值以位访问，不经过寄存器编解码", nameof(type));
            default:
                throw new ArgumentOutOfRangeException(nameof(type), $"未知 Modbus 值类型：{type}");
        }
    }

    /// <summary>字序规则：寄存器内部大端不变，LowHigh 对多寄存器值按字反转（4 字节 [W0][W1]→[W1][W0]；8 字节 [W0..W3]→[W3..W0]）。</summary>
    private static byte[] ApplyWordOrder(byte[] bigEndianBytes, ModbusWordOrder order)
    {
        if (order != ModbusWordOrder.LowHigh || bigEndianBytes.Length is not (4 or 8))
        {
            return bigEndianBytes;
        }

        // 字交换（寄存器内部字节序保持大端）：反转整个寄存器序列。
        var result = new byte[bigEndianBytes.Length];
        for (var word = 0; word < bigEndianBytes.Length / 2; word++)
        {
            var source = (bigEndianBytes.Length / 2 - 1 - word) * 2;
            result[word * 2] = bigEndianBytes[source];
            result[word * 2 + 1] = bigEndianBytes[source + 1];
        }

        return result;
    }

    private static byte[] UInt16Bytes(ushort value) => [(byte)(value >> 8), (byte)value];

    private static byte[] UInt32Bytes(uint value) =>
        [(byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value];

    private static byte[] UInt64Bytes(ulong value) =>
    [
        (byte)(value >> 56), (byte)(value >> 48), (byte)(value >> 40), (byte)(value >> 32),
        (byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value,
    ];

    private static byte[] StringBytes(string value, int registerCount)
    {
        var bytes = new byte[registerCount * 2];
        var encoded = System.Text.Encoding.ASCII.GetBytes(value);
        var copyLen = Math.Min(encoded.Length, bytes.Length);
        Array.Copy(encoded, bytes, copyLen);
        return bytes;
    }
}
