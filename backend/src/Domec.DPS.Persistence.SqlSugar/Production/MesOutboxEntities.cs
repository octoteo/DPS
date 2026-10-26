using System.Globalization;
using Domec.DPS.Application.Production;
using SqlSugar;

namespace Domec.DPS.Persistence.SqlSugar.Production;

/// <summary>
/// MES 事务性发件箱 SqlSugar 持久化实体。
/// 映射 SQLite 数据表: mes_outbox_events
/// </summary>
[SugarTable("mes_outbox_events")]
internal sealed class MesOutboxEventEntity
{
    [SugarColumn(ColumnName = "id", IsPrimaryKey = true)]
    public string Id { get; set; } = string.Empty;

    [SugarColumn(ColumnName = "event_type")]
    public string EventType { get; set; } = string.Empty;

    [SugarColumn(ColumnName = "aggregate_id")]
    public string AggregateId { get; set; } = string.Empty;

    [SugarColumn(ColumnName = "payload_json")]
    public string PayloadJson { get; set; } = string.Empty;

    [SugarColumn(ColumnName = "status")]
    public string Status { get; set; } = "Pending";

    [SugarColumn(ColumnName = "retry_count")]
    public int RetryCount { get; set; }

    [SugarColumn(ColumnName = "next_retry_at")]
    public string NextRetryAt { get; set; } = string.Empty;

    [SugarColumn(ColumnName = "created_at")]
    public string CreatedAt { get; set; } = string.Empty;

    [SugarColumn(ColumnName = "processed_at", IsNullable = true)]
    public string? ProcessedAt { get; set; }

    [SugarColumn(ColumnName = "last_error", IsNullable = true)]
    public string? LastError { get; set; }

    public static MesOutboxEventEntity FromDomain(MesOutboxEvent evt) => new()
    {
        Id = evt.Id,
        EventType = evt.EventType,
        AggregateId = evt.AggregateId,
        PayloadJson = evt.PayloadJson,
        Status = evt.Status,
        RetryCount = evt.RetryCount,
        NextRetryAt = evt.NextRetryAt.ToString("O"),
        CreatedAt = evt.CreatedAt.ToString("O"),
        ProcessedAt = evt.ProcessedAt?.ToString("O"),
        LastError = evt.LastError,
    };

    public MesOutboxEvent ToDomain() => new(
        Id,
        EventType,
        AggregateId,
        PayloadJson,
        Status,
        RetryCount,
        DateTimeOffset.Parse(NextRetryAt, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
        DateTimeOffset.Parse(CreatedAt, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
        ProcessedAt is null ? null : DateTimeOffset.Parse(ProcessedAt, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
        LastError);
}
