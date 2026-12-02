using Domec.DPS.Domain.Common;
using Domec.DPS.Domain.Production;
using Domec.DPS.Persistence.SqlSugar;
using Domec.DPS.Persistence.SqlSugar.Migrations;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Domec.DPS.Persistence.IntegrationTests;

public sealed class SqlSugarPalletStationCalibrationRepositoryTests : IAsyncLifetime
{
    private static readonly DateTimeOffset Now = new(2026, 10, 19, 8, 0, 0, TimeSpan.Zero);

    private readonly string _directory = Path.Combine(
        Path.GetTempPath(),
        "Domec.DPS.Calibration.Tests",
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
            Directory.Delete(_directory, true);
        }

        return Task.CompletedTask;
    }

    [Fact]
    public async Task MigrationSeedsTwentyStationsAndTwoPickBaselines()
    {
        await using var provider = CreateProvider();
        var migrator = provider.GetRequiredService<IBusinessDatabaseMigrator>();
        await migrator.MigrateAsync(CancellationToken.None);

        Assert.Equal("0046", (await migrator.GetStatusAsync(CancellationToken.None)).Version);

        var repository = provider.GetRequiredService<IPalletStationCalibrationRepository>();
        var all = await repository.ReadAllAsync(CancellationToken.None);

        // 验证 20 个工位 + 2 个进料抓取点 = 22 条基准记录
        Assert.Equal(22, all.Count);

        // A 区验证：10 工位 + 1 抓取点
        var areaA = await repository.ReadByAreaAsync(PalletRoute.Upper, CancellationToken.None);
        Assert.Equal(11, areaA.Count);

        // B 区验证：10 工位 + 1 抓取点
        var areaB = await repository.ReadByAreaAsync(PalletRoute.Lower, CancellationToken.None);
        Assert.Equal(11, areaB.Count);

        // 验证 A101~A110 全部存在且初始版本为 1
        for (var i = 1; i <= 10; i++)
        {
            var stationId = $"A1{i:D2}";
            var calib = await repository.GetByStationAsync(stationId, CancellationToken.None);
            Assert.NotNull(calib);
            Assert.Equal(stationId, calib.TargetId);
            Assert.Equal(stationId, calib.StationId);
            Assert.Equal(PalletRoute.Upper, calib.Area);
            Assert.Equal(CalibrationTargetType.PalletStation, calib.TargetType);
            Assert.Equal(0m, calib.X);
            Assert.Equal(0m, calib.Y);
            Assert.Equal(0m, calib.Z);
            Assert.Equal(0m, calib.R);
            Assert.Equal(1, calib.Version);
            Assert.Equal("system:bootstrap", calib.UpdatedBy);
        }

        // 验证 B101~B110 全部存在且初始版本为 1
        for (var i = 1; i <= 10; i++)
        {
            var stationId = $"B1{i:D2}";
            var calib = await repository.GetByStationAsync(stationId, CancellationToken.None);
            Assert.NotNull(calib);
            Assert.Equal(stationId, calib.TargetId);
            Assert.Equal(stationId, calib.StationId);
            Assert.Equal(PalletRoute.Lower, calib.Area);
            Assert.Equal(CalibrationTargetType.PalletStation, calib.TargetType);
            Assert.Equal(1, calib.Version);
        }

        // 验证 PICK_A 与 PICK_B
        var pickA = await repository.GetPickBaselineAsync(PalletRoute.Upper, CancellationToken.None);
        Assert.NotNull(pickA);
        Assert.Equal("PICK_A", pickA.TargetId);
        Assert.Null(pickA.StationId);
        Assert.Equal(PalletRoute.Upper, pickA.Area);
        Assert.Equal(CalibrationTargetType.PickBaseline, pickA.TargetType);

        var pickB = await repository.GetPickBaselineAsync(PalletRoute.Lower, CancellationToken.None);
        Assert.NotNull(pickB);
        Assert.Equal("PICK_B", pickB.TargetId);
        Assert.Null(pickB.StationId);
        Assert.Equal(PalletRoute.Lower, pickB.Area);
        Assert.Equal(CalibrationTargetType.PickBaseline, pickB.TargetType);
    }

    [Fact]
    public async Task SaveAsync_UpdatesCoordinates_AndEnforcesCasOptimisticLock()
    {
        await using var provider = CreateProvider();
        var migrator = provider.GetRequiredService<IBusinessDatabaseMigrator>();
        await migrator.MigrateAsync(CancellationToken.None);

        var repository = provider.GetRequiredService<IPalletStationCalibrationRepository>();

        // 1. 读取 A101 当前基准 (version = 1)
        var a101 = await repository.GetByStationAsync("A101", CancellationToken.None);
        Assert.NotNull(a101);
        Assert.Equal(1, a101.Version);

        // 2. 模拟示教当前点更新 (TeachIn)
        a101.TeachIn(1200.5m, 2300.25m, 350m, 90m, "operator:tech1", Now);
        Assert.Equal(2, a101.Version);

        // 3. 正确传入 expectedVersion = 1 保存成功
        await repository.SaveAsync(a101, expectedVersion: 1, CancellationToken.None);

        // 4. 重新查询验证已持久化
        var reloaded = await repository.GetByStationAsync("A101", CancellationToken.None);
        Assert.NotNull(reloaded);
        Assert.Equal(1200.5m, reloaded.X);
        Assert.Equal(2300.25m, reloaded.Y);
        Assert.Equal(350m, reloaded.Z);
        Assert.Equal(90m, reloaded.R);
        Assert.Equal(2, reloaded.Version);
        Assert.Equal("operator:tech1", reloaded.UpdatedBy);

        // 5. 模拟并发冲突：另一客户端尝试用过期版本 1 再次更新，必须抛出 CalibrationVersionConflict
        reloaded.UpdateCoordinates(1300m, 2400m, 360m, 0m, "operator:tech2", Now.AddMinutes(5));
        var conflict = await Assert.ThrowsAsync<DomainRuleException>(
            () => repository.SaveAsync(reloaded, expectedVersion: 1, CancellationToken.None).AsTask());
        Assert.Equal("CalibrationVersionConflict", conflict.Code);

        // 6. 使用最新版本 2 保存成功，版本推进到 4 (reloaded.UpdateCoordinates 自增到了 3，预期是 2)
        // 重新获取当前最新实体进行更新
        var current = await repository.GetByStationAsync("A101", CancellationToken.None);
        Assert.NotNull(current);
        Assert.Equal(2, current.Version);
        current.UpdateCoordinates(1300m, 2400m, 360m, 0m, "operator:tech2", Now.AddMinutes(5));
        Assert.Equal(3, current.Version);
        await repository.SaveAsync(current, expectedVersion: 2, CancellationToken.None);

        var finalEntity = await repository.GetByStationAsync("A101", CancellationToken.None);
        Assert.NotNull(finalEntity);
        Assert.Equal(3, finalEntity.Version);
        Assert.Equal(1300m, finalEntity.X);
    }

    [Fact]
    public async Task SaveAsync_RejectsDuplicateTargetId()
    {
        await using var provider = CreateProvider();
        var migrator = provider.GetRequiredService<IBusinessDatabaseMigrator>();
        await migrator.MigrateAsync(CancellationToken.None);

        var repository = provider.GetRequiredService<IPalletStationCalibrationRepository>();

        // 尝试新建一个已存在的工位 A101
        var duplicateA101 = PalletStationCalibration.CreateStation(
            "A101", new StationOrigin(10m, 20m, 30m, 0m), "engineer:test", Now);

        var ex = await Assert.ThrowsAsync<DomainRuleException>(
            () => repository.SaveAsync(duplicateA101, expectedVersion: null, CancellationToken.None).AsTask());
        Assert.Equal("DuplicateCalibrationTarget", ex.Code);
    }

    [Theory]
    [InlineData("A", "PICK_A", PalletRoute.Upper)]
    [InlineData("PICK_A", "PICK_A", PalletRoute.Upper)]
    [InlineData("Pick_A", "PICK_A", PalletRoute.Upper)]
    [InlineData("PickAreaA", "PICK_A", PalletRoute.Upper)]
    [InlineData("UPPER", "PICK_A", PalletRoute.Upper)]
    [InlineData("B", "PICK_B", PalletRoute.Lower)]
    [InlineData("PICK_B", "PICK_B", PalletRoute.Lower)]
    [InlineData("Pick_B", "PICK_B", PalletRoute.Lower)]
    [InlineData("PickAreaB", "PICK_B", PalletRoute.Lower)]
    [InlineData("LOWER", "PICK_B", PalletRoute.Lower)]
    public async Task GetPickBaselineAsync_SupportsAllAliasesAndTargetIds(string alias, string expectedTargetId, PalletRoute expectedArea)
    {
        await using var provider = CreateProvider();
        var migrator = provider.GetRequiredService<IBusinessDatabaseMigrator>();
        await migrator.MigrateAsync(CancellationToken.None);

        var repository = provider.GetRequiredService<IPalletStationCalibrationRepository>();

        var result = await repository.GetPickBaselineAsync(alias, CancellationToken.None);
        Assert.NotNull(result);
        Assert.Equal(expectedTargetId, result.TargetId);
        Assert.Equal(expectedArea, result.Area);
        Assert.Equal(CalibrationTargetType.PickBaseline, result.TargetType);
    }

    private ServiceProvider CreateProvider()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Persistence:Dps:DatabasePath"] = Path.Combine(_directory, "dps.db"),
                ["Persistence:Dps:BusyTimeoutSeconds"] = "5",
            })
            .Build();
        var services = new ServiceCollection();
        services.AddDpsPersistence(configuration);
        return services.BuildServiceProvider(validateScopes: true);
    }
}
