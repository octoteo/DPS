using Domec.DPS.Domain.Devices;
using Opc.Ua;

namespace Domec.DPS.Communication.OpcUa.Tests;

/// <summary>
/// OpcUaValueConverter 单测（无网络，文档 #58.1：类型转换 + Quality Mapping）。
/// </summary>
public sealed class OpcUaValueConverterTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void BooleanRoundTrip(bool value) => AssertRoundTrip(value, typeof(bool), BuiltInType.Boolean, value);

    [Theory]
    [InlineData(sbyte.MinValue)]
    [InlineData(sbyte.MaxValue)]
    public void SByteRoundTrip(sbyte value) => AssertRoundTrip(value, typeof(sbyte), BuiltInType.SByte, value);

    [Theory]
    [InlineData(byte.MinValue)]
    [InlineData(byte.MaxValue)]
    public void ByteRoundTrip(byte value) => AssertRoundTrip(value, typeof(byte), BuiltInType.Byte, value);

    [Theory]
    [InlineData(short.MinValue)]
    [InlineData(short.MaxValue)]
    public void Int16RoundTrip(short value) => AssertRoundTrip(value, typeof(short), BuiltInType.Int16, value);

    [Theory]
    [InlineData(ushort.MinValue)]
    [InlineData(ushort.MaxValue)]
    public void UInt16RoundTrip(ushort value) => AssertRoundTrip(value, typeof(ushort), BuiltInType.UInt16, value);

    [Theory]
    [InlineData(int.MinValue)]
    [InlineData(0)]
    [InlineData(int.MaxValue)]
    public void Int32RoundTrip(int value) => AssertRoundTrip(value, typeof(int), BuiltInType.Int32, value);

    [Theory]
    [InlineData(uint.MinValue)]
    [InlineData(uint.MaxValue)]
    public void UInt32RoundTrip(uint value) => AssertRoundTrip(value, typeof(uint), BuiltInType.UInt32, value);

    [Theory]
    [InlineData(long.MinValue)]
    [InlineData(long.MaxValue)]
    public void Int64RoundTrip(long value) => AssertRoundTrip(value, typeof(long), BuiltInType.Int64, value);

    [Theory]
    [InlineData(ulong.MinValue)]
    [InlineData(ulong.MaxValue)]
    public void UInt64RoundTrip(ulong value) => AssertRoundTrip(value, typeof(ulong), BuiltInType.UInt64, value);

    [Fact]
    public void FloatRoundTrip()
    {
        const float value = 3.14f;
        var variant = OpcUaValueConverter.ToVariant(value, typeof(float));
        Assert.Equal(BuiltInType.Float, variant.TypeInfo!.BuiltInType);
        Assert.Equal(value, OpcUaValueConverter.ToClrValue(ToDataValue(variant), typeof(float)));
    }

    [Fact]
    public void DoubleRoundTrip()
    {
        const double value = -99.99d;
        var variant = OpcUaValueConverter.ToVariant(value, typeof(double));
        Assert.Equal(BuiltInType.Double, variant.TypeInfo!.BuiltInType);
        Assert.Equal(value, OpcUaValueConverter.ToClrValue(ToDataValue(variant), typeof(double)));
    }

    [Fact]
    public void StringRoundTrip()
    {
        const string value = "Domec-DPS-扫码结果";
        var variant = OpcUaValueConverter.ToVariant(value, typeof(string));
        Assert.Equal(BuiltInType.String, variant.TypeInfo!.BuiltInType);
        Assert.Equal(value, OpcUaValueConverter.ToClrValue(ToDataValue(variant), typeof(string)));
    }

    [Fact]
    public void DateTimeOffsetRoundTripPreservesUtcInstant()
    {
        var value = new DateTimeOffset(2026, 8, 14, 12, 34, 56, 789, TimeSpan.FromHours(8));
        var variant = OpcUaValueConverter.ToVariant(value, typeof(DateTimeOffset));
        Assert.Equal(BuiltInType.DateTime, variant.TypeInfo!.BuiltInType);

        var converted = Assert.IsType<DateTimeOffset>(OpcUaValueConverter.ToClrValue(ToDataValue(variant), typeof(DateTimeOffset)));
        Assert.Equal(value.ToUnixTimeMilliseconds(), converted.ToUnixTimeMilliseconds());
        Assert.Equal(TimeSpan.Zero, converted.Offset);
    }

    [Fact]
    public void NullValueStaysNull()
    {
        var dataValue = new DataValue { Value = Variant.Null, StatusCode = StatusCodes.BadNodeIdUnknown };
        Assert.Null(OpcUaValueConverter.ToClrValue(dataValue, typeof(uint)));
    }

    [Fact]
    public void VariantCarriesCompatibleClrType()
    {
        // 服务端返回 Int64，点位声明 UInt32：按 IConvertible 数值收敛（文档 #17 类型兼容）。
        var dataValue = new DataValue { Value = new Variant(123L), StatusCode = StatusCodes.Good };
        Assert.Equal(123u, OpcUaValueConverter.ToClrValue(dataValue, typeof(uint)));
    }

    [Fact]
    public void ToVariantRejectsMismatchedDateTimeOffset()
    {
        Assert.Throws<InvalidCastException>(() => OpcUaValueConverter.ToVariant("not-a-date", typeof(DateTimeOffset)));
    }

    [Fact]
    public void BuiltInTypeMatrixSupportsDpsPointTypes()
    {
        Assert.True(OpcUaValueConverter.TryGetBuiltInType(typeof(bool), out var boolean));
        Assert.Equal(BuiltInType.Boolean, boolean);
        Assert.True(OpcUaValueConverter.TryGetBuiltInType(typeof(uint), out var uint32));
        Assert.Equal(BuiltInType.UInt32, uint32);
        Assert.True(OpcUaValueConverter.TryGetBuiltInType(typeof(double), out var doubleType));
        Assert.Equal(BuiltInType.Double, doubleType);
        Assert.True(OpcUaValueConverter.TryGetBuiltInType(typeof(string), out var stringType));
        Assert.Equal(BuiltInType.String, stringType);
        Assert.True(OpcUaValueConverter.TryGetBuiltInType(typeof(DateTimeOffset), out var dateTime));
        Assert.Equal(BuiltInType.DateTime, dateTime);
        Assert.True(OpcUaValueConverter.TryGetBuiltInType(typeof(string[]), out var stringArray));
        Assert.Equal(BuiltInType.String, stringArray);
    }

    [Fact]
    public void BuiltInTypeMatrixRejectsUnsupportedTypes()
    {
        Assert.False(OpcUaValueConverter.TryGetBuiltInType(typeof(decimal), out _));
        Assert.False(OpcUaValueConverter.TryGetBuiltInType(typeof(object), out _));
    }

    [Theory]
    [InlineData(StatusCodes.Good, DeviceQuality.Good)]
    [InlineData(0x0030_0000u, DeviceQuality.Good)] // Good* 子状态码（severity 00）
    [InlineData(StatusCodes.Uncertain, DeviceQuality.Uncertain)]
    [InlineData(0x4034_0000u, DeviceQuality.Uncertain)] // Uncertain* 子状态码（severity 01）
    [InlineData(StatusCodes.Bad, DeviceQuality.Bad)]
    [InlineData(StatusCodes.BadNodeIdUnknown, DeviceQuality.Bad)]
    [InlineData(StatusCodes.BadTypeMismatch, DeviceQuality.Bad)]
    [InlineData(0x8FFF_FFFFu, DeviceQuality.Bad)] // Bad* 子状态码（severity 1x）
    public void StatusCodeMapsToQuality(uint statusCode, DeviceQuality expected) =>
        Assert.Equal(expected, OpcUaValueConverter.ToQuality(new StatusCode(statusCode)));

    [Theory]
    [InlineData(StatusCodes.Good, "Good")]
    [InlineData(StatusCodes.BadNodeIdUnknown, "BadNodeIdUnknown")]
    [InlineData(StatusCodes.BadNotWritable, "BadNotWritable")]
    [InlineData(StatusCodes.BadCertificateUntrusted, "BadCertificateUntrusted")]
    [InlineData(StatusCodes.BadTimeout, "BadTimeout")]
    [InlineData(0x8123_4567u, "0x81234567")]
    public void ProtocolStatusCarriesWellKnownNames(uint statusCode, string expected) =>
        Assert.Equal(expected, OpcUaValueConverter.ToProtocolStatus(new StatusCode(statusCode)));

    [Fact]
    public void GoodQualityYieldsNullProtocolStatus()
    {
        Assert.Null(OpcUaValueConverter.ToProtocolStatusIfNotGood(new StatusCode(StatusCodes.Good)));
        Assert.NotNull(OpcUaValueConverter.ToProtocolStatusIfNotGood(new StatusCode(StatusCodes.Bad)));
    }

    [Fact]
    public void SourceTimestampNormalizesMinValueAndKinds()
    {
        Assert.Null(OpcUaValueConverter.ToSourceTimestamp(DateTime.MinValue));

        var unspecified = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Unspecified);
        var normalized = OpcUaValueConverter.ToSourceTimestamp(unspecified);
        Assert.Equal(TimeSpan.Zero, normalized!.Value.Offset);
        Assert.Equal(DateTimeKind.Utc, normalized.Value.UtcDateTime.Kind);

        var local = DateTime.SpecifyKind(unspecified, DateTimeKind.Local);
        var localNormalized = OpcUaValueConverter.ToSourceTimestamp(local);
        Assert.Equal(local.ToUniversalTime(), localNormalized!.Value.UtcDateTime);
    }

    [Fact]
    public void ToVariant_ConvertsInt32ToInt16Variant()
    {
        var variant = OpcUaValueConverter.ToVariant(123, BuiltInType.Int16);
        Assert.NotNull(variant.TypeInfo);
        Assert.Equal(BuiltInType.Int16, variant.TypeInfo.BuiltInType);
        Assert.IsType<short>(variant.Value);
        Assert.Equal((short)123, variant.Value);
    }

    [Fact]
    public void ToVariant_ConvertsDoubleToFloatVariant()
    {
        var variant = OpcUaValueConverter.ToVariant(1200.5, BuiltInType.Float);
        Assert.NotNull(variant.TypeInfo);
        Assert.Equal(BuiltInType.Float, variant.TypeInfo.BuiltInType);
        Assert.IsType<float>(variant.Value);
        Assert.Equal(1200.5f, variant.Value);
    }

    [Fact]
    public void ToVariant_ConvertsInt32ArrayToInt16Array()
    {
        int[] input = [10, 20, 30];
        var variant = OpcUaValueConverter.ToVariant(input, BuiltInType.Int16);
        Assert.NotNull(variant.TypeInfo);
        Assert.Equal(BuiltInType.Int16, variant.TypeInfo.BuiltInType);
        var shortArray = Assert.IsType<short[]>(variant.Value);
        short[] expected = [10, 20, 30];
        Assert.Equal(expected, shortArray);
    }

    private static void AssertRoundTrip(object value, Type clrType, BuiltInType expectedBuiltInType, object expected)
    {
        var variant = OpcUaValueConverter.ToVariant(value, clrType);
        Assert.NotNull(variant.TypeInfo);
        Assert.Equal(expectedBuiltInType, variant.TypeInfo.BuiltInType);

        var roundTripped = OpcUaValueConverter.ToClrValue(ToDataValue(variant), clrType);
        Assert.Equal(expected, roundTripped);
    }

    private static DataValue ToDataValue(Variant variant) => new()
    {
        Value = variant,
        StatusCode = StatusCodes.Good,
        SourceTimestamp = DateTime.UtcNow,
    };
}
