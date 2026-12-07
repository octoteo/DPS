using Domec.DPS.Domain.Common;
using Domec.DPS.Domain.Production;
using Domec.DPS.Domain.Recipes;

namespace Domec.DPS.Domain.Tests;

public sealed class PalletStationRuntimeTests
{
    private static readonly DateTimeOffset Now = new(2026, 8, 28, 2, 30, 0, TimeSpan.Zero);

    [Fact]
    public void Reservations_prevent_overselling_and_replan_only_inside_the_same_execution_domain()
    {
        var recipe = RecipeProductionSnapshot.Capture(PublishedEligibleRecipe());
        var allocator = new PalletStationAllocator();
        var first = ReadyStation("A101", PalletRouteDomain.Upper, 1);
        var second = ReadyStation("A102", PalletRouteDomain.Upper, 2);
        var lower = ReadyStation("B101", PalletRouteDomain.Lower, 11);
        var incoming = BarcodeLabel.CreateFromScan("BOX-3", recipe, Now);
        var one = RoutedReservation("BOX-1", recipe, first.Id);
        var two = RoutedReservation("BOX-2", recipe, first.Id);

        Assert.Null(allocator.EvaluateAndReserve(PalletRoute.Upper, incoming, [first, lower], [one, two], _ => true));
        Assert.Equal(second.Id, allocator.EvaluateAndReserve(PalletRoute.Upper, incoming, [first, second, lower],
            [one, two], _ => true)?.Id);
        Assert.Equal(first.Id, allocator.SelectTarget(PalletRoute.Upper, one, [first, second, lower],
            [one, two], _ => true)?.Id);
        Assert.Equal(second.Id, allocator.SelectTarget(PalletRoute.Upper, one, [first, second, lower],
            [one, two], station => station.Id != first.Id)?.Id);
        Assert.Null(allocator.SelectTarget(PalletRoute.Upper, one, [first, lower],
            [one, two], station => station.Id != first.Id));
    }

    [Fact]
    public void A_shared_packaging_recipe_does_not_allow_mixing_finished_materials()
    {
        var recipe = RecipeProductionSnapshot.Capture(PublishedEligibleRecipe());
        var station = ReadyStation("A101", PalletRouteDomain.Upper, 1);
        station.StartCycle(Guid.NewGuid(), recipe, new PalletCycleMaterial(null, "FG-OTHER", "其他成品"),
            "operator", Now, station.StateVersion);
        var incoming = BarcodeLabel.CreateFromScan("BOX-NEW", recipe, Now, finishedMaterialCode: "FG-NEW");
        Assert.Null(new PalletStationAllocator().EvaluateAndReserve(PalletRoute.Upper, incoming, [station], [], _ => true));
    }

    private static PalletStation ReadyStation(string id, PalletRouteDomain domain, int index)
    {
        var station = PalletStation.Create(id, new(domain, id[..1], index, index, true, PalletDispatchMode.Auto, null, Guid.NewGuid()), Now);
        station.SetPalletPresence(true, Now, station.StateVersion);
        return station;
    }

    private static BarcodeLabel RoutedReservation(string barcode, RecipeProductionSnapshot recipe, string stationId)
    {
        var label = BarcodeLabel.CreateFromScan(barcode, recipe, Now);
        label.BeginWeighing(Now);
        label.ApplyWeightResult(new WeightJudgmentOutcome.Judged(WeightVerdict.Continue, 0, 0, "通过"),
            10m, "kg", Devices.DeviceQuality.Good, Devices.DeviceFreshness.Fresh, true, Now, "weight/1", Now);
        label.CompleteFromEvidence(WeightVerdict.Continue, 1, Now);
        label.BeginRouting(Now);
        label.ApplyRouteDecision(PalletRoute.Upper, "routing/1", Now, stationId);
        return label;
    }

    [Fact]
    public void Empty_station_requires_confirmed_pallet_and_preserves_the_frozen_recipe()
    {
        var recipe = PublishedEligibleRecipe();
        var station = PalletStation.Create("C101", new(PalletRouteDomain.ManualOrAgv, "C区", 21, null, true, PalletDispatchMode.Auto, null), Now);
        var snapshot = RecipeProductionSnapshot.Capture(recipe);
        var material = new PalletCycleMaterial(recipe.Definition.FinishedMaterialId, "FG-01", "成品");
        Assert.False(station.IsPalletPresent);
        var blocked = Assert.Throws<DomainRuleException>(() =>
            station.StartCycle(Guid.NewGuid(), snapshot, material, "operator", Now, station.StateVersion));
        Assert.Equal("PalletStationNotReady", blocked.Code);
        station.SetPalletPresence(true, Now, station.StateVersion);
        station.StartCycle(Guid.NewGuid(), snapshot, material, "operator", Now, station.StateVersion);
        Assert.Equal(PalletStationState.Active, station.State);
        Assert.Equal(material, station.CurrentCycle!.Material);
        Assert.Equal(recipe.ContentHash, station.CurrentCycle.Recipe.ContentHash);
    }

    [Fact]
    public void Placement_is_unique_and_full_station_rejects_more_work()
    {
        var recipe = PublishedEligibleRecipe(totalBoxes: 2);
        var station = PalletStation.Create("P02", new(PalletRouteDomain.ManualOrAgv, "人工区", 0, null, true, PalletDispatchMode.Auto, null), Now);
        station.SetPalletPresence(true, Now, station.StateVersion);
        station.StartCycle(Guid.NewGuid(), RecipeProductionSnapshot.Capture(recipe), new PalletCycleMaterial(recipe.Definition.FinishedMaterialId, recipe.Publication!.Dependencies.FinishedMaterial.Code, recipe.Publication!.Dependencies.FinishedMaterial.Name), "operator", Now.AddMinutes(1), station.StateVersion);

        station.RecordPlacement(1, Now.AddMinutes(2), station.StateVersion);
        var duplicate = Assert.Throws<DomainRuleException>(() =>
            station.RecordPlacement(1, Now.AddMinutes(3), station.StateVersion));
        Assert.Equal("PalletPositionAlreadyOccupied", duplicate.Code);

        station.RecordPlacement(2, Now.AddMinutes(4), station.StateVersion);

        Assert.Equal(PalletStationState.Full, station.State);
        Assert.Equal(PalletCycleStatus.Completed, station.CurrentCycle!.Status);
        Assert.Equal(2, station.CurrentCycle.TotalPlacedCount);
        Assert.Throws<DomainRuleException>(() =>
            station.RecordPlacement(2, Now.AddMinutes(5), station.StateVersion));
    }

    [Fact]
    public void Forced_clear_keeps_reason_actor_actual_count_and_physical_confirmation()
    {
        var recipe = PublishedEligibleRecipe(totalBoxes: 2);
        var station = PalletStation.Create("P03", new(PalletRouteDomain.ManualOrAgv, "人工区", 0, null, true, PalletDispatchMode.Auto, null), Now);
        station.SetPalletPresence(true, Now, station.StateVersion);
        station.StartCycle(Guid.NewGuid(), RecipeProductionSnapshot.Capture(recipe), new PalletCycleMaterial(recipe.Definition.FinishedMaterialId, recipe.Publication!.Dependencies.FinishedMaterial.Code, recipe.Publication!.Dependencies.FinishedMaterial.Name), "operator", Now.AddMinutes(1), station.StateVersion);
        station.RecordPlacement(1, Now.AddMinutes(2), station.StateVersion);
        station.RequestClear("damaged pallet", "supervisor", Now.AddMinutes(3), station.StateVersion);

        var missingEvidence = Assert.Throws<DomainRuleException>(() => station.ConfirmCleared(
            physicalPalletAbsentConfirmed: false,
            plcResult: "Done",
            actorUserId: "supervisor",
            now: Now.AddMinutes(4),
            expectedStateVersion: station.StateVersion));
        Assert.Equal("PhysicalPalletConfirmationRequired", missingEvidence.Code);

        station.ConfirmCleared(true, "Done", "supervisor", Now.AddMinutes(5), station.StateVersion);

        Assert.Equal(PalletStationState.Empty, station.State);
        Assert.False(station.IsPalletPresent);
        Assert.Equal(PalletCycleStatus.ForceEnded, station.CurrentCycle!.Status);
        Assert.Equal("damaged pallet", station.CurrentCycle.ClearReason);
        Assert.Equal("supervisor", station.CurrentCycle.ClearedBy);
        Assert.Equal("Done", station.CurrentCycle.ClearDeviceResult);
        Assert.Equal(1, station.CurrentCycle.TotalPlacedCount);
    }

    private static RecipeVersion PublishedEligibleRecipe(Guid? finishedMaterialId = null, int totalBoxes = 2)
    {
        var finishedId = finishedMaterialId ?? Guid.Parse("11111111-1111-1111-1111-111111111111");
        var packagingId = Guid.NewGuid();
        var placements = Enumerable.Range(1, totalBoxes)
            .Select(sequence => new BoxPlacement(
                Guid.NewGuid(), sequence, 700m + (sequence - (totalBoxes + 1m) / 2) * 450m, 600m, BoxRotation.Deg0, "Front"))
            .ToArray();
        var definition = new RecipeDefinition(
            $"RCP-{Guid.NewGuid():N}",
            "Production recipe",
            finishedId,
            packagingId,
            10m,
            [new LayerPattern("A", placements)],
            new LayerRule(LayerRuleKind.SinglePatternRepeat, "A", null, 1));
        var dependencies = new RecipeDependencySnapshot(
            new MaterialRevisionSnapshot(finishedId, 3, "FG-01", "Finished", "FinishedGoods", "Active"),
            new PackagingMaterialRevisionSnapshot(
                packagingId, 4, "PKG-01", "Carton", "Packaging", "Active", 400, 300, 250, true),
            new CapabilityRevisionSnapshot(Guid.NewGuid(), 2, 3, "AxisLocked", 1, 1000, 1, 1000, 1, 1000));
        var constraints = new RecipeSiteConstraints(
            "gripper-rules/1", ["Front"], 0.5m, 500m,
            new PalletSpecificationSnapshot("pallet/1", 1400, 1200, 3000, 2000), 0m);
        var compilation = RecipeCompiler.Compile(definition, dependencies, constraints, RecipeGeometry.RuleSetVersion);
        Assert.True(
            compilation.Eligibility.Status == ProductionEligibilityStatus.Eligible,
            string.Join("; ", compilation.Issues.Select(issue => $"{issue.Code}:{issue.Path}")));
        var recipe = RecipeVersion.CreateDraft(Guid.NewGuid(), Guid.NewGuid(), 1, definition, "engineer", Now);
        recipe.SaveDraft(definition, RecipeLifecycle.ReviewReady, Now);
        recipe.SaveDraft(definition, RecipeLifecycle.Approved, Now);
        recipe.Publish(compilation, "publisher", "verified", Now);
        return recipe;
    }
}
