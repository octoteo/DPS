using Domec.DPS.Application.Dicts;
using Domec.DPS.Application.Pallets;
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
        Assert.Equal("0051", (await migrator.GetStatusAsync(CancellationToken.None)).Version);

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
