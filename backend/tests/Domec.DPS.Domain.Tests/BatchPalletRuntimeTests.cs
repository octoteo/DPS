using Domec.DPS.Domain.Common;
using Domec.DPS.Domain.Production;
using Domec.DPS.Domain.Recipes;

namespace Domec.DPS.Domain.Tests;

public sealed class BatchPalletRuntimeTests
{
    private static readonly DateTimeOffset Now = new(2026, 8, 28, 2, 30, 0, TimeSpan.Zero);

    [Fact]
    public void Batch_binds_exact_published_recipe_snapshot_and_preserves_running_version()
    {
        var recipe = PublishedEligibleRecipe();
        var batch = Batch.Create(
            Guid.NewGuid(), "BATCH-001", recipe, 100, "Manual", "planner", Now);

        batch.Start("operator", Now.AddMinutes(1), batch.Version);
        batch.RecordCompletedUnit(Now.AddMinutes(2), batch.Version);
        var boundHash = batch.Recipe.ContentHash;

        Assert.Equal(BatchStatus.Active, batch.Status);
        Assert.Equal(recipe.Id, batch.Recipe.RecipeVersionId);
        Assert.Equal(recipe.Definition.FinishedMaterialId, batch.Recipe.FinishedMaterialId);
        Assert.Equal(1, batch.ActualQuantity);
        Assert.Equal(boundHash, batch.Recipe.ContentHash);

        var stale = Assert.Throws<DomainRuleException>(() =>
            batch.Complete("shift end", "operator", Now.AddMinutes(3), batch.Version - 1));
        Assert.Equal("BatchVersionConflict", stale.Code);
    }

    [Fact]
    public void Pallet_cycle_requires_active_matching_batch_and_exact_eligible_recipe()
    {
        var recipe = PublishedEligibleRecipe();
        var otherRecipe = PublishedEligibleRecipe(finishedMaterialId: Guid.NewGuid());
        var batch = Batch.Create(Guid.NewGuid(), "BATCH-001", recipe, 100, "Manual", "planner", Now);
        batch.Start("operator", Now.AddMinutes(1), batch.Version);
        var station = PalletStation.Create("P01", Now);

        var mismatch = Assert.Throws<DomainRuleException>(() => station.StartCycle(
            Guid.NewGuid(), otherRecipe, batch, "operator", Now.AddMinutes(2), station.StateVersion));
        Assert.Equal("BatchRecipeMismatch", mismatch.Code);

        station.StartCycle(Guid.NewGuid(), recipe, batch, "operator", Now.AddMinutes(2), station.StateVersion);

        Assert.Equal(PalletStationState.Active, station.State);
        Assert.Equal(batch.Id, station.CurrentCycle!.BatchId);
        Assert.Equal(recipe.Id, station.CurrentCycle.Recipe.RecipeVersionId);
        Assert.Equal(recipe.ContentHash, station.CurrentCycle.Recipe.ContentHash);
    }

    [Fact]
    public void Placement_is_unique_and_full_station_rejects_more_work()
    {
        var recipe = PublishedEligibleRecipe(totalBoxes: 2);
        var station = PalletStation.Create("P02", Now);
        station.StartCycle(Guid.NewGuid(), recipe, null, "operator", Now.AddMinutes(1), station.StateVersion);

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
        var station = PalletStation.Create("P03", Now);
        station.StartCycle(Guid.NewGuid(), recipe, null, "operator", Now.AddMinutes(1), station.StateVersion);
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
