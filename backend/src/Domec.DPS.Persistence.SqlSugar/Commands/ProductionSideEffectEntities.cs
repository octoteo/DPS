using Domec.DPS.Application.Commands;
using SqlSugar;

namespace Domec.DPS.Persistence.SqlSugar.Commands;

[SugarTable("production_intents")]
internal sealed class ProductionIntentEntity
{
    [SugarColumn(ColumnName = "intent_id", IsPrimaryKey = true)]
    public string IntentId { get; set; } = string.Empty;

    [SugarColumn(ColumnName = "command_id")]
    public string CommandId { get; set; } = string.Empty;

    [SugarColumn(ColumnName = "intent_type")]
    public string IntentType { get; set; } = string.Empty;

    [SugarColumn(ColumnName = "payload_json")]
    public string PayloadJson { get; set; } = string.Empty;

    [SugarColumn(ColumnName = "status")]
    public string Status { get; set; } = string.Empty;

    [SugarColumn(ColumnName = "created_at")]
    public string CreatedAt { get; set; } = string.Empty;

    [SugarColumn(ColumnName = "completed_at", IsNullable = true)]
    public string? CompletedAt { get; set; }
}

[SugarTable("device_outbox")]
internal sealed class DeviceOutboxEntity
{
    [SugarColumn(ColumnName = "effect_id", IsPrimaryKey = true)]
    public string EffectId { get; set; } = string.Empty;

    [SugarColumn(ColumnName = "command_id")]
    public string CommandId { get; set; } = string.Empty;

    [SugarColumn(ColumnName = "intent_id")]
    public string IntentId { get; set; } = string.Empty;

    [SugarColumn(ColumnName = "device_id")]
    public string DeviceId { get; set; } = string.Empty;

    [SugarColumn(ColumnName = "operation_key")]
    public string OperationKey { get; set; } = string.Empty;

    [SugarColumn(ColumnName = "payload_json")]
    public string PayloadJson { get; set; } = string.Empty;

    [SugarColumn(ColumnName = "idempotency_key")]
    public string IdempotencyKey { get; set; } = string.Empty;

    [SugarColumn(ColumnName = "state")]
    public string State { get; set; } = string.Empty;

    [SugarColumn(ColumnName = "attempt_count")]
    public int AttemptCount { get; set; }

    [SugarColumn(ColumnName = "current_dispatch_id", IsNullable = true)]
    public string? CurrentDispatchId { get; set; }

    [SugarColumn(ColumnName = "outcome", IsNullable = true)]
    public string? Outcome { get; set; }

    [SugarColumn(ColumnName = "created_at")]
    public string CreatedAt { get; set; } = string.Empty;

    [SugarColumn(ColumnName = "updated_at")]
    public string UpdatedAt { get; set; } = string.Empty;

    [SugarColumn(ColumnName = "completed_at", IsNullable = true)]
    public string? CompletedAt { get; set; }
}

[SugarTable("device_dispatch_journal")]
internal sealed class DeviceDispatchJournalEntity
{
    [SugarColumn(ColumnName = "dispatch_id", IsPrimaryKey = true)]
    public string DispatchId { get; set; } = string.Empty;

    [SugarColumn(ColumnName = "effect_id")]
    public string EffectId { get; set; } = string.Empty;

    [SugarColumn(ColumnName = "command_id")]
    public string CommandId { get; set; } = string.Empty;

    [SugarColumn(ColumnName = "attempt")]
    public int Attempt { get; set; }

    [SugarColumn(ColumnName = "server_epoch")]
    public string ServerEpoch { get; set; } = string.Empty;

    [SugarColumn(ColumnName = "started_at")]
    public string StartedAt { get; set; } = string.Empty;

    [SugarColumn(ColumnName = "completed_at", IsNullable = true)]
    public string? CompletedAt { get; set; }

    [SugarColumn(ColumnName = "outcome", IsNullable = true)]
    public string? Outcome { get; set; }

    [SugarColumn(ColumnName = "protocol_code", IsNullable = true)]
    public string? ProtocolCode { get; set; }

    [SugarColumn(ColumnName = "detail", IsNullable = true)]
    public string? Detail { get; set; }
}

[SugarTable("device_inbox")]
internal sealed class DeviceInboxEntity
{
    [SugarColumn(ColumnName = "result_id", IsPrimaryKey = true)]
    public string ResultId { get; set; } = string.Empty;

    [SugarColumn(ColumnName = "dispatch_id")]
    public string DispatchId { get; set; } = string.Empty;

    [SugarColumn(ColumnName = "effect_id")]
    public string EffectId { get; set; } = string.Empty;

    [SugarColumn(ColumnName = "command_id")]
    public string CommandId { get; set; } = string.Empty;

    [SugarColumn(ColumnName = "outcome")]
    public string Outcome { get; set; } = string.Empty;

    [SugarColumn(ColumnName = "received_at")]
    public string ReceivedAt { get; set; } = string.Empty;
}

[SugarTable("side_effect_audit")]
internal sealed class SideEffectAuditEntity
{
    [SugarColumn(ColumnName = "audit_id", IsPrimaryKey = true)]
    public string AuditId { get; set; } = string.Empty;

    [SugarColumn(ColumnName = "result_id")]
    public string ResultId { get; set; } = string.Empty;

    [SugarColumn(ColumnName = "dispatch_id")]
    public string DispatchId { get; set; } = string.Empty;

    [SugarColumn(ColumnName = "effect_id")]
    public string EffectId { get; set; } = string.Empty;

    [SugarColumn(ColumnName = "command_id")]
    public string CommandId { get; set; } = string.Empty;

    [SugarColumn(ColumnName = "outcome")]
    public string Outcome { get; set; } = string.Empty;

    [SugarColumn(ColumnName = "protocol_code", IsNullable = true)]
    public string? ProtocolCode { get; set; }

    [SugarColumn(ColumnName = "detail", IsNullable = true)]
    public string? Detail { get; set; }

    [SugarColumn(ColumnName = "recorded_at")]
    public string RecordedAt { get; set; } = string.Empty;
}
