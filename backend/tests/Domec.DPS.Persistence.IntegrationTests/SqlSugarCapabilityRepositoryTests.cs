using Domec.DPS.Application.Capabilities;
using Domec.DPS.Application.Recipes;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Domain.Capabilities;
using Domec.DPS.Domain.Common;
using Domec.DPS.Domain.Recipes;
using Domec.DPS.Persistence.SqlSugar;
using Domec.DPS.Persistence.SqlSugar.Migrations;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Domec.DPS.Persistence.IntegrationTests;

public sealed class SqlSugarCapabilityRepositoryTests : IAsyncLifetime
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "Domec.DPS.Capability.Tests", Guid.NewGuid().ToString("N"));

    public Task InitializeAsync() { Directory.CreateDirectory(_directory); return Task.CompletedTask; }
    public Task DisposeAsync() { SqliteConnection.ClearAllPools(); if (Directory.Exists(_directory)) Directory.Delete(_directory, true); return Task.CompletedTask; }

    [Fact]
    public async Task MigrationDraftCasAndAtomicActivationAreEnforced()
    {
        await using var provider = CreateProvider();
        var migrator = provider.GetRequiredService<IBusinessDatabaseMigrator>();
        await migrator.MigrateAsync(CancellationToken.None);
        Assert.Equal("0030", (await migrator.GetStatusAsync(CancellationToken.None)).Version);
        var repository = provider.GetRequiredService<ICapabilityRepository>();
        var first = Draft(CapabilityScope.Mechanical, 1, 100, 500);
        await repository.SaveDraftAsync(first, null, CancellationToken.None);
        first.Activate("engineer", DateTimeOffset.UtcNow);
        await repository.ActivateAsync(first, null, 1, CancellationToken.None);
        Assert.Equal(CapabilityLifecycle.Active,
            (await repository.FindActiveAsync(CapabilityScope.Mechanical, CancellationToken.None))?.Lifecycle);

        var second = Draft(CapabilityScope.Mechanical, 2, 120, 480);
        await repository.SaveDraftAsync(second, null, CancellationToken.None);
        var previous = await repository.FindActiveAsync(CapabilityScope.Mechanical, CancellationToken.None);
        previous!.Supersede(DateTimeOffset.UtcNow);
        second.Activate("engineer", DateTimeOffset.UtcNow);
        await repository.ActivateAsync(second, previous, 1, CancellationToken.None);
        Assert.Equal(second.Id,
            (await repository.FindActiveAsync(CapabilityScope.Mechanical, CancellationToken.None))?.Id);

        var stale = Assert.Throws<DomainRuleException>(() => second.UpdateDraft(
            DimensionPolicy.AxisLocked, 130, 470, 100, 400, 50, 300, "stale", DateTimeOffset.UtcNow));
        Assert.Equal("ActiveCapabilityImmutable", stale.Code);
    }

    [Fact]
    public async Task CapabilityImpactReevaluatesFrozenPublishedRecipeDimensions()
    {
        await using var provider = CreateProvider();
        await provider.GetRequiredService<IBusinessDatabaseMigrator>().MigrateAsync(CancellationToken.None);
        var recipes = provider.GetRequiredService<IRecipeRepository>();
        var now = DateTimeOffset.UtcNow;
        var definition = new RecipeDefinition(
            "RCP-IMPACT",
            "Impact Recipe",
            Guid.Parse("11111111-1111-1111-1111-111111111111"),
            Guid.Parse("22222222-2222-2222-2222-222222222222"),
            1,
            [new LayerPattern("A", [new BoxPlacement(Guid.NewGuid(), 1, 200, 150, BoxRotation.Deg0, "Front")])],
            new LayerRule(LayerRuleKind.SinglePatternRepeat, "A", null, 1));
        var recipe = RecipeVersion.CreateDraft(Guid.NewGuid(), Guid.NewGuid(), 1, definition, "engineer", now);
        await recipes.SaveDraftAsync(recipe, null, Cursor(1), CancellationToken.None);
        recipe.SaveDraft(definition, RecipeLifecycle.ReviewReady, now.AddMinutes(1));
        await recipes.SaveDraftAsync(recipe, 1, Cursor(2), CancellationToken.None);
        recipe.SaveDraft(definition, RecipeLifecycle.Approved, now.AddMinutes(2));
        await recipes.SaveDraftAsync(recipe, 2, Cursor(3), CancellationToken.None);
        var compilation = RecipeCompiler.Compile(
            definition,
            Dependencies(),
            RecipeSiteConstraints.Unconfigured,
            "recipe-rules/1");
        recipe.Publish(compilation, "publisher", "impact baseline", now.AddMinutes(3));
        await recipes.PublishAsync(recipe, 3, Cursor(4), CancellationToken.None);

        var impact = await provider.GetRequiredService<ICapabilityImpactReader>().ReadAsync(
            Draft(CapabilityScope.Operational, 1, 100, 300),
            CancellationToken.None);

        Assert.Equal(1, impact.AffectedPublishedRecipeCount);
        Assert.True(impact.RecipeEligibilityIntegrationAvailable);
        Assert.Empty(impact.DisabledReasons);
    }

    private static PackagingCapabilityProfile Draft(
        CapabilityScope scope, long revision, decimal minimum, decimal maximum) =>
        PackagingCapabilityProfile.CreateDraft(Guid.NewGuid(), scope, revision, DimensionPolicy.AxisLocked,
            minimum, maximum, 100, 400, 50, 300, null, null, "test only", "test-user", DateTimeOffset.UtcNow);

    private static RuntimeEventCursor Cursor(long sequence) => new("impact-epoch", sequence + 1, sequence);

    private static RecipeDependencySnapshot Dependencies() => new(
        new MaterialRevisionSnapshot(
            Guid.Parse("11111111-1111-1111-1111-111111111111"), 1, "FG-01", "Finished", "FinishedGoods", "Active"),
        new PackagingMaterialRevisionSnapshot(
            Guid.Parse("22222222-2222-2222-2222-222222222222"), 1, "PKG-01", "Carton", "Packaging", "Active",
            400, 300, 250, true),
        new CapabilityRevisionSnapshot(
            Guid.Parse("33333333-3333-3333-3333-333333333333"), 1, 1, "AxisLocked",
            1, 1_000, 1, 1_000, 1, 1_000));

    private ServiceProvider CreateProvider()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Persistence:Dps:DatabasePath"] = Path.Combine(_directory, "dps.db"),
            ["Persistence:Dps:BusyTimeoutSeconds"] = "5",
        }).Build();
        var services = new ServiceCollection();
        services.AddDpsPersistence(configuration);
        return services.BuildServiceProvider(validateScopes: true);
    }
}
