using SqlSugar;

namespace Domec.DPS.Persistence.SqlSugar.Devices;

/// <summary>
/// 设备通信与交互日志持久化实体（迁移 0036，双向握手与工控交互一等公民）。
/// 包含紧凑字段，严格防膨胀设计，平均单行体积约 150 字节。
/// </summary>
[SugarTable("device_interaction_logs")]
internal sealed class DeviceInteractionLogEntity
{
    [SugarColumn(ColumnName = "log_id", IsPrimaryKey = true, IsIdentity = true)]
    public long LogId { get; set; }

    [SugarColumn(ColumnName = "correlation_id", Length = 64, IsNullable = true)]
    public string? CorrelationId { get; set; }

    [SugarColumn(ColumnName = "device_id", Length = 32)]
    public string DeviceId { get; set; } = string.Empty;

    [SugarColumn(ColumnName = "station_id", Length = 16, IsNullable = true)]
    public string? StationId { get; set; }

    [SugarColumn(ColumnName = "interaction_type", Length = 32)]
    public string InteractionType { get; set; } = string.Empty;

    [SugarColumn(ColumnName = "direction", Length = 16)]
    public string Direction { get; set; } = string.Empty;

    [SugarColumn(ColumnName = "status", Length = 16)]
    public string Status { get; set; } = string.Empty;

    [SugarColumn(ColumnName = "duration_ms")]
    public int DurationMs { get; set; }

    [SugarColumn(ColumnName = "payload_summary", Length = 512, IsNullable = true)]
    public string? PayloadSummary { get; set; }

    [SugarColumn(ColumnName = "detail", Length = 256, IsNullable = true)]
    public string? Detail { get; set; }

    [SugarColumn(ColumnName = "barcode", Length = 128, IsNullable = true)]
    public string? Barcode { get; set; }

    [SugarColumn(ColumnName = "raw_data", IsNullable = true)]
    public string? RawData { get; set; }

    [SugarColumn(ColumnName = "occurred_at_utc")]
    public string OccurredAtUtc { get; set; } = string.Empty;
}
