using SqlSugar;

namespace Domec.DPS.Persistence.SqlSugar.Commands;

[SugarTable("outbox_events")]
internal sealed class OutboxEventEntity
{
    [SugarColumn(ColumnName = "event_id", IsPrimaryKey = true)]
    public string EventId { get; set; } = string.Empty;

    [SugarColumn(ColumnName = "aggregate_id")]
    public string AggregateId { get; set; } = string.Empty;

    [SugarColumn(ColumnName = "aggregate_type")]
    public string AggregateType { get; set; } = string.Empty;

    [SugarColumn(ColumnName = "event_type")]
    public string EventType { get; set; } = string.Empty;

    [SugarColumn(ColumnName = "payload_json")]
    public string PayloadJson { get; set; } = string.Empty;

    [SugarColumn(ColumnName = "occurred_at")]
    public string OccurredAt { get; set; } = string.Empty;

    [SugarColumn(ColumnName = "server_epoch", IsNullable = true)]
    public string? ServerEpoch { get; set; }

    [SugarColumn(ColumnName = "snapshot_version", IsNullable = true)]
    public long? SnapshotVersion { get; set; }

    [SugarColumn(ColumnName = "stream_sequence", IsNullable = true)]
    public long? StreamSequence { get; set; }

    [SugarColumn(ColumnName = "published_at", IsNullable = true)]
    public string? PublishedAt { get; set; }

    [SugarColumn(ColumnName = "attempts")]
    public int Attempts { get; set; }

    [SugarColumn(ColumnName = "last_error", IsNullable = true)]
    public string? LastError { get; set; }
}
