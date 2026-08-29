using System.Globalization;
using Domec.DPS.Persistence.SqlSugar;
using Domec.DPS.Persistence.SqlSugar.Migrations;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Domec.DPS.Persistence.IntegrationTests;

/// <summary>
/// 验证 BusinessDatabaseMigrator 在 Schema mismatch（旧 Schema、表结构不匹配）时的拒绝启动行为，
/// 以及 Migrate 模式下 Schema 升级与 SchemaVersion 记录的正确性。
///
/// 这对应 DPS 工程规则 #4（Contract 变更必须同步 Schema/Contract Test）和 #9：
/// Server 在 ValidateOnly 模式下调用 IBusinessDatabaseMigrator.ValidateAsync，
/// 失败时 Operational Runtime 必须拒绝启动。
/// </summary>
public sealed class SchemaMismatchTests : IAsyncLifetime
{
    private readonly string _directory = Path.Combine(
        Path.GetTempPath(),
        "Domec.DPS.Tests.SchemaMismatch",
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
    public async Task ValidateAsync_RejectsLegacySchemaMissingLatestMigration()
    {
        var dbPath = await CreateLegacySchemaDatabaseAsync();

        await using var provider = CreateProvider(dbPath);
        var migrator = provider.GetRequiredService<IBusinessDatabaseMigrator>();

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => migrator.ValidateAsync(CancellationToken.None));

        Assert.Contains("missing required migration 0009", exception.Message);
        Assert.Contains("current is 0009", exception.Message);
    }

    [Fact]
    public async Task ValidateAsync_RejectsLegacyTableShapeWithDroppedColumn()
    {
        var dbPath = await CreateMigratedDatabaseAsync();
        SqliteConnection.ClearAllPools();

        // Simulate a legacy schema by removing a column added in a later migration.
        // SQLite supports ALTER TABLE DROP COLUMN since 3.35.0 (Microsoft.Data.Sqlite bundles a recent version).
        await using (var connection = new SqliteConnection($"Data Source={dbPath};Cache=Shared"))
        {
            await connection.OpenAsync();
            await using var cmd = connection.CreateCommand();
            cmd.CommandText = "ALTER TABLE materials DROP COLUMN tare_weight_kg;";
            await cmd.ExecuteNonQueryAsync();
        }

        SqliteConnection.ClearAllPools();

        await using var provider = CreateProvider(dbPath);
        var migrator = provider.GetRequiredService<IBusinessDatabaseMigrator>();

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => migrator.ValidateAsync(CancellationToken.None));

        Assert.Contains("does not match the required 0009 schema", exception.Message);
        Assert.Contains("materials", exception.Message);
    }

    [Fact]
    public async Task GetStatusAsync_ReportsNonWritableWhenSchemaMismatches()
    {
        // 对应"Server 在 ValidateOnly 模式下拒绝启动 Operational Runtime"：
        // Server 启动时调用 ValidateAsync（ValidateOnly 模式），失败则拒绝启动 Operational Runtime。
        // GetStatusAsync 是 Runtime 启动前用来判定是否可进入 Operational 状态的探针，
        // 当 Schema mismatch 时必须返回 Writable=false 并附 DisabledReason，Runtime 才能拒绝启动。
        var dbPath = await CreateLegacySchemaDatabaseAsync();

        await using var provider = CreateProvider(dbPath);
        var migrator = provider.GetRequiredService<IBusinessDatabaseMigrator>();

        var status = await migrator.GetStatusAsync(CancellationToken.None);

        Assert.False(status.Writable);
        Assert.NotNull(status.DisabledReason);
        Assert.Contains("missing required migration 0009", status.DisabledReason);
        Assert.Equal("unknown", status.Version);
    }

    [Fact]
    public async Task GetStatusAsync_ReportsNonWritableWhenDatabaseFileMissing()
    {
        // 对应"Server 在 ValidateOnly 模式下拒绝启动 Operational Runtime"的另一种失败路径：
        // 数据库文件本身缺失（首次部署未先执行 Migrate）。
        var dbPath = Path.Combine(_directory, "missing.db");

        await using var provider = CreateProvider(dbPath);
        var migrator = provider.GetRequiredService<IBusinessDatabaseMigrator>();

        var status = await migrator.GetStatusAsync(CancellationToken.None);

        Assert.False(status.Writable);
        Assert.NotNull(status.DisabledReason);
        Assert.Contains("Business database does not exist", status.DisabledReason);
        Assert.Equal("unknown", status.Version);
    }

    [Fact]
    public async Task MigrateAsync_UpgradesLegacySchemaToCurrentVersion()
    {
        var dbPath = await CreateLegacySchemaDatabaseAsync();
        var historicalChecksums = await ReadChecksumsAsync(dbPath, "0009");

        await using var provider = CreateProvider(dbPath);
        var migrator = provider.GetRequiredService<IBusinessDatabaseMigrator>();

        // Migrate 模式：Server 启动时若 DatabaseStartup:Mode=Migrate，调用 MigrateAsync 升级 Schema。
        await migrator.MigrateAsync(CancellationToken.None);

        // 升级后 ValidateAsync 必须通过（对应 Server 切回 ValidateOnly 模式后能正常启动 Operational Runtime）。
        await migrator.ValidateAsync(CancellationToken.None);

        // 升级后的表必须存在且结构正确。
        Assert.Equal(1, await CountIndexAsync(dbPath, "ux_capability_active_scope"));
        Assert.Equal(1, await CountIndexAsync(dbPath, "ux_capability_scope_revision"));
        Assert.Equal(1, await CountIndexAsync(dbPath, "ix_capability_scope_lifecycle_revision"));
        Assert.Equal(1, await CountIndexAsync(dbPath, "ux_device_outbox_idempotency"));
        Assert.Equal(1, await CountIndexAsync(dbPath, "ix_device_dispatch_incomplete"));
        Assert.Equal(1, await CountIndexAsync(dbPath, "ux_recipe_family_revision"));
        Assert.Equal(1, await CountIndexAsync(dbPath, "ix_recipe_lifecycle_updated"));
        Assert.Equal(1, await CountIndexAsync(dbPath, "ux_batches_code_normalized"));
        Assert.Equal(1, await CountIndexAsync(dbPath, "ux_batches_single_active"));
        Assert.Equal(1, await CountIndexAsync(dbPath, "ix_pallet_cycles_station_started"));
        Assert.Equal(1, await CountIndexAsync(dbPath, "ux_pallet_placements_cycle_sequence"));
        Assert.Equal(
            historicalChecksums.ToArray(),
            (await ReadChecksumsAsync(dbPath, "0009")).ToArray());
    }

    [Fact]
    public async Task SchemaHistory_RecordsCurrentSchemaVersionAfterMigration()
    {
        var dbPath = await CreateMigratedDatabaseAsync();
        SqliteConnection.ClearAllPools();

        await using var provider = CreateProvider(dbPath);
        var migrator = provider.GetRequiredService<IBusinessDatabaseMigrator>();

        // SchemaVersion 记录必须正确更新到当前版本（BusinessDatabaseMigrator.CurrentVersion = "0009"）。
        const string currentVersion = "0009";
        var status = await migrator.GetStatusAsync(CancellationToken.None);
        Assert.Equal(currentVersion, status.Version);
        Assert.True(status.Writable);

        await using var connection = new SqliteConnection($"Data Source={dbPath};Cache=Shared;Mode=ReadOnly");
        await connection.OpenAsync();

        await using (var versionCmd = connection.CreateCommand())
        {
            versionCmd.CommandText =
                "SELECT version FROM schema_history WHERE version = $version;";
            versionCmd.Parameters.AddWithValue("$version", currentVersion);
            var recordedVersion = Convert.ToString(
                await versionCmd.ExecuteScalarAsync(), CultureInfo.InvariantCulture);
            Assert.Equal(currentVersion, recordedVersion);
        }

        await using (var countCmd = connection.CreateCommand())
        {
            countCmd.CommandText = "SELECT COUNT(*) FROM schema_history;";
            var rowCount = Convert.ToInt32(
                await countCmd.ExecuteScalarAsync(), CultureInfo.InvariantCulture);
            // 迁移记录必须与 BusinessDatabaseMigrator 内置的迁移集合一一对应（0001..0009）。
            Assert.Equal(9, rowCount);
        }

        // 再次 Migrate 必须保持幂等：SchemaVersion 记录不变。
        await migrator.MigrateAsync(CancellationToken.None);
        await using (var recountCmd = connection.CreateCommand())
        {
            recountCmd.CommandText = "SELECT COUNT(*) FROM schema_history;";
            var rowCountAfterRemigrate = Convert.ToInt32(
                await recountCmd.ExecuteScalarAsync(), CultureInfo.InvariantCulture);
            Assert.Equal(9, rowCountAfterRemigrate);
        }
    }

    /// <summary>
    /// 创建一个停留在 0008 版本的"旧 Schema"数据库：
    /// 先 Migrate 到当前版本（0009），然后回退——删除 0009 引入的表和索引，
    /// 并从 schema_history 中删除 0009 记录。
    /// 这模拟了升级前已部署但尚未应用 0009 迁移的现场数据库。
    /// </summary>
    private async Task<string> CreateLegacySchemaDatabaseAsync()
    {
        var dbPath = await CreateMigratedDatabaseAsync();
        SqliteConnection.ClearAllPools();

        await using var connection = new SqliteConnection($"Data Source={dbPath};Cache=Shared");
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();

        foreach (var indexName in new[]
        {
            "ux_batches_code_normalized",
            "ux_batches_single_active",
            "ix_batches_status_updated",
            "ix_pallet_cycles_station_started",
            "ix_pallet_cycles_batch",
            "ux_pallet_placements_cycle_sequence",
            "ux_pallet_placements_cycle_placement",
        })
        {
            await using var dropDeviceIndex = connection.CreateCommand();
            dropDeviceIndex.Transaction = (SqliteTransaction)transaction;
            dropDeviceIndex.CommandText = $"DROP INDEX IF EXISTS {indexName};";
            await dropDeviceIndex.ExecuteNonQueryAsync();
        }

        foreach (var tableName in new[]
        {
            "pallet_placements",
            "pallet_cycles",
            "pallet_stations",
            "batches",
        })
        {
            await using var dropDeviceTable = connection.CreateCommand();
            dropDeviceTable.Transaction = (SqliteTransaction)transaction;
            dropDeviceTable.CommandText = $"DROP TABLE IF EXISTS {tableName};";
            await dropDeviceTable.ExecuteNonQueryAsync();
        }

        await using var deleteDeviceHistory = connection.CreateCommand();
        deleteDeviceHistory.Transaction = (SqliteTransaction)transaction;
        deleteDeviceHistory.CommandText =
            "DELETE FROM schema_history WHERE version = '0009';";
        await deleteDeviceHistory.ExecuteNonQueryAsync();

        await transaction.CommitAsync();
        return dbPath;
    }

    private async Task<string> CreateMigratedDatabaseAsync()
    {
        var dbPath = Path.Combine(_directory, $"dps-{Guid.NewGuid():N}.db");

        await using var provider = CreateProvider(dbPath);
        await provider.GetRequiredService<IBusinessDatabaseMigrator>()
            .MigrateAsync(CancellationToken.None);
        SqliteConnection.ClearAllPools();
        return dbPath;
    }

    private static ServiceProvider CreateProvider(string dbPath)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Persistence:Dps:DatabasePath"] = dbPath,
                ["Persistence:Dps:BusyTimeoutSeconds"] = "5",
            })
            .Build();
        var services = new ServiceCollection();
        services.AddDpsPersistence(configuration);
        return services.BuildServiceProvider(validateScopes: true);
    }

    private static async Task<int> CountIndexAsync(string dbPath, string indexName)
    {
        await using var connection = new SqliteConnection($"Data Source={dbPath};Cache=Shared;Mode=ReadOnly");
        await connection.OpenAsync();
        await using var cmd = connection.CreateCommand();
        cmd.CommandText =
            "SELECT COUNT(*) FROM sqlite_master WHERE type = 'index' AND name = $name;";
        cmd.Parameters.AddWithValue("$name", indexName);
        return Convert.ToInt32(await cmd.ExecuteScalarAsync(), CultureInfo.InvariantCulture);
    }

    private static async Task<Dictionary<string, string>> ReadChecksumsAsync(
        string dbPath,
        string excludedVersion)
    {
        SqliteConnection.ClearAllPools();
        var checksums = new Dictionary<string, string>(StringComparer.Ordinal);
        {
            await using var connection = new SqliteConnection($"Data Source={dbPath};Cache=Private;Mode=ReadOnly;Pooling=False");
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText =
                "SELECT version, checksum FROM schema_history WHERE version <> $excluded ORDER BY version;";
            command.Parameters.AddWithValue("$excluded", excludedVersion);
            await using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                checksums.Add(reader.GetString(0), reader.GetString(1));
            }
        }

        SqliteConnection.ClearAllPools();
        return checksums;
    }
}
