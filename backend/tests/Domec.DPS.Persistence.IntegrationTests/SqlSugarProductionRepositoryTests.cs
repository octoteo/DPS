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
    public async Task Pallet_topology_refreshes_after_configuration_commits_without_assigning_a_plc_slot()
    {
        var topology = _provider.GetRequiredService<IPalletStationTopologyProvider>();
        var production = _provider.GetRequiredService<IProductionRepository>();
        var original = topology.GetAllStationIds();
        Assert.Equal(20, original.Count);
        Assert.Same(original, topology.GetAllStationIds());
        Assert.Equal(1, topology.GetIndex("a101"));
        Assert.Equal("B110", topology.GetStationId(20));

        var expanded = PalletStation.Create("C101", new PalletStationConfiguration(
            PalletRouteDomain.ManualOrAgv, "C区", 21, null, true, PalletDispatchMode.Auto, null), Now);
        await production.RegisterPalletStationAsync(expanded, Cursor(1), CancellationToken.None);
        var registered = topology.GetAllStationIds();
        Assert.Equal(21, registered.Count);
        Assert.Equal("C101", registered[^1]);
        Assert.DoesNotContain("C101", original);
        Assert.False(topology.TryGetIndex("C101", out _));
        Assert.DoesNotContain("C101", topology.GetBoundStationIds());
        Assert.Equal(20, (await production.ReadBoundPalletStationsAsync(CancellationToken.None)).Count);

        var expected = expanded.StateVersion;
        expanded.Configure(expanded.Configuration with { DisplayOrder = 0 }, Now, expected);
        await production.UpdatePalletStationConfigurationAsync(expanded, expected, Cursor(2), CancellationToken.None);
        Assert.Equal("C101", topology.GetAllStationIds()[0]);
        Assert.Equal("C101", registered[^1]);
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
        var station = Assert.Single(stations, item => item.Id == "A101");
        Assert.False(station.IsPalletPresent);
        Assert.Equal(PalletRouteDomain.Upper, station.Configuration.RouteDomain);
        Assert.Equal(1, station.Configuration.PlcIndex);
        station.SetPalletPresence(true, Now, station.StateVersion);
        await production.UpdatePalletStationAsync(station, station.StateVersion - 1, Cursor(9), CancellationToken.None);
        var initialVersion = station.StateVersion;

        station.StartCycle(Guid.NewGuid(), RecipeProductionSnapshot.Capture(recipe), new PalletCycleMaterial(recipe.Definition.FinishedMaterialId, recipe.Publication!.Dependencies.FinishedMaterial.Code, recipe.Publication!.Dependencies.FinishedMaterial.Name), "operator", Now, station.StateVersion);
        await production.StartPalletCycleAsync(station, initialVersion, Cursor(10), CancellationToken.None);
        station.RecordPlacement(1, Now.AddMinutes(1), station.StateVersion);
        await production.UpdatePalletStationAsync(station, initialVersion + 1, Cursor(11), CancellationToken.None);
        station.RequestClear("test clear", "supervisor", Now.AddMinutes(2), station.StateVersion);
        await production.UpdatePalletStationAsync(station, initialVersion + 2, Cursor(12), CancellationToken.None);
        station.ConfirmCleared(true, "Done", "supervisor", Now.AddMinutes(3), station.StateVersion);
        await production.UpdatePalletStationAsync(station, initialVersion + 3, Cursor(13), CancellationToken.None);

        var persisted = (await production.FindPalletStationAsync("A101", CancellationToken.None))!;
        Assert.Equal(PalletStationState.Empty, persisted.State);
        Assert.Equal(PalletCycleStatus.ForceEnded, persisted.CurrentCycle!.Status);
        Assert.Single(persisted.CurrentCycle.Placements);
        Assert.Equal("test clear", persisted.CurrentCycle.ClearReason);
        Assert.Equal("Done", persisted.CurrentCycle.ClearDeviceResult);

        Assert.False(persisted.IsPalletPresent);
        var completed = await production.ReadCompletedPalletCyclesAsync(1, 20, CancellationToken.None);
        Assert.Equal(persisted.CurrentCycle.Id, Assert.Single(completed.Items).Id);
        Assert.Equal(1, Assert.Single(completed.MaterialTotals).Boxes);
        var pending = await outbox.GetPendingAsync("production-epoch", 50, CancellationToken.None);
        Assert.Equal(5, pending.Count(item => item.Notification is PalletStationNotification));
        var changed = Assert.IsType<PalletStationNotification>(
            pending.Last(item => item.Notification is PalletStationNotification).Notification);
        Assert.Equal(PalletStationState.Empty, changed.State);
        Assert.Equal(1, changed.TotalPlacedCount);
    }

    [Fact]
    public async Task DocumentNumberGenerator_and_PalletBinding_Orders_and_DeleteProtection()
    {
        var generator = _provider.GetRequiredService<Domec.DPS.Application.Common.IDocumentNumberGenerator>();
        var pallets = _provider.GetRequiredService<Domec.DPS.Application.Pallets.IPalletRepository>();
        var production = _provider.GetRequiredService<IProductionRepository>();
        var recipes = _provider.GetRequiredService<IRecipeRepository>();

        var day1 = new DateTimeOffset(2026, 12, 7, 10, 0, 0, TimeSpan.FromHours(8));
        var day2 = day1.AddDays(1);
        Assert.Equal("PO202612070001", await generator.NextAsync(Domec.DPS.Application.Common.DocumentNumberRule.ProductionOrder, day1, CancellationToken.None));
        Assert.Equal("PO202612070002", await generator.NextAsync(Domec.DPS.Application.Common.DocumentNumberRule.ProductionOrder, day1, CancellationToken.None));
        Assert.Equal("PO202612080001", await generator.NextAsync(Domec.DPS.Application.Common.DocumentNumberRule.ProductionOrder, day2, CancellationToken.None));

        var pallet = Domec.DPS.Domain.Pallets.Pallet.Create(
            Guid.NewGuid(),
            "PLT-1210",
            "1200×1000标准托盘",
            "A",
            Domec.DPS.Domain.Pallets.PalletStatus.Active,
            1200m,
            1000m,
            150m,
            1500m,
            2000m,
            null,
            Now);
        await pallets.SaveAsync(pallet, null, CancellationToken.None);

        var recipe = await SavePublishedRecipeAsync(recipes);
        var station = (await production.FindPalletStationAsync("A102", CancellationToken.None))!;
        var version = station.StateVersion;
        station.SetPalletPresence(true, Now, version, pallet.Id);
        await production.UpdatePalletStationAsync(station, version, Cursor(20), CancellationToken.None);

        var loaded = (await production.FindPalletStationAsync("A102", CancellationToken.None))!;
        Assert.Equal(pallet.Id, loaded.Configuration.PalletId);
        Assert.Equal("PLT-1210", loaded.BoundPallet?.Code);

        var docNo = await generator.NextAsync(Domec.DPS.Application.Common.DocumentNumberRule.ProductionOrder, day1, CancellationToken.None);
        var palletSnapshot = new PalletCyclePalletSnapshot(
            pallet.Id, pallet.Code, pallet.Name, pallet.LengthMm, pallet.WidthMm, pallet.HeightMm, pallet.MaxLoadKg);
        loaded.StartCycle(
            Guid.NewGuid(),
            RecipeProductionSnapshot.Capture(recipe),
            new PalletCycleMaterial(recipe.Definition.FinishedMaterialId, "FG-01", "Finished"),
            "operator",
            Now,
            loaded.StateVersion,
            docNo,
            "2026-12-07",
            palletSnapshot);
        await production.StartPalletCycleAsync(loaded, loaded.StateVersion - 1, Cursor(21), CancellationToken.None);

        var orderPage = await production.ReadProductionOrdersAsync(
            new ProductionOrderQuery(1, 20, "2026-12-07", null, pallet.Id, null, docNo),
            CancellationToken.None);
        var order = Assert.Single(orderPage.Items);
        Assert.Equal(docNo, order.DocumentNo);
        Assert.Equal("PLT-1210", order.Pallet?.Code);
        Assert.Equal(1, orderPage.Summary.ActiveOrders);

        var refCount = await pallets.CountRuntimeReferencesAsync("PLT-1210", CancellationToken.None);
        Assert.True(refCount >= 2);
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
