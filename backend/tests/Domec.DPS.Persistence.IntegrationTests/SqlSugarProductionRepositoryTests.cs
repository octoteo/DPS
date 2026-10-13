using Domec.DPS.Application.Production;
using Domec.DPS.Application.Realtime;
using Domec.DPS.Application.Recipes;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Domain.Common;
using Domec.DPS.Domain.Production;
using Domec.DPS.Domain.Recipes;
using Domec.DPS.Persistence.SqlSugar;
using Domec.DPS.Persistence.SqlSugar.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Domec.DPS.Persistence.IntegrationTests;

public sealed class SqlSugarProductionRepositoryTests : IAsyncLifetime
{
    private readonly string _directory = Path.Combine(
        Path.GetTempPath(), "Domec.DPS.Tests.Production", Guid.NewGuid().ToString("N"));
    private ServiceProvider _provider = null!;
    private static readonly DateTimeOffset Now = new(2026, 8, 28, 3, 0, 0, TimeSpan.Zero);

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
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true);
    }

    [Fact]
    public async Task Only_one_batch_can_be_active_and_conflicting_transition_rolls_back()
    {
        var recipes = _provider.GetRequiredService<IRecipeRepository>();
        var production = _provider.GetRequiredService<IProductionRepository>();
        var recipe = await SavePublishedRecipeAsync(recipes);
        var first = Batch.Create(Guid.NewGuid(), "BATCH-001", recipe, 10, "Manual", "planner", Now);
        var second = Batch.Create(Guid.NewGuid(), "BATCH-002", recipe, 10, "Manual", "planner", Now);
        await production.CreateBatchAsync(first, Cursor(1), CancellationToken.None);
        await production.CreateBatchAsync(second, Cursor(2), CancellationToken.None);
        first.Start("operator", Now.AddMinutes(1), first.Version);
        second.Start("operator", Now.AddMinutes(1), second.Version);

        await production.UpdateBatchAsync(first, 1, Cursor(3), CancellationToken.None);
        var conflict = await Assert.ThrowsAsync<DomainRuleException>(async () =>
            await production.UpdateBatchAsync(second, 1, Cursor(4), CancellationToken.None));

        Assert.Equal("ActiveBatchConflict", conflict.Code);
        Assert.Equal(BatchStatus.Planned,
            (await production.FindBatchAsync(second.Id, CancellationToken.None))!.Status);
        Assert.Equal(first.Id, (await production.FindActiveBatchAsync(CancellationToken.None))!.Id);
    }

    [Fact]
    public async Task Pallet_station_cycle_placement_and_clear_are_versioned_atomic_and_realtime_visible()
    {
        var recipes = _provider.GetRequiredService<IRecipeRepository>();
        var production = _provider.GetRequiredService<IProductionRepository>();
        var outbox = _provider.GetRequiredService<IRealtimeOutboxStore>();
        var recipe = await SavePublishedRecipeAsync(recipes);
        var stations = await production.ReadPalletStationsAsync(CancellationToken.None);
        Assert.Equal(20, stations.Count);
        var station = Assert.Single(stations, item => item.Id == "P01");
        var initialVersion = station.StateVersion;

        station.StartCycle(Guid.NewGuid(), recipe, null, "operator", Now, station.StateVersion);
        await production.StartPalletCycleAsync(station, initialVersion, Cursor(10), CancellationToken.None);
        station.RecordPlacement(1, Now.AddMinutes(1), station.StateVersion);
        await production.UpdatePalletStationAsync(station, initialVersion + 1, Cursor(11), CancellationToken.None);
        station.RequestClear("test clear", "supervisor", Now.AddMinutes(2), station.StateVersion);
        await production.UpdatePalletStationAsync(station, initialVersion + 2, Cursor(12), CancellationToken.None);
        station.ConfirmCleared(true, "Done", "supervisor", Now.AddMinutes(3), station.StateVersion);
        await production.UpdatePalletStationAsync(station, initialVersion + 3, Cursor(13), CancellationToken.None);

        var persisted = (await production.FindPalletStationAsync("P01", CancellationToken.None))!;
        Assert.Equal(PalletStationState.Empty, persisted.State);
        Assert.Equal(PalletCycleStatus.ForceEnded, persisted.CurrentCycle!.Status);
        Assert.Single(persisted.CurrentCycle.Placements);
        Assert.Equal("test clear", persisted.CurrentCycle.ClearReason);
        Assert.Equal("Done", persisted.CurrentCycle.ClearDeviceResult);

        var pending = await outbox.GetPendingAsync("production-epoch", 50, CancellationToken.None);
        Assert.Equal(4, pending.Count(item => item.Notification is PalletStationNotification));
        var changed = Assert.IsType<PalletStationNotification>(
            pending.Last(item => item.Notification is PalletStationNotification).Notification);
        Assert.Equal(PalletStationState.Empty, changed.State);
        Assert.Equal(1, changed.TotalPlacedCount);
    }

    private static async Task<RecipeVersion> SavePublishedRecipeAsync(IRecipeRepository repository)
    {
        var finishedId = Guid.NewGuid();
        var packagingId = Guid.NewGuid();
        var definition = new RecipeDefinition(
            "DPS-RCP-PROD",
            "Production",
            finishedId,
            packagingId,
            10m,
            [new LayerPattern("A", [
                new BoxPlacement(Guid.NewGuid(), 1, 475, 600, BoxRotation.Deg0, "Front"),
                new BoxPlacement(Guid.NewGuid(), 2, 925, 600, BoxRotation.Deg0, "Front")])],
            new LayerRule(LayerRuleKind.SinglePatternRepeat, "A", null, 1));
        var dependencies = new RecipeDependencySnapshot(
            new MaterialRevisionSnapshot(finishedId, 1, "FG-01", "Finished", "FinishedGoods", "Active"),
            new PackagingMaterialRevisionSnapshot(
                packagingId, 1, "PKG-01", "Carton", "Packaging", "Active", 400, 300, 250, true),
            new CapabilityRevisionSnapshot(Guid.NewGuid(), 1, 1, "AxisLocked", 1, 1000, 1, 1000, 1, 1000));
        var constraints = new RecipeSiteConstraints(
            "gripper-rules/1", ["Front"], 0.5m, 500m,
            new PalletSpecificationSnapshot("pallet/1", 1400, 1200, 3000, 2000), 0m);
        var recipe = RecipeVersion.CreateDraft(Guid.NewGuid(), Guid.NewGuid(), 1, definition, "engineer", Now);
        await repository.SaveDraftAsync(recipe, null, Cursor(100), CancellationToken.None);
        recipe.SaveDraft(definition, RecipeLifecycle.ReviewReady, Now);
        await repository.SaveDraftAsync(recipe, 1, Cursor(101), CancellationToken.None);
        recipe.SaveDraft(definition, RecipeLifecycle.Approved, Now);
        await repository.SaveDraftAsync(recipe, 2, Cursor(102), CancellationToken.None);
        recipe.Publish(
            RecipeCompiler.Compile(definition, dependencies, constraints, RecipeGeometry.RuleSetVersion),
            "publisher",
            "verified",
            Now);
        await repository.PublishAsync(recipe, 3, Cursor(103), CancellationToken.None);
        return recipe;
    }

    private static RuntimeEventCursor Cursor(long sequence) =>
        new("production-epoch", sequence + 100, sequence);
}
