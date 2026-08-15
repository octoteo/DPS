using Domec.DPS.Communication.Modbus.Mbap;

namespace Domec.DPS.Communication.Modbus.Tests.Mbap;

public sealed class MbapCodecTests
{
    [Fact]
    public void Encode_ProducesMbapHeaderAndPdu()
    {
        var frame = new MbapFrame(0x1234, 0x07, 0x03, new byte[] { 0x00, 0x64, 0x00, 0x02 });

        var bytes = MbapCodec.Encode(frame);

        // TransactionId(2) + ProtocolId=0(2) + Length(2)=UnitId+FC+Data + UnitId + FC + Data
        Assert.Equal(
        [
            0x12, 0x34,             // TransactionId
            0x00, 0x00,             // ProtocolId = 0
            0x00, 0x06,             // Length = UnitId(1) + FC(1) + Data(4)
            0x07,                   // UnitId
            0x03,                   // FunctionCode
            0x00, 0x64, 0x00, 0x02, // PDU Data
        ], bytes);
    }

    [Fact]
    public void Encode_EmptyData_LengthFieldCoversUnitAndFunctionCodeOnly()
    {
        var frame = new MbapFrame(1, 1, 0x06, Array.Empty<byte>());

        var bytes = MbapCodec.Encode(frame);

        Assert.Equal([0x00, 0x01, 0x00, 0x00, 0x00, 0x02, 0x01, 0x06], bytes);
    }

    [Fact]
    public void TryDecode_SingleFrame_ParsesFieldsAndConsumesBuffer()
    {
        var encoded = MbapCodec.Encode(new MbapFrame(0xBEEF, 0x10, 0x10, new byte[] { 0x11, 0x22, 0x33 }));
        ReadOnlyMemory<byte> buffer = encoded;

        Assert.True(MbapCodec.TryDecode(ref buffer, out var frame));
        Assert.Equal((ushort)0xBEEF, frame.TransactionId);
        Assert.Equal((byte)0x10, frame.UnitId);
        Assert.Equal((byte)0x10, frame.FunctionCode);
        Assert.Equal(new byte[] { 0x11, 0x22, 0x33 }, frame.Data.ToArray());
        Assert.Equal(0, buffer.Length);
    }

    [Fact]
    public void TryDecode_TwoFramesInOneBuffer_ParsesBoth()
    {
        var first = MbapCodec.Encode(new MbapFrame(1, 1, 0x03, new byte[] { 0x00, 0x64, 0x00, 0x02 }));
        var second = MbapCodec.Encode(new MbapFrame(2, 1, 0x06, new byte[] { 0x00, 0x0A, 0x12, 0x34 }));
        byte[] concatenated = [.. first, .. second];
        ReadOnlyMemory<byte> buffer = concatenated;

        Assert.True(MbapCodec.TryDecode(ref buffer, out var frame1));
        Assert.Equal((ushort)1, frame1.TransactionId);
        Assert.True(MbapCodec.TryDecode(ref buffer, out var frame2));
        Assert.Equal((ushort)2, frame2.TransactionId);
        Assert.False(MbapCodec.TryDecode(ref buffer, out _));
        Assert.Equal(0, buffer.Length);
    }

    [Fact]
    public void TryDecode_HalfFrame_ReturnsFalseAndDoesNotConsume()
    {
        var encoded = MbapCodec.Encode(new MbapFrame(9, 9, 0x03, new byte[] { 0x00, 0x64, 0x00, 0x02 }));
        ReadOnlyMemory<byte> buffer = encoded.AsMemory(0, encoded.Length - 1);

        Assert.False(MbapCodec.TryDecode(ref buffer, out _));
        Assert.Equal(encoded.Length - 1, buffer.Length);
    }

    [Fact]
    public void TryDecode_OnlyHeader_ReturnsFalse()
    {
        ReadOnlyMemory<byte> buffer = new byte[MbapCodec.HeaderLength - 1];

        Assert.False(MbapCodec.TryDecode(ref buffer, out _));
    }

    [Theory]
    [InlineData(0x00, 0x01)] // Length < 2（连 FC 都不完整）
    [InlineData(0x00, 0xFF)] // Length > 254（超出最大 PDU）
    [InlineData(0xFF, 0xFF)]
    public void TryDecode_InvalidLengthField_Throws(byte lengthHigh, byte lengthLow)
    {
        ReadOnlyMemory<byte> buffer = new byte[]
        {
            0x00, 0x01,             // TransactionId
            0x00, 0x00,             // ProtocolId
            lengthHigh, lengthLow,  // Length（非法）
            0x01, 0x03,             // UnitId + FC
        };

        Assert.Throws<InvalidDataException>(() => MbapCodec.TryDecode(ref buffer, out _));
    }

    [Fact]
    public void TryDecode_NonZeroProtocolId_Throws()
    {
        ReadOnlyMemory<byte> buffer = new byte[] { 0x00, 0x01, 0x00, 0x01, 0x00, 0x02, 0x01, 0x06 };

        Assert.Throws<InvalidDataException>(() => MbapCodec.TryDecode(ref buffer, out _));
    }
}
