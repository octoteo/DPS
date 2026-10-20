using System.Collections.Concurrent;
using Domec.DPS.Domain.Common;
using Domec.DPS.Domain.Production;
using Domec.DPS.Persistence.SqlSugar;
using Domec.DPS.Persistence.SqlSugar.Migrations;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Domec.DPS.Persistence.IntegrationTests;

public sealed class SqlSugarPalletStationCalibrationChallengeTests : IAsyncLifetime
{
    private static readonly DateTimeOffset Now = new(2026, 10, 19, 8, 0, 0, TimeSpan.Zero);

    private readonly string _directory = Path.Combine(
        Path.GetTempPath(),
        "Domec.DPS.Calibration.ChallengeTests",
        Guid.NewGuid().ToString("N"));

    public Task InitializeAsync()
    {
        Directory.CreateDirectory(_directory);
        return Task.CompletedTask;
    }

    public Task DisposeAsync()
    {
        SqliteConnection.ClearAllPools();
        try
        {
            if (Directory.Exists(_directory))
            {
                Directory.Delete(_directory, true);
            }
        }
        catch (IOException)
        {
            // 忽略临时目录清理时的连接延迟释放
        }

        return Task.CompletedTask;
    }

    // =========================================================================
    // 1. CAS 乐观锁防篡改冲突判定实证 (CAS ExpectedVersion Conflict Detection)
    // =========================================================================

    [Fact]
    public async Task SaveAsync_EnforcesCas_RejectsStaleExpectedVersionAfterConcurrentUpdate()
    {
        await using var provider = CreateProvider();
        var migrator = provider.GetRequiredService<IBusinessDatabaseMigrator>();
        await migrator.MigrateAsync(CancellationToken.None);

        var repository = provider.GetRequiredService<IPalletStationCalibrationRepository>();

        // 1. 两名操作员 A 与 B 同时加载工位 A101 基准数据 (初始 Version = 1)
        var clientAData = await repository.GetByStationAsync("A101", CancellationToken.None);
        var clientBData = await repository.GetByStationAsync("A101", CancellationToken.None);

        Assert.NotNull(clientAData);
        Assert.NotNull(clientBData);
        Assert.Equal(1, clientAData.Version);
        Assert.Equal(1, clientBData.Version);

        // 2. 操作员 A 执行示教更新，并以 ExpectedVersion = 1 提交
        clientAData.TeachIn(1100m, 2100m, 310m, 0m, "operator:A", Now);
        await repository.SaveAsync(clientAData, expectedVersion: 1, CancellationToken.None);

        // 3. 验证数据库中 A101 版本已晋级为 2
        var current = await repository.GetByStationAsync("A101", CancellationToken.None);
        Assert.NotNull(current);
        Assert.Equal(2, current.Version);
        Assert.Equal(1100m, current.X);

        // 4. 操作员 B 在不知情的情况下，仍以 ExpectedVersion = 1 尝试保存自己的修改
        clientBData.TeachIn(1200m, 2200m, 320m, 90m, "operator:B", Now.AddSeconds(1));
        var conflictEx = await Assert.ThrowsAsync<DomainRuleException>(
            () => repository.SaveAsync(clientBData, expectedVersion: 1, CancellationToken.None).AsTask());

        // 实证：必须抛出 CalibrationVersionConflict 并且拒绝写入
        Assert.Equal("CalibrationVersionConflict", conflictEx.Code);

        // 5. 验证操作员 B 的写入被完全阻断，数据未被覆盖篡改
        var untouched = await repository.GetByStationAsync("A101", CancellationToken.None);
        Assert.NotNull(untouched);
        Assert.Equal(2, untouched.Version);
        Assert.Equal(1100m, untouched.X);
        Assert.Equal("operator:A", untouched.UpdatedBy);
    }

    [Fact]
    public async Task SaveAsync_MultiClientIsolatedConnections_ExactlyOneSucceedsOnSameVersion()
    {
        // 模拟多个独立客户端连接并发提交
        await using var initProvider = CreateProvider();
        var migrator = initProvider.GetRequiredService<IBusinessDatabaseMigrator>();
        await migrator.MigrateAsync(CancellationToken.None);

        const int clientCount = 5;
        var barrier = new Barrier(clientCount);
        var successCount = 0;
        var conflictCount = 0;
        var errors = new ConcurrentBag<Exception>();

        var tasks = Enumerable.Range(1, clientCount).Select(async i =>
        {
            await using var clientProvider = CreateProvider();
            var repo = clientProvider.GetRequiredService<IPalletStationCalibrationRepository>();

            var entity = await repo.GetByStationAsync("A102", CancellationToken.None);
            Assert.NotNull(entity);
            entity.TeachIn(1500m + i, 2500m + i, 350m, 0m, $"operator:{i}", Now);

            await Task.Yield();
            barrier.SignalAndWait();

            try
            {
                await repo.SaveAsync(entity, expectedVersion: 1, CancellationToken.None);
                Interlocked.Increment(ref successCount);
            }
            catch (DomainRuleException ex) when (ex.Code == "CalibrationVersionConflict")
            {
                Interlocked.Increment(ref conflictCount);
            }
            catch (Exception ex)
            {
                errors.Add(ex);
            }
        }).ToArray();

        await Task.WhenAll(tasks);

        // 验证有且仅有 1 个客户端更新成功，其余客户端全部收到 CAS 冲突拦截
        Assert.Empty(errors);
        Assert.Equal(1, successCount);
        Assert.Equal(clientCount - 1, conflictCount);

        // 验证数据库最终版本推进至 2
        await using var verifyProvider = CreateProvider();
        var verifyRepo = verifyProvider.GetRequiredService<IPalletStationCalibrationRepository>();
        var finalEntity = await verifyRepo.GetByStationAsync("A102", CancellationToken.None);
        Assert.NotNull(finalEntity);
        Assert.Equal(2, finalEntity.Version);
    }

    // =========================================================================
    // 2. 坐标数值边界与浮点精度 Roundtrip 测试
    // =========================================================================

    [Theory]
    [InlineData(0.001, 0.001, 0.001, 0.0)]
    [InlineData(1234.567, 5678.891, 120.345, 45.0)]
    [InlineData(-9999.99, -8888.88, 1000.0, -179.9)]
    [InlineData(0.0, 0.0, 0.0, 0.0)]
    public async Task SaveAsync_PreservesIndustrialPrecisionCoordinates(
        double x, double y, double z, double r)
    {
        await using var provider = CreateProvider();
        var migrator = provider.GetRequiredService<IBusinessDatabaseMigrator>();
        await migrator.MigrateAsync(CancellationToken.None);

        var repository = provider.GetRequiredService<IPalletStationCalibrationRepository>();

        var record = await repository.GetByStationAsync("B101", CancellationToken.None);
        Assert.NotNull(record);

        var targetX = (decimal)x;
        var targetY = (decimal)y;
        var targetZ = (decimal)z;
        var targetR = (decimal)r;

        record.UpdateCoordinates(targetX, targetY, targetZ, targetR, "operator:precision", Now);
        await repository.SaveAsync(record, expectedVersion: 1, CancellationToken.None);

        var reloaded = await repository.GetByStationAsync("B101", CancellationToken.None);
        Assert.NotNull(reloaded);
        Assert.Equal(targetX, reloaded.X);
        Assert.Equal(targetY, reloaded.Y);
        Assert.Equal(targetZ, reloaded.Z);
        Assert.Equal(targetR, reloaded.R);
        Assert.Equal(2, reloaded.Version);
    }

    // =========================================================================
    // 3. 非法工位查询与 Fail-Closed 安全测试
    // =========================================================================

    [Theory]
    [InlineData("UNKNOWN")]
    [InlineData("A999")]
    [InlineData("C101")]
    [InlineData("A101' OR '1'='1")]
    [InlineData(" ")]
    public async Task GetByStationAsync_ReturnsNullForInvalidOrNonExistentStations(string invalidStation)
    {
        await using var provider = CreateProvider();
        var migrator = provider.GetRequiredService<IBusinessDatabaseMigrator>();
        await migrator.MigrateAsync(CancellationToken.None);

        var repository = provider.GetRequiredService<IPalletStationCalibrationRepository>();

        var result = await repository.GetByStationAsync(invalidStation, CancellationToken.None);
        Assert.Null(result);
    }

    private ServiceProvider CreateProvider()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Persistence:Dps:DatabasePath"] = Path.Combine(_directory, "dps.db"),
                ["Persistence:Dps:BusyTimeoutSeconds"] = "15",
            })
            .Build();
        var services = new ServiceCollection();
        services.AddDpsPersistence(configuration);
        return services.BuildServiceProvider(validateScopes: true);
    }
}
