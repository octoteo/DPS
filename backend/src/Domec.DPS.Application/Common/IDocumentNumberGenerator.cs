using System.Globalization;

namespace Domec.DPS.Application.Common;

/// <summary>
/// 单据编号流水号重置周期策略。
/// </summary>
public enum DocumentSequenceResetPolicy
{
    /// <summary>按天重置（例如 20261207）。</summary>
    Daily,

    /// <summary>按月重置（例如 202612）。</summary>
    Monthly,

    /// <summary>永不重置（全局递增）。</summary>
    Never,
}

/// <summary>
/// 通用单据编号规则定义。
/// </summary>
public sealed record DocumentNumberRule(
    string DocType,
    string Prefix,
    DocumentSequenceResetPolicy ResetPolicy = DocumentSequenceResetPolicy.Daily,
    string DateFormat = "yyyyMMdd",
    int SequenceWidth = 4,
    string Separator = "-")
{
    /// <summary>
    /// 生产管理托盘码垛单据编号规则（如 PO202612070001）。
    /// </summary>
    public static readonly DocumentNumberRule ProductionOrder = new(
        "ProductionOrder",
        "PO",
        DocumentSequenceResetPolicy.Daily,
        "yyyyMMdd",
        4,
        string.Empty);

    /// <summary>
    /// 根据时间戳计算当前周期键。
    /// </summary>
    public string ResolvePeriodKey(DateTimeOffset localTimestamp) => ResetPolicy switch
    {
        DocumentSequenceResetPolicy.Daily => localTimestamp.ToString("yyyyMMdd", CultureInfo.InvariantCulture),
        DocumentSequenceResetPolicy.Monthly => localTimestamp.ToString("yyyyMM", CultureInfo.InvariantCulture),
        DocumentSequenceResetPolicy.Never => "ALL",
        _ => throw new InvalidOperationException($"Unsupported reset policy: {ResetPolicy}"),
    };

    /// <summary>
    /// 将周期与流水号格式化为正式单据编号。
    /// </summary>
    public string Format(DateTimeOffset localTimestamp, long sequence)
    {
        var seqText = sequence.ToString(CultureInfo.InvariantCulture).PadLeft(SequenceWidth, '0');
        if (ResetPolicy == DocumentSequenceResetPolicy.Never || string.IsNullOrWhiteSpace(DateFormat))
        {
            return string.Concat(Prefix, Separator, seqText);
        }

        var dateSegment = localTimestamp.ToString(DateFormat, CultureInfo.InvariantCulture);
        return string.Concat(Prefix, Separator, dateSegment, Separator, seqText);
    }
}

/// <summary>
/// 通用业务单据编号创建引擎。
/// 保证同一业务类型及周期内单据编号严格单调递增、全局唯一且断电重启不重号。
/// </summary>
public interface IDocumentNumberGenerator
{
    /// <summary>
    /// 生成下一个单据编号。如果在事务内调用，将自动参与当前数据库事务（回滚不残留）。
    /// </summary>
    ValueTask<string> NextAsync(
        DocumentNumberRule rule,
        DateTimeOffset timestamp,
        CancellationToken cancellationToken);
}
