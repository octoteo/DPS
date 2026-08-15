using Domec.DPS.Communication.Modbus.Mbap;

namespace Domec.DPS.Communication.Modbus.Tests.Mbap;

public sealed class MbapRequestsTests
{
    [Fact]
    public void BuildReadCoils_ProducesGoldenPdu()
    {
        Assert.Equal([0x00, 0x64, 0x00, 0x0A], MbapRequests.BuildReadCoils(100, 10));
    }

    [Fact]
    public void BuildReadDiscreteInputs_ProducesGoldenPdu()
    {
        Assert.Equal([0x01, 0x00, 0x00, 0x08], MbapRequests.BuildReadDiscreteInputs(0x0100, 8));
    }

    [Fact]
    public void BuildReadHoldingRegisters_ProducesGoldenPdu()
    {
        Assert.Equal([0x00, 0x64, 0x00, 0x04], MbapRequests.BuildReadHoldingRegisters(100, 4));
    }

    [Fact]
    public void BuildReadInputRegisters_ProducesGoldenPdu()
    {
        Assert.Equal([0x03, 0xE8, 0x00, 0x7D], MbapRequests.BuildReadInputRegisters(1000, 125));
    }

    [Fact]
    public void BuildWriteSingleCoil_ProducesOnOffValues()
    {
        Assert.Equal([0x00, 0x05, 0xFF, 0x00], MbapRequests.BuildWriteSingleCoil(5, true));
        Assert.Equal([0x00, 0x05, 0x00, 0x00], MbapRequests.BuildWriteSingleCoil(5, false));
    }

    [Fact]
    public void BuildWriteSingleRegister_ProducesGoldenPdu()
    {
        Assert.Equal([0x00, 0x0A, 0x12, 0x34], MbapRequests.BuildWriteSingleRegister(10, 0x1234));
    }

    [Fact]
    public void BuildWriteMultipleCoils_PacksBitsLsbFirst()
    {
        // start=19 count=3 byteCount=1 packed: bit0|bit2 = 0x05
        Assert.Equal([0x00, 0x13, 0x00, 0x03, 0x01, 0x05], MbapRequests.BuildWriteMultipleCoils(19, [true, false, true]));
    }

    [Fact]
    public void BuildWriteMultipleRegisters_ProducesGoldenPdu()
    {
        Assert.Equal([0x00, 0x64, 0x00, 0x02, 0x04, 0x11, 0x11, 0x22, 0x22], MbapRequests.BuildWriteMultipleRegisters(100, [0x1111, 0x2222]));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(126)]
    public void BuildReadRegisters_RejectsOutOfRangeQuantity(ushort quantity)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => MbapRequests.BuildReadHoldingRegisters(0, quantity));
    }

    [Fact]
    public void BuildReadCoils_RejectsOutOfRangeQuantity()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => MbapRequests.BuildReadCoils(0, 2001));
    }

    [Fact]
    public void BuildRead_RejectsAddressOverflow()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => MbapRequests.BuildReadHoldingRegisters(65535, 2));
    }

    [Fact]
    public void ParseReadRegistersResponse_UnpacksBigEndianWords()
    {
        var frame = new MbapFrame(1, 1, 0x03, new byte[] { 0x04, 0x12, 0x34, 0x56, 0x78 });

        var words = MbapRequests.ParseReadRegistersResponse(frame, 0x03, 2);

        Assert.Equal([0x1234, 0x5678], words);
    }

    [Fact]
    public void ParseReadBitsResponse_UnpacksPackedBits()
    {
        // 16 位：byte0=0x05（bit0/bit2）、byte1=0x03（bit8/bit9）
        var frame = new MbapFrame(1, 1, 0x01, new byte[] { 0x02, 0x05, 0x03 });

        var bits = MbapRequests.ParseReadBitsResponse(frame, 0x01, 16);

        Assert.True(bits[0]);
        Assert.False(bits[1]);
        Assert.True(bits[2]);
        Assert.True(bits[8]);
        Assert.True(bits[9]);
        Assert.False(bits[15]);
    }

    [Fact]
    public void ParseReadResponse_RejectsByteCountMismatch()
    {
        var frame = new MbapFrame(1, 1, 0x03, new byte[] { 0x03, 0x12, 0x34, 0x56 });

        Assert.Throws<ModbusResponseFormatException>(
            () => MbapRequests.ParseReadRegistersResponse(frame, 0x03, 2));
    }

    [Fact]
    public void ParseReadResponse_RejectsFunctionCodeMismatch()
    {
        var frame = new MbapFrame(1, 1, 0x04, new byte[] { 0x04, 0x12, 0x34, 0x56, 0x78 });

        Assert.Throws<ModbusResponseFormatException>(
            () => MbapRequests.ParseReadRegistersResponse(frame, 0x03, 2));
    }

    [Fact]
    public void ThrowIfExceptionResponse_ThrowsWithExceptionCode()
    {
        var frame = new MbapFrame(1, 1, 0x83, new byte[] { 0x02 });

        var exception = Assert.Throws<ModbusExceptionResponseException>(
            () => MbapRequests.ThrowIfExceptionResponse(frame, 0x03));

        Assert.Equal((byte)0x02, exception.ExceptionCode);
        Assert.Equal("ModbusException:0x02 IllegalDataAddress", exception.Message);
    }

    [Fact]
    public void ThrowIfExceptionResponse_ReturnsFalseForNormalResponse()
    {
        var frame = new MbapFrame(1, 1, 0x03, new byte[] { 0x04, 0x12, 0x34, 0x56, 0x78 });

        Assert.False(MbapRequests.ThrowIfExceptionResponse(frame, 0x03));
    }

    [Fact]
    public void ParseWriteSingleResponse_ValidatesEcho()
    {
        var frame = new MbapFrame(1, 1, 0x06, new byte[] { 0x00, 0x0A, 0x12, 0x34 });

        Assert.Equal((ushort)0x1234, MbapRequests.ParseWriteSingleResponse(frame, 0x06, 10));

        var mismatched = new MbapFrame(1, 1, 0x06, new byte[] { 0x00, 0x0B, 0x12, 0x34 });
        Assert.Throws<ModbusResponseFormatException>(
            () => MbapRequests.ParseWriteSingleResponse(mismatched, 0x06, 10));
    }

    [Fact]
    public void ParseWriteMultipleResponse_ValidatesEcho()
    {
        var frame = new MbapFrame(1, 1, 0x10, new byte[] { 0x00, 0x64, 0x00, 0x02 });

        MbapRequests.ParseWriteMultipleResponse(frame, 0x10, 100, 2);

        var mismatched = new MbapFrame(1, 1, 0x10, new byte[] { 0x00, 0x64, 0x00, 0x03 });
        Assert.Throws<ModbusResponseFormatException>(
            () => MbapRequests.ParseWriteMultipleResponse(mismatched, 0x10, 100, 2));
    }
}
