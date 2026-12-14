using Domec.DPS.Application.Materials;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Domain.Common;
using Domec.DPS.Domain.Materials;
using Domec.DPS.Domain.Recipes;
using Domec.DPS.Persistence.SqlSugar;
using Domec.DPS.Persistence.SqlSugar.Migrations;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Domec.DPS.Persistence.IntegrationTests;

public sealed class SqlSugarMaterialBomRepositoryTests : IAsyncLifetime
{
    /// <summary>与仓储一致的可序列化选项（枚举转字符串，供 JSON 列使用）。</summary>
    private static readonly JsonSerializerOptions RecipeJsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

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

    [Fact]
    public async Task OrderableFinishedMaterials_RequiresEnabledBomAndPublishedRecipe_AndDeduplicates()
    {
        await using var provider = CreateProvider();
        await provider.GetRequiredService<IBusinessDatabaseMigrator>().MigrateAsync(CancellationToken.None);

        var matRepo = provider.GetRequiredService<IMaterialRepository>();
        var bomRepo = provider.GetRequiredService<IMaterialBomRepository>();
        var now = DateTimeOffset.UtcNow;

        var pkg = CreatePkg("PKG-ORD");
        var fg1 = CreateFg("FG-ORD-1");
        var fg2 = CreateFg("FG-ORD-2");
        await matRepo.SaveAsync(pkg, null, CancellationToken.None);
        await matRepo.SaveAsync(fg1, null, CancellationToken.None);
        await matRepo.SaveAsync(fg2, null, CancellationToken.None);

        var header = MaterialBomHeader.Create(Guid.NewGuid(), null, pkg, true, null, "tester", now);
        await bomRepo.SaveHeaderAsync(header, null, "HeaderCreated", Cursor(20), CancellationToken.None);
        var item1 = header.AddItem(Guid.NewGuid(), fg1, pkg.Status, 100, 10m, 9m, true, null, now);
        var item2 = header.AddItem(Guid.NewGuid(), fg2, pkg.Status, 200, 12m, 11m, true, null, now);
        await bomRepo.SaveItemAsync(item1, null, header, null, null, "ItemAdded", Cursor(21), CancellationToken.None);
        await bomRepo.SaveItemAsync(item2, null, header, null, null, "ItemAdded", Cursor(22), CancellationToken.None);

        // 该包装物料尚无已发布配方：全部不可开单（口径与 Pallet.StartCycle 同源）。
        var beforePublish = await bomRepo.ReadOrderableFinishedMaterialsAsync(null, CancellationToken.None);
        Assert.DoesNotContain(beforePublish.Items, item => item.Code.StartsWith("FG-ORD", StringComparison.Ordinal));

        // 写入一条已发布配方（仅需最小定义与包装物料依赖，供 SQL 交叉校验使用）。
        InsertPublishedRecipe(provider, pkg, fg1);

        var afterPublish = await bomRepo.ReadOrderableFinishedMaterialsAsync(null, CancellationToken.None);
        var matched = afterPublish.Items.Where(item => item.Code.StartsWith("FG-ORD", StringComparison.Ordinal)).ToArray();

        // 同一包装物料下的两个成品均可开单。
        Assert.Equal(2, matched.Length);
        Assert.Contains(matched, item => item.Code == "FG-ORD-1");
        Assert.Contains(matched, item => item.Code == "FG-ORD-2");
        Assert.All(matched, item => Assert.Equal(pkg.Code, item.PackagingMaterialCode));

        // 关键字过滤按成品编码匹配。
        var filtered = await bomRepo.ReadOrderableFinishedMaterialsAsync("FG-ORD-2", CancellationToken.None);
        Assert.Single(filtered.Items, item => item.Code == "FG-ORD-2");

        // 停用明细后，该成品不再可开单。
        // 停用/移除走 RemoveItemAsync（physicalDelete=false 即置为停用），
        // 不能用 SaveItemAsync——那个方法语义是插入/更新明细，会触发同纸箱重复成品约束。
        item2.Disable(now.AddSeconds(1));
        await bomRepo.RemoveItemAsync(
            item2, item2.Version - 1, header, physicalDelete: false, Cursor(23), CancellationToken.None);
        var afterDisable = await bomRepo.ReadOrderableFinishedMaterialsAsync(null, CancellationToken.None);
        Assert.Contains(afterDisable.Items, item => item.Code == "FG-ORD-1");
        Assert.DoesNotContain(afterDisable.Items, item => item.Code == "FG-ORD-2");
    }

    /// <summary>
    /// 回归保护（对应 2026-12 现场故障）：
    /// 当发布快照里的 packagingMaterial.materialId 与 BOM 头包装物料 ID 不一致时，
    /// 该成品必须从可开单候选中剔除。
    ///
    /// 为何需要这条测试：2026-11-19 的物料导入只 UPDATE 了 recipe_versions.packaging_material_id 列，
    /// 没同步 publication_json 内的依赖快照，导致 12 个已发布配方的快照指向已停用的原型纸箱。
    /// ProductionRecipeGate 的严格相等校验把 428 个成品全部剔除，接口返回空数组，
    /// 现场表现正是「成品物料无法选择」。原测试只覆盖 ID 一致的正向路径，
    /// 无法捕获这一类回归。
    /// </summary>
    [Fact]
    public async Task OrderableFinishedMaterials_ExcludesRecipeWhoseSnapshotPackagingMismatchesBom()
    {
        await using var provider = CreateProvider();
        await provider.GetRequiredService<IBusinessDatabaseMigrator>().MigrateAsync(CancellationToken.None);

        var matRepo = provider.GetRequiredService<IMaterialRepository>();
        var bomRepo = provider.GetRequiredService<IMaterialBomRepository>();
        var now = DateTimeOffset.UtcNow;

        // 两个同箱规的包装物料：BOM 指向 pkgBom，快照将故意指向 pkgStale。
        var pkgBom = CreatePkg("PKG-BOM");
        var pkgStale = CreatePkg("PKG-STALE");
        var fg = CreateFg("FG-DRIFT");
        await matRepo.SaveAsync(pkgBom, null, CancellationToken.None);
        await matRepo.SaveAsync(pkgStale, null, CancellationToken.None);
        await matRepo.SaveAsync(fg, null, CancellationToken.None);

        var header = MaterialBomHeader.Create(Guid.NewGuid(), null, pkgBom, true, null, "tester", now);
        await bomRepo.SaveHeaderAsync(header, null, "HeaderCreated", Cursor(30), CancellationToken.None);
        var item = header.AddItem(Guid.NewGuid(), fg, pkgBom.Status, 100, 10m, 9m, true, null, now);
        await bomRepo.SaveItemAsync(item, null, header, null, null, "ItemAdded", Cursor(31), CancellationToken.None);

        // 快照故意指向另一个（同箱规、已停用）包装物料，复现“列已改、JSON 未改”的伤口。
        InsertPublishedRecipe(provider, pkgStale, fg);

        var afterDrift = await bomRepo.ReadOrderableFinishedMaterialsAsync(null, CancellationToken.None);
        Assert.DoesNotContain(afterDrift.Items, x => x.Code == "FG-DRIFT");

        // 反向验证：把快照与列钮齐到同一个包装物料后，必须重新变为可开单。
        // 这证明剔除确实由 ID 不一致引起，而不是管道或工位等无关因素。
        AlignRecipeSnapshotPackaging(provider, pkgBom);
        var afterAlign = await bomRepo.ReadOrderableFinishedMaterialsAsync(null, CancellationToken.None);
        var hit = Assert.Single(afterAlign.Items, x => x.Code == "FG-DRIFT");
        Assert.Equal(pkgBom.Code, hit.PackagingMaterialCode);
    }

    /// <summary>
    /// 把测试配方的快照包装物料改为指定物料，并同步列值。
    /// 模拟修复后的自洽状态（列与 JSON 指向同一包装物料）。
    /// </summary>
    private static void AlignRecipeSnapshotPackaging(ServiceProvider provider, Material packaging)
    {
        var db = provider.GetRequiredService<global::SqlSugar.ISqlSugarClient>();
        var row = db.Ado.GetDataTable(
            "SELECT recipe_version_id, definition_json, publication_json FROM recipe_versions WHERE code = 'RCP-ORD' LIMIT 1");
        Assert.Equal(1, row.Rows.Count);

        var row0 = row.Rows[0];
        var definitionJson = Convert.ToString(row0["definition_json"], CultureInfo.InvariantCulture)!;
        var publicationJson = Convert.ToString(row0["publication_json"], CultureInfo.InvariantCulture)!;

        var definition = JsonSerializer.Deserialize<RecipeDefinition>(definitionJson, RecipeJsonOptions)!;
        var publication = JsonSerializer.Deserialize<RecipeCompilationResult>(publicationJson, RecipeJsonOptions)!;

        var alignedDefinition = definition with { PackagingMaterialId = packaging.Id };
        var alignedDependencies = publication.Dependencies with
        {
            PackagingMaterial = new PackagingMaterialRevisionSnapshot(
                packaging.Id, 1, packaging.Code, packaging.Name, "Packaging", "Active",
                packaging.LengthMm!.Value, packaging.WidthMm!.Value, packaging.HeightMm!.Value,
                EnabledForPalletizing: true),
        };
        var alignedPublication = publication with { Dependencies = alignedDependencies };

        db.Ado.ExecuteCommand(
            "UPDATE recipe_versions SET packaging_material_id = $pkg, definition_json = $def, publication_json = $pub WHERE code = 'RCP-ORD'",
            new global::SqlSugar.SugarParameter("pkg", packaging.Id.ToString("D")),
            new global::SqlSugar.SugarParameter("def", JsonSerializer.Serialize(alignedDefinition, RecipeJsonOptions)),
            new global::SqlSugar.SugarParameter("pub", JsonSerializer.Serialize(alignedPublication, RecipeJsonOptions)));
    }

    /// <summary>
    /// 写入一条**可被生产准入判定接受**的已发布配方：
    /// publication_json 必须包含与 BOM 包装物料完全一致的箱规与真实垛型，
    /// 否则 ProductionRecipeGate 会正确拒绝（这正是本次修复的核心行为）。
    /// </summary>
    private static void InsertPublishedRecipe(ServiceProvider provider, Material packaging, Material finished)
    {
        var db = provider.GetRequiredService<global::SqlSugar.ISqlSugarClient>();
        var definition = new RecipeDefinition(
            "RCP-ORD",
            "可开单测试配方",
            finished.Id,
            packaging.Id,
            10m,
            [
                new LayerPattern("A",
                [
                    new BoxPlacement(Guid.NewGuid(), 1, 100m, 100m, BoxRotation.Deg0, "Front"),
                ]),
            ],
            new LayerRule(LayerRuleKind.SinglePatternRepeat, "A", null, 1));

        var dependencies = new RecipeDependencySnapshot(
            new MaterialRevisionSnapshot(finished.Id, 1, finished.Code, finished.Name, "FinishedGoods", "Active"),
            new PackagingMaterialRevisionSnapshot(
                packaging.Id, 1, packaging.Code, packaging.Name, "Packaging", "Active",
                packaging.LengthMm!.Value, packaging.WidthMm!.Value, packaging.HeightMm!.Value,
                EnabledForPalletizing: true),
            new CapabilityRevisionSnapshot(
                Guid.NewGuid(), 1, 1, "Uniform",
                0m, 5000m, 0m, 5000m, 0m, 5000m));

        // 单箱单层：TotalBoxes 必须 ≥ 1，否则 Capture 会拒绝。
        var layout = new ExpandedPalletLayout(
            1400m, 1200m, 1, 1, packaging.HeightMm!.Value,
            [
                new ExpandedBoxPlacement(1, 1, "A", Guid.NewGuid(), 1, 100m, 100m, 0m, BoxRotation.Deg0, "Front"),
            ]);

        var publication = new RecipeCompilationResult(
            layout,
            dependencies,
            new RecipeSiteConstraints(
                "vacuum-gripper/v1", ["Front"], 0.75m, 500m,
                new PalletSpecificationSnapshot("pallet-unified-r1", 1400m, 1200m, 2000m, 3000m),
                0m),
            RecipeGeometry.RuleSetVersion,
            [],
            new ProductionEligibility(ProductionEligibilityStatus.Eligible, []),
            "test-content-hash");

        db.Ado.ExecuteCommand(
            """
            INSERT INTO recipe_versions (
                recipe_version_id, recipe_id, revision, code, code_normalized, name, lifecycle,
                finished_material_id, packaging_material_id, definition_json, publication_json,
                content_hash, published_at, eligibility_status,
                created_by, version, created_at, updated_at, is_default)
            VALUES ($id, $recipeId, 1, 'RCP-ORD', 'RCP-ORD', '可开单测试配方', 'Published',
                $fg, $pkg, $definition, $publication, 'test-content-hash', $now, 'Eligible', 'tester', 1, $now, $now, 0);
            """,
            new global::SqlSugar.SugarParameter("id", Guid.NewGuid().ToString("D")),
            new global::SqlSugar.SugarParameter("recipeId", Guid.NewGuid().ToString("D")),
            new global::SqlSugar.SugarParameter("fg", finished.Id.ToString("D")),
            new global::SqlSugar.SugarParameter("pkg", packaging.Id.ToString("D")),
            new global::SqlSugar.SugarParameter("definition", JsonSerializer.Serialize(definition, RecipeJsonOptions)),
            new global::SqlSugar.SugarParameter("publication", JsonSerializer.Serialize(publication, RecipeJsonOptions)),
            new global::SqlSugar.SugarParameter("now", DateTimeOffset.UtcNow.ToString("O")));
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
