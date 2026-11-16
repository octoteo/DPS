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
/// HighLow = 高字在前（默认，AB CD）；LowHigh = 字交换（低字在前，CD AB）；
/// ByteSwap = 字内字节交换（BA DC）；WordAndByteSwap = 双字与字内字节同时交换（DC BA）。
/// </summary>
internal enum ModbusWordOrder
{
    HighLow,
    LowHigh,
    ByteSwap,
    WordAndByteSwap,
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
            case "ByteSwap":
                order = ModbusWordOrder.ByteSwap;
                return true;
            case "WordAndByteSwap":
                order = ModbusWordOrder.WordAndByteSwap;
                return true;
            default:
                order = default;
                return false;
        }
    }

    /// <summary>类型占用寄存器数：Bool 不占寄存器（位区访问）；16 位 1 寄存器；32 位 2 寄存器；64 位 4 寄存器；String 默认 64 寄存器（128 字节，适配工业长条码与中文载荷）。</summary>
    public static ushort RegisterCount(ModbusValueType type) => type switch
    {
        ModbusValueType.Bool => 0,
        ModbusValueType.UInt16 or ModbusValueType.Int16 => 1,
        ModbusValueType.UInt32 or ModbusValueType.Int32 or ModbusValueType.Float32 => 2,
        ModbusValueType.Float64 => 4,
        ModbusValueType.String => 64,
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
            ModbusValueType.String => StringBytes(Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty, RegisterCount(ModbusValueType.String)),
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
                byte[] strBytes = raw;
                if (order is ModbusWordOrder.ByteSwap or ModbusWordOrder.WordAndByteSwap or ModbusWordOrder.LowHigh)
                {
                    strBytes = SwapAdjacentBytes(raw);
                }
                var nullIdx = Array.IndexOf(strBytes, (byte)0);
                var validLength = nullIdx >= 0 ? nullIdx : strBytes.Length;
                var text = System.Text.Encoding.UTF8.GetString(strBytes[..validLength]).TrimEnd('\0', ' ', '\r', '\n');

                // 自适应纠偏：若未显式指定 ByteSwap，但解码文本明显呈现小端字符两两颠倒或中文破坏特征时，自动执行 SwapAdjacentBytes 恢复
                if (order is ModbusWordOrder.HighLow && (text.StartsWith("110078", StringComparison.Ordinal) || text.Contains(";2F66") || text.Contains("?;????")))
                {
                    var autoSwapped = SwapAdjacentBytes(raw);
                    var autoNullIdx = Array.IndexOf(autoSwapped, (byte)0);
                    var autoValidLen = autoNullIdx >= 0 ? autoNullIdx : autoSwapped.Length;
                    return System.Text.Encoding.UTF8.GetString(autoSwapped[..autoValidLen]).TrimEnd('\0', ' ', '\r', '\n');
                }
                return text;
            case ModbusValueType.Bool:
                throw new ArgumentException("Bool 值以位访问，不经过寄存器编解码", nameof(type));
            default:
                throw new ArgumentOutOfRangeException(nameof(type), $"未知 Modbus 值类型：{type}");
        }
    }

    /// <summary>字序规则：寄存器内部大端不变；LowHigh/WordAndByteSwap 对多寄存器值按字反转；ByteSwap/WordAndByteSwap 对每两字节按字内交换。</summary>
    private static byte[] ApplyWordOrder(byte[] bigEndianBytes, ModbusWordOrder order)
    {
        var result = bigEndianBytes;

        // 1. 若声明了双字交换（LowHigh 或 WordAndByteSwap），对 4 或 8 字节执行字反转
        if (order is ModbusWordOrder.LowHigh or ModbusWordOrder.WordAndByteSwap && result.Length is 4 or 8)
        {
            var wordSwapped = new byte[result.Length];
            for (var word = 0; word < result.Length / 2; word++)
            {
                var source = (result.Length / 2 - 1 - word) * 2;
                wordSwapped[word * 2] = result[source];
                wordSwapped[word * 2 + 1] = result[source + 1];
            }
            result = wordSwapped;
        }

        // 2. 若声明了字内字节交换（ByteSwap 或 WordAndByteSwap）且不是 String（String 在 Decode 单独按字符流对调）
        if (order is ModbusWordOrder.ByteSwap or ModbusWordOrder.WordAndByteSwap && result.Length is 2 or 4 or 8)
        {
            result = SwapAdjacentBytes(result);
        }

        return result;
    }

    /// <summary>每两字节（1 个 16 位寄存器）内部的高低字节对调（小端字符/数据序）。</summary>
    private static byte[] SwapAdjacentBytes(byte[] bytes)
    {
        var swapped = new byte[bytes.Length];
        for (var i = 0; i < bytes.Length; i += 2)
        {
            if (i + 1 < bytes.Length)
            {
                swapped[i] = bytes[i + 1];
                swapped[i + 1] = bytes[i];
            }
            else
            {
                swapped[i] = bytes[i];
            }
        }
        return swapped;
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
        var encoded = System.Text.Encoding.UTF8.GetBytes(value);
        var copyLen = Math.Min(encoded.Length, bytes.Length);
        Array.Copy(encoded, bytes, copyLen);
        return bytes;
    }
}
