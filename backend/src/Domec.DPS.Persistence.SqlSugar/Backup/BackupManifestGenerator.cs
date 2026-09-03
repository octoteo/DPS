using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;

namespace Domec.DPS.Persistence.SqlSugar.Backup;

/// <summary>
/// 生成双库 Backup Manifest，供 Backup/Restore Gate 复验。
/// 该类只读取两个 SQLite 文件并计算 SHA256/SchemaVersion，不做跨库原子保证。
/// </summary>
public sealed partial class BackupManifestGenerator
{
    private readonly ILogger<BackupManifestGenerator> _logger;

    public BackupManifestGenerator(ILogger<BackupManifestGenerator> logger)
    {
        _logger = logger;
    }

    /// <summary>
    /// 生成 Backup Manifest。
    /// </summary>
    /// <param name="dpsDbPath">production.db 绝对路径。</param>
    /// <param name="identityDbPath">identity.db 绝对路径。</param>
    /// <param name="releaseId">发布包 ReleaseId。</param>
    /// <param name="createdBy">触发 Backup 的 Actor。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <param name="backupMethod">Backup 方式，默认 "VACUUM INTO"。</param>
    /// <param name="configurationVersion">Site Configuration 版本；未签署时传 "TODO_SITE_CONFIRMATION"。</param>
    /// <param name="configurationSha256">Site Configuration SHA256；未签署时传空字符串。</param>
    public async Task<BackupManifest> GenerateAsync(
        string dpsDbPath,
        string identityDbPath,
        string releaseId,
        string createdBy,
        CancellationToken cancellationToken,
        string backupMethod = "VACUUM INTO",
        string configurationVersion = "TODO_SITE_CONFIRMATION",
        string configurationSha256 = "")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dpsDbPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(identityDbPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(releaseId);
        ArgumentException.ThrowIfNullOrWhiteSpace(createdBy);

        if (!File.Exists(dpsDbPath))
        {
            throw new FileNotFoundException("production.db file not found.", dpsDbPath);
        }

        if (!File.Exists(identityDbPath))
        {
            throw new FileNotFoundException("identity.db file not found.", identityDbPath);
        }

        cancellationToken.ThrowIfCancellationRequested();

        var backupEpoch = DateTimeOffset.UtcNow;
        var dpsSha256 = await ComputeSha256Async(dpsDbPath, cancellationToken).ConfigureAwait(false);
        var identitySha256 = await ComputeSha256Async(identityDbPath, cancellationToken).ConfigureAwait(false);
        var dpsSchemaVersion = await ReadDpsSchemaVersionAsync(dpsDbPath, cancellationToken).ConfigureAwait(false);
        var identitySchemaVersion = await ReadIdentitySchemaVersionAsync(identityDbPath, cancellationToken).ConfigureAwait(false);

        var manifest = new BackupManifest
        {
            ReleaseId = releaseId,
            BackupEpoch = backupEpoch,
            DpsDbSchemaVersion = dpsSchemaVersion,
            DpsDbSha256 = dpsSha256,
            IdentityDbSchemaVersion = identitySchemaVersion,
            IdentityDbSha256 = identitySha256,
            ConfigurationVersion = configurationVersion,
            ConfigurationSha256 = configurationSha256,
            CreatedAtUtc = DateTimeOffset.UtcNow,
            CreatedBy = createdBy,
            BackupMethod = backupMethod,
        };

        ManifestGenerated(
            _logger,
            manifest.ReleaseId,
            manifest.DpsDbSchemaVersion,
            manifest.DpsDbSha256,
            manifest.IdentityDbSchemaVersion,
            manifest.IdentityDbSha256,
            manifest.BackupMethod);

        return manifest;
    }

    /// <summary>
    /// 使用 SQLite VACUUM INTO 在线生成备份文件。VACUUM INTO 是 SQLite 3.27+ 的非阻塞快照方式。
    /// </summary>
    public async Task VacuumIntoAsync(string sourceDbPath, string destinationDbPath, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceDbPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationDbPath);

        if (!File.Exists(sourceDbPath))
        {
            throw new FileNotFoundException("Source database not found.", sourceDbPath);
        }

        var destinationDir = Path.GetDirectoryName(destinationDbPath);
        if (!string.IsNullOrEmpty(destinationDir))
        {
            Directory.CreateDirectory(destinationDir);
        }

        if (File.Exists(destinationDbPath))
        {
            File.Delete(destinationDbPath);
        }

        cancellationToken.ThrowIfCancellationRequested();

        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = sourceDbPath,
            Mode = SqliteOpenMode.ReadWrite,
            Cache = SqliteCacheMode.Private,
            Pooling = false,
        }.ToString();

        await using var connection = new SqliteConnection(connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);

        var escaped = destinationDbPath.Replace("'", "''");
        await using var command = connection.CreateCommand();
        command.CommandText = $"VACUUM INTO '{escaped}';";
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);

        var destinationConnectionString = new SqliteConnectionStringBuilder
        {
            DataSource = destinationDbPath,
            Mode = SqliteOpenMode.ReadWrite,
            Cache = SqliteCacheMode.Private,
            Pooling = false,
        }.ToString();
        await using (var destination = new SqliteConnection(destinationConnectionString))
        {
            await destination.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var wal = destination.CreateCommand();
            wal.CommandText = "PRAGMA journal_mode=WAL;";
            var journalMode = Convert.ToString(
                await wal.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false),
                System.Globalization.CultureInfo.InvariantCulture);
            if (!string.Equals(journalMode, "wal", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    $"Backup snapshot could not enable WAL journal mode; SQLite returned '{journalMode}'.");
            }

            await using var synchronous = destination.CreateCommand();
            synchronous.CommandText = "PRAGMA synchronous=FULL;";
            await synchronous.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        VacuumIntoCompleted(_logger, sourceDbPath, destinationDbPath);
    }

    private static async Task<string> ComputeSha256Async(string filePath, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(
            filePath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite,
            bufferSize: 81920,
            options: FileOptions.Asynchronous | FileOptions.SequentialScan);
        var hash = await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private static async Task<string> ReadDpsSchemaVersionAsync(string dbPath, CancellationToken cancellationToken)
    {
        // schema_history 表在首次安装、迁移未应用前不存在；返回 "0000" 表示空数据库。
        return await ReadScalarFromHistoryAsync(
            dbPath,
            "SELECT version FROM schema_history ORDER BY version DESC LIMIT 1;",
            tableExistsQuery: "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='schema_history';",
            emptyValue: "0000",
            cancellationToken).ConfigureAwait(false);
    }

    private static async Task<string> ReadIdentitySchemaVersionAsync(string dbPath, CancellationToken cancellationToken)
    {
        // __EFMigrationsHistory 表在首次安装前不存在；返回 "0000" 表示空数据库。
        return await ReadScalarFromHistoryAsync(
            dbPath,
            "SELECT MigrationId FROM __EFMigrationsHistory ORDER BY MigrationId DESC LIMIT 1;",
            tableExistsQuery: "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='__EFMigrationsHistory';",
            emptyValue: "0000",
            cancellationToken).ConfigureAwait(false);
    }

    private static async Task<string> ReadScalarFromHistoryAsync(
        string dbPath,
        string valueQuery,
        string tableExistsQuery,
        string emptyValue,
        CancellationToken cancellationToken)
    {
        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = dbPath,
            Mode = SqliteOpenMode.ReadOnly,
            Cache = SqliteCacheMode.Private,
            Pooling = false,
        }.ToString();

        await using var connection = new SqliteConnection(connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);

        await using (var existsCommand = connection.CreateCommand())
        {
            existsCommand.CommandText = tableExistsQuery;
            var count = Convert.ToInt32(
                await existsCommand.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false),
                System.Globalization.CultureInfo.InvariantCulture);
            if (count == 0)
            {
                return emptyValue;
            }
        }

        await using var valueCommand = connection.CreateCommand();
        valueCommand.CommandText = valueQuery;
        var result = await valueCommand.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        if (result == null || result == DBNull.Value)
        {
            return emptyValue;
        }

        return Convert.ToString(result, System.Globalization.CultureInfo.InvariantCulture)
            ?? emptyValue;
    }

    [LoggerMessage(
        3001,
        LogLevel.Information,
        "Generated backup manifest: ReleaseId={releaseId}, DpsSchema={dpsSchema}, DpsSha256={dpsSha256}, "
            + "IdentitySchema={identitySchema}, IdentitySha256={identitySha256}, Method={method}.")]
    private static partial void ManifestGenerated(
        ILogger logger,
        string releaseId,
        string dpsSchema,
        string dpsSha256,
        string identitySchema,
        string identitySha256,
        string method);

    [LoggerMessage(
        3002,
        LogLevel.Information,
        "VACUUM INTO completed: source={source}, destination={destination}.")]
    private static partial void VacuumIntoCompleted(ILogger logger, string source, string destination);
}
