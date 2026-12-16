using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Domec.DPS.Application.Capabilities;
using Domec.DPS.Application.Materials;
using Domec.DPS.Application.Pallets;
using Domec.DPS.Application.Realtime;
using Domec.DPS.Application.Recipes;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Domain.Capabilities;
using Domec.DPS.Domain.Materials;
using Domec.DPS.Domain.Pallets;
using Domec.DPS.Domain.Recipes;
using Domec.DPS.Persistence.SqlSugar.Migrations;
using Domec.DPS.Tools.RecipeDependencyRepair;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace Domec.DPS.Persistence.IntegrationTests;

/// <summary>
/// P1-04 回归：旧版 RiFeng 导入脚本曾直接 UPDATE 已发布配方的 JSON 并保留旧 contentHash，
/// 且只在关系列仍为旧编码时进入修复。以下用例使用真实 SQLite 迁移库、真实配方编译器与
/// RecipeVersion 领域修订/发布流程，验证：
/// 1. 存量“关系列已对齐但 JSON 仍指旧物料”的已发布配方可被检测并受控修订修复；
/// 2. 旧脚本“改了 JSON 却保留旧 hash”的假对齐也能被检测并重新编译修复；
/// 3. 原已发布版本任何字段都不被改写，新版本 contentHash/依赖快照与真实编译器完全一致。
/// </summary>
public sealed class RecipeDependencyRepairToolTests : IAsyncLifetime
{
    private static readonly JsonSerializerOptions PersistenceJson = CreateJsonOptions();

    private readonly string _directory = Path.Combine(
        Path.GetTempPath(), "Domec.DPS.Tests.RecipeRepair", Guid.NewGuid().ToString("N"));
    private string _databasePath = null!;
    private ServiceProvider _provider = null!;

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(_directory);
        _databasePath = Path.Combine(_directory, "production.db");
        _provider = RecipeDependencyRepairHost.CreateProvider(_databasePath, SiteConstraintConfiguration());
        await _provider.GetRequiredService<IBusinessDatabaseMigrator>()
            .MigrateAsync(CancellationToken.None);
    }

    public async Task DisposeAsync()
    {
        await _provider.DisposeAsync();
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    [Fact]
    public async Task InterruptedRepairBlocksRetryUntilRevisionIsPublished()
    {
        var scenario = await SeedPublishedLegacyRecipeAsync();
        var repairer = _provider.GetRequiredService<RecipeDependencyRepairer>();

        // 模拟 2026-11-19 旧版导入：只把关系列改成新物料，definition/publication 与 hash 原封不动。
        await using (var connection = await OpenConnectionAsync())
        await using (var command = connection.CreateCommand())
        {
            command.CommandText =
                "UPDATE recipe_versions SET packaging_material_id = $pkg, finished_material_id = $fg " +
                "WHERE recipe_version_id = $id";
            command.Parameters.AddWithValue("$pkg", scenario.NewPackagingId.ToString("D"));
            command.Parameters.AddWithValue("$fg", scenario.NewFinishedId.ToString("D"));
            command.Parameters.AddWithValue("$id", scenario.SourceRecipeVersionId.ToString("D"));
            Assert.Equal(1, await command.ExecuteNonQueryAsync());
        }

        await using var db = await OpenConnectionAsync();
        await using var trigger = db.CreateCommand();
        trigger.CommandText = "CREATE TRIGGER interrupt_publish BEFORE UPDATE ON recipe_versions WHEN NEW.lifecycle='Published' BEGIN SELECT RAISE(ABORT,'interrupted'); END;";
        await trigger.ExecuteNonQueryAsync();
        Assert.Equal("Blocked", Assert.Single(await repairer.RepairAsync(null, true, "test", "中断")).Status);
        Assert.Equal(2, (await ReadRawRecipeRowsAsync()).Count);
        Assert.Equal("Blocked", Assert.Single(await repairer.RepairAsync(null, true, "test", "重试")).Status);
        Assert.Equal(2, (await ReadRawRecipeRowsAsync()).Count);
    }

    [Fact]
    public async Task Legacy_relation_columns_aligned_but_json_still_old_are_detected_and_repaired_by_new_published_revision()
    {
        var scenario = await SeedPublishedLegacyRecipeAsync();
        var repairer = _provider.GetRequiredService<RecipeDependencyRepairer>();
        var repository = _provider.GetRequiredService<IRecipeRepository>();
        var compilationService = _provider.GetRequiredService<IRecipeCompilationService>();

        // 模拟 2026-11-19 旧版导入：只把关系列改成新物料，definition/publication 与 hash 原封不动。
        await using (var connection = await OpenConnectionAsync())
        await using (var command = connection.CreateCommand())
        {
            command.CommandText =
                "UPDATE recipe_versions SET packaging_material_id = $pkg, finished_material_id = $fg " +
                "WHERE recipe_version_id = $id";
            command.Parameters.AddWithValue("$pkg", scenario.NewPackagingId.ToString("D"));
            command.Parameters.AddWithValue("$fg", scenario.NewFinishedId.ToString("D"));
            command.Parameters.AddWithValue("$id", scenario.SourceRecipeVersionId.ToString("D"));
            Assert.Equal(1, await command.ExecuteNonQueryAsync());
        }

        var beforeRepair = await ReadRawRecipeRowAsync(scenario.SourceRecipeVersionId);
        var findings = await repairer.DetectAsync();
        var finding = Assert.Single(findings);
        Assert.Equal(scenario.SourceRecipeVersionId, finding.RecipeVersionId);
        Assert.True(finding.IsLatestRevision);
        Assert.Contains("DefinitionFinishedMaterialMismatch", finding.Reasons);
        Assert.Contains("DefinitionPackagingMaterialMismatch", finding.Reasons);
        Assert.Contains("PublicationFinishedMaterialMismatch", finding.Reasons);
        Assert.Contains("PublicationPackagingMaterialMismatch", finding.Reasons);

        // 演练模式不得写库。
        var planned = await repairer.RepairAsync(null, apply: false, "test-repair", "受控修复演练");
        var plannedOutcome = Assert.Single(planned);
        Assert.Equal("Planned", plannedOutcome.Status);
        Assert.Equal(2, plannedOutcome.NewRevision);
        var onlyRow = Assert.Single(await ReadRawRecipeRowsAsync());
        Assert.Equal(scenario.SourceRecipeVersionId.ToString("D"), onlyRow["recipe_version_id"]);

        // 正式执行受控修订：真实编译器编译 → 新修订发布，旧版本不动。
        var outcomes = await repairer.RepairAsync(null, apply: true, "test-repair", "受控修复回归测试");
        var outcome = Assert.Single(outcomes);
        Assert.Equal("Repaired", outcome.Status);
        Assert.NotNull(outcome.NewRecipeVersionId);
        Assert.Equal(2, outcome.NewRevision);
        Assert.NotEqual(scenario.SourceRecipeVersionId, outcome.NewRecipeVersionId.Value);

        var afterRepair = await ReadRawRecipeRowAsync(scenario.SourceRecipeVersionId);
        AssertRowsIdentical(beforeRepair, afterRepair);

        var expectedDefinition = scenario.OldDefinition with
        {
            FinishedMaterialId = scenario.NewFinishedId,
            PackagingMaterialId = scenario.NewPackagingId,
        };
        var expectedCompilation = await compilationService.CompileAsync(expectedDefinition, CancellationToken.None);
        Assert.False(expectedCompilation.HasBlockingIssues);
        Assert.Equal(outcome.ContentHash, expectedCompilation.ContentHash);

        var newRow = await ReadRawRecipeRowAsync(outcome.NewRecipeVersionId.Value);
        Assert.Equal(JsonSerializer.Serialize(expectedDefinition, PersistenceJson), newRow["definition_json"]);
        Assert.Equal(JsonSerializer.Serialize(expectedCompilation, PersistenceJson), newRow["publication_json"]);
        Assert.Equal(expectedCompilation.ContentHash, newRow["content_hash"]);
        Assert.Equal(expectedCompilation.Eligibility.Status.ToString(), newRow["eligibility_status"]);
        Assert.Equal(scenario.NewFinishedId.ToString("D"), newRow["finished_material_id"]);
        Assert.Equal(scenario.NewPackagingId.ToString("D"), newRow["packaging_material_id"]);
        Assert.Equal("Published", newRow["lifecycle"]);
        Assert.Equal("2", newRow["revision"]);
        Assert.Equal(scenario.RecipeId.ToString("D"), newRow["recipe_id"]);

        var persistedNew = await repository.FindAsync(outcome.NewRecipeVersionId.Value, CancellationToken.None);
        Assert.NotNull(persistedNew);
        Assert.Equal(RecipeLifecycle.Published, persistedNew.Lifecycle);
        Assert.Equal(scenario.NewFinishedId, persistedNew.Definition.FinishedMaterialId);
        Assert.Equal(scenario.NewPackagingId, persistedNew.Definition.PackagingMaterialId);
        Assert.Equal(scenario.NewFinishedId, persistedNew.Publication!.Dependencies.FinishedMaterial.MaterialId);
        Assert.Equal(scenario.NewPackagingId, persistedNew.Publication.Dependencies.PackagingMaterial.MaterialId);
        Assert.Equal(expectedCompilation.ContentHash, persistedNew.ContentHash);
        Assert.Equal(expectedCompilation.Dependencies.FinishedMaterial, persistedNew.Publication.Dependencies.FinishedMaterial);
        Assert.Equal(expectedCompilation.Dependencies.PackagingMaterial, persistedNew.Publication.Dependencies.PackagingMaterial);
        Assert.Equal(expectedCompilation.Dependencies.OperationalCapability, persistedNew.Publication.Dependencies.OperationalCapability);
        Assert.Equal(expectedCompilation.RuleSetVersion, persistedNew.Publication.RuleSetVersion);
        Assert.Equal(expectedCompilation.Layout.TotalBoxes, persistedNew.Publication.Layout.TotalBoxes);
        Assert.Equal(expectedCompilation.Layout.TotalHeightMm, persistedNew.Publication.Layout.TotalHeightMm);

        // 原已发布版本仍在且内容未变；它只是历史版本，不再可被自动重复修订。
        var persistedOld = await repository.FindAsync(scenario.SourceRecipeVersionId, CancellationToken.None);
        Assert.NotNull(persistedOld);
        Assert.Equal(RecipeLifecycle.Published, persistedOld.Lifecycle);
        Assert.Equal(scenario.OldPublication.ContentHash, persistedOld.ContentHash);
        Assert.Equal(scenario.OldFinishedId, persistedOld.Definition.FinishedMaterialId);
        Assert.Equal(scenario.OldPackagingId, persistedOld.Definition.PackagingMaterialId);

        var rescan = await repairer.DetectAsync();
        Assert.NotEmpty(rescan);
        Assert.All(rescan, item => Assert.False(item.IsLatestRevision));
        var rerun = await repairer.RepairAsync(null, apply: true, "test-repair", "重复执行应幂等且不再产生新版本");
        Assert.All(rerun, item => Assert.Equal("Superseded", item.Status));
        Assert.Equal(2, (await ReadRawRecipeRowsAsync()).Count);
    }

    [Fact]
    public async Task Fake_aligned_json_with_stale_content_hash_is_detected_and_recompiled_into_real_snapshot()
    {
        var scenario = await SeedPublishedLegacyRecipeAsync();
        var repairer = _provider.GetRequiredService<RecipeDependencyRepairer>();
        var compilationService = _provider.GetRequiredService<IRecipeCompilationService>();

        // 模拟旧 _align_recipe_json 的输出：关系列、definition、publication.dependencies 都指向新物料，
        // 但 publication.contentHash 与行 content_hash 仍是旧编译结果（假对齐）。
        var fakeDefinition = scenario.OldDefinition with
        {
            FinishedMaterialId = scenario.NewFinishedId,
            PackagingMaterialId = scenario.NewPackagingId,
        };
        var fakeDependencies = scenario.OldPublication.Dependencies with
        {
            FinishedMaterial = new MaterialRevisionSnapshot(
                scenario.NewFinishedId, 1, "FG-NEW", "New Finished", "FinishedGoods", "Active"),
            PackagingMaterial = new PackagingMaterialRevisionSnapshot(
                scenario.NewPackagingId, 1, "PKG-NEW", "New Carton", "Packaging", "Active",
                400, 300, 250, true, "Right"),
        };
        var fakePublication = scenario.OldPublication with { Dependencies = fakeDependencies };

        await using (var connection = await OpenConnectionAsync())
        await using (var command = connection.CreateCommand())
        {
            command.CommandText =
                "UPDATE recipe_versions SET packaging_material_id = $pkg, finished_material_id = $fg, " +
                "definition_json = $definition, publication_json = $publication " +
                "WHERE recipe_version_id = $id";
            command.Parameters.AddWithValue("$pkg", scenario.NewPackagingId.ToString("D"));
            command.Parameters.AddWithValue("$fg", scenario.NewFinishedId.ToString("D"));
            command.Parameters.AddWithValue("$definition", JsonSerializer.Serialize(fakeDefinition, PersistenceJson));
            command.Parameters.AddWithValue("$publication", JsonSerializer.Serialize(fakePublication, PersistenceJson));
            command.Parameters.AddWithValue("$id", scenario.SourceRecipeVersionId.ToString("D"));
            Assert.Equal(1, await command.ExecuteNonQueryAsync());
        }

        var beforeRepair = await ReadRawRecipeRowAsync(scenario.SourceRecipeVersionId);
        var finding = Assert.Single(await repairer.DetectAsync());
        Assert.Contains("PublicationContentHashMismatch", finding.Reasons);
        Assert.DoesNotContain("DefinitionPackagingMaterialMismatch", finding.Reasons);
        Assert.DoesNotContain("DefinitionFinishedMaterialMismatch", finding.Reasons);
        Assert.DoesNotContain("PublicationPackagingMaterialMismatch", finding.Reasons);
        Assert.DoesNotContain("PublicationFinishedMaterialMismatch", finding.Reasons);
        Assert.Equal(scenario.OldPublication.ContentHash, finding.PublicationContentHash);
        Assert.Equal(scenario.OldPublication.ContentHash, finding.RowContentHash);

        var outcome = Assert.Single(await repairer.RepairAsync(
            null, apply: true, "test-repair", "修复旧脚本假对齐的配方快照"));
        Assert.Equal("Repaired", outcome.Status);
        Assert.NotNull(outcome.NewRecipeVersionId);
        Assert.Equal(2, outcome.NewRevision);

        // 原假对齐记录不被原地覆盖。
        AssertRowsIdentical(beforeRepair, await ReadRawRecipeRowAsync(scenario.SourceRecipeVersionId));

        var expectedCompilation = await compilationService.CompileAsync(fakeDefinition, CancellationToken.None);
        Assert.False(expectedCompilation.HasBlockingIssues);
        Assert.NotEqual(scenario.OldPublication.ContentHash, expectedCompilation.ContentHash);
        Assert.Equal(expectedCompilation.ContentHash, outcome.ContentHash);

        var newRow = await ReadRawRecipeRowAsync(outcome.NewRecipeVersionId.Value);
        Assert.Equal(JsonSerializer.Serialize(fakeDefinition, PersistenceJson), newRow["definition_json"]);
        Assert.Equal(JsonSerializer.Serialize(expectedCompilation, PersistenceJson), newRow["publication_json"]);
        Assert.Equal(expectedCompilation.ContentHash, newRow["content_hash"]);
        Assert.Equal("Published", newRow["lifecycle"]);
        Assert.Equal("2", newRow["revision"]);
    }

    [Fact]
    public async Task Importer_repair_plan_drives_controlled_revision_for_relation_columns_that_are_still_legacy()
    {
        var scenario = await SeedPublishedLegacyRecipeAsync();
        var repairer = _provider.GetRequiredService<RecipeDependencyRepairer>();
        var compilationService = _provider.GetRequiredService<IRecipeCompilationService>();

        // 旧关系列/JSON 自身仍然自洽，检测器无法凭库内数据猜出映射；导入计划提供受控目标。
        Assert.Empty(await repairer.DetectAsync());
        var beforeRepair = await ReadRawRecipeRowAsync(scenario.SourceRecipeVersionId);
        var plan = new Dictionary<Guid, RecipeRepairPlanEntry>
        {
            [scenario.SourceRecipeVersionId] = new(
                scenario.SourceRecipeVersionId.ToString("D"),
                scenario.RecipeId.ToString("D"),
                1,
                "RCP-LEGACY-01",
                "Published",
                scenario.NewFinishedId.ToString("D"),
                scenario.NewPackagingId.ToString("D"),
                "definitionDependencyMismatch,publicationDependencyMismatch"),
        };

        var planned = Assert.Single(await repairer.RepairAsync(plan, apply: false, "test-repair", "计划演练"));
        Assert.Equal("Planned", planned.Status);
        AssertRowsIdentical(beforeRepair, await ReadRawRecipeRowAsync(scenario.SourceRecipeVersionId));

        var outcome = Assert.Single(await repairer.RepairAsync(plan, apply: true, "test-repair", "按导入计划修复"));
        Assert.Equal("Repaired", outcome.Status);
        Assert.NotNull(outcome.NewRecipeVersionId);
        Assert.Equal(2, outcome.NewRevision);
        AssertRowsIdentical(beforeRepair, await ReadRawRecipeRowAsync(scenario.SourceRecipeVersionId));

        var expectedDefinition = scenario.OldDefinition with
        {
            FinishedMaterialId = scenario.NewFinishedId,
            PackagingMaterialId = scenario.NewPackagingId,
        };
        var expectedCompilation = await compilationService.CompileAsync(expectedDefinition, CancellationToken.None);
        Assert.Equal(expectedCompilation.ContentHash, outcome.ContentHash);
        var newRow = await ReadRawRecipeRowAsync(outcome.NewRecipeVersionId.Value);
        Assert.Equal(JsonSerializer.Serialize(expectedCompilation, PersistenceJson), newRow["publication_json"]);
        Assert.Equal(expectedCompilation.ContentHash, newRow["content_hash"]);
        Assert.Equal(scenario.NewPackagingId.ToString("D"), newRow["packaging_material_id"]);
        Assert.Equal(scenario.NewFinishedId.ToString("D"), newRow["finished_material_id"]);
    }

    private async Task<SeededScenario> SeedPublishedLegacyRecipeAsync()
    {
        var now = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
        var capabilityRepository = _provider.GetRequiredService<ICapabilityRepository>();
        var materialRepository = _provider.GetRequiredService<IMaterialRepository>();
        var palletRepository = _provider.GetRequiredService<IPalletRepository>();
        var recipeRepository = _provider.GetRequiredService<IRecipeRepository>();

        var mechanical = PackagingCapabilityProfile.CreateDraft(
            Guid.NewGuid(), Domec.DPS.Domain.Capabilities.CapabilityScope.Mechanical, 1,
            Domec.DPS.Domain.Capabilities.DimensionPolicy.NormalizedHorizontalSides,
            50, 1000, 50, 1000, 10, 500, null, null, "repair-test mechanical", "test", now);
        await capabilityRepository.SaveDraftAsync(mechanical, null, CancellationToken.None);
        mechanical.Activate("test", now);
        await capabilityRepository.ActivateAsync(mechanical, null, 1, CancellationToken.None);

        var operational = PackagingCapabilityProfile.CreateDraft(
            Guid.NewGuid(), Domec.DPS.Domain.Capabilities.CapabilityScope.Operational, 1,
            Domec.DPS.Domain.Capabilities.DimensionPolicy.NormalizedHorizontalSides,
            50, 500, 50, 400, 10, 300, null, null, "repair-test operational", "test", now);
        await capabilityRepository.SaveDraftAsync(operational, null, CancellationToken.None);
        operational.Activate("test", now);
        await capabilityRepository.ActivateAsync(operational, null, 1, CancellationToken.None);
        var activeOperational = await capabilityRepository.FindActiveAsync(
            Domec.DPS.Domain.Capabilities.CapabilityScope.Operational, CancellationToken.None)
            ?? throw new InvalidOperationException("Operational capability was not activated.");

        var pallet = Pallet.Create(
            Guid.NewGuid(), "PLT-REPAIR", "修复回归基准托盘", "A", PalletStatus.Active,
            1400, 1200, 150, 3000, 2000, null, now);
        await palletRepository.SaveAsync(pallet, null, CancellationToken.None);

        var oldFinished = Material.Create(
            Guid.NewGuid(), "FG-OLD", "Old Finished", MaterialKind.FinishedGoods, MaterialStatus.Inactive,
            null, null, null, "piece", null, null, null, false, null, now);
        await materialRepository.SaveAsync(oldFinished, null, CancellationToken.None);
        var oldPackaging = Material.Create(
            Guid.NewGuid(), "PACK-OLD", "Old Carton", MaterialKind.Packaging, MaterialStatus.Inactive,
            400, 300, 250, "box", null, null, 0.5m, true, null, now,
            capabilityValidated: true, labelFace: "Right");
        await materialRepository.SaveAsync(oldPackaging, null, CancellationToken.None);

        var newFinished = Material.Create(
            Guid.NewGuid(), "FG-NEW", "New Finished", MaterialKind.FinishedGoods, MaterialStatus.Active,
            null, null, null, "piece", null, null, null, false, null, now);
        await materialRepository.SaveAsync(newFinished, null, CancellationToken.None);
        var newPackaging = Material.Create(
            Guid.NewGuid(), "PKG-NEW", "New Carton", MaterialKind.Packaging, MaterialStatus.Active,
            400, 300, 250, "box", null, null, 0.5m, true, null, now,
            capabilityValidated: true, labelFace: "Right");
        await materialRepository.SaveAsync(newPackaging, null, CancellationToken.None);

        var oldDefinition = new RecipeDefinition(
            "RCP-LEGACY-01",
            "Legacy recipe",
            oldFinished.Id,
            oldPackaging.Id,
            2.5m,
            [
                new LayerPattern(
                    "PRIMARY",
                    [new BoxPlacement(Guid.NewGuid(), 1, 700, 600, BoxRotation.Deg0, "Right")]),
            ],
            new LayerRule(LayerRuleKind.SinglePatternRepeat, "PRIMARY", null, 2));
        var oldDependencies = new RecipeDependencySnapshot(
            new MaterialRevisionSnapshot(
                oldFinished.Id, 1, "FG-OLD", "Old Finished", "FinishedGoods", "Active"),
            new PackagingMaterialRevisionSnapshot(
                oldPackaging.Id, 1, "PACK-OLD", "Old Carton", "Packaging", "Active",
                400, 300, 250, true, "Right"),
            new CapabilityRevisionSnapshot(
                activeOperational.Id,
                activeOperational.Revision,
                activeOperational.Version,
                activeOperational.DimensionPolicy.ToString(),
                activeOperational.MinLengthMm,
                activeOperational.MaxLengthMm,
                activeOperational.MinWidthMm,
                activeOperational.MaxWidthMm,
                activeOperational.MinHeightMm,
                activeOperational.MaxHeightMm));
        var siteConstraints = new RecipeSiteConstraints(
            "test-physical/1",
            ["Right"],
            0.75m,
            500m,
            new PalletSpecificationSnapshot(
                $"pallet-unified-r{pallet.Version}", 1400, 1200, 2000, 3000),
            0m);
        var oldPublication = RecipeCompiler.Compile(
            oldDefinition, oldDependencies, siteConstraints, RecipeGeometry.RuleSetVersion);
        Assert.False(oldPublication.HasBlockingIssues);

        var recipeId = Guid.NewGuid();
        var recipe = RecipeVersion.CreateDraft(
            Guid.NewGuid(), recipeId, 1, oldDefinition, "seed-engineer", now);
        await recipeRepository.SaveDraftAsync(recipe, null, SeedCursor(1), CancellationToken.None);
        recipe.SaveDraft(oldDefinition, RecipeLifecycle.ReviewReady, now.AddMinutes(1));
        await recipeRepository.SaveDraftAsync(recipe, 1, SeedCursor(2), CancellationToken.None);
        recipe.SaveDraft(oldDefinition, RecipeLifecycle.Approved, now.AddMinutes(2));
        await recipeRepository.SaveDraftAsync(recipe, 2, SeedCursor(3), CancellationToken.None);
        recipe.Publish(oldPublication, "seed-publisher", "初始发布", now.AddMinutes(3));
        await recipeRepository.PublishAsync(recipe, 3, SeedCursor(4), CancellationToken.None);

        return new SeededScenario(
            recipeId,
            recipe.Id,
            oldFinished.Id,
            oldPackaging.Id,
            newFinished.Id,
            newPackaging.Id,
            oldDefinition,
            oldPublication);
    }

    private static Dictionary<string, string?> SiteConstraintConfiguration() => new(StringComparer.OrdinalIgnoreCase)
    {
        ["Recipes:SiteConstraints:GripperAndLabelRulesVersion"] = "test-physical/1",
        ["Recipes:SiteConstraints:AllowedLabelFaces:0"] = "Right",
        ["Recipes:SiteConstraints:MinimumBoxGapMm"] = "0",
        ["Recipes:SiteConstraints:MinimumSupportRatio"] = "0.75",
        ["Recipes:SiteConstraints:MaximumCenterOfMassOffsetMm"] = "500",
    };

    private static RuntimeEventCursor SeedCursor(long sequence) => new("seed-epoch", sequence + 1, sequence);

    private async Task<SqliteConnection> OpenConnectionAsync()
    {
        var connection = new SqliteConnection(
            $"Data Source={_databasePath};Cache=Shared;Pooling=False;Default Timeout=5");
        await connection.OpenAsync();
        return connection;
    }

    private async Task<Dictionary<string, string?>> ReadRawRecipeRowAsync(Guid recipeVersionId)
    {
        var rows = await ReadRawRecipeRowsAsync(recipeVersionId);
        return Assert.Single(rows);
    }

    private async Task<List<Dictionary<string, string?>>> ReadRawRecipeRowsAsync(Guid? recipeVersionId = null)
    {
        await using var connection = await OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText =
            "SELECT recipe_version_id, recipe_id, revision, code, code_normalized, name, lifecycle, " +
            "finished_material_id, packaging_material_id, nominal_packed_unit_weight_kg, definition_json, " +
            "publication_json, eligibility_status, content_hash, created_by, published_by, publish_reason, " +
            "version, created_at, updated_at, published_at, is_default FROM recipe_versions " +
            (recipeVersionId is null ? "ORDER BY recipe_id, revision" : "WHERE recipe_version_id = $id");
        if (recipeVersionId is not null)
        {
            command.Parameters.AddWithValue("$id", recipeVersionId.Value.ToString("D"));
        }
        var rows = new List<Dictionary<string, string?>>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            var row = new Dictionary<string, string?>(StringComparer.Ordinal);
            for (var index = 0; index < reader.FieldCount; index++)
            {
                row[reader.GetName(index)] = reader.IsDBNull(index)
                    ? null
                    : Convert.ToString(reader.GetValue(index), CultureInfo.InvariantCulture);
            }
            rows.Add(row);
        }
        return rows;
    }

    private static void AssertRowsIdentical(
        Dictionary<string, string?> expected,
        Dictionary<string, string?> actual)
    {
        Assert.Equal(expected.Count, actual.Count);
        foreach (var (key, value) in expected)
        {
            Assert.True(actual.TryGetValue(key, out var actualValue), $"Missing column {key}.");
            Assert.Equal(value, actualValue);
        }
    }

    private static JsonSerializerOptions CreateJsonOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        options.Converters.Add(new JsonStringEnumConverter());
        return options;
    }

    private sealed record SeededScenario(
        Guid RecipeId,
        Guid SourceRecipeVersionId,
        Guid OldFinishedId,
        Guid OldPackagingId,
        Guid NewFinishedId,
        Guid NewPackagingId,
        RecipeDefinition OldDefinition,
        RecipeCompilationResult OldPublication);
}
