using Domec.DPS.Application.Devices;
using SqlSugar;

namespace Domec.DPS.Persistence.SqlSugar.Devices;

/// <summary>设备台账行（迁移 0006）：一行 = 一台设备的当前草稿；active_revision 指向激活快照。</summary>
[SugarTable("device_ledger")]
internal sealed class DeviceLedgerEntity
{
    [SugarColumn(ColumnName = "device_id", IsPrimaryKey = true)] public string DeviceId { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "name")] public string Name { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "device_type")] public string DeviceType { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "device_profile")] public string DeviceProfile { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "protocol")] public string Protocol { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "connection_profile")] public string ConnectionProfile { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "binding_profile")] public string BindingProfile { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "enabled")] public bool Enabled { get; set; }
    [SugarColumn(ColumnName = "criticality")] public string Criticality { get; set; } = "Normal";
    [SugarColumn(ColumnName = "timing_profile")] public string TimingProfile { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "revision")] public int Revision { get; set; }
    [SugarColumn(ColumnName = "active_revision", IsNullable = true)] public int? ActiveRevision { get; set; }
    [SugarColumn(ColumnName = "configuration_sha256", IsNullable = true)] public string? ConfigurationSha256 { get; set; }
    [SugarColumn(ColumnName = "staged_revision", IsNullable = true)] public int? StagedRevision { get; set; }
    [SugarColumn(ColumnName = "staged_sha256", IsNullable = true)] public string? StagedSha256 { get; set; }
    [SugarColumn(ColumnName = "staged_activation_id", IsNullable = true)] public string? StagedActivationId { get; set; }
    [SugarColumn(ColumnName = "activation_phase")] public string ActivationPhase { get; set; } = "None";
    [SugarColumn(ColumnName = "created_at_utc")] public string CreatedAtUtc { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "updated_at_utc")] public string UpdatedAtUtc { get; set; } = string.Empty;

    public static DeviceLedgerEntity FromDraft(DeviceLedgerDraft draft) => new()
    {
        DeviceId = draft.DeviceId,
        Name = draft.Name,
        DeviceType = draft.DeviceType,
        DeviceProfile = draft.DeviceProfile,
        Protocol = draft.Protocol,
        ConnectionProfile = draft.ConnectionProfileJson,
        BindingProfile = draft.BindingProfileJson,
        Enabled = draft.Enabled,
        Criticality = draft.Criticality,
        TimingProfile = draft.TimingProfileJson ?? string.Empty,
        Revision = draft.Revision,
        ActiveRevision = draft.ActiveRevision,
        ConfigurationSha256 = draft.ConfigurationSha256,
        StagedRevision = draft.StagedRevision,
        StagedSha256 = draft.StagedSha256,
        StagedActivationId = draft.StagedActivationId,
        ActivationPhase = string.IsNullOrEmpty(draft.ActivationPhase) ? "None" : draft.ActivationPhase,
        CreatedAtUtc = draft.CreatedAtUtc.ToString("O"),
        UpdatedAtUtc = draft.UpdatedAtUtc.ToString("O"),
    };

    public DeviceLedgerDraft ToDraft() => new(
        DeviceId,
        Name,
        DeviceType,
        DeviceProfile,
        Protocol,
        ConnectionProfile,
        BindingProfile,
        string.IsNullOrEmpty(TimingProfile) ? null : TimingProfile,
        Enabled,
        Criticality,
        Revision,
        ActiveRevision,
        ConfigurationSha256,
        DateTimeOffset.Parse(CreatedAtUtc, System.Globalization.CultureInfo.InvariantCulture),
        DateTimeOffset.Parse(UpdatedAtUtc, System.Globalization.CultureInfo.InvariantCulture),
        StagedRevision,
        StagedSha256,
        StagedActivationId,
        ActivationPhase);
}

/// <summary>版本化配置资产行（迁移 0006，文档 #44/#45）。</summary>
[SugarTable("device_config_assets")]
internal sealed class DeviceConfigAssetEntity
{
    [SugarColumn(ColumnName = "asset_id", IsPrimaryKey = true)] public string AssetId { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "kind")] public string Kind { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "asset_key")] public string AssetKey { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "version")] public long Version { get; set; }
    [SugarColumn(ColumnName = "content_json")] public string ContentJson { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "sha256")] public string Sha256 { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "created_at_utc")] public string CreatedAtUtc { get; set; } = string.Empty;
}

/// <summary>设备写操作审计行（迁移 0006，文档 #47；无敏感凭证字段）。</summary>
[SugarTable("device_write_audit")]
internal sealed class DeviceWriteAuditEntity
{
    [SugarColumn(ColumnName = "audit_id", IsPrimaryKey = true)] public string AuditId { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "device_id")] public string DeviceId { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "logical_key")] public string LogicalKey { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "operation_kind")] public string OperationKind { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "value_summary")] public string ValueSummary { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "protocol")] public string Protocol { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "correlation_id", IsNullable = true)] public string? CorrelationId { get; set; }
    [SugarColumn(ColumnName = "command_id")] public string CommandId { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "user", IsNullable = true)] public string? User { get; set; }
    [SugarColumn(ColumnName = "requested_at_utc")] public string RequestedAtUtc { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "completed_at_utc")] public string CompletedAtUtc { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "duration_ms")] public int DurationMs { get; set; }
    [SugarColumn(ColumnName = "result_transport_status")] public string ResultTransportStatus { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "protocol_status", IsNullable = true)] public string? ProtocolStatus { get; set; }
}
