using Domec.DPS.Domain.Common;
using Domec.DPS.Domain.Production;
using Domec.DPS.Domain.Recipes;

namespace Domec.DPS.Domain.Tests;

public sealed class RobotTaskTests
{
    private static readonly DateTimeOffset Now = new(2026, 8, 29, 8, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Robot_area_mapping_is_fixed_and_rejects_cross_domain_placement()
    {
        var position = new PalletPositionSnapshot(1, 1, Guid.NewGuid(), 1, 100m, 100m, 0m, BoxRotation.Deg0, "Front");

        // ROB-001：上层机械手只可向上层执行域工位放料。
        var violation = Assert.Throws<DomainRuleException>(() => PlaceTask.Create(
            Guid.NewGuid(), "BOX-1", PalletRoute.Upper, "Robot1", "P01", PalletRouteDomain.Lower, position, Now));
        Assert.Equal("RobotDomainViolation", violation.Code);

        var valid = PlaceTask.Create(Guid.NewGuid(), "BOX-1", PalletRoute.Lower, "Robot2", "P01", PalletRouteDomain.Lower, position, Now);
        Assert.Equal(1, valid.LayerNumber);
    }

    [Fact]
    public void Pick_task_lifecycle_follows_submitted_executing_done()
    {
        var task = PickTask.Create(Guid.NewGuid(), "BOX-2", PalletRoute.Upper, "Robot1", 7, Now);

        task.MarkSubmitted(3, Now.AddMinutes(1));
        Assert.Equal(RobotTaskStatus.Submitted, task.Status);
        Assert.Equal(3, task.TaskSeq);
        Assert.True(task.IsUnfinished);

        task.MarkExecuting(Now.AddMinutes(2));
        Assert.Equal(RobotTaskStatus.Executing, task.Status);

        task.MarkDone(Now.AddMinutes(3));
        Assert.Equal(RobotTaskStatus.Done, task.Status);
        Assert.False(task.IsUnfinished);

        // 终态后不可再迁移（状态机闭合）。
        Assert.Throws<DomainRuleException>(() => task.MarkExecuting(Now.AddMinutes(4)));
    }

    [Fact]
    public void Unknown_only_from_submitted_and_failed_only_from_executing()
    {
        var unknown = PickTask.Create(Guid.NewGuid(), "BOX-3", PalletRoute.Lower, "Robot2", 8, Now);
        unknown.MarkSubmitted(2, Now);
        unknown.MarkUnknown("dispatch outcome unknown", Now.AddMinutes(1));
        Assert.Equal(RobotTaskStatus.Unknown, unknown.Status);
        Assert.False(unknown.IsUnfinished);

        var failed = PlaceTask.Create(
            Guid.NewGuid(), "BOX-3", PalletRoute.Lower, "Robot2", "P01",
            PalletRouteDomain.Lower,
            new PalletPositionSnapshot(1, 1, Guid.NewGuid(), 1, 100m, 100m, 0m, BoxRotation.Deg0, "Front"), Now);
        failed.MarkSubmitted(2, Now);

        // PLZ-008：Submitted（Dispatch 不可证明）不允许直接 Failed。
        Assert.Throws<DomainRuleException>(() => failed.MarkFailed("no evidence", Now));
        failed.MarkExecuting(Now.AddMinutes(1));
        failed.MarkFailed("PLC reported failure", Now.AddMinutes(2));
        Assert.Equal(RobotTaskStatus.Failed, failed.Status);
    }

    [Fact]
    public void BoxFlow_pick_place_stages_form_a_closed_chain()
    {
        var flow = RoutedFlow();

        flow.BeginPicking(Now.AddMinutes(1));
        Assert.Equal(LinePassStage.Picking, flow.LineStage);
        Assert.Throws<DomainRuleException>(() => flow.BeginPlacing(Now.AddMinutes(2)));

        flow.MarkHeldByRobot(Now.AddMinutes(3));
        Assert.Equal(LinePassStage.HeldByRobot, flow.LineStage);

        flow.BeginPlacing(Now.AddMinutes(4));
        flow.MarkPlaced(Now.AddMinutes(5));
        Assert.Equal(LinePassStage.Placed, flow.LineStage);
        Assert.NotNull(flow.EndedAt);
    }

    private static BarcodeLabel RoutedFlow()
    {
        var flow = BarcodeLabel.CreateFromScan("BOX-RT-7",Snapshot, Now);
        flow.BeginWeighing(Now);
        flow.ApplyWeightResult(
            WeightJudgment.Evaluate(Snapshot.NominalPackedUnitWeightKg, WeightPolicyV1.Create("WeightPolicy-V1", 5),
                new WeightEvidence(10.2m, "kg", Domec.DPS.Domain.Devices.DeviceQuality.Good, Domec.DPS.Domain.Devices.DeviceFreshness.Fresh, true, Now)),
            10.2m, "kg", Domec.DPS.Domain.Devices.DeviceQuality.Good, Domec.DPS.Domain.Devices.DeviceFreshness.Fresh, true, Now,
            "WeightPolicy-V1", Now);
        flow.CompleteFromEvidence(WeightVerdict.Continue, 1, Now);
        flow.BeginRouting(Now);
        flow.ApplyRouteDecision(PalletRoute.Upper, "RoutingPolicy-V1", Now);
        flow.CompleteRouting(PalletRoute.Upper, 2, Now);
        return flow;
    }

    private static readonly RecipeProductionSnapshot Snapshot =
        RecipeProductionSnapshot.Capture(PublishedRecipe());

    private static RecipeVersion PublishedRecipe()
    {
        var finishedId = Guid.NewGuid();
        var packagingId = Guid.NewGuid();
        var definition = new RecipeDefinition(
            "DPS-RCP-ROBOT",
            "Robot",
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
        var compilation = RecipeCompiler.Compile(definition, dependencies, constraints, RecipeGeometry.RuleSetVersion);
        var recipe = RecipeVersion.CreateDraft(Guid.NewGuid(), Guid.NewGuid(), 1, definition, "engineer", Now);
        recipe.SaveDraft(definition, RecipeLifecycle.ReviewReady, Now);
        recipe.SaveDraft(definition, RecipeLifecycle.Approved, Now);
        recipe.Publish(compilation, "publisher", "verified", Now);
        return recipe;
    }
}
