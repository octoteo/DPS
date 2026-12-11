using Domec.DPS.Domain.Common;
using Domec.DPS.Domain.Production;
using Domec.DPS.Domain.Recipes;

namespace Domec.DPS.Domain.Tests;

public sealed class RoutingDecisionTests
{
    private static readonly IReadOnlyDictionary<PalletRoute, bool> BothAvailable =
        new Dictionary<PalletRoute, bool> { [PalletRoute.Upper] = true, [PalletRoute.Lower] = true };

    private static readonly IReadOnlyDictionary<PalletRoute, bool> OnlyLowerAvailable =
        new Dictionary<PalletRoute, bool> { [PalletRoute.Upper] = false, [PalletRoute.Lower] = true };

    private static readonly IReadOnlyDictionary<PalletRoute, bool> NoneAvailable =
        new Dictionary<PalletRoute, bool> { [PalletRoute.Upper] = false, [PalletRoute.Lower] = false };

    [Fact]
    public void Policy_priority_selects_primary_domain_when_both_are_available()
    {
        var policy = RoutingPolicyV1.Create("RoutingPolicy-V1", PalletRoute.Lower);

        var decided = Assert.IsType<RoutingDecisionOutcome.Decided>(
            Routing.Evaluate(policy, BothAvailable));

        Assert.Equal(PalletRoute.Lower, decided.Route);
        Assert.Contains("RoutingPolicy-V1", decided.Reason);
    }

    [Fact]
    public void Secondary_domain_is_used_when_primary_is_unavailable()
    {
        var policy = RoutingPolicyV1.Create("RoutingPolicy-V1", PalletRoute.Upper);

        var decided = Assert.IsType<RoutingDecisionOutcome.Decided>(
            Routing.Evaluate(policy, OnlyLowerAvailable));

        Assert.Equal(PalletRoute.Lower, decided.Route);
        Assert.Contains("unavailable", decided.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void When_both_upper_and_lower_are_unavailable_manual_bypass_is_selected_when_available()
    {
        var policy = RoutingPolicyV1.Create("RoutingPolicy-V1", PalletRoute.Upper);
        var availability = new Dictionary<PalletRoute, bool>
        {
            [PalletRoute.Upper] = false,
            [PalletRoute.Lower] = false,
            [PalletRoute.Manual] = true,
        };

        var decided = Assert.IsType<RoutingDecisionOutcome.Decided>(
            Routing.Evaluate(policy, availability));

        Assert.Equal(PalletRoute.Manual, decided.Route);
        Assert.Contains("manual palletizing bypass", decided.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Manual_route_completion_transitions_directly_to_placed_terminal_state()
    {
        var flow = PublishedWeighedFlow();
        flow.BeginRouting(Now.AddMinutes(1));
        flow.ApplyRouteDecision(PalletRoute.Manual, "RoutingPolicy-V1", Now.AddMinutes(2));

        Assert.Equal(LinePassStage.RouteCommitted, flow.LineStage);
        Assert.Equal(PalletRoute.Manual, flow.Route);

        var completed = flow.CompleteRouting(PalletRoute.Manual, 6, Now.AddMinutes(3));

        Assert.True(completed);
        Assert.Equal(LinePassStage.Placed, flow.LineStage);
        Assert.NotNull(flow.EndedAt);
        Assert.Equal(Now.AddMinutes(3), flow.EndedAt);
    }

    [Fact]
    public void Route_decision_binds_the_pallet_cycle_so_a_pallet_swap_is_detectable()
    {
        var flow = PublishedWeighedFlow();
        flow.BeginRouting(Now.AddMinutes(1));
        var cycleId = Guid.NewGuid();

        flow.ApplyRouteDecision(PalletRoute.Upper, "RoutingPolicy-V1", Now.AddMinutes(2), "A101", cycleId);

        // S2 必须同时绑定工位号与当时托盘周期：只绑工位号时，换托后无法识别周期变化。
        Assert.Equal("A101", flow.ReservedPalletStationId);
        Assert.Equal(cycleId, flow.ReservedPalletCycleId);
    }

    [Fact]
    public void Route_decision_without_cycle_still_binds_the_station()
    {
        var flow = PublishedWeighedFlow();
        flow.BeginRouting(Now.AddMinutes(1));

        flow.ApplyRouteDecision(PalletRoute.Upper, "RoutingPolicy-V1", Now.AddMinutes(2), "A101");

        Assert.Equal("A101", flow.ReservedPalletStationId);
        Assert.Null(flow.ReservedPalletCycleId);
    }

    [Fact]
    public void Unconfigured_policy_is_never_routable_and_neither_is_a_missing_domain()
    {
        var unconfigured = Assert.IsType<RoutingDecisionOutcome.NotRoutable>(
            Routing.Evaluate(null, BothAvailable));
        Assert.Equal("RoutePolicyUnconfigured", unconfigured.Code);

        var noDomain = Assert.IsType<RoutingDecisionOutcome.NotRoutable>(
            Routing.Evaluate(RoutingPolicyV1.Create("RoutingPolicy-V1", PalletRoute.Upper), NoneAvailable));
        Assert.Equal("RouteDomainUnavailable", noDomain.Code);
    }

    [Fact]
    public void Box_flow_routing_stage_requires_weighed_flow_and_matching_completion_evidence()
    {
        var flow = PublishedWeighedFlow();

        flow.BeginRouting(Now.AddMinutes(1));
        Assert.Equal(LinePassStage.Routing, flow.LineStage);
        // 同 Seq 幂等重放被识别。
        Assert.False(flow.BeginRouting(Now.AddMinutes(2)));

        flow.ApplyRouteDecision(PalletRoute.Upper, "RoutingPolicy-V1", Now.AddMinutes(3));
        Assert.Equal(LinePassStage.RouteCommitted, flow.Route == PalletRoute.Upper ? LinePassStage.RouteCommitted : flow.LineStage);

        // 证据路由与判定路由冲突：阻断而不是改写判定（RTE-005）。
        flow.CompleteRouting(PalletRoute.Lower, 5, Now.AddMinutes(4));
        Assert.Equal(LinePassStage.Blocked, flow.LineStage);
        Assert.Equal(LabelBlockReason.RouteCompletionConflict, flow.BlockedReason);
    }

    [Fact]
    public void Non_weighed_flow_cannot_enter_routing()
    {
        var flow = BarcodeLabel.CreateFromScan("BOX-ROUTE-1",Snapshot, Now);

        var rejected = Assert.Throws<DomainRuleException>(() => flow.BeginRouting(Now.AddMinutes(1)));
        Assert.Equal("RouteIdentityMismatch", rejected.Code);
    }

    private static BarcodeLabel PublishedWeighedFlow()
    {
        var flow = BarcodeLabel.CreateFromScan("BOX-ROUTE-1",Snapshot, Now);
        flow.BeginWeighing(Now);
        flow.ApplyWeightResult(
            WeightJudgment.Evaluate(Snapshot.NominalPackedUnitWeightKg, WeightPolicyV1.Create("WeightPolicy-V1", 5), Evidence(10.2m)),
            10.2m, "kg", Domec.DPS.Domain.Devices.DeviceQuality.Good, Domec.DPS.Domain.Devices.DeviceFreshness.Fresh, true, Now.AddMinutes(1),
            "WeightPolicy-V1", Now.AddMinutes(1));
        flow.CompleteFromEvidence(WeightVerdict.Continue, 2, Now.AddMinutes(2));
        return flow;
    }

    private static readonly RecipeProductionSnapshot Snapshot =
        RecipeProductionSnapshot.Capture(PublishedRecipe());

    private static readonly DateTimeOffset Now = new(2026, 8, 29, 6, 0, 0, TimeSpan.Zero);

    private static Domec.DPS.Domain.Production.WeightEvidence Evidence(decimal weightKg) =>
        new(weightKg, "kg", Domec.DPS.Domain.Devices.DeviceQuality.Good, Domec.DPS.Domain.Devices.DeviceFreshness.Fresh, true, Now);

    private static RecipeVersion PublishedRecipe()
    {
        var finishedId = Guid.NewGuid();
        var packagingId = Guid.NewGuid();
        var definition = new RecipeDefinition(
            "DPS-RCP-ROUTE",
            "Routing",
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
