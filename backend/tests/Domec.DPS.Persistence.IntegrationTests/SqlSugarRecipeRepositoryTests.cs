using Domec.DPS.Application.Materials;
using Domec.DPS.Application.Realtime;
using Domec.DPS.Application.Recipes;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Domain.Common;
using Domec.DPS.Domain.Materials;
using Domec.DPS.Domain.Recipes;
using Domec.DPS.Persistence.SqlSugar;
using Domec.DPS.Persistence.SqlSugar.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SqlSugar;

namespace Domec.DPS.Persistence.IntegrationTests;

public sealed class SqlSugarRecipeRepositoryTests : IAsyncLifetime
{
    private readonly string _directory = Path.Combine(
        Path.GetTempPath(), "Domec.DPS.Tests.Recipes", Guid.NewGuid().ToString("N"));
    private ServiceProvider _provider = null!;

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(_directory);
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Persistence:Dps:DatabasePath"] = Path.Combine(_directory, "production.db"),
                ["Persistence:Dps:BusyTimeoutSeconds"] = "5",
            })
            .Build();
        var services = new ServiceCollection();
        services.AddDpsPersistence(configuration);
        _provider = services.BuildServiceProvider(validateScopes: true);
        await _provider.GetRequiredService<IBusinessDatabaseMigrator>().MigrateAsync(CancellationToken.None);
    }

    public async Task DisposeAsync()
    {
        await _provider.DisposeAsync();
        SqliteConnectionClear();
        if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true);
    }

    [Fact]
    public async Task Draft_publish_and_revision_are_atomic_versioned_and_realtime_visible()
    {
        var repository = _provider.GetRequiredService<IRecipeRepository>();
        var outbox = _provider.GetRequiredService<IRealtimeOutboxStore>();
        var now = new DateTimeOffset(2026, 8, 26, 0, 0, 0, TimeSpan.Zero);
        var definition = Definition();
        var recipe = RecipeVersion.CreateDraft(Guid.NewGuid(), Guid.NewGuid(), 1, definition, "engineer", now);

        await repository.SaveDraftAsync(recipe, null, Cursor(1), CancellationToken.None);
        recipe.SaveDraft(definition, RecipeLifecycle.ReviewReady, now.AddMinutes(1));
        await repository.SaveDraftAsync(recipe, 1, Cursor(2), CancellationToken.None);
        recipe.SaveDraft(definition, RecipeLifecycle.Approved, now.AddMinutes(2));
        await repository.SaveDraftAsync(recipe, 2, Cursor(3), CancellationToken.None);
        var compilation = RecipeCompiler.Compile(
            definition, Dependencies(), RecipeSiteConstraints.Unconfigured, "recipe-rules/1");
        recipe.Publish(compilation, "publisher", "engineering publication", now.AddMinutes(3));
        await repository.PublishAsync(recipe, 3, Cursor(4), CancellationToken.None);

        var persisted = await repository.FindAsync(recipe.Id, CancellationToken.None);
        Assert.NotNull(persisted);
        Assert.Equal(RecipeLifecycle.Published, persisted.Lifecycle);
        Assert.Equal(compilation.ContentHash, persisted.ContentHash);
        Assert.Equal(ProductionEligibilityStatus.NotEvaluated, persisted.ProductionEligibility!.Status);
        Assert.Equal(3, persisted.Publication!.Layout.TotalBoxes);

        var pending = await outbox.GetPendingAsync("recipe-epoch", 20, CancellationToken.None);
        Assert.Equal(4, pending.Count);
        var publishedNotification = Assert.IsType<RecipeVersionNotification>(pending[^1].Notification);
        Assert.Equal(RecipeLifecycle.Published, publishedNotification.Lifecycle);
        Assert.Equal(compilation.ContentHash, publishedNotification.ContentHash);

        var revision = persisted.CreateRevision(Guid.NewGuid(), "engineer", now.AddMinutes(4));
        await repository.CreateRevisionAsync(persisted.Id, persisted.Version, revision, Cursor(5), CancellationToken.None);
        Assert.Equal(2, (await repository.ReadPageAsync(
            new RecipeVersionQuery(1, 20, null, null), CancellationToken.None)).Total);
        Assert.Equal(compilation.ContentHash, (await repository.FindAsync(persisted.Id, CancellationToken.None))!.ContentHash);
    }

    [Fact]
    public async Task Version_conflict_and_outbox_conflict_roll_back_recipe_write()
    {
        var repository = _provider.GetRequiredService<IRecipeRepository>();
        var now = new DateTimeOffset(2026, 8, 26, 0, 0, 0, TimeSpan.Zero);
        var first = RecipeVersion.CreateDraft(Guid.NewGuid(), Guid.NewGuid(), 1, Definition(), "engineer", now);
        await repository.SaveDraftAsync(first, null, Cursor(1), CancellationToken.None);
        first.SaveDraft(Definition() with { Name = "Updated" }, RecipeLifecycle.Draft, now.AddMinutes(1));
        var stale = await Assert.ThrowsAsync<DomainRuleException>(async () =>
            await repository.SaveDraftAsync(first, 99, Cursor(2), CancellationToken.None));
        Assert.Equal("RecipeVersionConflict", stale.Code);

        var second = RecipeVersion.CreateDraft(
            Guid.NewGuid(), Guid.NewGuid(), 1, Definition() with { Code = "DPS-RCP-02" }, "engineer", now);
        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await repository.SaveDraftAsync(second, null, Cursor(1), CancellationToken.None));
        Assert.Null(await repository.FindAsync(second.Id, CancellationToken.None));
    }

    [Fact]
    public async Task Material_change_and_recipe_revalidation_roll_back_together_on_conflict()
    {
        var recipes = _provider.GetRequiredService<IRecipeRepository>();
        var materials = _provider.GetRequiredService<IMaterialRepository>();
        var now = new DateTimeOffset(2026, 8, 26, 0, 0, 0, TimeSpan.Zero);
        var definition = Definition();
        var material = Material.Create(
            definition.PackagingMaterialId,
            "PKG-01",
            "Carton",
            MaterialKind.Packaging,
            MaterialStatus.Active,
            400,
            300,
            250,
            "box",
            null,
            null,
            null,
            true,
            null,
            now,
            capabilityValidated: true);
        await materials.SaveAsync(material, null, CancellationToken.None);
        var recipe = RecipeVersion.CreateDraft(Guid.NewGuid(), Guid.NewGuid(), 1, definition, "engineer", now);
        await recipes.SaveDraftAsync(recipe, null, Cursor(10), CancellationToken.None);
        recipe.SaveDraft(definition, RecipeLifecycle.ReviewReady, now.AddMinutes(1));
        await recipes.SaveDraftAsync(recipe, 1, Cursor(11), CancellationToken.None);
        recipe.SaveDraft(definition, RecipeLifecycle.Approved, now.AddMinutes(2));
        await recipes.SaveDraftAsync(recipe, 2, Cursor(12), CancellationToken.None);
        recipe.Publish(
            RecipeCompiler.Compile(
                definition, Dependencies(), RecipeSiteConstraints.Unconfigured, "recipe-rules/1"),
            "publisher",
            "verified",
            now.AddMinutes(3));
        await recipes.PublishAsync(recipe, 3, Cursor(13), CancellationToken.None);
        var persisted = (await recipes.FindAsync(recipe.Id, CancellationToken.None))!;
        persisted.MarkNeedsRevalidation(now.AddMinutes(4));
        material.Update(
            material.Code,
            "Carton revision 2",
            material.Kind,
            material.Status,
            material.LengthMm,
            material.WidthMm,
            material.HeightMm,
            material.UnitOfMeasure,
            material.Barcode,
            material.Gtin,
            material.TareWeightKg,
            material.EnabledForPalletizing,
            material.Notes,
            now.AddMinutes(4),
            capabilityValidated: true);

        var conflict = await Assert.ThrowsAsync<DomainRuleException>(async () =>
            await materials.SaveAndInvalidateRecipesAsync(
                material,
                1,
                [new RecipeRevalidationWrite(persisted, 999, Cursor(14))],
                CancellationToken.None));

        Assert.Equal("RecipeVersionConflict", conflict.Code);
        var unchangedMaterial = (await materials.FindAsync(material.Id, CancellationToken.None))!;
        Assert.Equal(1, unchangedMaterial.Version);
        Assert.Equal("Carton", unchangedMaterial.Name);
        Assert.Equal(RecipeLifecycle.Published,
            (await recipes.FindAsync(recipe.Id, CancellationToken.None))!.Lifecycle);

        await materials.SaveAndInvalidateRecipesAsync(
            material,
            1,
            [new RecipeRevalidationWrite(persisted, persisted.Version - 1, Cursor(15))],
            CancellationToken.None);

        Assert.Equal(2, (await materials.FindAsync(material.Id, CancellationToken.None))!.Version);
        Assert.Equal(RecipeLifecycle.NeedsRevalidation,
            (await recipes.FindAsync(recipe.Id, CancellationToken.None))!.Lifecycle);
        var outbox = _provider.GetRequiredService<IRealtimeOutboxStore>();
        var pending = await outbox.GetPendingAsync("recipe-epoch", 50, CancellationToken.None);
        var invalidated = Assert.IsType<RecipeVersionNotification>(pending[^1].Notification);
        Assert.Equal(RecipeLifecycle.NeedsRevalidation, invalidated.Lifecycle);
        Assert.Equal(ProductionEligibilityStatus.Ineligible, invalidated.ProductionEligibility);
    }

    private static RuntimeEventCursor Cursor(long sequence) => new("recipe-epoch", sequence + 1, sequence);

    private static RecipeDefinition Definition() => new(
        "DPS-RCP-01",
        "Recipe",
        Guid.Parse("11111111-1111-1111-1111-111111111111"),
        Guid.Parse("22222222-2222-2222-2222-222222222222"),
        12.5m,
        [new LayerPattern("A", [new BoxPlacement(Guid.NewGuid(), 1, 200, 150, BoxRotation.Deg0, "Front")])],
        new LayerRule(LayerRuleKind.SinglePatternRepeat, "A", null, 3));

    private static RecipeDependencySnapshot Dependencies() => new(
        new MaterialRevisionSnapshot(
            Guid.Parse("11111111-1111-1111-1111-111111111111"), 1, "FG-01", "Finished", "FinishedGoods", "Active"),
        new PackagingMaterialRevisionSnapshot(
            Guid.Parse("22222222-2222-2222-2222-222222222222"), 1, "PKG-01", "Carton", "Packaging", "Active",
            400, 300, 250, true),
        new CapabilityRevisionSnapshot(
            Guid.Parse("33333333-3333-3333-3333-333333333333"), 1, 1, "AxisLocked",
            1, 1000, 1, 1000, 1, 1000));

    private static void SqliteConnectionClear() => Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
}
