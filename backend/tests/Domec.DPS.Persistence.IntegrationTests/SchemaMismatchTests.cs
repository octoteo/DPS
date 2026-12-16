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

        Assert.Contains("missing required migration 0014", exception.Message);
        Assert.Contains("current is 0058", exception.Message);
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

        Assert.Contains("does not match the required 0058 schema", exception.Message);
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
        Assert.Contains("missing required migration 0014", status.DisabledReason);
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
        var historicalChecksums = await ReadChecksumsAsync(dbPath, "0015");

        await using var provider = CreateProvider(dbPath);
        var migrator = provider.GetRequiredService<IBusinessDatabaseMigrator>();

        // Migrate 模式：Server 启动时若 DatabaseStartup:Mode=Migrate，调用 MigrateAsync 升级 Schema。
        await migrator.MigrateAsync(CancellationToken.None);

        // 升级后 ValidateAsync 必须通过（对应 Server 切回 ValidateOnly 模式后能正常启动 Operational Runtime）。
        await migrator.ValidateAsync(CancellationToken.None);

        // 升级不得改写既有历史记录：旧迁移的 checksum 原样保留。
        var checksumsAfterUpgrade = await ReadChecksumsAsync(dbPath, "0015");
        foreach (var (version, checksum) in historicalChecksums)
        {
            Assert.Equal(checksum, checksumsAfterUpgrade[version]);
        }

        // 升级后的表必须存在且结构正确。
        Assert.Equal(1, await CountIndexAsync(dbPath, "ux_capability_active_scope"));
        Assert.Equal(1, await CountIndexAsync(dbPath, "ux_capability_scope_revision"));
        Assert.Equal(1, await CountIndexAsync(dbPath, "ix_capability_scope_lifecycle_revision"));
        Assert.Equal(1, await CountIndexAsync(dbPath, "ux_device_outbox_idempotency"));
        Assert.Equal(1, await CountIndexAsync(dbPath, "ix_device_dispatch_incomplete"));
        Assert.Equal(1, await CountIndexAsync(dbPath, "ux_recipe_family_revision"));
        Assert.Equal(1, await CountIndexAsync(dbPath, "ix_recipe_lifecycle_updated"));
        Assert.Equal(1, await CountIndexAsync(dbPath, "ux_pallet_stations_plc_index"));
        Assert.Equal(1, await CountIndexAsync(dbPath, "ix_pallet_cycles_ended"));
        Assert.Equal(1, await CountIndexAsync(dbPath, "ix_pallet_cycles_station_started"));
        Assert.Equal(1, await CountIndexAsync(dbPath, "ux_pallet_placements_cycle_sequence"));
        Assert.Equal(1, await CountIndexAsync(dbPath, "ux_pallets_code_normalized"));
        Assert.Equal(1, await CountIndexAsync(dbPath, "ix_pallets_area_status_code"));
        // 0015 撤销了 placement_id 在层间复用导致的唯一约束（码放身份以 global_sequence 为准）。
        Assert.Equal(0, await CountIndexAsync(dbPath, "ux_pallet_placements_cycle_placement"));
    }

    [Fact]
    public async Task SchemaHistory_RecordsCurrentSchemaVersionAfterMigration()
    {
        var dbPath = await CreateMigratedDatabaseAsync();
        SqliteConnection.ClearAllPools();

        await using var provider = CreateProvider(dbPath);
        var migrator = provider.GetRequiredService<IBusinessDatabaseMigrator>();

        // SchemaVersion 记录必须正确更新到当前版本（BusinessDatabaseMigrator.CurrentVersion）。
        const string currentVersion = "0058";
        var status = await migrator.GetStatusAsync(CancellationToken.None);
        Assert.Equal(currentVersion, status.Version);
        Assert.True(status.Writable);

        await using var connection = new SqliteConnection($"Data Source={dbPath};Cache=Shared;Mode=ReadOnly");
        await connection.OpenAsync();

        await using (var versionCmd = connection.CreateCommand())
        {
            versionCmd.CommandText =
                "SELECT checksum FROM schema_history WHERE version = $version;";
            versionCmd.Parameters.AddWithValue("$version", currentVersion);
            var recordedChecksum = Convert.ToString(await versionCmd.ExecuteScalarAsync(), CultureInfo.InvariantCulture);
            Assert.False(string.IsNullOrWhiteSpace(recordedChecksum));
            Assert.Equal(64, recordedChecksum?.Length);
        }

        await using (var countCmd = connection.CreateCommand())
        {
            countCmd.CommandText = "SELECT COUNT(*) FROM schema_history;";
            var rowCount = Convert.ToInt32(
                await countCmd.ExecuteScalarAsync(), CultureInfo.InvariantCulture);
            // 迁移记录必须与 BusinessDatabaseMigrator 内置的迁移集合一一对应（0001..0058）。
            Assert.Equal(58, rowCount);
        }

        // 再次 Migrate 必须保持幂等：SchemaVersion 记录不变。
        await migrator.MigrateAsync(CancellationToken.None);
        await using (var recountCmd = connection.CreateCommand())
        {
            recountCmd.CommandText = "SELECT COUNT(*) FROM schema_history;";
            var rowCountAfterRemigrate = Convert.ToInt32(
                await recountCmd.ExecuteScalarAsync(), CultureInfo.InvariantCulture);
            Assert.Equal(58, rowCountAfterRemigrate);
        }
    }

    /// <summary>
    /// 0054 迁移必须在 0053 旧库上重建到位周期表的状态约束，保留历史数据并允许写入 PickChannelReleased。
    /// 现场旧库不可能重新执行 0050 建表，因此这里把当前库降级为 0053 状态来模拟真实升级路径。
    /// </summary>
    [Fact]
    public async Task MigrateAsync_0054_AllowsPickChannelReleasedAndPreservesArrivalRows()
    {
        var dbPath = await CreateMigratedDatabaseAsync();
        await DowngradeArrivalCycleTableTo0053Async(dbPath);

        await using var provider = CreateProvider(dbPath);
        var migrator = provider.GetRequiredService<IBusinessDatabaseMigrator>();
        await migrator.MigrateAsync(CancellationToken.None);
        await migrator.ValidateAsync(CancellationToken.None);

        SqliteConnection.ClearAllPools();
        await using var connection = new SqliteConnection($"Data Source={dbPath};Cache=Shared");
        await connection.OpenAsync();

        // 历史行保留，且新状态域允许正常放料链路写入 PickChannelReleased。
        await using (var update = connection.CreateCommand())
        {
            update.CommandText = """
                UPDATE conveyor_arrival_cycles
                SET status = 'PickChannelReleased', updated_at = updated_at, version = version + 1
                WHERE cycle_id = 'CYCLE-0054-UPGRADE';
                """;
            Assert.Equal(1, await update.ExecuteNonQueryAsync());
        }

        await using (var read = connection.CreateCommand())
        {
            read.CommandText =
                "SELECT status FROM conveyor_arrival_cycles WHERE cycle_id = 'CYCLE-0054-UPGRADE';";
            Assert.Equal(
                "PickChannelReleased",
                Convert.ToString(await read.ExecuteScalarAsync(), CultureInfo.InvariantCulture));
        }

        // 旧状态约束中的非法状态仍必须被拒绝，重建不得放宽为无约束。
        await using (var invalid = connection.CreateCommand())
        {
            invalid.CommandText = """
                UPDATE conveyor_arrival_cycles
                SET status = 'NotARealStatus'
                WHERE cycle_id = 'CYCLE-0054-UPGRADE';
                """;
            await Assert.ThrowsAsync<SqliteException>(() => invalid.ExecuteNonQueryAsync());
        }
    }

    /// <summary>
    /// 创建一个停留在 0011 版本的"旧 Schema"数据库：
    /// 先 Migrate 到当前版本（0017），然后回退——删除 0014 引入的租约与策略表，
    /// 并从 schema_history 中删除 0014 记录。
    /// 这模拟了升级前已部署但尚未应用 0014 迁移的现场数据库。
    /// </summary>
    private async Task<string> CreateLegacySchemaDatabaseAsync()
    {
        var dbPath = await CreateMigratedDatabaseAsync();
        SqliteConnection.ClearAllPools();

        await using var connection = new SqliteConnection($"Data Source={dbPath};Cache=Shared");
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();

        foreach (var tableName in new[]
        { "control_leases", "remote_control_policy" })
        {
            await using var dropDeviceTable = connection.CreateCommand();
            dropDeviceTable.Transaction = (SqliteTransaction)transaction;
            dropDeviceTable.CommandText = $"DROP TABLE IF EXISTS {tableName};";
            await dropDeviceTable.ExecuteNonQueryAsync();
        }

        await using var deleteDeviceHistory = connection.CreateCommand();
        deleteDeviceHistory.Transaction = (SqliteTransaction)transaction;
        deleteDeviceHistory.CommandText =
            "DELETE FROM schema_history WHERE version = '0014';";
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

    /// <summary>把已迁移库降级为 0053 的旧到位周期表（状态域不含 PickChannelReleased），并删掉 0054 迁移记录。</summary>
    private static async Task DowngradeArrivalCycleTableTo0053Async(string dbPath)
    {
        SqliteConnection.ClearAllPools();
        await using var connection = new SqliteConnection($"Data Source={dbPath};Cache=Shared");
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();

        await using (var insert = connection.CreateCommand())
        {
            insert.Transaction = (SqliteTransaction)transaction;
            insert.CommandText = """
                INSERT OR REPLACE INTO conveyor_arrival_cycles (
                    arrival_cycle_id, device_id, station_point, station_id, area, cycle_id, barcode,
                    gross_weight_kg, net_weight_kg, box_length_mm, box_width_mm, box_height_mm, quality_flag,
                    data_ready_at, data_acked_at, pick_requested_at, pick_acknowledged_at, pick_done_at,
                    status, blocked_reason, block_detail, created_at, updated_at, version)
                VALUES ('ARRIVAL-UPGRADE-HISTORY', 'CONVEYOR-01', 'Station3028.Arrival', '3028', 'Upper',
                    'CYCLE-0054-UPGRADE', 'BOX-UPGRADE-0001', 12.0, 11.0, 600.0, 400.0, 300.0, NULL,
                    '2026-12-01T00:00:00.0000000+00:00', NULL, NULL, NULL, NULL,
                    'PickDone', NULL, NULL, '2026-12-01T00:00:00.0000000+00:00',
                    '2026-12-01T00:00:00.0000000+00:00', 2);
                """;
            Assert.Equal(1, await insert.ExecuteNonQueryAsync());
        }

        await using (var rebuild = connection.CreateCommand())
        {
            rebuild.Transaction = (SqliteTransaction)transaction;
            rebuild.CommandText = """
                CREATE TABLE conveyor_arrival_cycles_old (
                    arrival_cycle_id TEXT NOT NULL PRIMARY KEY,
                    device_id TEXT NOT NULL,
                    station_point TEXT NOT NULL,
                    station_id TEXT NOT NULL,
                    area TEXT NOT NULL CHECK (area IN ('Upper', 'Lower')),
                    cycle_id TEXT NOT NULL,
                    barcode TEXT NULL,
                    gross_weight_kg REAL NULL,
                    net_weight_kg REAL NULL,
                    box_length_mm REAL NULL,
                    box_width_mm REAL NULL,
                    box_height_mm REAL NULL,
                    quality_flag INTEGER NULL,
                    data_ready_at TEXT NOT NULL,
                    data_acked_at TEXT NULL,
                    pick_requested_at TEXT NULL,
                    pick_acknowledged_at TEXT NULL,
                    pick_done_at TEXT NULL,
                    status TEXT NOT NULL CHECK (status IN ('AwaitingData', 'AwaitingPick', 'Planning', 'PickDispatched', 'PickDone', 'Closed', 'Blocked')),
                    blocked_reason TEXT NULL,
                    block_detail TEXT NULL,
                    created_at TEXT NOT NULL,
                    updated_at TEXT NOT NULL,
                    version INTEGER NOT NULL CHECK (version >= 1)
                );

                INSERT INTO conveyor_arrival_cycles_old
                SELECT * FROM conveyor_arrival_cycles;

                DROP TABLE conveyor_arrival_cycles;

                ALTER TABLE conveyor_arrival_cycles_old RENAME TO conveyor_arrival_cycles;

                CREATE UNIQUE INDEX ux_conveyor_arrival_cycle
                ON conveyor_arrival_cycles(station_point, cycle_id);
                CREATE INDEX ix_conveyor_arrival_status
                ON conveyor_arrival_cycles(status, updated_at DESC);
                CREATE INDEX ix_conveyor_arrival_barcode
                ON conveyor_arrival_cycles(barcode, updated_at DESC);

                DELETE FROM schema_history WHERE version = '0054';
                """;
            await rebuild.ExecuteNonQueryAsync();
        }

        await transaction.CommitAsync();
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
