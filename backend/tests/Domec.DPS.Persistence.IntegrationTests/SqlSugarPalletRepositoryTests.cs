using Domec.DPS.Application.Dicts;
using Domec.DPS.Application.Pallets;
using Domec.DPS.Application.Production;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Domain.Common;
using Domec.DPS.Domain.Pallets;
using Domec.DPS.Persistence.SqlSugar;
using Domec.DPS.Persistence.SqlSugar.Migrations;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Domec.DPS.Persistence.IntegrationTests;

public sealed class SqlSugarPalletRepositoryTests : IAsyncLifetime
{
    private readonly string _directory = Path.Combine(
        Path.GetTempPath(),
        "Domec.DPS.Pallet.Tests",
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
    public async Task MigrationSeedsTwentyPalletsAndEnforcesCrudCasAndAreaReferenceProtection()
    {
        await using var provider = CreateProvider();
        var migrator = provider.GetRequiredService<IBusinessDatabaseMigrator>();
        await migrator.MigrateAsync(CancellationToken.None);
        Assert.Equal("0057", (await migrator.GetStatusAsync(CancellationToken.None)).Version);

        var repository = provider.GetRequiredService<IPalletRepository>();
        var dictStore = provider.GetRequiredService<IDictStore>();

        // 1. 验证迁移 0022 预置 20 条初始托盘记录（A01~A10, B01~B10），规格留空，状态为 Inactive
        var initialPage = await repository.ReadPageAsync(new PalletQuery(1, 50, null, null, null), CancellationToken.None);
        Assert.Equal(20, initialPage.Total);
        Assert.Equal(20, initialPage.Items.Count);
        Assert.Equal("A01", initialPage.Items[0].Code);
        Assert.Null(initialPage.Items[0].LengthMm);
        Assert.Null(initialPage.Items[0].MaxLoadKg);
        Assert.Equal(PalletStatus.Inactive, initialPage.Items[0].Status);

        // 2. 按区域筛选
        var areaAPage = await repository.ReadPageAsync(new PalletQuery(1, 50, "A", null, null), CancellationToken.None);
        Assert.Equal(10, areaAPage.Total);

        // 3. 更新 A01 补齐尺寸并启用，验证 CAS 乐观锁
        var a01 = await repository.FindByCodeAsync("a01", CancellationToken.None);
        Assert.NotNull(a01);
        a01.Update(
            "A01",
            "A区01号标准托盘",
            "A",
            PalletStatus.Active,
            1200m,
            1000m,
            150m,
            1500m,
            2000m,
            "木制托盘",
            DateTimeOffset.UtcNow);
        await repository.SaveAsync(a01, 1, CancellationToken.None);

        var stale = await Assert.ThrowsAsync<DomainRuleException>(async () =>
            await repository.SaveAsync(a01, 1, CancellationToken.None));
        Assert.Equal("PalletVersionConflict", stale.Code);

        // 4. 重复编码冲突
        var duplicate = Pallet.Create(
            Guid.NewGuid(),
            "a01",
            "重复托盘",
            "A",
            PalletStatus.Inactive,
            null,
            null,
            null,
            null,
            null,
            null,
            DateTimeOffset.UtcNow);
        var dupConflict = await Assert.ThrowsAsync<DomainRuleException>(async () =>
            await repository.SaveAsync(duplicate, null, CancellationToken.None));
        Assert.Equal("DuplicatePalletCode", dupConflict.Code);

        // 5. 新增自定义区域 C，新建 C01 托盘，验证删除区域字典项 C 时触发反向引用保护 DictItemReferencedByPallet
        var areaSnap = await dictStore.GetSnapshotAsync("PalletArea", CancellationToken.None);
        Assert.NotNull(areaSnap);
        var cursor = new RuntimeEventCursor("test-epoch", 1, 1);
        var savedAreaC = await dictStore.SaveDataAsync(
            typeCode: "PalletArea",
            typeInstanceId: areaSnap.TypeInstanceId,
            dataId: null,
            label: "C区",
            value: "C",
            sortOrder: 30,
            isEnabled: true,
            remark: "扩展C区",
            cssClass: null,
            listClass: null,
            actorUserId: "tester",
            expectedVersion: null,
            cursor: cursor,
            cancellationToken: CancellationToken.None);

        var c01 = Pallet.Create(
            Guid.NewGuid(),
            "C01",
            "C区01号托盘",
            "C",
            PalletStatus.Inactive,
            null,
            null,
            null,
            null,
            null,
            null,
            DateTimeOffset.UtcNow);
        await repository.SaveAsync(c01, null, CancellationToken.None);

        Assert.Equal(1, await dictStore.CountPalletAreaReferencesAsync("C", CancellationToken.None));

        var refEx = await Assert.ThrowsAsync<DomainRuleException>(async () =>
            await dictStore.DeleteDataAsync(
                typeCode: "PalletArea",
                typeInstanceId: areaSnap.TypeInstanceId,
                dataId: savedAreaC.Id,
                value: "C",
                expectedVersion: savedAreaC.Version,
                cursor: new RuntimeEventCursor("test-epoch", 2, 2),
                cancellationToken: CancellationToken.None));
        Assert.Equal("DictItemReferencedByPallet", refEx.Code);

        // 6. 删除停用且无引用的 C01 托盘成功后，C 区字典项即可正常删除
        await repository.DeleteAsync(c01.Id, 1, CancellationToken.None);
        Assert.Null(await repository.FindAsync(c01.Id, CancellationToken.None));

        await dictStore.DeleteDataAsync(
            typeCode: "PalletArea",
            typeInstanceId: areaSnap.TypeInstanceId,
            dataId: savedAreaC.Id,
            value: "C",
            expectedVersion: savedAreaC.Version,
            cursor: new RuntimeEventCursor("test-epoch", 3, 3),
            cancellationToken: CancellationToken.None);
    }

    [Fact]
    public async Task InactivePalletBoundToStationIsNotExposedAsActiveBinding()
    {
        // 为何必须如此（Why）：前端用「工位是否带 pallet.palletId」判断该工位能否开单。
        // 若停用托盘仍被装配成 binding，工位会显示为可开单，操作员选中后才被后端
        // RequireActivePalletSnapshotAsync 拒绝，属于典型的「先允许后报错」体验缺陷。
        // 因此仓储层在装配 binding 时就只认启用托盘，与后端开单校验同源。
        await using var provider = CreateProvider();
        var migrator = provider.GetRequiredService<IBusinessDatabaseMigrator>();
        await migrator.MigrateAsync(CancellationToken.None);

        var pallets = provider.GetRequiredService<IPalletRepository>();
        var production = provider.GetRequiredService<IProductionRepository>();

        // 1. A01 先启用（规格齐备），确认此时能作为 binding 暴露
        var a01 = await pallets.FindByCodeAsync("A01", CancellationToken.None);
        Assert.NotNull(a01);
        // Update 会自行递增 Version，CAS 必须传递增前的版本号
        var activeExpectedVersion = a01.Version;
        a01.Update("A01", "A区01号标准托盘", "A", PalletStatus.Active,
            1400m, 1200m, 150m, 3000m, 2000m, null, DateTimeOffset.UtcNow);
        await pallets.SaveAsync(a01, activeExpectedVersion, CancellationToken.None);

        var activeStation = await production.FindPalletStationAsync("A101", CancellationToken.None);
        Assert.NotNull(activeStation);
        Assert.NotNull(activeStation.Configuration.PalletId);

        var withActive = await production.ReadPalletStationsAsync(CancellationToken.None);
        var a101 = withActive.Single(station => station.Id == "A101");
        Assert.NotNull(a101.BoundPallet);
        Assert.Equal(a01.Id, a101.BoundPallet!.PalletId);

        // 2. 将 A01 停用后，同一工位的 binding 必须为空（但 PalletId 绑定关系仍保留，
        //    以便重新启用托盘后无需重新绑定工位）。
        a01 = await pallets.FindByCodeAsync("A01", CancellationToken.None);
        Assert.NotNull(a01);
        var inactiveExpectedVersion = a01.Version;
        a01.Update("A01", "A区01号标准托盘", "A", PalletStatus.Inactive,
            1400m, 1200m, 150m, 3000m, 2000m, null, DateTimeOffset.UtcNow);
        await pallets.SaveAsync(a01, inactiveExpectedVersion, CancellationToken.None);

        var afterDeactivate = await production.ReadPalletStationsAsync(CancellationToken.None);
        var a101After = afterDeactivate.Single(station => station.Id == "A101");
        Assert.Equal(a01.Id, a101After.Configuration.PalletId);
        Assert.Null(a101After.BoundPallet);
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
