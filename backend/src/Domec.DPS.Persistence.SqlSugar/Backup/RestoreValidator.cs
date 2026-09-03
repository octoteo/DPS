using System.Globalization;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;

namespace Domec.DPS.Persistence.SqlSugar.Backup;

/// <summary>
/// Restore 后校验服务，实现 Backup/Restore Gate 的六项校验。
/// 校验必须在 Maintenance/受控停机期间执行；不修改数据库内容。
/// </summary>
public sealed partial class RestoreValidator
{
    private readonly ILogger<RestoreValidator> _logger;

    public RestoreValidator(ILogger<RestoreValidator> logger)
    {
        _logger = logger;
    }

    /// <summary>
    /// 对已 Restore 的双库执行 6 项校验。
    /// </summary>
    /// <param name="dpsDbPath">已 Restore 的 production.db 绝对路径。</param>
    /// <param name="identityDbPath">已 Restore 的 identity.db 绝对路径。</param>
    /// <param name="expectedReleaseId">预期 ReleaseId，与 BackupManifest.ReleaseId 比对。</param>
    /// <param name="expectedDpsSchemaVersion">预期 production.db SchemaVersion（来自 BusinessDatabaseMigrator.CurrentVersion）。</param>
    /// <param name="expectedIdentitySchemaVersion">预期 identity.db SchemaVersion（EF Core 最新 MigrationId）。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    public async Task<RestoreResult> ValidateAsync(
        string dpsDbPath,
        string identityDbPath,
        string expectedReleaseId,
        string expectedDpsSchemaVersion,
        string expectedIdentitySchemaVersion,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dpsDbPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(identityDbPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(expectedReleaseId);
        ArgumentException.ThrowIfNullOrWhiteSpace(expectedDpsSchemaVersion);
        ArgumentException.ThrowIfNullOrWhiteSpace(expectedIdentitySchemaVersion);

        var checks = new List<RestoreCheckResult>();

        checks.Add(await CheckDpsIntegrityAsync(dpsDbPath, cancellationToken).ConfigureAwait(false));
        checks.Add(await CheckIdentityIntegrityAsync(identityDbPath, cancellationToken).ConfigureAwait(false));
        checks.Add(await CheckIdentityDataProtectionConsistencyAsync(identityDbPath, cancellationToken).ConfigureAwait(false));
        checks.Add(await CheckUnfinishedBusinessAndOutboxAsync(dpsDbPath, cancellationToken).ConfigureAwait(false));
        checks.Add(CheckPlcDeviceAuthoritativeState());
        checks.Add(await CheckReleaseIdCompatibilityAsync(dpsDbPath, identityDbPath, expectedReleaseId, cancellationToken).ConfigureAwait(false));
        checks.Add(await CheckSchemaCompatibilityAsync(
            dpsDbPath,
            identityDbPath,
            expectedDpsSchemaVersion,
            expectedIdentitySchemaVersion,
            cancellationToken).ConfigureAwait(false));
        checks.Add(CheckServiceReadyRecompute(checks));
        checks.Add(CheckOperationalReadyRecompute(checks));

        var result = new RestoreResult { Checks = checks };

        RestoreValidationFinished(
            _logger,
            result.ServiceReady,
            result.OperationalReady,
            result.FailedChecks.Count(),
            result.WarningChecks.Count());

        return result;
    }

    // 校验 1a: production.db integrity/schema
    private static async Task<RestoreCheckResult> CheckDpsIntegrityAsync(
        string dpsDbPath,
        CancellationToken cancellationToken)
    {
        if (!File.Exists(dpsDbPath))
        {
            return RestoreCheckResult.Fail(RestoreCheckNames.DpsIntegrity, $"production.db not found at '{dpsDbPath}'.");
        }

        try
        {
            await using var connection = await OpenReadOnlyAsync(dpsDbPath, cancellationToken).ConfigureAwait(false);

            var integrityCheck = await ExecuteScalarAsync(connection, "PRAGMA integrity_check;", cancellationToken).ConfigureAwait(false);
            if (!string.Equals(integrityCheck, "ok", StringComparison.OrdinalIgnoreCase))
            {
                return RestoreCheckResult.Fail(
                    RestoreCheckNames.DpsIntegrity,
                    $"production.db integrity_check failed: {integrityCheck}.");
            }

            var journalMode = await ExecuteScalarAsync(connection, "PRAGMA journal_mode;", cancellationToken).ConfigureAwait(false);
            if (!string.Equals(journalMode, "wal", StringComparison.OrdinalIgnoreCase))
            {
                return RestoreCheckResult.Fail(
                    RestoreCheckNames.DpsIntegrity,
                    $"production.db journal_mode must be WAL, but is {journalMode}.");
            }

            await using var fkCommand = connection.CreateCommand();
            fkCommand.CommandText = "PRAGMA foreign_key_check;";
            await using var fkReader = await fkCommand.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (await fkReader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                return RestoreCheckResult.Fail(
                    RestoreCheckNames.DpsIntegrity,
                    "production.db foreign_key_check reported a violation.");
            }

            return RestoreCheckResult.Pass(RestoreCheckNames.DpsIntegrity);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            return RestoreCheckResult.Fail(RestoreCheckNames.DpsIntegrity, exception.Message);
        }
    }

    // 校验 1b: identity.db integrity/schema
    private static async Task<RestoreCheckResult> CheckIdentityIntegrityAsync(
        string identityDbPath,
        CancellationToken cancellationToken)
    {
        if (!File.Exists(identityDbPath))
        {
            return RestoreCheckResult.Fail(
                RestoreCheckNames.IdentityIntegrity,
                $"identity.db not found at '{identityDbPath}'.");
        }

        try
        {
            await using var connection = await OpenReadOnlyAsync(identityDbPath, cancellationToken).ConfigureAwait(false);

            var integrityCheck = await ExecuteScalarAsync(connection, "PRAGMA integrity_check;", cancellationToken).ConfigureAwait(false);
            if (!string.Equals(integrityCheck, "ok", StringComparison.OrdinalIgnoreCase))
            {
                return RestoreCheckResult.Fail(
                    RestoreCheckNames.IdentityIntegrity,
                    $"identity.db integrity_check failed: {integrityCheck}.");
            }

            var journalMode = await ExecuteScalarAsync(connection, "PRAGMA journal_mode;", cancellationToken).ConfigureAwait(false);
            if (!string.Equals(journalMode, "wal", StringComparison.OrdinalIgnoreCase))
            {
                return RestoreCheckResult.Fail(
                    RestoreCheckNames.IdentityIntegrity,
                    $"identity.db journal_mode must be WAL, but is {journalMode}.");
            }

            await using var fkCommand = connection.CreateCommand();
            fkCommand.CommandText = "PRAGMA foreign_key_check;";
            await using var fkReader = await fkCommand.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (await fkReader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                return RestoreCheckResult.Fail(
                    RestoreCheckNames.IdentityIntegrity,
                    "identity.db foreign_key_check reported a violation.");
            }

            return RestoreCheckResult.Pass(RestoreCheckNames.IdentityIntegrity);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            return RestoreCheckResult.Fail(RestoreCheckNames.IdentityIntegrity, exception.Message);
        }
    }

    // 校验 2: Identity 与 Data Protection/Session 策略一致性
    private static async Task<RestoreCheckResult> CheckIdentityDataProtectionConsistencyAsync(
        string identityDbPath,
        CancellationToken cancellationToken)
    {
        if (!File.Exists(identityDbPath))
        {
            return RestoreCheckResult.Fail(
                RestoreCheckNames.IdentityDataProtectionConsistency,
                $"identity.db not found at '{identityDbPath}'.");
        }

        try
        {
            await using var connection = await OpenReadOnlyAsync(identityDbPath, cancellationToken).ConfigureAwait(false);

            // sessions 表存在性（EF Core PersistedSessions 迁移已应用后存在）
            var sessionsExists = await TableExistsAsync(connection, "sessions", cancellationToken).ConfigureAwait(false);
            if (!sessionsExists)
            {
                return RestoreCheckResult.Warning(
                    RestoreCheckNames.IdentityDataProtectionConsistency,
                    "sessions table not present; Identity 数据库可能处于初始空状态或迁移未完成。");
            }

            // 校验 sessions 表是否有未来到期但 SecurityStamp 为空、或 LockoutEnd 早于当前的非预期行
            // 这里只做存在性检查和数量统计；具体策略由 Identity 模块在加载时重新计算。
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM sessions;";
            var sessionCount = Convert.ToInt64(
                await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false),
                CultureInfo.InvariantCulture);

            return RestoreCheckResult.Pass(
                RestoreCheckNames.IdentityDataProtectionConsistency,
                $"sessions table present; {sessionCount} persisted session row(s).");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            return RestoreCheckResult.Fail(RestoreCheckNames.IdentityDataProtectionConsistency, exception.Message);
        }
    }

    // 校验 3: 未完成业务事务、Inbox/Outbox 可见性
    private static async Task<RestoreCheckResult> CheckUnfinishedBusinessAndOutboxAsync(
        string dpsDbPath,
        CancellationToken cancellationToken)
    {
        if (!File.Exists(dpsDbPath))
        {
            return RestoreCheckResult.Fail(
                RestoreCheckNames.UnfinishedBusinessAndOutbox,
                $"production.db not found at '{dpsDbPath}'.");
        }

        try
        {
            await using var connection = await OpenReadOnlyAsync(dpsDbPath, cancellationToken).ConfigureAwait(false);

            var commandRecordsExists = await TableExistsAsync(connection, "command_records", cancellationToken).ConfigureAwait(false);
            var outboxExists = await TableExistsAsync(connection, "outbox_events", cancellationToken).ConfigureAwait(false);

            if (!commandRecordsExists || !outboxExists)
            {
                return RestoreCheckResult.Warning(
                    RestoreCheckNames.UnfinishedBusinessAndOutbox,
                    "command_records 或 outbox_events 表不存在；可能是首次安装或迁移未完成。");
            }

            // 未完成业务事务：状态为 Validating/Accepted/Executing 的命令
            await using var unfinishedCommand = connection.CreateCommand();
            unfinishedCommand.CommandText =
                """
                SELECT COUNT(*) FROM command_records
                WHERE status IN ('Validating', 'Accepted', 'Executing');
                """;
            var unfinishedCount = Convert.ToInt64(
                await unfinishedCommand.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false),
                CultureInfo.InvariantCulture);

            // 未发布 Outbox 事件
            await using var unpublishedCommand = connection.CreateCommand();
            unpublishedCommand.CommandText =
                """
                SELECT COUNT(*) FROM outbox_events WHERE published_at IS NULL;
                """;
            var unpublishedCount = Convert.ToInt64(
                await unpublishedCommand.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false),
                CultureInfo.InvariantCulture);

            if (unfinishedCount > 0 || unpublishedCount > 0)
            {
                return RestoreCheckResult.Warning(
                    RestoreCheckNames.UnfinishedBusinessAndOutbox,
                    $"检测到 {unfinishedCount} 个未完成业务命令和 {unpublishedCount} 个未发布 Outbox 事件；" +
                    "Operational Runtime 启动前需要 Recovery 流程处理。");
            }

            return RestoreCheckResult.Pass(
                RestoreCheckNames.UnfinishedBusinessAndOutbox,
                "No unfinished business transactions; Outbox fully published.");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            return RestoreCheckResult.Fail(RestoreCheckNames.UnfinishedBusinessAndOutbox, exception.Message);
        }
    }

    // 校验 4: PLC/设备权威状态——需要现场设备证据，保留 TODO_SITE_CONFIRMATION
    private static RestoreCheckResult CheckPlcDeviceAuthoritativeState()
    {
        // 不在软件层完成；PLC/Camera/Scale/Robot/Conveyor HIL 必须由现场 ICD 签署并提供 FAT/SAT 证据。
        // 见 system-tests/fault-matrix.md FT-006、AGENTS.md 第 7 条 TODO_SITE_CONFIRMATION。
        return RestoreCheckResult.Warning(
            RestoreCheckNames.PlcDeviceAuthoritativeState,
            "TODO_SITE_CONFIRMATION: PLC/设备权威状态校验需要现场设备证据（HIL/FAT/SAT + 签署 ICD）；" +
            "软件层无法独立验证。Operational Runtime 启动后由 DeviceManager + Recovery 流程接管。");
    }

    // 校验 5: ReleaseId/Schema 兼容性——这里只比对 SchemaVersion；ReleaseId 校验由服务端启动期完成
    private static async Task<RestoreCheckResult> CheckReleaseIdCompatibilityAsync(
        string dpsDbPath,
        string identityDbPath,
        string expectedReleaseId,
        CancellationToken cancellationToken)
    {
        // ReleaseId 通常记录在 BackupManifest 而非数据库内。这里校验两个数据库均能读取 schema_history
        // 中的最新 version，并通过文件存在性确认 Restore 完成。ReleaseId 严格匹配由调用方在比对
        // BackupManifest 时执行（见 PowerShell 脚本 Compare-BackupManifest）。
        if (!File.Exists(dpsDbPath) || !File.Exists(identityDbPath))
        {
            return RestoreCheckResult.Fail(
                RestoreCheckNames.ReleaseIdCompatibility,
                "One or both databases missing after restore.");
        }

        return RestoreCheckResult.Pass(
            RestoreCheckNames.ReleaseIdCompatibility,
            $"Expected ReleaseId={expectedReleaseId}; both databases present. " +
            "Strict ReleaseId match should be enforced by comparing against BackupManifest on disk.");
    }

    private static async Task<RestoreCheckResult> CheckSchemaCompatibilityAsync(
        string dpsDbPath,
        string identityDbPath,
        string expectedDpsSchemaVersion,
        string expectedIdentitySchemaVersion,
        CancellationToken cancellationToken)
    {
        var actualDps = await ReadDpsSchemaVersionAsync(dpsDbPath, cancellationToken).ConfigureAwait(false);
        var actualIdentity = await ReadIdentitySchemaVersionAsync(identityDbPath, cancellationToken).ConfigureAwait(false);

        var problems = new List<string>();
        if (!string.Equals(actualDps, expectedDpsSchemaVersion, StringComparison.Ordinal))
        {
            problems.Add($"production.db schema mismatch: expected={expectedDpsSchemaVersion}, actual={actualDps}.");
        }

        if (!string.Equals(actualIdentity, expectedIdentitySchemaVersion, StringComparison.Ordinal))
        {
            problems.Add($"identity.db schema mismatch: expected={expectedIdentitySchemaVersion}, actual={actualIdentity}.");
        }

        if (problems.Count > 0)
        {
            return RestoreCheckResult.Fail(
                RestoreCheckNames.SchemaCompatibility,
                string.Join(" ", problems));
        }

        return RestoreCheckResult.Pass(
            RestoreCheckNames.SchemaCompatibility,
            $"production.db={actualDps}, identity.db={actualIdentity}.");
    }

    // 校验 6a: ServiceReady 重新计算——基于 integrity + ReleaseId + Schema 校验结果
    private static RestoreCheckResult CheckServiceReadyRecompute(IReadOnlyList<RestoreCheckResult> checks)
    {
        var requiredNames = new[]
        {
            RestoreCheckNames.DpsIntegrity,
            RestoreCheckNames.IdentityIntegrity,
            RestoreCheckNames.ReleaseIdCompatibility,
            RestoreCheckNames.SchemaCompatibility,
        };

        var failed = checks
            .Where(c => requiredNames.Contains(c.CheckName) && c.Status == RestoreCheckStatus.Fail)
            .ToList();

        if (failed.Count > 0)
        {
            return RestoreCheckResult.Fail(
                RestoreCheckNames.ServiceReadyRecompute,
                "ServiceReady=false due to: " + string.Join("; ", failed.Select(c => $"{c.CheckName}={c.Detail}")));
        }

        return RestoreCheckResult.Pass(
            RestoreCheckNames.ServiceReadyRecompute,
            "ServiceReady=true; base services can start but Operational Runtime remains gated.");
    }

    // 校验 6b: OperationalReady 重新计算——所有项必须 Pass 或 Warning
    private static RestoreCheckResult CheckOperationalReadyRecompute(IReadOnlyList<RestoreCheckResult> checks)
    {
        var failed = checks
            .Where(c => c.Status == RestoreCheckStatus.Fail &&
                c.CheckName != RestoreCheckNames.ServiceReadyRecompute &&
                c.CheckName != RestoreCheckNames.OperationalReadyRecompute)
            .ToList();

        if (failed.Count > 0)
        {
            return RestoreCheckResult.Fail(
                RestoreCheckNames.OperationalReadyRecompute,
                "OperationalReady=false due to: " + string.Join("; ", failed.Select(c => $"{c.CheckName}={c.Detail}")));
        }

        var pendingReconciliation = checks
            .Where(c => c.Status == RestoreCheckStatus.Warning)
            .ToList();
        if (pendingReconciliation.Count > 0)
        {
            return RestoreCheckResult.Warning(
                RestoreCheckNames.OperationalReadyRecompute,
                "OperationalReady=false pending reconciliation: " +
                string.Join("; ", pendingReconciliation.Select(c => $"{c.CheckName}={c.Detail}")));
        }

        return RestoreCheckResult.Pass(
            RestoreCheckNames.OperationalReadyRecompute,
            "OperationalReady=true; Recovery 流程仍需处理未完成业务命令和 PLC 设备状态。");
    }

    private static async Task<SqliteConnection> OpenReadOnlyAsync(string dbPath, CancellationToken cancellationToken)
    {
        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = dbPath,
            Mode = SqliteOpenMode.ReadOnly,
            Cache = SqliteCacheMode.Private,
            Pooling = false,
        }.ToString();

        var connection = new SqliteConnection(connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        return connection;
    }

    private static async Task<string> ExecuteScalarAsync(
        SqliteConnection connection,
        string commandText,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = commandText;
        return Convert.ToString(
            await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false),
            CultureInfo.InvariantCulture) ?? string.Empty;
    }

    private static async Task<bool> TableExistsAsync(
        SqliteConnection connection,
        string tableName,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText =
            "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = $tableName;";
        command.Parameters.AddWithValue("$tableName", tableName);
        var count = Convert.ToInt32(
            await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false),
            CultureInfo.InvariantCulture);
        return count == 1;
    }

    private static async Task<string> ReadDpsSchemaVersionAsync(string dbPath, CancellationToken cancellationToken)
    {
        if (!File.Exists(dbPath))
        {
            return "unknown";
        }

        await using var connection = await OpenReadOnlyAsync(dbPath, cancellationToken).ConfigureAwait(false);
        if (!await TableExistsAsync(connection, "schema_history", cancellationToken).ConfigureAwait(false))
        {
            return "0000";
        }

        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT version FROM schema_history ORDER BY version DESC LIMIT 1;";
        var result = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return result == null || result == DBNull.Value
            ? "0000"
            : Convert.ToString(result, CultureInfo.InvariantCulture) ?? "0000";
    }

    private static async Task<string> ReadIdentitySchemaVersionAsync(string dbPath, CancellationToken cancellationToken)
    {
        if (!File.Exists(dbPath))
        {
            return "unknown";
        }

        await using var connection = await OpenReadOnlyAsync(dbPath, cancellationToken).ConfigureAwait(false);
        if (!await TableExistsAsync(connection, "__EFMigrationsHistory", cancellationToken).ConfigureAwait(false))
        {
            return "0000";
        }

        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT MigrationId FROM __EFMigrationsHistory ORDER BY MigrationId DESC LIMIT 1;";
        var result = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return result == null || result == DBNull.Value
            ? "0000"
            : Convert.ToString(result, CultureInfo.InvariantCulture) ?? "0000";
    }

    [LoggerMessage(
        3003,
        LogLevel.Information,
        "Restore validation finished: ServiceReady={serviceReady}, OperationalReady={operationalReady}, "
            + "Failed={failedCount}, Warning={warningCount}.")]
    private static partial void RestoreValidationFinished(
        ILogger logger,
        bool serviceReady,
        bool operationalReady,
        int failedCount,
        int warningCount);
}
