using Domec.DPS.Domain.Common;
using Domec.DPS.Domain.Production;
using Domec.DPS.Persistence.SqlSugar;
using Domec.DPS.Persistence.SqlSugar.Migrations;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SqlSugar;

namespace Domec.DPS.Persistence.IntegrationTests;

/// <summary>
/// 对抗性实证测试挑战：针对 0026 标定迁移、数据库硬约束（唯一索引、检查约束）与 CAS 并发压测
/// </summary>
public sealed class CalibrationDatabaseIntegrityChallengerTests : IAsyncLifetime
{
    private static readonly DateTimeOffset Now = new(2026, 10, 19, 10, 0, 0, TimeSpan.Zero);

    private readonly string _directory = Path.Combine(
        Path.GetTempPath(),
        "Domec.DPS.Calibration.IntegrityTests",
        Guid.NewGuid().ToString("N"));

    private string DatabasePath => Path.Combine(_directory, "dps.db");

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
            Directory.Delete(_directory, true);
        }

        return Task.CompletedTask;
    }

    [Fact]
    public async Task DirectSql_TargetIdUniqueIndex_BlocksDuplicateInsert()
    {
        await using var provider = CreateProvider();
        var migrator = provider.GetRequiredService<IBusinessDatabaseMigrator>();
        await migrator.MigrateAsync(CancellationToken.None);

        await using var connection = new SqliteConnection($"Data Source={DatabasePath}");
        await connection.OpenAsync();

        await using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            INSERT INTO pallet_station_calibrations (
                calibration_id, target_type, target_id, area, station_id,
                x, y, z, r, version, updated_by, created_at, updated_at
            ) VALUES (
                $id, 'Station', 'A101', 'A', 'A101',
                100, 200, 300, 0, 1, 'adversary', datetime('now'), datetime('now')
            );
            """;
        cmd.Parameters.AddWithValue("$id", Guid.NewGuid().ToString("D"));

        var ex = await Assert.ThrowsAsync<SqliteException>(() => cmd.ExecuteNonQueryAsync());
        Assert.Contains("UNIQUE constraint failed", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("target_id", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task DirectSql_PickBaselineAreaUniqueIndex_BlocksDuplicatePickBaselineForSameArea()
    {
        await using var provider = CreateProvider();
        var migrator = provider.GetRequiredService<IBusinessDatabaseMigrator>();
        await migrator.MigrateAsync(CancellationToken.None);

        await using var connection = new SqliteConnection($"Data Source={DatabasePath}");
        await connection.OpenAsync();

        // 尝试为 A 区插入第二个 PickBaseline（已有 PICK_A）
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            INSERT INTO pallet_station_calibrations (
                calibration_id, target_type, target_id, area, station_id,
                x, y, z, r, version, updated_by, created_at, updated_at
            ) VALUES (
                $id, 'PickBaseline', 'PICK_A_EXTRA', 'A', NULL,
                0, 0, 0, 0, 1, 'adversary', datetime('now'), datetime('now')
            );
            """;
        cmd.Parameters.AddWithValue("$id", Guid.NewGuid().ToString("D"));

        var ex = await Assert.ThrowsAsync<SqliteException>(() => cmd.ExecuteNonQueryAsync());
        Assert.Contains("UNIQUE constraint failed", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task DirectSql_CheckConstraint_RejectsInvalidArea()
    {
        await using var provider = CreateProvider();
        var migrator = provider.GetRequiredService<IBusinessDatabaseMigrator>();
        await migrator.MigrateAsync(CancellationToken.None);

        await using var connection = new SqliteConnection($"Data Source={DatabasePath}");
        await connection.OpenAsync();

        await using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            INSERT INTO pallet_station_calibrations (
                calibration_id, target_type, target_id, area, station_id,
                x, y, z, r, version, updated_by, created_at, updated_at
            ) VALUES (
                $id, 'Station', 'C101', 'C', 'C101',
                0, 0, 0, 0, 1, 'adversary', datetime('now'), datetime('now')
            );
            """;
        cmd.Parameters.AddWithValue("$id", Guid.NewGuid().ToString("D"));

        var ex = await Assert.ThrowsAsync<SqliteException>(() => cmd.ExecuteNonQueryAsync());
        Assert.Contains("CHECK constraint failed", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task DirectSql_CheckConstraint_RejectsInvalidTargetType()
    {
        await using var provider = CreateProvider();
        var migrator = provider.GetRequiredService<IBusinessDatabaseMigrator>();
        await migrator.MigrateAsync(CancellationToken.None);

        await using var connection = new SqliteConnection($"Data Source={DatabasePath}");
        await connection.OpenAsync();

        await using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            INSERT INTO pallet_station_calibrations (
                calibration_id, target_type, target_id, area, station_id,
                x, y, z, r, version, updated_by, created_at, updated_at
            ) VALUES (
                $id, 'UnknownTarget', 'X101', 'A', 'X101',
                0, 0, 0, 0, 1, 'adversary', datetime('now'), datetime('now')
            );
            """;
        cmd.Parameters.AddWithValue("$id", Guid.NewGuid().ToString("D"));

        var ex = await Assert.ThrowsAsync<SqliteException>(() => cmd.ExecuteNonQueryAsync());
        Assert.Contains("CHECK constraint failed", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task DirectSql_CheckConstraint_RejectsZeroOrNegativeVersion()
    {
        await using var provider = CreateProvider();
        var migrator = provider.GetRequiredService<IBusinessDatabaseMigrator>();
        await migrator.MigrateAsync(CancellationToken.None);

        await using var connection = new SqliteConnection($"Data Source={DatabasePath}");
        await connection.OpenAsync();

        await using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            INSERT INTO pallet_station_calibrations (
                calibration_id, target_type, target_id, area, station_id,
                x, y, z, r, version, updated_by, created_at, updated_at
            ) VALUES (
                $id, 'Station', 'A199', 'A', 'A199',
                0, 0, 0, 0, 0, 'adversary', datetime('now'), datetime('now')
            );
            """;
        cmd.Parameters.AddWithValue("$id", Guid.NewGuid().ToString("D"));

        var ex = await Assert.ThrowsAsync<SqliteException>(() => cmd.ExecuteNonQueryAsync());
        Assert.Contains("CHECK constraint failed", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ConcurrencyStress_TenParallelThreads_ExactlyOneSucceedsNineConflict()
    {
        await using var provider = CreateProvider();
        var migrator = provider.GetRequiredService<IBusinessDatabaseMigrator>();
        await migrator.MigrateAsync(CancellationToken.None);

        var repository = provider.GetRequiredService<IPalletStationCalibrationRepository>();

        // 读取初始 A102 (version = 1)
        var initial = await repository.GetByStationAsync("A102", CancellationToken.None);
        Assert.NotNull(initial);
        Assert.Equal(1, initial.Version);

        const int threadCount = 10;
        var successCount = 0;
        var conflictCount = 0;
        var otherErrors = new List<Exception>();

        var tasks = Enumerable.Range(1, threadCount).Select(async threadIndex =>
        {
            // 每个任务克隆一份实体对象并尝试更新
            var entity = await repository.GetByStationAsync("A102", CancellationToken.None);
            Assert.NotNull(entity);
            entity.UpdateCoordinates(100m * threadIndex, 200m * threadIndex, 300m, 0m, $"thread-{threadIndex}", Now);

            try
            {
                // 所有线程并发尝试以 expectedVersion = 1 保存
                await repository.SaveAsync(entity, expectedVersion: 1, CancellationToken.None);
                Interlocked.Increment(ref successCount);
            }
            catch (DomainRuleException ex) when (ex.Code == "CalibrationVersionConflict")
            {
                Interlocked.Increment(ref conflictCount);
            }
            catch (Exception ex)
            {
                lock (otherErrors)
                {
                    otherErrors.Add(ex);
                }
            }
        });

        await Task.WhenAll(tasks);

        Assert.Empty(otherErrors);
        Assert.Equal(1, successCount);
        Assert.Equal(9, conflictCount);

        // 最终数据验证：version 必须为 2
        var finalEntity = await repository.GetByStationAsync("A102", CancellationToken.None);
        Assert.NotNull(finalEntity);
        Assert.Equal(2, finalEntity.Version);
    }

    private ServiceProvider CreateProvider()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Persistence:Dps:DatabasePath"] = DatabasePath,
                ["Persistence:Dps:BusyTimeoutSeconds"] = "5",
            })
            .Build();
        var services = new ServiceCollection();
        services.AddDpsPersistence(configuration);
        return services.BuildServiceProvider(validateScopes: true);
    }
}
