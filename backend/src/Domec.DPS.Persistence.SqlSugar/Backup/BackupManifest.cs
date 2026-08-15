using System.Text.Json;
using System.Text.Json.Serialization;

namespace Domec.DPS.Persistence.SqlSugar.Backup;

/// <summary>
/// 双库 Backup Manifest，遵循 Phase 0 Backup/Restore Gate（参见
/// docs/governance/phase-0-deviations-and-gates.md 第 2.3 节）。
/// 两个 SQLite 数据库无法跨库原子提交，Manifest 仅是事后证据，
/// 不等价于一致性快照。
/// </summary>
public sealed record BackupManifest
{
    /// <summary>发布包 ReleaseId（来自 ReleaseOptions.ServerReleaseId）。</summary>
    public required string ReleaseId { get; init; }

    /// <summary>Backup 时刻（UTC），用于关联双库文件和演练日志。</summary>
    public required DateTimeOffset BackupEpoch { get; init; }

    /// <summary>dps.db 当前 SchemaVersion（schema_history 中最新 version）。</summary>
    public required string DpsDbSchemaVersion { get; init; }

    /// <summary>dps.db 文件 SHA256（小写十六进制）。</summary>
    public required string DpsDbSha256 { get; init; }

    /// <summary>identity.db 当前 SchemaVersion（__EFMigrationsHistory 中最新 MigrationId）。</summary>
    public required string IdentityDbSchemaVersion { get; init; }

    /// <summary>identity.db 文件 SHA256（小写十六进制）。</summary>
    public required string IdentityDbSha256 { get; init; }

    /// <summary>Site Configuration 版本；未签署时为 "TODO_SITE_CONFIRMATION"。</summary>
    public required string ConfigurationVersion { get; init; }

    /// <summary>Site Configuration 文件 SHA256；未签署时为空字符串。</summary>
    public required string ConfigurationSha256 { get; init; }

    /// <summary>Manifest 写入时刻（UTC）。</summary>
    public required DateTimeOffset CreatedAtUtc { get; init; }

    /// <summary>触发 Backup 的 Actor UserId/Name。</summary>
    public required string CreatedBy { get; init; }

    /// <summary>Backup 方式，例如 "VACUUM INTO" / "FileCopy"。</summary>
    public required string BackupMethod { get; init; }

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    public string ToJson() => JsonSerializer.Serialize(this, SerializerOptions);

    public static BackupManifest FromJson(string json) =>
        JsonSerializer.Deserialize<BackupManifest>(json, SerializerOptions)
            ?? throw new InvalidOperationException("BackupManifest JSON deserialized to null.");
}
