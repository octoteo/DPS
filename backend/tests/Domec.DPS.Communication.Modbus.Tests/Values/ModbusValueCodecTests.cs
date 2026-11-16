using Domec.DPS.Communication.Modbus.Values;

namespace Domec.DPS.Communication.Modbus.Tests.Values;

public sealed class ModbusValueCodecTests
{
    [Fact]
    public void RegisterCount_FollowsTypeRegisterLayout()
    {
        Assert.Equal(0, ModbusValueCodec.RegisterCount(ModbusValueType.Bool));
        Assert.Equal(1, ModbusValueCodec.RegisterCount(ModbusValueType.UInt16));
        Assert.Equal(1, ModbusValueCodec.RegisterCount(ModbusValueType.Int16));
        Assert.Equal(2, ModbusValueCodec.RegisterCount(ModbusValueType.UInt32));
        Assert.Equal(2, ModbusValueCodec.RegisterCount(ModbusValueType.Int32));
        Assert.Equal(2, ModbusValueCodec.RegisterCount(ModbusValueType.Float32));
        Assert.Equal(4, ModbusValueCodec.RegisterCount(ModbusValueType.Float64));
        Assert.Equal(64, ModbusValueCodec.RegisterCount(ModbusValueType.String));
    }

    [Theory]
    [InlineData("Bool", "Bool")]
    [InlineData("UInt16", "UInt16")]
    [InlineData("Int16", "Int16")]
    [InlineData("UInt32", "UInt32")]
    [InlineData("Int32", "Int32")]
    [InlineData("Float32", "Float32")]
    [InlineData("Float64", "Float64")]
    [InlineData("String", "String")]
    public void TryParseType_MapsKnownNames(string dataType, string expectedName)
    {
        Assert.True(ModbusValueCodec.TryParseType(dataType, out var type));
        Assert.Equal(expectedName, type.ToString());
    }

    [Theory]
    [InlineData("UInt8")]
    [InlineData("Double")]
    [InlineData("uint16")]
    [InlineData("")]
    public void TryParseType_RejectsUnknownNames(string dataType)
    {
        Assert.False(ModbusValueCodec.TryParseType(dataType, out _));
    }

    [Fact]
    public void TryParseWordOrder_DefaultsToHighLowOnMissingValue()
    {
        Assert.True(ModbusValueCodec.TryParseWordOrder(null, out var fromNull));
        Assert.Equal(ModbusWordOrder.HighLow, fromNull);
        Assert.True(ModbusValueCodec.TryParseWordOrder("", out var fromEmpty));
        Assert.Equal(ModbusWordOrder.HighLow, fromEmpty);
    }

    [Theory]
    [InlineData("HighLow", "HighLow")]
    [InlineData("LowHigh", "LowHigh")]
    [InlineData("ByteSwap", "ByteSwap")]
    [InlineData("WordAndByteSwap", "WordAndByteSwap")]
    public void TryParseWordOrder_MapsKnownNames(string wordOrder, string expectedName)
    {
        Assert.True(ModbusValueCodec.TryParseWordOrder(wordOrder, out var parsed));
        Assert.Equal(expectedName, parsed.ToString());
    }

    [Theory]
    [InlineData("highlow")]
    [InlineData("ABC")]
    public void TryParseWordOrder_RejectsUnknownNames(string wordOrder)
    {
        Assert.False(ModbusValueCodec.TryParseWordOrder(wordOrder, out _));
    }

    [Fact]
    public void Encode_UInt32_HighLow_IsBigEndianWords()
    {
        Assert.Equal([0x12, 0x34, 0x56, 0x78], ModbusValueCodec.Encode(0x12345678u, ModbusValueType.UInt32, ModbusWordOrder.HighLow));
    }

    [Fact]
    public void Encode_UInt32_LowHigh_SwapsWords()
    {
        Assert.Equal([0x56, 0x78, 0x12, 0x34], ModbusValueCodec.Encode(0x12345678u, ModbusValueType.UInt32, ModbusWordOrder.LowHigh));
    }

    [Fact]
    public void Encode_Int32_NegativeValue_UsesTwoComplement()
    {
        // -2 = 0xFFFFFFFE
        Assert.Equal([0xFF, 0xFF, 0xFF, 0xFE], ModbusValueCodec.Encode(-2, ModbusValueType.Int32, ModbusWordOrder.HighLow));
    }

    [Fact]
    public void Encode_Float32_UsesIeee754BigEndian()
    {
        // 3.5f = 0x40600000
        Assert.Equal([0x40, 0x60, 0x00, 0x00], ModbusValueCodec.Encode(3.5f, ModbusValueType.Float32, ModbusWordOrder.HighLow));
        Assert.Equal([0x00, 0x00, 0x40, 0x60], ModbusValueCodec.Encode(3.5f, ModbusValueType.Float32, ModbusWordOrder.LowHigh));
    }

    [Fact]
    public void Encode_Int16_NegativeValue()
    {
        // -300 = 0xFED4
        Assert.Equal([0xFE, 0xD4], ModbusValueCodec.Encode((short)-300, ModbusValueType.Int16, ModbusWordOrder.HighLow));
    }

    [Fact]
    public void Encode_Bool_RejectsRegisterPath()
    {
        Assert.Throws<ArgumentException>(
            () => ModbusValueCodec.Encode(true, ModbusValueType.Bool, ModbusWordOrder.HighLow));
    }

    [Fact]
    public void Decode_UInt32_BothWordOrders()
    {
        var highLow = Assert.IsType<uint>(ModbusValueCodec.Decode([0x12, 0x34, 0x56, 0x78], ModbusValueType.UInt32, ModbusWordOrder.HighLow));
        Assert.Equal(0x12345678u, highLow);
        var lowHigh = Assert.IsType<uint>(ModbusValueCodec.Decode([0x56, 0x78, 0x12, 0x34], ModbusValueType.UInt32, ModbusWordOrder.LowHigh));
        Assert.Equal(0x12345678u, lowHigh);
    }

    [Fact]
    public void Decode_Int32_BothWordOrders()
    {
        var highLow = Assert.IsType<int>(ModbusValueCodec.Decode([0xFF, 0xFF, 0xFF, 0xFE], ModbusValueType.Int32, ModbusWordOrder.HighLow));
        Assert.Equal(-2, highLow);
        var lowHigh = Assert.IsType<int>(ModbusValueCodec.Decode([0xFF, 0xFE, 0xFF, 0xFF], ModbusValueType.Int32, ModbusWordOrder.LowHigh));
        Assert.Equal(-2, lowHigh);
    }

    [Fact]
    public void Decode_Float32_BothWordOrders()
    {
        var highLow = Assert.IsType<float>(ModbusValueCodec.Decode([0x40, 0x60, 0x00, 0x00], ModbusValueType.Float32, ModbusWordOrder.HighLow));
        Assert.Equal(3.5f, highLow);
        var lowHigh = Assert.IsType<float>(ModbusValueCodec.Decode([0x00, 0x00, 0x40, 0x60], ModbusValueType.Float32, ModbusWordOrder.LowHigh));
        Assert.Equal(3.5f, lowHigh);
    }

    [Fact]
    public void Encode_Float64_UsesIeee754BigEndian()
    {
        // 1.25 = 0x3FF4000000000000（4 寄存器，高字在前）
        Assert.Equal(
            [0x3F, 0xF4, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00],
            ModbusValueCodec.Encode(1.25, ModbusValueType.Float64, ModbusWordOrder.HighLow));
        // LowHigh：4 个寄存器整组反转（低字在前）。
        Assert.Equal(
            [0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x3F, 0xF4],
            ModbusValueCodec.Encode(1.25, ModbusValueType.Float64, ModbusWordOrder.LowHigh));
    }

    [Fact]
    public void Decode_Float64_BothWordOrders()
    {
        var highLow = Assert.IsType<double>(ModbusValueCodec.Decode(
            [0x3F, 0xF4, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00], ModbusValueType.Float64, ModbusWordOrder.HighLow));
        Assert.Equal(1.25, highLow);
        var lowHigh = Assert.IsType<double>(ModbusValueCodec.Decode(
            [0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x3F, 0xF4], ModbusValueType.Float64, ModbusWordOrder.LowHigh));
        Assert.Equal(1.25, lowHigh);
    }

    [Fact]
    public void Decode_UInt16_BigEndian()
    {
        var unsigned = Assert.IsType<ushort>(ModbusValueCodec.Decode([0xAB, 0xCD], ModbusValueType.UInt16, ModbusWordOrder.HighLow));
        Assert.Equal((ushort)0xABCD, unsigned);
        var signed = Assert.IsType<short>(ModbusValueCodec.Decode([0xAB, 0xCD], ModbusValueType.Int16, ModbusWordOrder.HighLow));
        Assert.Equal((short)-21555, signed);
    }

    [Fact]
    public void RoundTrip_AllTypes_AllWordOrders()
    {
        foreach (var order in new[] { ModbusWordOrder.HighLow, ModbusWordOrder.LowHigh })
        {
            var u16 = Assert.IsType<ushort>(ModbusValueCodec.Decode(ModbusValueCodec.Encode((ushort)0x1234, ModbusValueType.UInt16, order), ModbusValueType.UInt16, order));
            Assert.Equal((ushort)0x1234, u16);
            var i16 = Assert.IsType<short>(ModbusValueCodec.Decode(ModbusValueCodec.Encode((short)-300, ModbusValueType.Int16, order), ModbusValueType.Int16, order));
            Assert.Equal((short)-300, i16);
            var u32 = Assert.IsType<uint>(ModbusValueCodec.Decode(ModbusValueCodec.Encode(0xDEADBEEFu, ModbusValueType.UInt32, order), ModbusValueType.UInt32, order));
            Assert.Equal(0xDEADBEEFu, u32);
            var i32 = Assert.IsType<int>(ModbusValueCodec.Decode(ModbusValueCodec.Encode(int.MinValue, ModbusValueType.Int32, order), ModbusValueType.Int32, order));
            Assert.Equal(int.MinValue, i32);
            var f32 = Assert.IsType<float>(ModbusValueCodec.Decode(ModbusValueCodec.Encode(-123.75f, ModbusValueType.Float32, order), ModbusValueType.Float32, order));
            Assert.Equal(-123.75f, f32);
            var f64 = Assert.IsType<double>(ModbusValueCodec.Decode(ModbusValueCodec.Encode(-98765.4321, ModbusValueType.Float64, order), ModbusValueType.Float64, order));
            Assert.Equal(-98765.4321, f64);
        }
    }

    [Fact]
    public void EncodeWords_UInt32_SplitsByWordOrder()
    {
        Assert.Equal([0x1234, 0x5678], ModbusValueCodec.EncodeWords(0x12345678u, ModbusValueType.UInt32, ModbusWordOrder.HighLow));
        Assert.Equal([0x5678, 0x1234], ModbusValueCodec.EncodeWords(0x12345678u, ModbusValueType.UInt32, ModbusWordOrder.LowHigh));
    }

    [Fact]
    public void EncodeWords_UInt16_SingleWord()
    {
        Assert.Equal([0x00FF], ModbusValueCodec.EncodeWords((ushort)0x00FF, ModbusValueType.UInt16, ModbusWordOrder.HighLow));
    }

    [Fact]
    public void EncodeDecode_String_Roundtrip()
    {
        var text = "BOX-2026-TEST";
        var encoded = ModbusValueCodec.Encode(text, ModbusValueType.String, ModbusWordOrder.HighLow);
        Assert.Equal(128, encoded.Length);
        var decoded = Assert.IsType<string>(ModbusValueCodec.Decode(encoded, ModbusValueType.String, ModbusWordOrder.HighLow));
        Assert.Equal(text, decoded);
    }

    [Fact]
    public void Decode_String_ByteSwap_And_Utf8_DecodesCorrectly()
    {
        // 模拟海康相机小端字节存储的中文与条码：条码:RF123
        var utf8Bytes = System.Text.Encoding.UTF8.GetBytes("条码:RF123");
        var rawRegisters = new byte[utf8Bytes.Length + (utf8Bytes.Length % 2)];
        Array.Copy(utf8Bytes, rawRegisters, utf8Bytes.Length);

        // 模拟字内两字节在 Modbus 传输时高低颠倒
        var swapped = new byte[rawRegisters.Length];
        for (int i = 0; i < rawRegisters.Length; i += 2)
        {
            swapped[i] = rawRegisters[i + 1];
            swapped[i + 1] = rawRegisters[i];
        }

        var decoded = Assert.IsType<string>(ModbusValueCodec.Decode(swapped, ModbusValueType.String, ModbusWordOrder.ByteSwap));
        Assert.Equal("条码:RF123", decoded);
    }
}
