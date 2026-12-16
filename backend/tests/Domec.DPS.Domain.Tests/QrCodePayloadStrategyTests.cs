using System.Globalization;
using Domec.DPS.Domain.Production;
using Xunit;

namespace Domec.DPS.Domain.Tests;

/// <summary>
/// Feature 7: 二维码载荷策略化解耦与元数据扩展测试套件。
/// </summary>
public sealed class QrCodePayloadStrategyTests
{
    [Fact]
    public void Parse_StandardMultiLineTags_ExtractsAllMetadataFieldsCorrectly()
    {
        // Arrange
        var raw = """
            条码:BOX-2026-X01
            毛重:15.5
            净重:14.2
            批号:LOT-20261026-A
            产线:LINE-03
            生产日期:2026-10-26T08:30:00Z
            班次:甲班
            检验员:OP-88
            """;

        // Act
        var payload = QrCodePayloadParser.Parse(raw);

        // Assert
        Assert.Equal("BOX-2026-X01", payload.Barcode);
        Assert.Equal(15.5m, payload.GrossWeightKg);
        Assert.Equal(14.2m, payload.NetWeightKg);
        Assert.True(payload.HasGrossWeight);
        Assert.True(payload.HasNetWeight);
        Assert.Equal("LOT-20261026-A", payload.LotNumber);
        Assert.Equal("LINE-03", payload.LineCode);
        Assert.NotNull(payload.ProducedAt);
        Assert.Equal(DateTimeOffset.Parse("2026-10-26T08:30:00Z", CultureInfo.InvariantCulture), payload.ProducedAt);
        Assert.Equal("甲班", payload.Metadata["班次"]);
        Assert.Equal("OP-88", payload.Metadata["检验员"]);
        Assert.Equal(raw.Trim(), payload.RawText);
    }

    [Theory]
    [InlineData("BOX-CSV-001,12.5,10.2", "BOX-CSV-001", 12.5, 10.2)]
    [InlineData("BOX-CN-002，8.8，7.6", "BOX-CN-002", 8.8, 7.6)]
    [InlineData("BOX-TSV-003\t20.0\t18.5", "BOX-TSV-003", 20.0, 18.5)]
    [InlineData("BOX-SEMI-004;6.6;5.5", "BOX-SEMI-004", 6.6, 5.5)]
    [InlineData("BOX-PIPE-005|30.5|28.0", "BOX-PIPE-005", 30.5, 28.0)]
    public void Parse_DelimiterSeparated_ExtractsBarcodeAndWeightsWithoutTagPollution(
        string raw,
        string expectedBarcode,
        decimal expectedGross,
        decimal expectedNet)
    {
        // Act
        var payload = QrCodePayloadParser.Parse(raw);

        // Assert
        Assert.Equal(expectedBarcode, payload.Barcode);
        Assert.Equal(expectedGross, payload.GrossWeightKg);
        Assert.Equal(expectedNet, payload.NetWeightKg);
        Assert.True(payload.HasGrossWeight);
        Assert.True(payload.HasNetWeight);
    }

    [Fact]
    public void Parse_DelimiterWithKeyValuePairs_ExtractsLotAndLineMetadata()
    {
        // Arrange
        var raw = "BOX-CSV-ADV,18.0,16.5,Lot=BATCH-888,Line=PACK-01,Shift=Night";

        // Act
        var payload = QrCodePayloadParser.Parse(raw);

        // Assert
        Assert.Equal("BOX-CSV-ADV", payload.Barcode);
        Assert.Equal(18.0m, payload.GrossWeightKg);
        Assert.Equal(16.5m, payload.NetWeightKg);
        Assert.Equal("BATCH-888", payload.LotNumber);
        Assert.Equal("PACK-01", payload.LineCode);
        Assert.Equal("Night", payload.Metadata["Shift"]);
    }

    [Fact]
    public void Parse_TaggedBarcodeWithTabSeparators_DoesNotPolluteBarcodeAndExtractsAllFields()
    {
        // Arrange
        const string raw = "条码:BOX-TAB-TAG\t毛重:10.5\t净重:9.5\t批次:LOT-TAB\t线体:LINE-TAB";

        // Act
        var payload = QrCodePayloadParser.Parse(raw);

        // Assert: 验证制表符被正确排除，条码不被整行后续字段污染
        Assert.Equal("BOX-TAB-TAG", payload.Barcode);
        Assert.Equal(10.5m, payload.GrossWeightKg);
        Assert.Equal(9.5m, payload.NetWeightKg);
        Assert.Equal("LOT-TAB", payload.LotNumber);
        Assert.Equal("LINE-TAB", payload.LineCode);
    }

    [Fact]
    public void Parse_DelimiterWithIso8601TimestampContainingColons_ExtractsProducedAtWithoutKeySplitting()
    {
        // Arrange: 工业界常见混合分隔符与带内部时间分隔冒号的标准 ISO 8601 时间戳
        const string raw = "BOX-MIXED-07,15.5;14.2|Lot=LOT-999\tLine=LINE-01\r\n2026-10-26T12:00:00Z";

        // Act
        var payload = QrCodePayloadParser.Parse(raw);

        // Assert: 验证时间戳完整识别为 ProducedAt，且没有被破坏切分为 2026-10-26T12=00:00Z 垃圾键值对
        Assert.Equal("BOX-MIXED-07", payload.Barcode);
        Assert.Equal(15.5m, payload.GrossWeightKg);
        Assert.Equal(14.2m, payload.NetWeightKg);
        Assert.Equal("LOT-999", payload.LotNumber);
        Assert.Equal("LINE-01", payload.LineCode);
        Assert.NotNull(payload.ProducedAt);
        Assert.Equal(new DateTimeOffset(2026, 10, 26, 12, 0, 0, TimeSpan.Zero), payload.ProducedAt.Value);
        Assert.False(payload.Metadata.ContainsKey("2026-10-26T12"));
    }

    [Fact]
    public void Parse_TaggedBarcodeWithCustomKvAndTabs_PreservesMetadataAndTokens()
    {
        // Arrange
        const string raw = "SN:CODE-1\tFieldA:VAL1\tFieldB:VAL2";

        // Act
        var payload = QrCodePayloadParser.Parse(raw);

        // Assert
        Assert.Equal("CODE-1", payload.Barcode);
        Assert.Equal("VAL1", payload.Metadata["FieldA"]);
        Assert.Equal("VAL2", payload.Metadata["FieldB"]);
    }

    [Fact]
    public void Deconstruct_4Elements_BackwardCompatibilityPreserved()
    {
        // Arrange
        var payload = QrCodePayloadParser.Parse("条码:OLD-DECONSTRUCT;毛重:5.5;净重:4.5");

        // Act - 使用原 4 元素解构签名
        var (barcode, gross, net, raw) = payload;

        // Assert
        Assert.Equal("OLD-DECONSTRUCT", barcode);
        Assert.Equal(5.5m, gross);
        Assert.Equal(4.5m, net);
        Assert.Equal("条码:OLD-DECONSTRUCT;毛重:5.5;净重:4.5", raw);
    }

    [Fact]
    public void Deconstruct_8Elements_ExtractsAllExtendedMetadata()
    {
        // Arrange
        var payload = QrCodePayloadParser.Parse("条码:EXT-01;毛重:10.0;净重:9.0;批次:LOT-99;线体:L-1;日期:2026-10-26T12:00:00Z");

        // Act - 使用完整 8 元素解构签名
        var (barcode, gross, net, raw, lot, line, date, meta) = payload;

        // Assert
        Assert.Equal("EXT-01", barcode);
        Assert.Equal(10.0m, gross);
        Assert.Equal(9.0m, net);
        Assert.Equal("LOT-99", lot);
        Assert.Equal("L-1", line);
        Assert.NotNull(date);
        Assert.NotNull(meta);
    }

    [Fact]
    public void CompositeParser_RegisterCustomStrategy_PrioritizesCustomParsing()
    {
        // Arrange: 自定义前缀专有格式策略，例如 "CUSTOM@BOX123@25.5"
        var customParser = new CompositeQrCodePayloadParser([
            new CustomSpecialPrefixStrategy(order: 50),
            new RegexQrCodePayloadStrategy(order: 100),
            new DelimiterQrCodePayloadStrategy(order: 200),
            new FallbackQrCodePayloadStrategy(order: 1000)
        ]);

        var input = "CUSTOM@SPECIAL-BOX-99@33.3";

        // Act
        var payload = customParser.Parse(input);

        // Assert
        Assert.Equal("SPECIAL-BOX-99", payload.Barcode);
        Assert.Equal(33.3m, payload.GrossWeightKg);
        Assert.Equal("CustomStrategy", payload.Metadata["Strategy"]);
    }

    [Fact]
    public void BoxFlow_CreateAndRehydrate_PreservesRawTextAndMetadata()
    {
        // Arrange
        var raw = "条码:BOX-PRESERVE-001;毛重:12.3;净重:11.1;批号:LOT-FLOW-1";
        var payload = QrCodePayloadParser.Parse(raw);
        var now = DateTimeOffset.UtcNow;

        // Act 1: 通过 QrCodePayload 创建 BarcodeLabel
        var flow = BarcodeLabel.CreateFromScan(
            payload.Barcode,
            recipe: null,
            now: now,
            grossWeightKg: payload.GrossWeightKg,
            netWeightKg: payload.NetWeightKg,
            rawText: payload.RawText,
            producedAt: payload.ProducedAt,
            metadata: payload.Metadata);

        // Assert 1: 领域属性完全留存
        Assert.Equal("BOX-PRESERVE-001", flow.Id);
        Assert.Equal(12.3m, flow.GrossWeightKg);
        Assert.Equal(11.1m, flow.NetWeightKg);
        Assert.Equal(raw, flow.RawText);
        Assert.NotNull(flow.Metadata);

        // Act 2: 重水化 Rehydrate
        var rehydrated = BarcodeLabel.Rehydrate(
            flow.Id,
            flow.WorkOrderCode,
            flow.FinishedMaterialCode,
            flow.FinishedMaterialName,
            flow.ProducedAt,
            flow.GrossWeightKg,
            flow.NetWeightKg,
            flow.WeightKg,
            flow.Remark,
            flow.Source,
            flow.MaterialBindingStatus,
            flow.Status,
            flow.LineStage,
            flow.MesSyncedAt,
            flow.RawText,
            flow.Metadata,
            flow.Recipe,
            flow.WeightUnit,
            flow.WeightQuality,
            flow.WeightFreshness,
            flow.WeightStable,
            flow.WeightObservedAt,
            flow.PolicyVersion,
            flow.DeviationKg,
            flow.DeviationPercent,
            flow.Verdict,
            flow.JudgmentReason,
            flow.Route,
            flow.RoutingPolicyVersion,
            flow.RoutedAt,
            flow.BlockedReason,
            flow.BlockDetail,
            flow.CreatedBy,
            flow.CreatedAt,
            flow.IdentifiedAt,
            flow.UpdatedAt,
            flow.EndedAt,
            flow.Version);

        // Assert 2: 重水化后无损还原
        Assert.Equal(flow.RawText, rehydrated.RawText);
        Assert.Equal(flow.Metadata.Count, rehydrated.Metadata.Count);
    }

    [Fact]
    public void Parse_SiteCompositePayload_ExtractsProductionOrderBarcodeWeightsAndMaterialCode()
    {
        // 样例 1：生产单号;重复箱码;条码:箱码 + 毛重/净重（无物料编码）
        var first = QrCodePayloadParser.Parse(
            "1100894569;RF2660290480306;条码:RF2660290480306\n毛重:12.7\n净重:11.7");

        Assert.Equal("1100894569", first.WorkOrderCode);
        Assert.Equal("RF2660290480306", first.Barcode);
        Assert.Equal(12.7m, first.GrossWeightKg);
        Assert.Equal(11.7m, first.NetWeightKg);
        Assert.Null(first.MaterialCode);

        // 样例 2：追加物料编码
        var second = QrCodePayloadParser.Parse(
            "1100894535;RF2660290395919;条码:RF2660290395919\n毛重:17.9\n净重:16.9\n物料编码:1100011099");

        Assert.Equal("1100894535", second.WorkOrderCode);
        Assert.Equal("RF2660290395919", second.Barcode);
        Assert.Equal(17.9m, second.GrossWeightKg);
        Assert.Equal(16.9m, second.NetWeightKg);
        Assert.Equal("1100011099", second.MaterialCode);
        Assert.Equal("1100011099", second.Metadata["物料编码"]);

        // 样例 3：省略重复箱码段与物料编码
        var third = QrCodePayloadParser.Parse(
            "1100891640;条码:RF2660290484846\n毛重:15\n净重:14");

        Assert.Equal("1100891640", third.WorkOrderCode);
        Assert.Equal("RF2660290484846", third.Barcode);
        Assert.Equal(15m, third.GrossWeightKg);
        Assert.Equal(14m, third.NetWeightKg);
        Assert.Null(third.MaterialCode);
    }

    [Fact]
    public void Parse_LegacyFormats_NeverInferProductionOrderFromBarcode()
    {
        var tagFirst = QrCodePayloadParser.Parse("条码:BOX-OLD;毛重:5.5;净重:4.5");
        Assert.Null(tagFirst.WorkOrderCode);
        Assert.Equal("BOX-OLD", tagFirst.Barcode);

        var delimiter = QrCodePayloadParser.Parse("BOX-CSV-001,12.5,10.2");
        Assert.Null(delimiter.WorkOrderCode);
        Assert.Equal("BOX-CSV-001", delimiter.Barcode);

        var singleBarePrefix = QrCodePayloadParser.Parse("BOX-ONLY;毛重:5.5;净重:4.5");
        Assert.Null(singleBarePrefix.WorkOrderCode);
        Assert.Equal("BOX-ONLY", singleBarePrefix.Barcode);

        var positionalWeightWithTag = QrCodePayloadParser.Parse("BOX-SEMI-004;6.6;5.5;批次:L001");
        Assert.Null(positionalWeightWithTag.WorkOrderCode);
        Assert.Equal("BOX-SEMI-004", positionalWeightWithTag.Barcode);
        Assert.Equal("L001", positionalWeightWithTag.LotNumber);

        var numericBarcodeWithPositionalWeights = QrCodePayloadParser.Parse("1100011099;12.5;10.2;批次:L001");
        Assert.Null(numericBarcodeWithPositionalWeights.WorkOrderCode);
        Assert.Equal("1100011099", numericBarcodeWithPositionalWeights.Barcode);
    }

    [Fact]
    public void Parse_CompactSiteFormats_ExtractProductionOrderAndMaterialCodeWithoutAllTags()
    {
        var taglessPair = QrCodePayloadParser.Parse("1100894569;RF2660290480306");
        Assert.Equal("1100894569", taglessPair.WorkOrderCode);
        Assert.Equal("RF2660290480306", taglessPair.Barcode);
        Assert.Null(taglessPair.GrossWeightKg);
        Assert.Null(taglessPair.MaterialCode);

        var orderBarcodeMaterial = QrCodePayloadParser.Parse("1100894569;RF2660290480306;物料编码:1100011099");
        Assert.Equal("1100894569", orderBarcodeMaterial.WorkOrderCode);
        Assert.Equal("RF2660290480306", orderBarcodeMaterial.Barcode);
        Assert.Equal("1100011099", orderBarcodeMaterial.MaterialCode);

        var barcodeMaterial = QrCodePayloadParser.Parse("RF2660290480306;物料编码:1100011099");
        Assert.Null(barcodeMaterial.WorkOrderCode);
        Assert.Equal("RF2660290480306", barcodeMaterial.Barcode);
        Assert.Equal("1100011099", barcodeMaterial.MaterialCode);

        var fullWidth = QrCodePayloadParser.Parse("1100894569；RF2660290480306；物料编码：1100011099");
        Assert.Equal("1100894569", fullWidth.WorkOrderCode);
        Assert.Equal("RF2660290480306", fullWidth.Barcode);
        Assert.Equal("1100011099", fullWidth.MaterialCode);
    }

    [Fact]
    public void Parse_TwoBarePrefixSegmentsWithoutExplicitBarcodeTag_UsesFirstAsOrderAndSecondAsBarcode()
    {
        var payload = QrCodePayloadParser.Parse("1100894569;RF2660290480306;毛重:12.7;净重:11.7");

        Assert.Equal("1100894569", payload.WorkOrderCode);
        Assert.Equal("RF2660290480306", payload.Barcode);
        Assert.Equal(12.7m, payload.GrossWeightKg);
        Assert.Equal(11.7m, payload.NetWeightKg);
    }

    private sealed class CustomSpecialPrefixStrategy(int order) : IQrCodePayloadStrategy
    {
        public int Order { get; } = order;

        public bool CanHandle(string rawText) =>
            rawText.StartsWith("CUSTOM@", StringComparison.OrdinalIgnoreCase);

        public QrCodePayload Parse(string rawText)
        {
            var parts = rawText.Split('@');
            var barcode = parts.Length > 1 ? parts[1] : rawText;
            decimal? gross = parts.Length > 2 && decimal.TryParse(parts[2], CultureInfo.InvariantCulture, out var g) ? g : null;
            var meta = new Dictionary<string, string> { ["Strategy"] = "CustomStrategy" };
            return new QrCodePayload(barcode, gross, null, rawText, Metadata: meta);
        }
    }
}
