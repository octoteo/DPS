using Domec.DPS.Application.Materials;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Domain.Common;
using Domec.DPS.Domain.Materials;
using Domec.DPS.Persistence.SqlSugar;
using Domec.DPS.Persistence.SqlSugar.Migrations;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Domec.DPS.Persistence.IntegrationTests;

public sealed class SqlSugarMaterialBomRepositoryTests : IAsyncLifetime
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "Domec.DPS.Bom.Tests", Guid.NewGuid().ToString("N"));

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
    public async Task PartialUniqueIndex_BlocksSecondActiveBomForSameFinishedMaterial_AndDisabledReleasesIt()
    {
        await using var provider = CreateProvider();
        var migrator = provider.GetRequiredService<IBusinessDatabaseMigrator>();
        await migrator.MigrateAsync(CancellationToken.None);

        var matRepo = provider.GetRequiredService<IMaterialRepository>();
        var bomRepo = provider.GetRequiredService<IMaterialBomRepository>();
        var now = DateTimeOffset.UtcNow;

        var pkg1 = CreatePkg("PKG-A");
        var pkg2 = CreatePkg("PKG-B");
        var fg = CreateFg("FG-001");
        await matRepo.SaveAsync(pkg1, null, CancellationToken.None);
        await matRepo.SaveAsync(pkg2, null, CancellationToken.None);
        await matRepo.SaveAsync(fg, null, CancellationToken.None);

        var header1 = MaterialBomHeader.Create(Guid.NewGuid(), null, pkg1, true, null, "tester", now);
        var header2 = MaterialBomHeader.Create(Guid.NewGuid(), null, pkg2, true, null, "tester", now);
        await bomRepo.SaveHeaderAsync(header1, null, "HeaderCreated", Cursor(1), CancellationToken.None);
        await bomRepo.SaveHeaderAsync(header2, null, "HeaderCreated", Cursor(2), CancellationToken.None);

        // 同一包装纸箱重复建头必须被数据库唯一索引阻断
        var duplicatePkgHeader = MaterialBomHeader.Create(Guid.NewGuid(), "BOM-PKG-A-DUP", pkg1, true, null, "tester", now);
        var pkgEx = await Assert.ThrowsAsync<DomainRuleException>(async () =>
            await bomRepo.SaveHeaderAsync(duplicatePkgHeader, null, "HeaderCreated", Cursor(3), CancellationToken.None));
        Assert.Equal("PackagingMaterialBomAlreadyExists", pkgEx.Code);

        var item1 = header1.AddItem(Guid.NewGuid(), fg, pkg1.Status, 200, 15.6m, 14.4m, true, null, now);
        await bomRepo.SaveItemAsync(item1, null, header1, null, null, "ItemAdded", Cursor(4), CancellationToken.None);

        // 同一成品在第二个纸箱上启用必须被数据库部分唯一索引阻断
        var item2 = header2.AddItem(Guid.NewGuid(), fg, pkg2.Status, 300, 20.1m, 18.8m, true, null, now);
        var ex = await Assert.ThrowsAsync<DomainRuleException>(async () =>
            await bomRepo.SaveItemAsync(item2, null, header2, null, null, "ItemAdded", Cursor(5), CancellationToken.None));
        Assert.Equal("FinishedMaterialAlreadyBoundToActiveBom", ex.Code);

        // 查询解析必须精确命中 PKG-A 与 item1 的装箱参数
        var resolved = await bomRepo.FindActiveByFinishedMaterialCodeAsync("fg-001", CancellationToken.None);
        Assert.NotNull(resolved);
        Assert.Equal(pkg1.Id, resolved.PackagingMaterialId);
        Assert.Equal(200, resolved.PackQuantity);
        Assert.Equal(15.6m, resolved.NominalGrossWeightKg);

        // 停用 item1 后，释放唯一占用，允许迁移到 header2
        item1.Disable(now.AddSeconds(1));
        await bomRepo.SaveItemAsync(item2, null, header2, item1, 1, "ItemAdded", Cursor(6), CancellationToken.None);

        var resolvedAfter = await bomRepo.FindActiveByFinishedMaterialCodeAsync("FG-001", CancellationToken.None);
        Assert.NotNull(resolvedAfter);
        Assert.Equal(pkg2.Id, resolvedAfter.PackagingMaterialId);
        Assert.Equal(300, resolvedAfter.PackQuantity);

        // 物料删除 BOM 引用计数校验
        Assert.True(await matRepo.CountBomReferencesAsync(pkg1.Id, CancellationToken.None) > 0);
        Assert.True(await matRepo.CountBomReferencesAsync(fg.Id, CancellationToken.None) > 0);
    }

    [Fact]
    public async Task DisabledHeader_PreventsLineResolution_AndBatchRemoveWorks()
    {
        await using var provider = CreateProvider();
        await provider.GetRequiredService<IBusinessDatabaseMigrator>().MigrateAsync(CancellationToken.None);

        var matRepo = provider.GetRequiredService<IMaterialRepository>();
        var bomRepo = provider.GetRequiredService<IMaterialBomRepository>();
        var now = DateTimeOffset.UtcNow;

        var pkg = CreatePkg("PKG-C");
        var fg1 = CreateFg("FG-C1");
        var fg2 = CreateFg("FG-C2");
        await matRepo.SaveAsync(pkg, null, CancellationToken.None);
        await matRepo.SaveAsync(fg1, null, CancellationToken.None);
        await matRepo.SaveAsync(fg2, null, CancellationToken.None);

        var header = MaterialBomHeader.Create(Guid.NewGuid(), null, pkg, true, null, "tester", now);
        await bomRepo.SaveHeaderAsync(header, null, "HeaderCreated", Cursor(10), CancellationToken.None);

        var item1 = header.AddItem(Guid.NewGuid(), fg1, pkg.Status, 100, 10m, 9m, true, null, now);
        var item2 = header.AddItem(Guid.NewGuid(), fg2, pkg.Status, 200, 12m, 11m, true, null, now);
        await bomRepo.SaveItemAsync(item1, null, header, null, null, "ItemAdded", Cursor(11), CancellationToken.None);
        await bomRepo.SaveItemAsync(item2, null, header, null, null, "ItemAdded", Cursor(12), CancellationToken.None);

        // 停用头部后，即使子项 is_enabled=1，产线查询也不能命中
        header.Disable(now.AddSeconds(1));
        await bomRepo.DeleteHeaderAsync(header, 1, physicalDelete: false, Cursor(13), CancellationToken.None);
        Assert.Null(await bomRepo.FindActiveByFinishedMaterialCodeAsync("FG-C1", CancellationToken.None));

        // 批量物理删除子项
        var batchRes = await bomRepo.BatchRemoveItemsAsync(
            header,
            [],
            [(item1, 1), (item2, 1)],
            Cursor(14),
            CancellationToken.None);
        Assert.Equal(2, batchRes.DeletedCount);
        var detail = await bomRepo.GetHeaderDetailAsync(header.Id, CancellationToken.None);
        Assert.NotNull(detail);
        Assert.Empty(detail.Items);
    }

    private ServiceProvider CreateProvider()
    {
        var dbPath = Path.Combine(_directory, "dps.db");
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Persistence:Dps:DatabasePath"] = dbPath,
                ["Persistence:Dps:BusyTimeoutSeconds"] = "5",
            })
            .Build();
        var services = new ServiceCollection();
        services.AddDpsPersistence(configuration);
        return services.BuildServiceProvider();
    }

    private static RuntimeEventCursor Cursor(long seq) => new("TEST-EPOCH", seq, seq);

    private static Material CreatePkg(string code) =>
        Material.Create(Guid.NewGuid(), code, $"箱 {code}", MaterialKind.Packaging, MaterialStatus.Active,
            540m, 360m, 465m, "piece", null, null, 1.2m, true, null, DateTimeOffset.UtcNow, capabilityValidated: true);

    private static Material CreateFg(string code) =>
        Material.Create(Guid.NewGuid(), code, $"成品 {code}", MaterialKind.FinishedGoods, MaterialStatus.Active,
            null, null, null, "set", null, null, null, false, null, DateTimeOffset.UtcNow);
}
