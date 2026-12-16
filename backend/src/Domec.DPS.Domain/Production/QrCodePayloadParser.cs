using System.Buffers;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Domec.DPS.Domain.Production;

/// <summary>
/// 二维码载荷结构化解析结果。
/// CAM-01 采集到的原始二维码多字段文本（条码、毛重、净重、批次、产线、时间戳及元数据）解析后的强类型值对象。
/// </summary>
public sealed record QrCodePayload(
    string Barcode,
    decimal? GrossWeightKg,
    decimal? NetWeightKg,
    string RawText,
    string? LotNumber = null,
    string? LineCode = null,
    DateTimeOffset? ProducedAt = null,
    IReadOnlyDictionary<string, string>? Metadata = null)
{
    private static readonly IReadOnlyDictionary<string, string> EmptyMetadata =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 自定义元数据字典（键名不区分大小写）。
    /// </summary>
    public IReadOnlyDictionary<string, string> Metadata { get; init; } =
        Metadata ?? EmptyMetadata;

    /// <summary>
    /// 生产单号（现场复合载荷首段，如 1100894569）。
    /// </summary>
    public string? WorkOrderCode { get; init; }

    /// <summary>
    /// 箱内成品物料编码（载荷显式“物料编码”字段）。
    /// </summary>
    public string? MaterialCode { get; init; }

    /// <summary>
    /// 是否携带标称毛重。
    /// </summary>
    public bool HasGrossWeight => GrossWeightKg is > 0;

    /// <summary>
    /// 是否携带标称净重。
    /// </summary>
    public bool HasNetWeight => NetWeightKg is > 0;

    /// <summary>
    /// 支持原 4 元素解构签名：var (barcode, gross, net, raw) = payload;
    /// 确保既有单测与上层解构逻辑无感平滑迁移与 100% 向后兼容。
    /// </summary>
    public void Deconstruct(
        out string barcode,
        out decimal? grossWeightKg,
        out decimal? netWeightKg,
        out string rawText)
    {
        barcode = Barcode;
        grossWeightKg = GrossWeightKg;
        netWeightKg = NetWeightKg;
        rawText = RawText;
    }

    /// <summary>
    /// 支持完整 8 元素解构签名。
    /// </summary>
    public void Deconstruct(
        out string barcode,
        out decimal? grossWeightKg,
        out decimal? netWeightKg,
        out string rawText,
        out string? lotNumber,
        out string? lineCode,
        out DateTimeOffset? producedAt,
        out IReadOnlyDictionary<string, string> metadata)
    {
        barcode = Barcode;
        grossWeightKg = GrossWeightKg;
        netWeightKg = NetWeightKg;
        rawText = RawText;
        lotNumber = LotNumber;
        lineCode = LineCode;
        producedAt = ProducedAt;
        metadata = Metadata;
    }
}

/// <summary>
/// 组合二维码载荷聚合解析器。
/// 协调优先级有序策略链，支持依赖注入与运行时策略动态扩展。
/// </summary>
public sealed class CompositeQrCodePayloadParser
{
    private readonly List<IQrCodePayloadStrategy> _strategies = [];
    private readonly object _syncRoot = new();

    /// <summary>
    /// 全局默认聚合解析器实例（内置工业标准策略集）。
    /// </summary>
    public static CompositeQrCodePayloadParser Default { get; } = CreateDefault();

    public CompositeQrCodePayloadParser()
    {
    }

    public CompositeQrCodePayloadParser(IEnumerable<IQrCodePayloadStrategy> strategies)
    {
        ArgumentNullException.ThrowIfNull(strategies);
        _strategies.AddRange(strategies);
        SortStrategies();
    }

    /// <summary>
    /// 注册自定义策略（支持运行时动态插拔）。
    /// </summary>
    public void RegisterStrategy(IQrCodePayloadStrategy strategy)
    {
        ArgumentNullException.ThrowIfNull(strategy);
        lock (_syncRoot)
        {
            _strategies.Add(strategy);
            SortStrategies();
        }
    }

    private static readonly char[] DefaultDelimiters = [',', '，', '\t', ';', '；', '|', '\r', '\n'];

    /// <summary>
    /// 遍历策略链执行解析。首个 CanHandle 命中且成功解析的策略返回结果。
    /// 严格限制原始文本最大 4096 字符防 ReDoS，过滤非打印控制字符（保留换行与制表符）。
    /// </summary>
    public QrCodePayload Parse(string rawText)
    {
        if (string.IsNullOrWhiteSpace(rawText))
        {
            return new QrCodePayload(string.Empty, null, null, rawText ?? string.Empty);
        }

        var trimmed = rawText.Trim();
        if (trimmed.Length > 4096)
        {
            trimmed = trimmed[..4096];
        }

        trimmed = CleanControlCharacters(trimmed);

        List<IQrCodePayloadStrategy> snapshot;
        lock (_syncRoot)
        {
            snapshot = [.. _strategies];
        }

        foreach (var strategy in snapshot)
        {
            if (strategy.CanHandle(trimmed))
            {
                var payload = strategy.Parse(trimmed);
                if (!string.IsNullOrWhiteSpace(payload.Barcode))
                {
                    return payload;
                }
            }
        }

        // 终极保底：若纯分隔符则安全置空，避免产生非法 Barcode 异常
        var fallbackBarcode = trimmed.Trim(DefaultDelimiters);
        return new QrCodePayload(fallbackBarcode, null, null, trimmed);
    }

    private static string CleanControlCharacters(string input)
    {
        return new string(input.Where(c => !char.IsControl(c) || c == '\r' || c == '\n' || c == '\t').ToArray());
    }

    private void SortStrategies()
    {
        _strategies.Sort((a, b) => a.Order.CompareTo(b.Order));
    }

    /// <summary>
    /// 创建开箱即用的默认策略链（标准正则、多分隔符与纯文本保底）。
    /// </summary>
    public static CompositeQrCodePayloadParser CreateDefault()
    {
        return new CompositeQrCodePayloadParser([
            new RegexQrCodePayloadStrategy(order: 100),
            new DelimiterQrCodePayloadStrategy(order: 200),
            new FallbackQrCodePayloadStrategy(order: 1000)
        ]);
    }
}

/// <summary>
/// 增强型标准前缀正则表达式策略。
/// 支持提取条码、毛重、净重、批次号、产线代号、生产日期及任意 Key:Value 键值对。
/// </summary>
public sealed partial class RegexQrCodePayloadStrategy(int order = 100) : IQrCodePayloadStrategy
{
    public int Order { get; } = order;

    [GeneratedRegex(@"(?:条码|Barcode|Code|SN)[^\S\r\n]*[:：][^\S\r\n]*([^;\r\n,|，；\t]+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CreateBarcodeRegex();

    [GeneratedRegex(@"(?:毛重|GrossWeight|Gross|GW)[^\S\r\n]*[:：][^\S\r\n]*([0-9]+(?:\.[0-9]+)?)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CreateGrossWeightRegex();

    [GeneratedRegex(@"(?:净重|NetWeight|Net|NW)[^\S\r\n]*[:：][^\S\r\n]*([0-9]+(?:\.[0-9]+)?)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CreateNetWeightRegex();

    [GeneratedRegex(@"(?:批次|批号|Lot|Batch|LotNo)[^\S\r\n]*[:：][^\S\r\n]*([^;\r\n,|，；\t]+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CreateLotRegex();

    [GeneratedRegex(@"(?:产线|线体|Line|LineCode)[^\S\r\n]*[:：][^\S\r\n]*([^;\r\n,|，；\t]+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CreateLineRegex();

    [GeneratedRegex(@"(?:生产日期|日期|Date|ProducedAt|MfgDate)[^\S\r\n]*[:：][^\S\r\n]*([^;\r\n,|，；\t]+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CreateDateRegex();

    [GeneratedRegex(@"(?:条码|物料编码|Barcode|Code|SN|毛重|Gross|GW|净重|Net|NW|批次|批号|Lot|产线|Line|日期|Date)[^\S\r\n]*[:：]", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CreateTagProbeRegex();

    [GeneratedRegex(@"([^\s:：;,\|，；\r\n\t]+)[^\S\r\n]*[:：][^\S\r\n]*([^;\r\n,|，；\t]+)", RegexOptions.CultureInvariant)]
    private static partial Regex CreateGenericKvRegex();

    private static readonly char[] FallbackDelimiters = ['\r', '\n', ';', '；', '|', ',', '，', '\t'];

    public bool CanHandle(string rawText)
    {
        if (string.IsNullOrWhiteSpace(rawText)) return false;
        if (CreateTagProbeRegex().IsMatch(rawText)) return true;
        return IsSiteOrderBarcodePair(ExtractLeadingBareSegments(rawText.Trim()));
    }

    public QrCodePayload Parse(string rawText)
    {
        var trimmed = rawText.Trim();
        var barcodeMatch = CreateBarcodeRegex().Match(trimmed);
        var grossMatch = CreateGrossWeightRegex().Match(trimmed);
        var netMatch = CreateNetWeightRegex().Match(trimmed);
        var lotMatch = CreateLotRegex().Match(trimmed);
        var lineMatch = CreateLineRegex().Match(trimmed);
        var dateMatch = CreateDateRegex().Match(trimmed);

        string barcode = barcodeMatch.Success ? barcodeMatch.Groups[1].Value.Trim() : string.Empty;

        // 现场复合载荷首段为数字生产单号（可带一个与“条码:”相同的重复箱码段）。
        // 有显式“条码:”标记时要求首行前缀为 1~2 段且首段为数字，避免把旧位置重量字段误判为生产单号；
        // 无显式“条码:”时仅识别“数字生产单号;含字母箱码”两段式，其余旧格式保持“首段即箱码”。
        var leadingBare = ExtractLeadingBareSegments(trimmed);
        string? workOrderCode = null;
        if (barcodeMatch.Success)
        {
            if (leadingBare.Count is 1 or 2 && IsProductionOrderToken(leadingBare[0]))
            {
                workOrderCode = leadingBare[0];
            }
        }
        else if (IsSiteOrderBarcodePair(leadingBare))
        {
            workOrderCode = leadingBare[0];
            barcode = leadingBare[1];
        }

        // 旧格式回退：取首个分隔段作为箱码
        if (string.IsNullOrWhiteSpace(barcode))
        {
            var segments = trimmed.Split(FallbackDelimiters, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            barcode = segments.Length > 0 ? segments[0] : string.Empty;
        }

        decimal? grossWeightKg = ParseWeight(grossMatch);
        decimal? netWeightKg = ParseWeight(netMatch);
        string? lotNumber = lotMatch.Success ? lotMatch.Groups[1].Value.Trim() : null;
        string? lineCode = lineMatch.Success ? lineMatch.Groups[1].Value.Trim() : null;
        DateTimeOffset? producedAt = ParseDate(dateMatch);

        // 提取额外通用键值对元数据
        var metadata = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match match in CreateGenericKvRegex().Matches(trimmed))
        {
            var k = match.Groups[1].Value.Trim();
            var v = match.Groups[2].Value.Trim();
            if (!string.IsNullOrEmpty(k) && !string.IsNullOrEmpty(v))
            {
                metadata[k] = v;
            }
        }

        var materialCode = metadata.TryGetValue("物料编码", out var rawMaterialCode)
            ? rawMaterialCode.Trim()
            : null;

        return new QrCodePayload(
            barcode,
            grossWeightKg,
            netWeightKg,
            trimmed,
            lotNumber,
            lineCode,
            producedAt,
            metadata)
        {
            WorkOrderCode = string.IsNullOrWhiteSpace(workOrderCode) ? null : workOrderCode.Trim(),
            MaterialCode = string.IsNullOrWhiteSpace(materialCode) ? null : materialCode,
        };
    }

    private static List<string> ExtractLeadingBareSegments(string trimmed)
    {
        var leadingBareSegments = new List<string>();
        var firstLineEnd = trimmed.IndexOfAny(['\r', '\n']);
        var firstLine = firstLineEnd >= 0 ? trimmed[..firstLineEnd] : trimmed;
        var headerTokens = firstLine.Split([';', '；'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        foreach (var token in headerTokens)
        {
            if (token.IndexOfAny([':', '：', '=']) >= 0)
            {
                break;
            }
            leadingBareSegments.Add(token);
        }

        return leadingBareSegments;
    }

    private static bool IsSiteOrderBarcodePair(List<string> leadingBareSegments) =>
        leadingBareSegments.Count == 2 &&
        IsProductionOrderToken(leadingBareSegments[0]) &&
        IsBoxBarcodeToken(leadingBareSegments[1]);

    private static bool IsProductionOrderToken(string token) =>
        token.Length > 0 && token.All(char.IsAsciiDigit);

    private static bool IsBoxBarcodeToken(string token) =>
        token.Any(char.IsAsciiLetter);

    private static decimal? ParseWeight(Match match)
    {
        if (match.Success &&
            decimal.TryParse(match.Groups[1].Value, NumberStyles.Number, CultureInfo.InvariantCulture, out var val) &&
            val > 0)
        {
            return val;
        }
        return null;
    }

    private static DateTimeOffset? ParseDate(Match match)
    {
        if (match.Success &&
            DateTimeOffset.TryParse(match.Groups[1].Value.Trim(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var dto))
        {
            return dto;
        }
        return null;
    }
}

/// <summary>
/// 多工业分隔符纯文本切分策略。
/// 针对现场无标签的 CSV、TSV、管道符分割纯文本，支持逗号（英/中）、制表符、分号、竖线及换行符等。
/// </summary>
public sealed partial class DelimiterQrCodePayloadStrategy(int order = 200) : IQrCodePayloadStrategy
{
    public int Order { get; } = order;

    private static readonly char[] DelimiterChars = [',', '，', '\t', ';', '；', '|', '\r', '\n'];
    private static readonly SearchValues<char> Delimiters = SearchValues.Create(DelimiterChars);
    private static readonly SearchValues<char> KvSeparators = SearchValues.Create(['=', ':', '：']);

    [GeneratedRegex(@"^([0-9]+(?:\.[0-9]+)?)(?:\s*(?:kg|g|KG|G))?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CreateNumericWeightRegex();

    public bool CanHandle(string rawText)
    {
        if (string.IsNullOrWhiteSpace(rawText)) return false;
        return rawText.AsSpan().IndexOfAny(Delimiters) >= 0;
    }

    public QrCodePayload Parse(string rawText)
    {
        var trimmed = rawText.Trim();
        var tokens = trimmed.Split(DelimiterChars, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        if (tokens.Length == 0)
        {
            return new QrCodePayload(string.Empty, null, null, trimmed);
        }

        // 第一个 token 作为物理条码
        var barcode = tokens[0];
        decimal? grossWeightKg = null;
        decimal? netWeightKg = null;
        string? lotNumber = null;
        string? lineCode = null;
        DateTimeOffset? producedAt = null;
        var metadata = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        var numRegex = CreateNumericWeightRegex();
        int numericCount = 0;

        for (int i = 1; i < tokens.Length; i++)
        {
            var token = tokens[i];

            // 1. 优先检查是否为纯数字或带单位重量（避免十进制数字如 12.1 被时间戳解析器误解析为日期）
            var match = numRegex.Match(token);
            if (match.Success && decimal.TryParse(match.Groups[1].Value, NumberStyles.Number, CultureInfo.InvariantCulture, out var weightVal) && weightVal > 0)
            {
                if (numericCount == 0)
                {
                    grossWeightKg = weightVal;
                    numericCount++;
                }
                else if (numericCount == 1)
                {
                    netWeightKg = weightVal;
                    numericCount++;
                }
                continue;
            }

            // 2. 检查是否为合法时间戳（如 ISO 8601: 2026-10-26T12:00:00Z，前置于键值对切分以避免内部冒号被截断）
            if (producedAt is null && DateTimeOffset.TryParse(token, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsedDate))
            {
                producedAt = parsedDate;
                continue;
            }

            // 检查是否为键值对形如 k=v 或 k:v
            int kvSep = token.AsSpan().IndexOfAny(KvSeparators);
            if (kvSep > 0 && kvSep < token.Length - 1)
            {
                var k = token[..kvSep].Trim();
                var v = token[(kvSep + 1)..].Trim();
                metadata[k] = v;
                if (k.Equals("Lot", StringComparison.OrdinalIgnoreCase) || k.Equals("Batch", StringComparison.OrdinalIgnoreCase) || k.Equals("批次", StringComparison.OrdinalIgnoreCase) || k.Equals("批号", StringComparison.OrdinalIgnoreCase))
                    lotNumber = v;
                else if (k.Equals("Line", StringComparison.OrdinalIgnoreCase) || k.Equals("LineCode", StringComparison.OrdinalIgnoreCase) || k.Equals("产线", StringComparison.OrdinalIgnoreCase))
                    lineCode = v;
                else if (producedAt is null && (k.Equals("Date", StringComparison.OrdinalIgnoreCase) || k.Equals("ProducedAt", StringComparison.OrdinalIgnoreCase) || k.Equals("日期", StringComparison.OrdinalIgnoreCase) || k.Equals("生产日期", StringComparison.OrdinalIgnoreCase)) && DateTimeOffset.TryParse(v, CultureInfo.InvariantCulture, DateTimeStyles.None, out var kvDate))
                    producedAt = kvDate;
                continue;
            }

            // 其他位置字段记录入元数据字典
            metadata[$"Field{i + 1}"] = token;
        }

        return new QrCodePayload(
            barcode,
            grossWeightKg,
            netWeightKg,
            trimmed,
            lotNumber,
            lineCode,
            producedAt,
            metadata);
    }
}

/// <summary>
/// 纯文本终极保底策略。
/// 将任何未识别格式的输入整串作为 Barcode 输出。
/// </summary>
public sealed class FallbackQrCodePayloadStrategy(int order = 1000) : IQrCodePayloadStrategy
{
    private static readonly char[] DelimiterChars = [',', '，', '\t', ';', '；', '|', '\r', '\n'];
    public int Order { get; } = order;

    public bool CanHandle(string rawText) => true;

    public QrCodePayload Parse(string rawText)
    {
        var trimmed = rawText.Trim();
        var barcode = trimmed.Trim(DelimiterChars);
        return new QrCodePayload(barcode, null, null, trimmed);
    }
}

/// <summary>
/// 工业级多格式二维码文本解析器门面。
/// 静态方法委托给 CompositeQrCodePayloadParser.Default，保证 100% 向后兼容。
/// </summary>
public static class QrCodePayloadParser
{
    /// <summary>
    /// 解析 CAM-01 采集的原始文本（委托给 CompositeQrCodePayloadParser.Default）。
    /// </summary>
    /// <param name="rawText">扫码相机读取的原始字符串。</param>
    /// <returns>标准化解析对象。</returns>
    public static QrCodePayload Parse(string rawText) =>
        CompositeQrCodePayloadParser.Default.Parse(rawText);
}
