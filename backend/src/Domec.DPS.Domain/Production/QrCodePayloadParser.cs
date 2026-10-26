using System.Globalization;
using System.Text.RegularExpressions;

namespace Domec.DPS.Domain.Production;

/// <summary>
/// 二维码载荷结构化解析结果。
/// CAM-01 采集到的原始二维码多字段文本（条码、毛重、净重）解析后的强类型值对象。
/// </summary>
public sealed record QrCodePayload(
    string Barcode,
    decimal? GrossWeightKg,
    decimal? NetWeightKg,
    string RawText)
{
    /// <summary>
    /// 是否携带标称毛重。
    /// </summary>
    public bool HasGrossWeight => GrossWeightKg is > 0;

    /// <summary>
    /// 是否携带标称净重。
    /// </summary>
    public bool HasNetWeight => NetWeightKg is > 0;
}

/// <summary>
/// 工业级多格式二维码文本解析器。
/// 针对现场 CAM-01 扫码枪采集文本：
/// 形如：
/// 条码:RF2666612381289
/// 毛重:6.6
/// 净重:5.6
/// 或中文冒号、带空格、制表符及纯条码单行等格式进行自适应健壮提取。
/// </summary>
public static partial class QrCodePayloadParser
{
    private static readonly Regex BarcodeRegex = CreateBarcodeRegex();
    private static readonly Regex GrossWeightRegex = CreateGrossWeightRegex();
    private static readonly Regex NetWeightRegex = CreateNetWeightRegex();

    [GeneratedRegex(@"(?:条码|Barcode|Code|SN)\s*[:：]\s*([^;\r\n,|，；]+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CreateBarcodeRegex();

    [GeneratedRegex(@"(?:毛重|GrossWeight|Gross|GW)\s*[:：]\s*([0-9]+(?:\.[0-9]+)?)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CreateGrossWeightRegex();

    [GeneratedRegex(@"(?:净重|NetWeight|Net|NW)\s*[:：]\s*([0-9]+(?:\.[0-9]+)?)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CreateNetWeightRegex();

    /// <summary>
    /// 解析 CAM-01 采集的原始文本。
    /// 若包含结构化多行标签，提取对应条码、毛重与净重；
    /// 若为普通单行字符串，则整体作为物理条码，重量为 null。
    /// </summary>
    /// <param name="rawText">扫码相机读取的原始字符串。</param>
    /// <returns>标准化解析对象。</returns>
    public static QrCodePayload Parse(string rawText)
    {
        if (string.IsNullOrWhiteSpace(rawText))
        {
            return new QrCodePayload(string.Empty, null, null, rawText ?? string.Empty);
        }

        var trimmed = rawText.Trim();

        // 尝试匹配结构化字段
        var barcodeMatch = BarcodeRegex.Match(trimmed);
        var grossMatch = GrossWeightRegex.Match(trimmed);
        var netMatch = NetWeightRegex.Match(trimmed);

        string barcode;
        if (barcodeMatch.Success)
        {
            barcode = barcodeMatch.Groups[1].Value.Trim();
        }
        else
        {
            // 如果不含 "条码:" 等关键字，检查是否为多行文本或以分隔符分隔的多段文本；取首个条码段
            var lines = trimmed.Split(['\r', '\n', ';', '；', '|'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            barcode = lines.Length > 0 ? lines[0] : trimmed;
        }

        decimal? grossWeightKg = null;
        if (grossMatch.Success &&
            decimal.TryParse(grossMatch.Groups[1].Value, NumberStyles.Number, CultureInfo.InvariantCulture, out var parsedGross) &&
            parsedGross > 0)
        {
            grossWeightKg = parsedGross;
        }

        decimal? netWeightKg = null;
        if (netMatch.Success &&
            decimal.TryParse(netMatch.Groups[1].Value, NumberStyles.Number, CultureInfo.InvariantCulture, out var parsedNet) &&
            parsedNet > 0)
        {
            netWeightKg = parsedNet;
        }

        return new QrCodePayload(barcode, grossWeightKg, netWeightKg, trimmed);
    }
}
