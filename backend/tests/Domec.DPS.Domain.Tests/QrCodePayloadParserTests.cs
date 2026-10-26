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

    [Fact]
    public void Parse_WhenInputExceeds4096Chars_TruncatesAndParsesSafely()
    {
        // 构造超过 4096 字符的超长输入（5000 字符），首部包含有效条码与重量
        var prefix = "条码:BOX-TRUNCATE-TEST\r\n毛重:15.5\r\n净重:12.0\r\n";
        var hugeText = prefix + new string('A', 5000);

        var result = QrCodePayloadParser.Parse(hugeText);

        Assert.Equal("BOX-TRUNCATE-TEST", result.Barcode);
        Assert.Equal(15.5m, result.GrossWeightKg);
        Assert.Equal(12.0m, result.NetWeightKg);
        Assert.True(result.RawText.Length <= 4096);
    }

    [Theory]
    [InlineData(",,,,;;;|\t\r\n")]
    [InlineData(",,,,,,")]
    [InlineData(";;;;;;")]
    [InlineData("||||||")]
    public void Parse_WhenInputIsOnlyDelimiters_ReturnsEmptyBarcode(string input)
    {
        var result = QrCodePayloadParser.Parse(input);

        Assert.Equal(string.Empty, result.Barcode);
        Assert.Null(result.GrossWeightKg);
        Assert.Null(result.NetWeightKg);
    }

    [Fact]
    public void Parse_WhenInputHasControlCharacters_SanitizesWithoutCrashing()
    {
        // 包含 \0, \u0001 等底层硬件或传输杂质控制字符
        const string rawText = "条码:BOX\0-CTRL\u0001-01\r\n毛重:10.5\t净重:8.5";

        var result = QrCodePayloadParser.Parse(rawText);

        Assert.Equal("BOX-CTRL-01", result.Barcode);
        Assert.Equal(10.5m, result.GrossWeightKg);
        Assert.Equal(8.5m, result.NetWeightKg);
    }

    [Fact]
    public void Parse_WhenBarcodeTagEmptyFollowedByNewline_DoesNotSwallowNextLineTag()
    {
        // 条码标签冒号后为空并立即换行，不应跨行吞掉第二行的毛重标签
        const string rawText = "条码:   \r\n毛重: 10.5\r\n净重: 8.0";

        var result = QrCodePayloadParser.Parse(rawText);

        // 标签匹配为空，回退到非空段切分时应安全处理，且重量依然能正确提取
        Assert.Equal(10.5m, result.GrossWeightKg);
        Assert.Equal(8.0m, result.NetWeightKg);
        Assert.DoesNotContain("毛重", result.Barcode);
    }
}
