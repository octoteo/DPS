using System.Globalization;
using Domec.DPS.Domain.Production;
using SqlSugar;

namespace Domec.DPS.Persistence.SqlSugar.Production;

[SugarTable("control_leases")]
internal sealed class ControlLeaseEntity
{
    [SugarColumn(ColumnName = "lease_id", IsPrimaryKey = true)] public string LeaseId { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "target")] public string Target { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "owner_user_id")] public string OwnerUserId { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "terminal_id")] public string TerminalId { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "status")] public string Status { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "last_heartbeat_at")] public string LastHeartbeatAt { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "version")] public long Version { get; set; }
    [SugarColumn(ColumnName = "created_at")] public string CreatedAt { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "updated_at")] public string UpdatedAt { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "ended_at", IsNullable = true)] public string? EndedAt { get; set; }

    public static ControlLeaseEntity FromDomain(ControlLease lease) => new()
    {
        LeaseId = lease.Id.ToString("D"),
        Target = lease.Target,
        OwnerUserId = lease.OwnerUserId,
        TerminalId = lease.TerminalId,
        Status = lease.Status.ToString(),
        LastHeartbeatAt = lease.LastHeartbeatAt.ToString("O"),
        Version = lease.Version,
        CreatedAt = lease.CreatedAt.ToString("O"),
        UpdatedAt = lease.UpdatedAt.ToString("O"),
        EndedAt = lease.EndedAt?.ToString("O"),
    };

    public ControlLease ToDomain() => ControlLease.Rehydrate(
        Guid.Parse(LeaseId),
        Target,
        OwnerUserId,
        TerminalId,
        Enum.Parse<ControlLeaseStatus>(Status, ignoreCase: false),
        Parse(LastHeartbeatAt),
        Version,
        Parse(CreatedAt),
        Parse(UpdatedAt),
        ParseNullable(EndedAt));

    private static DateTimeOffset Parse(string value) =>
        DateTimeOffset.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);

    private static DateTimeOffset? ParseNullable(string? value) =>
        value is null ? null : Parse(value);
}

[SugarTable("remote_control_policy")]
internal sealed class RemoteControlPolicyEntity
{
    [SugarColumn(ColumnName = "id", IsPrimaryKey = true)] public int Id { get; set; }
    [SugarColumn(ColumnName = "enabled")] public bool Enabled { get; set; }
    [SugarColumn(ColumnName = "changed_by", IsNullable = true)] public string? ChangedBy { get; set; }
    [SugarColumn(ColumnName = "changed_at")] public string ChangedAt { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "version")] public long Version { get; set; }

    public static RemoteControlPolicyEntity FromDomain(RemoteControlPolicyState state) => new()
    {
        Id = 1,
        Enabled = state.Enabled,
        ChangedBy = state.ChangedBy,
        ChangedAt = state.ChangedAt.ToString("O"),
        Version = state.Version,
    };

    public RemoteControlPolicyState ToDomain() => RemoteControlPolicyState.Rehydrate(
        Enabled,
        ChangedBy,
        Parse(ChangedAt),
        Version);

    private static DateTimeOffset Parse(string value) =>
        DateTimeOffset.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
}
