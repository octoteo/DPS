using System.Globalization;
using Domec.DPS.Persistence.SqlSugar;
using Domec.DPS.Persistence.SqlSugar.Migrations;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Domec.DPS.Persistence.IntegrationTests;

/// <summary>
/// 0057 生产单据编辑/删除迁移的专项回归。
///
/// 为何必须有这组测试：
///   BusinessDatabaseMigrator 在事务中执行迁移，SQLite 在事务内忽略
///   PRAGMA foreign_keys = OFF。若脚本仍直接 DROP TABLE pallet_cycles，
///   只要库里存在一条 pallet_placements，升级就会触发 FOREIGN KEY constraint failed。
///   必须用“真实迁移 SQL + 外键开启 + 事务 + 存量码放记录”验证。
/// </summary>
public sealed class ProductionOrderMigrationTests : IAsyncLifetime
{
    private const string Historical0057Checksum =
        "E90CB29AECFD6415ACE6AAEA14A349C4F59B0D16D953DBCD42FB16AE97208EDA";
    private readonly string _directory = Path.Combine(
        Path.GetTempPath(),
        "Domec.DPS.Tests.ProductionOrderMigration",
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
    public async Task Migration0057_PreservesExistingCyclesAndPlacements_WithForeignKeysEnabled()
    {
        await using var database = new SqliteConnection("Data Source=:memory:;Foreign Keys=True");
        await database.OpenAsync();

        await using (var setup = database.CreateCommand())
        {
            setup.CommandText =
                """
                CREATE TABLE pallet_stations (
                    pallet_station_id TEXT PRIMARY KEY
                );
                CREATE TABLE pallets (
                    pallet_id TEXT PRIMARY KEY,
                    code_normalized TEXT
                );
                CREATE TABLE pallet_cycles (
                    pallet_cycle_id TEXT NOT NULL PRIMARY KEY,
                    pallet_station_id TEXT NOT NULL,
                    recipe_version_id TEXT NOT NULL,
                    finished_material_id TEXT NULL,
                    finished_material_code TEXT NOT NULL,
                    finished_material_name TEXT NULL,
                    packaging_material_code TEXT NOT NULL,
                    packaging_dimensions TEXT NOT NULL,
                    recipe_snapshot_json TEXT NOT NULL,
                    status TEXT NOT NULL CHECK (status IN (
                        'Active', 'Clearing', 'Completed', 'ForceEnded', 'Terminated')),
                    started_by TEXT NOT NULL,
                    clear_reason TEXT NULL,
                    cleared_by TEXT NULL,
                    clear_device_result TEXT NULL,
                    version INTEGER NOT NULL CHECK (version >= 1),
                    started_at TEXT NOT NULL,
                    updated_at TEXT NOT NULL,
                    ended_at TEXT NULL,
                    cleared_at TEXT NULL,
                    document_no TEXT NULL,
                    business_date TEXT NULL,
                    pallet_id TEXT NULL REFERENCES pallets(pallet_id),
                    pallet_code TEXT NULL,
                    pallet_name TEXT NULL,
                    pallet_dimensions TEXT NULL,
                    pallet_max_load_kg NUMERIC NULL,
                    FOREIGN KEY (pallet_station_id) REFERENCES pallet_stations(pallet_station_id)
                );
                CREATE TABLE pallet_placements (
                    pallet_cycle_id TEXT NOT NULL,
                    global_sequence INTEGER NOT NULL CHECK (global_sequence > 0),
                    layer_number INTEGER NOT NULL CHECK (layer_number > 0),
                    placement_id TEXT NOT NULL,
                    committed_at TEXT NOT NULL,
                    FOREIGN KEY (pallet_cycle_id) REFERENCES pallet_cycles(pallet_cycle_id)
                );
                CREATE UNIQUE INDEX ux_pallet_placements_cycle_sequence
                    ON pallet_placements(pallet_cycle_id, global_sequence);

                INSERT INTO pallet_stations (pallet_station_id) VALUES ('A101');
                INSERT INTO pallets (pallet_id, code_normalized) VALUES ('pallet-legacy', 'A01');
                INSERT INTO pallet_cycles (
                    pallet_cycle_id, pallet_station_id, recipe_version_id,
                    finished_material_id, finished_material_code, finished_material_name,
                    packaging_material_code, packaging_dimensions, recipe_snapshot_json,
                    status, started_by, clear_reason, cleared_by, clear_device_result,
                    version, started_at, updated_at, ended_at, cleared_at, document_no,
                    business_date, pallet_id, pallet_code, pallet_name, pallet_dimensions,
                    pallet_max_load_kg)
                VALUES (
                    'cycle-legacy', 'A101', 'recipe-legacy', 'fg-legacy', 'FG-LEGACY', '历史成品',
                    'PKG-LEGACY', '540x360x465', '{}', 'Active', 'operator-legacy',
                    NULL, NULL, NULL, 1, '2026-12-15T01:00:00.0000000Z',
                    '2026-12-15T01:00:00.0000000Z', NULL, NULL, 'PO202612150001',
                    '2026-12-15', 'pallet-legacy', 'A01', '历史托盘', '1400x1200', 3000);
                INSERT INTO pallet_placements (
                    pallet_cycle_id, global_sequence, layer_number, placement_id, committed_at)
                VALUES
                    ('cycle-legacy', 1, 1, 'placement-1', '2026-12-15T01:00:01.0000000Z'),
                    ('cycle-legacy', 2, 1, 'placement-2', '2026-12-15T01:00:02.0000000Z');
                """;
            await setup.ExecuteNonQueryAsync();
        }

        await using (var foreignKeys = database.CreateCommand())
        {
            foreignKeys.CommandText = "PRAGMA foreign_keys;";
            Assert.Equal(1L, await foreignKeys.ExecuteScalarAsync());
        }

        using var stream = typeof(IBusinessDatabaseMigrator).Assembly.GetManifestResourceStream(
            "Domec.DPS.Persistence.SqlSugar.Migrations.0057_production_order_edit_and_delete.sql")!;
        using var reader = new StreamReader(stream);
        var migrationSql = (await reader.ReadToEndAsync()).Replace("\r\n", "\n", StringComparison.Ordinal);

        // 与真实迁移一致：外键开启，整个脚本处于同一事务内。
        await using (var transaction = (SqliteTransaction)await database.BeginTransactionAsync())
        {
            await using var migrate = database.CreateCommand();
            migrate.Transaction = transaction;
            migrate.CommandText = migrationSql;
            await migrate.ExecuteNonQueryAsync();
            await transaction.CommitAsync();
        }

        await using (var verify = database.CreateCommand())
        {
            verify.CommandText =
                """
                SELECT
                    (SELECT COUNT(*) FROM pallet_cycles WHERE pallet_cycle_id = 'cycle-legacy'
                        AND finished_material_code = 'FG-LEGACY'
                        AND remark IS NULL AND deleted_by IS NULL
                        AND delete_reason IS NULL AND deleted_at IS NULL),
                    (SELECT COUNT(*) FROM pallet_placements WHERE pallet_cycle_id = 'cycle-legacy'),
                    (SELECT COUNT(*) FROM sqlite_master
                        WHERE type = 'index' AND name = 'ix_pallet_cycles_status'),
                    (SELECT COUNT(*) FROM sqlite_master
                        WHERE type = 'index' AND name = 'ux_pallet_placements_cycle_sequence'),
                    (SELECT COUNT(*) FROM sqlite_master WHERE name = 'pallet_placements_0057');
                """;
            await using var rows = await verify.ExecuteReaderAsync();
            Assert.True(await rows.ReadAsync());
            Assert.Equal(1L, rows.GetInt64(0));
            Assert.Equal(2L, rows.GetInt64(1));
            Assert.Equal(1L, rows.GetInt64(2));
            Assert.Equal(1L, rows.GetInt64(3));
            Assert.Equal(0L, rows.GetInt64(4));
        }

        await using (var integrity = database.CreateCommand())
        {
            integrity.CommandText = "PRAGMA foreign_key_check;";
            await using var violations = await integrity.ExecuteReaderAsync();
            Assert.False(await violations.ReadAsync());
        }

        await using (var softDelete = database.CreateCommand())
        {
            softDelete.CommandText =
                """
                UPDATE pallet_cycles
                SET status = 'Deleted', deleted_by = 'operator-1', delete_reason = '历史数据核对',
                    deleted_at = '2026-12-15T02:00:00.0000000Z'
                WHERE pallet_cycle_id = 'cycle-legacy';
                """;
            Assert.Equal(1, await softDelete.ExecuteNonQueryAsync());
        }

        await using (var foreignKeysAfter = database.CreateCommand())
        {
            foreignKeysAfter.CommandText = "PRAGMA foreign_keys;";
            Assert.Equal(1L, await foreignKeysAfter.ExecuteScalarAsync());
        }
    }

    [Fact]
    public async Task Migrator_AcceptsHistorical0057Checksum_ForAlreadyUpgradedDatabase()
    {
        var dbPath = Path.Combine(_directory, $"historical-{Guid.NewGuid():N}.db");
        await using (var provider = CreateProvider(dbPath))
        {
            await provider.GetRequiredService<IBusinessDatabaseMigrator>()
                .MigrateAsync(CancellationToken.None);
        }

        SqliteConnection.ClearAllPools();
        await using (var connection = new SqliteConnection($"Data Source={dbPath};Pooling=False"))
        {
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = "UPDATE schema_history SET checksum = $checksum WHERE version = '0057';";
            command.Parameters.AddWithValue("$checksum", Historical0057Checksum);
            Assert.Equal(1, await command.ExecuteNonQueryAsync());
        }

        SqliteConnection.ClearAllPools();
        await using var afterProvider = CreateProvider(dbPath);
        var migrator = afterProvider.GetRequiredService<IBusinessDatabaseMigrator>();
        await migrator.MigrateAsync(CancellationToken.None);
        await migrator.ValidateAsync(CancellationToken.None);
        Assert.Equal("0057", (await migrator.GetStatusAsync(CancellationToken.None)).Version);

        await using var read = new SqliteConnection(
            $"Data Source={dbPath};Cache=Private;Mode=ReadOnly;Pooling=False");
        await read.OpenAsync();
        await using var history = read.CreateCommand();
        history.CommandText = "SELECT COUNT(*) FROM schema_history WHERE version = '0057';";
        Assert.Equal(1L, Convert.ToInt64(await history.ExecuteScalarAsync(), CultureInfo.InvariantCulture));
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
}
