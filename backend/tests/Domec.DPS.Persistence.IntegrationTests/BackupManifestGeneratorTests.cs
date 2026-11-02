using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Domec.DPS.Persistence.SqlSugar;
using Domec.DPS.Persistence.SqlSugar.Backup;
using Domec.DPS.Persistence.SqlSugar.Migrations;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Domec.DPS.Persistence.IntegrationTests;

public sealed class BackupManifestGeneratorTests : IAsyncLifetime
{
    private readonly string _directory = Path.Combine(
        Path.GetTempPath(),
        "Domec.DPS.Tests.Backup",
        Guid.NewGuid().ToString("N"));

    public Task InitializeAsync()
    {
        Directory.CreateDirectory(_directory);
        return Task.CompletedTask;
    }

    public Task DisposeAsync()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }

        return Task.CompletedTask;
    }

    [Fact]
    public void RestoreReadinessFailsClosedWhenRequiredChecksAreMissingOrReconciliationIsPending()
    {
        var missing = new RestoreResult { Checks = [] };
        Assert.False(missing.ServiceReady);
        Assert.False(missing.OperationalReady);

        var pending = new RestoreResult
        {
            Checks =
            [
                RestoreCheckResult.Pass(RestoreCheckNames.DpsIntegrity),
                RestoreCheckResult.Pass(RestoreCheckNames.IdentityIntegrity),
                RestoreCheckResult.Pass(RestoreCheckNames.ReleaseIdCompatibility),
                RestoreCheckResult.Pass(RestoreCheckNames.SchemaCompatibility),
                RestoreCheckResult.Warning(
                    RestoreCheckNames.OperationalReadyRecompute,
                    "PLC/device reconciliation pending."),
            ],
        };
        Assert.True(pending.ServiceReady);
        Assert.False(pending.OperationalReady);
    }

    [Fact]
    public async Task GenerateAsync_WithMigratedDatabases_PopulatesManifestWithSchemaVersionAndSha256()
    {
        var dpsDbPath = Path.Combine(_directory, "dps.db");
        var identityDbPath = Path.Combine(_directory, "identity.db");

        await using var provider = CreateDpsProvider(dpsDbPath);
        var migrator = provider.GetRequiredService<IBusinessDatabaseMigrator>();
        await migrator.MigrateAsync(CancellationToken.None);

        await CreateIdentityHistoryAsync(identityDbPath, "20260810162212_InitialIdentity");

        var generator = new BackupManifestGenerator(NullLogger<BackupManifestGenerator>.Instance);
        var manifest = await generator.GenerateAsync(
            dpsDbPath,
            identityDbPath,
            releaseId: "0.1.0-test",
            createdBy: "test-user",
            CancellationToken.None,
            backupMethod: "VACUUM INTO");

        Assert.Equal("0.1.0-test", manifest.ReleaseId);
        Assert.Equal("0030", manifest.DpsDbSchemaVersion);
        Assert.Equal("20260810162212_InitialIdentity", manifest.IdentityDbSchemaVersion);
        Assert.Equal("VACUUM INTO", manifest.BackupMethod);
        Assert.Equal("test-user", manifest.CreatedBy);
        Assert.Equal("TODO_SITE_CONFIRMATION", manifest.ConfigurationVersion);
        Assert.Equal(string.Empty, manifest.ConfigurationSha256);

        var expectedDpsSha = await ComputeSha256Async(dpsDbPath);
        var expectedIdentitySha = await ComputeSha256Async(identityDbPath);
        Assert.Equal(expectedDpsSha, manifest.DpsDbSha256);
        Assert.Equal(expectedIdentitySha, manifest.IdentityDbSha256);

        Assert.True(manifest.BackupEpoch <= DateTimeOffset.UtcNow);
        Assert.True(manifest.CreatedAtUtc >= manifest.BackupEpoch);
    }

    [Fact]
    public async Task GenerateAsync_WithMissingHistoryTables_ReturnsZeroSchemaVersion()
    {
        var dpsDbPath = Path.Combine(_directory, "empty-dps.db");
        var identityDbPath = Path.Combine(_directory, "empty-identity.db");

        await CreateEmptySqliteDatabaseAsync(dpsDbPath);
        await CreateEmptySqliteDatabaseAsync(identityDbPath);

        var generator = new BackupManifestGenerator(NullLogger<BackupManifestGenerator>.Instance);
        var manifest = await generator.GenerateAsync(
            dpsDbPath,
            identityDbPath,
            releaseId: "0.1.0-empty",
            createdBy: "test-empty",
            CancellationToken.None);

        Assert.Equal("0000", manifest.DpsDbSchemaVersion);
        Assert.Equal("0000", manifest.IdentityDbSchemaVersion);

        var expectedDpsSha = await ComputeSha256Async(dpsDbPath);
        var expectedIdentitySha = await ComputeSha256Async(identityDbPath);
        Assert.Equal(expectedDpsSha, manifest.DpsDbSha256);
        Assert.Equal(expectedIdentitySha, manifest.IdentityDbSha256);
    }

    [Fact]
    public async Task GenerateAsync_ThrowsForMissingDpsDb()
    {
        var generator = new BackupManifestGenerator(NullLogger<BackupManifestGenerator>.Instance);
        await Assert.ThrowsAsync<FileNotFoundException>(() => generator.GenerateAsync(
            Path.Combine(_directory, "missing-dps.db"),
            Path.Combine(_directory, "missing-identity.db"),
            "r",
            "u",
            CancellationToken.None));
    }

    [Fact]
    public async Task ToJson_FromJson_RoundTripPreservesAllFields()
    {
        var dpsDbPath = Path.Combine(_directory, "roundtrip-dps.db");
        var identityDbPath = Path.Combine(_directory, "roundtrip-identity.db");

        await using var provider = CreateDpsProvider(dpsDbPath);
        await provider.GetRequiredService<IBusinessDatabaseMigrator>().MigrateAsync(CancellationToken.None);
        await CreateIdentityHistoryAsync(identityDbPath, "20260811021020_PersistedSessions");

        var generator = new BackupManifestGenerator(NullLogger<BackupManifestGenerator>.Instance);
        var original = await generator.GenerateAsync(
            dpsDbPath,
            identityDbPath,
            releaseId: "1.2.3-release",
            createdBy: "roundtrip-user",
            CancellationToken.None,
            backupMethod: "FileCopy",
            configurationVersion: "site-2026-08-14",
            configurationSha256: "abc123");

        var json = original.ToJson();
        Assert.Contains("\"releaseId\": \"1.2.3-release\"", json);
        Assert.Contains("\"backupMethod\": \"FileCopy\"", json);
        Assert.Contains("\"configurationVersion\": \"site-2026-08-14\"", json);
        Assert.Contains("\"configurationSha256\": \"abc123\"", json);

        var deserialized = BackupManifest.FromJson(json);
        Assert.Equal(original.ReleaseId, deserialized.ReleaseId);
        Assert.Equal(original.BackupEpoch, deserialized.BackupEpoch);
        Assert.Equal(original.DpsDbSchemaVersion, deserialized.DpsDbSchemaVersion);
        Assert.Equal(original.DpsDbSha256, deserialized.DpsDbSha256);
        Assert.Equal(original.IdentityDbSchemaVersion, deserialized.IdentityDbSchemaVersion);
        Assert.Equal(original.IdentityDbSha256, deserialized.IdentityDbSha256);
        Assert.Equal(original.ConfigurationVersion, deserialized.ConfigurationVersion);
        Assert.Equal(original.ConfigurationSha256, deserialized.ConfigurationSha256);
        Assert.Equal(original.CreatedAtUtc, deserialized.CreatedAtUtc);
        Assert.Equal(original.CreatedBy, deserialized.CreatedBy);
        Assert.Equal(original.BackupMethod, deserialized.BackupMethod);
    }

    [Fact]
    public async Task VacuumIntoAsync_CreatesValidBackupWithConsistentSchema()
    {
        var dpsDbPath = Path.Combine(_directory, "vacuum-source.db");
        var destinationPath = Path.Combine(_directory, "subdir", "vacuum-dest.db");

        await using var provider = CreateDpsProvider(dpsDbPath);
        await provider.GetRequiredService<IBusinessDatabaseMigrator>().MigrateAsync(CancellationToken.None);

        var generator = new BackupManifestGenerator(NullLogger<BackupManifestGenerator>.Instance);
        await generator.VacuumIntoAsync(dpsDbPath, destinationPath, CancellationToken.None);

        Assert.True(File.Exists(destinationPath));

        // VACUUM INTO 产生紧凑化副本，字节级 SHA256 会与源文件不同；
        // 校验逻辑一致性：integrity_check 通过、Schema 版本一致、表存在。
        await using var connection = new SqliteConnection($"Data Source={destinationPath};Mode=ReadOnly");
        await connection.OpenAsync();

        await using var integrityCommand = connection.CreateCommand();
        integrityCommand.CommandText = "PRAGMA integrity_check;";
        var integrity = Convert.ToString(
            await integrityCommand.ExecuteScalarAsync(),
            System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal("ok", integrity);

        await using var journalCommand = connection.CreateCommand();
        journalCommand.CommandText = "PRAGMA journal_mode;";
        var journalMode = Convert.ToString(
            await journalCommand.ExecuteScalarAsync(),
            System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal("wal", journalMode);

        await using var versionCommand = connection.CreateCommand();
        versionCommand.CommandText = "SELECT version FROM schema_history ORDER BY version DESC LIMIT 1;";
        var version = Convert.ToString(
            await versionCommand.ExecuteScalarAsync(),
            System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal("0030", version);

        await using var tableCommand = connection.CreateCommand();
        tableCommand.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='command_records';";
        var tableCount = Convert.ToInt32(
            await tableCommand.ExecuteScalarAsync(),
            System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal(1, tableCount);
    }

    [Fact]
    public async Task GenerateAsync_TwoConsecutiveCallsReturnStableSha256()
    {
        var dpsDbPath = Path.Combine(_directory, "stable-dps.db");
        var identityDbPath = Path.Combine(_directory, "stable-identity.db");

        await using var provider = CreateDpsProvider(dpsDbPath);
        await provider.GetRequiredService<IBusinessDatabaseMigrator>().MigrateAsync(CancellationToken.None);
        await CreateIdentityHistoryAsync(identityDbPath, "20260810162212_InitialIdentity");

        var generator = new BackupManifestGenerator(NullLogger<BackupManifestGenerator>.Instance);
        var first = await generator.GenerateAsync(dpsDbPath, identityDbPath, "r", "u", CancellationToken.None);
        var second = await generator.GenerateAsync(dpsDbPath, identityDbPath, "r", "u", CancellationToken.None);

        Assert.Equal(first.DpsDbSha256, second.DpsDbSha256);
        Assert.Equal(first.IdentityDbSha256, second.IdentityDbSha256);
        Assert.Equal(first.DpsDbSchemaVersion, second.DpsDbSchemaVersion);
        Assert.Equal(first.IdentityDbSchemaVersion, second.IdentityDbSchemaVersion);
    }

    private static async Task<string> ComputeSha256Async(string filePath)
    {
        await using var stream = new FileStream(
            filePath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite,
            bufferSize: 81920,
            options: FileOptions.Asynchronous | FileOptions.SequentialScan);
        var hash = await SHA256.HashDataAsync(stream);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private static async Task CreateEmptySqliteDatabaseAsync(string path)
    {
        var connectionString = $"Data Source={path};Mode=ReadWriteCreate";
        await using var connection = new SqliteConnection(connectionString);
        await connection.OpenAsync();
        // 仅创建数据库文件，不创建任何表
        await using var command = connection.CreateCommand();
        command.CommandText = "CREATE TABLE IF NOT EXISTS _placeholder (id INTEGER PRIMARY KEY);";
        await command.ExecuteNonQueryAsync();
    }

    private static async Task CreateIdentityHistoryAsync(string path, string latestMigrationId)
    {
        var connectionString = $"Data Source={path};Mode=ReadWriteCreate";
        await using var connection = new SqliteConnection(connectionString);
        await connection.OpenAsync();

        await using (var pragma = connection.CreateCommand())
        {
            pragma.CommandText = "PRAGMA journal_mode=WAL;";
            await pragma.ExecuteNonQueryAsync();
        }

        await using (var create = connection.CreateCommand())
        {
            create.CommandText =
                """
                CREATE TABLE IF NOT EXISTS __EFMigrationsHistory (
                    MigrationId TEXT NOT NULL PRIMARY KEY,
                    ProductVersion TEXT NOT NULL
                );
                """;
            await create.ExecuteNonQueryAsync();
        }

        await using (var insert = connection.CreateCommand())
        {
            insert.CommandText =
                """
                INSERT INTO __EFMigrationsHistory(MigrationId, ProductVersion)
                VALUES ($id, $version);
                """;
            insert.Parameters.AddWithValue("$id", latestMigrationId);
            insert.Parameters.AddWithValue("$version", "10.0.10");
            await insert.ExecuteNonQueryAsync();
        }
    }

    private static ServiceProvider CreateDpsProvider(string dpsDbPath)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Persistence:Dps:DatabasePath"] = dpsDbPath,
                ["Persistence:Dps:BusyTimeoutSeconds"] = "5",
            })
            .Build();
        var services = new ServiceCollection();
        services.AddDpsPersistence(configuration);
        return services.BuildServiceProvider(validateScopes: true);
    }
}
