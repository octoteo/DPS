using Domec.DPS.Application.Common;
using SqlSugar;

namespace Domec.DPS.Persistence.SqlSugar.Common;

/// <summary>
/// 基于 SQLite Single-Writer 原子 UPSERT 的通用单据编号生成引擎实现。
/// </summary>
internal sealed class SqlSugarDocumentNumberGenerator(ISqlSugarClient database) : IDocumentNumberGenerator
{
    public ValueTask<string> NextAsync(
        DocumentNumberRule rule,
        DateTimeOffset timestamp,
        CancellationToken cancellationToken) =>
        ValueTask.FromResult(NextSync(rule, timestamp, cancellationToken));

    internal string NextSync(
        DocumentNumberRule rule,
        DateTimeOffset timestamp,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(rule);
        if (string.IsNullOrWhiteSpace(rule.DocType))
        {
            throw new ArgumentException("DocType must not be empty.", nameof(rule));
        }

        cancellationToken.ThrowIfCancellationRequested();

        // 使用本地产线时区计算业务周期与单据日期段
        var localTime = timestamp.ToLocalTime();
        var periodKey = rule.ResolvePeriodKey(localTime);
        var nowIso = DateTimeOffset.UtcNow.ToString("O");

        var nextSeq = database.Ado.GetLong(
            """
            INSERT INTO document_number_sequences (doc_type, period_key, current_seq, updated_at)
            VALUES (@docType, @periodKey, 1, @updatedAt)
            ON CONFLICT(doc_type, period_key) DO UPDATE SET
                current_seq = document_number_sequences.current_seq + 1,
                updated_at = excluded.updated_at
            RETURNING current_seq;
            """,
            new
            {
                docType = rule.DocType.Trim(),
                periodKey,
                updatedAt = nowIso,
            });

        return rule.Format(localTime, nextSeq);
    }
}
