using Domec.DPS.Domain.Production;
using Xunit;

namespace Domec.DPS.Domain.Tests;

public sealed class QrCodePayloadParserTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   \t  \r\n ")]
    public void Parse_WhenInputIsNullOrWhiteSpace_ReturnsEmptyPayload(string? rawText)
    {
        var result = QrCodePayloadParser.Parse(rawText!);

        Assert.Equal(string.Empty, result.Barcode);
        Assert.Null(result.GrossWeightKg);
        Assert.Null(result.NetWeightKg);
        Assert.False(result.HasGrossWeight);
        Assert.False(result.HasNetWeight);
    }

    [Fact]
    public void Parse_WhenInputIsSingleLinePlainBarcode_ExtractsBarcodeWithoutWeight()
    {
        const string rawText = "BOX202610260001";

        var result = QrCodePayloadParser.Parse(rawText);

        Assert.Equal("BOX202610260001", result.Barcode);
        Assert.Null(result.GrossWeightKg);
        Assert.Null(result.NetWeightKg);
        Assert.False(result.HasGrossWeight);
        Assert.False(result.HasNetWeight);
    }

    [Fact]
    public void Parse_WhenInputIsChineseColonFormatted_ExtractsAllFields()
    {
        const string rawText = "条码：RF2666612381289\r\n毛重：6.60\r\n净重：5.60";

        var result = QrCodePayloadParser.Parse(rawText);

        Assert.Equal("RF2666612381289", result.Barcode);
        Assert.Equal(6.60m, result.GrossWeightKg);
        Assert.Equal(5.60m, result.NetWeightKg);
        Assert.True(result.HasGrossWeight);
        Assert.True(result.HasNetWeight);
    }

    [Fact]
    public void Parse_WhenInputIsEnglishLabelsWithMixedColonsAndSpaces_ExtractsAllFields()
    {
        const string rawText = "Barcode:  RF9988776655  \nGrossWeight : 12.35\nNetWeight: 10.50";

        var result = QrCodePayloadParser.Parse(rawText);

        Assert.Equal("RF9988776655", result.Barcode);
        Assert.Equal(12.35m, result.GrossWeightKg);
        Assert.Equal(10.50m, result.NetWeightKg);
        Assert.True(result.HasGrossWeight);
        Assert.True(result.HasNetWeight);
    }

    [Fact]
    public void Parse_WhenInputUsesShortTags_ExtractsAllFields()
    {
        const string rawText = "SN: BATCH-001-X\nGW: 8.2\nNW: 7.1";

        var result = QrCodePayloadParser.Parse(rawText);

        Assert.Equal("BATCH-001-X", result.Barcode);
        Assert.Equal(8.2m, result.GrossWeightKg);
        Assert.Equal(7.1m, result.NetWeightKg);
        Assert.True(result.HasGrossWeight);
        Assert.True(result.HasNetWeight);
    }

    [Fact]
    public void Parse_WhenWeightsAreZeroOrNegative_TreatsThemAsNull()
    {
        const string rawText = "条码: BOX-ERR\n毛重: 0\n净重: -5.0";

        var result = QrCodePayloadParser.Parse(rawText);

        Assert.Equal("BOX-ERR", result.Barcode);
        Assert.Null(result.GrossWeightKg);
        Assert.Null(result.NetWeightKg);
        Assert.False(result.HasGrossWeight);
        Assert.False(result.HasNetWeight);
    }

    [Fact]
    public void Parse_WhenInputIsSingleLineSemicolonDelimited_ExtractsAllFieldsCleanly()
    {
        const string rawText = "条码:RF2666612381289;毛重:6.6;净重:5.6";

        var result = QrCodePayloadParser.Parse(rawText);

        Assert.Equal("RF2666612381289", result.Barcode);
        Assert.Equal(6.6m, result.GrossWeightKg);
        Assert.Equal(5.6m, result.NetWeightKg);
        Assert.True(result.HasGrossWeight);
        Assert.True(result.HasNetWeight);
    }

    [Fact]
    public void Parse_WhenInputIsSingleLineCommaDelimitedWithUnits_ExtractsAllFieldsCleanly()
    {
        const string rawText = "SN:RF999888777,GW:15.5kg,NW:12.3kg";

        var result = QrCodePayloadParser.Parse(rawText);

        Assert.Equal("RF999888777", result.Barcode);
        Assert.Equal(15.5m, result.GrossWeightKg);
        Assert.Equal(12.3m, result.NetWeightKg);
        Assert.True(result.HasGrossWeight);
        Assert.True(result.HasNetWeight);
    }

    [Fact]
    public void Parse_WhenInputHasNoBarcodeTagButIsSemicolonDelimited_ExtractsFirstSegmentAsBarcode()
    {
        const string rawText = "RF123456789;毛重:7.2;净重:6.1";

        var result = QrCodePayloadParser.Parse(rawText);

        Assert.Equal("RF123456789", result.Barcode);
        Assert.Equal(7.2m, result.GrossWeightKg);
        Assert.Equal(6.1m, result.NetWeightKg);
        Assert.True(result.HasGrossWeight);
        Assert.True(result.HasNetWeight);
    }
}
