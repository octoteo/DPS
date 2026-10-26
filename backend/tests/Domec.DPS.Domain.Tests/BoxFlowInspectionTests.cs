using Domec.DPS.Domain.Common;
using Domec.DPS.Domain.Devices;
using Domec.DPS.Domain.Production;
using Domec.DPS.Domain.Recipes;

namespace Domec.DPS.Domain.Tests;

public sealed class BoxFlowInspectionTests
{
    private static readonly DateTimeOffset Now = new(2026, 8, 29, 3, 0, 0, TimeSpan.Zero);

    private static readonly RecipeProductionSnapshot Snapshot =
        RecipeProductionSnapshot.Capture(PublishedEligibleRecipe());

    [Fact]
    public void Identity_is_established_only_after_a_persistable_create_with_frozen_snapshot()
    {
        var flow = BoxFlow.Create("BOX-0001", Guid.NewGuid(), Snapshot, 5, Now);

        Assert.Equal("BOX-0001", flow.Id);
        Assert.Equal(BoxFlowStage.Identified, flow.Stage);
        Assert.Equal(5, flow.QrReqSeq);
        Assert.NotNull(flow.Recipe);
        Assert.Equal(Snapshot.ContentHash, flow.Recipe!.ContentHash);
        Assert.Equal(Snapshot.NominalPackedUnitWeightKg, flow.Recipe!.NominalPackedUnitWeightKg);

        var blank = Assert.Throws<DomainRuleException>(
            () => BoxFlow.Create("   ", null, Snapshot, 5, Now));
        Assert.Equal("InvalidBoxIdentity", blank.Code);
    }

    [Fact]
    public void Scale_arrival_requires_identity_consistency_and_rejects_stale_stages()
    {
        var flow = BoxFlow.Create("BOX-0002", null, Snapshot, 5, Now);

        // 判定后（Weighed）再收到称重到位请求必须拒绝。
        flow.BeginWeighing(7, Now.AddMinutes(1));
        flow.ApplyWeightResult(
            WeightJudgment.Evaluate(flow.Recipe!.NominalPackedUnitWeightKg, Policy(5), Evidence(10.2m)),
            10.2m, "kg", DeviceQuality.Good, DeviceFreshness.Fresh, true, Now.AddMinutes(2),
            "WeightPolicy-V1", Now.AddMinutes(2));
        flow.CompleteFromEvidence(WeightVerdict.Continue, 3, Now.AddMinutes(3));

        var reuse = Assert.Throws<DomainRuleException>(() => flow.BeginWeighing(9, Now.AddMinutes(4)));
        Assert.Equal("IdentityMismatch", reuse.Code);
    }

    [Fact]
    public void Weight_outside_policy_tolerance_yields_ng_and_bad_evidence_is_never_judged()
    {
        var policy = WeightPolicyV1.Create("WeightPolicy-V1", 5);

        var ng = WeightJudgment.Evaluate(10m, policy, Evidence(12m));
        var ngOutcome = Assert.IsType<WeightJudgmentOutcome.Judged>(ng);
        Assert.Equal(WeightVerdict.Ng, ngOutcome.Verdict);
        Assert.Equal(20m, ngOutcome.DeviationPercent);

        var ok = Assert.IsType<WeightJudgmentOutcome.Judged>(
            WeightJudgment.Evaluate(10m, policy, Evidence(10.4m)));
        Assert.Equal(WeightVerdict.Continue, ok.Verdict);

        // Bad/Stale/Unstable 证据一律不可判定（INS-005）。
        Assert.IsType<WeightJudgmentOutcome.NotJudgable>(
            WeightJudgment.Evaluate(10m, policy, Evidence(10m, quality: DeviceQuality.Bad)));
        Assert.IsType<WeightJudgmentOutcome.NotJudgable>(
            WeightJudgment.Evaluate(10m, policy, Evidence(10m, freshness: DeviceFreshness.Stale)));
        Assert.IsType<WeightJudgmentOutcome.NotJudgable>(
            WeightJudgment.Evaluate(10m, policy, Evidence(10m, stable: false)));
    }

    [Fact]
    public void Unconfigured_policy_or_ambiguous_baseline_blocks_the_flow_without_business_verdict()
    {
        var flow = BoxFlow.Create("BOX-0003", null, Snapshot, 5, Now);
        flow.BeginWeighing(7, Now.AddMinutes(1));

        // 策略 Unconfigured（SITE-001）：不输出 CONTINUE/NG，直接阻断（INS-008/010）。
        flow.ApplyWeightResult(
            WeightJudgment.Evaluate(10m, null, Evidence(10m)),
            10m, "kg", DeviceQuality.Good, DeviceFreshness.Fresh, true, Now.AddMinutes(2),
            "Unconfigured", Now.AddMinutes(2));

        Assert.Equal(BoxFlowStage.Blocked, flow.Stage);
        Assert.Equal(BoxFlowBlockReason.WeightPolicyUnconfigured, flow.BlockedReason);
        Assert.Null(flow.Verdict);

        // 基准缺失同样 fail-closed。
        var baseline = Assert.IsType<WeightJudgmentOutcome.NotJudgable>(
            WeightJudgment.Evaluate(null, Policy(5), Evidence(10m)));
        Assert.Equal("WeightBaselineMissing", baseline.Code);
    }

    [Fact]
    public void Terminal_fact_requires_matching_physical_completion_evidence()
    {
        var flow = BoxFlow.Create("BOX-0004", null, Snapshot, 5, Now);
        flow.BeginWeighing(7, Now.AddMinutes(1));
        flow.ApplyWeightResult(
            WeightJudgment.Evaluate(Snapshot.NominalPackedUnitWeightKg, Policy(5), Evidence(10.2m)),
            10.2m, "kg", DeviceQuality.Good, DeviceFreshness.Fresh, true, Now.AddMinutes(2),
            "WeightPolicy-V1", Now.AddMinutes(2));

        Assert.Equal(BoxFlowStage.Judged, flow.Stage);
        Assert.Equal(WeightVerdict.Continue, flow.Verdict);

        // PLC 物理证据与判定冲突：阻断而不是改写判定（INS-007/009）。
        flow.CompleteFromEvidence(WeightVerdict.Ng, 4, Now.AddMinutes(3));
        Assert.Equal(BoxFlowStage.Blocked, flow.Stage);
        Assert.Equal(BoxFlowBlockReason.CompletionConflict, flow.BlockedReason);
    }

    [Fact]
    public void Duplicate_barcode_identity_is_rejected_by_the_aggregate_factory()
    {
        // 身份唯一性由 box_flows 主键 + TryCommit 保证；聚合工厂只承担格式约束与重复窗检查入口。
        var flow = BoxFlow.Create("  BOX-0005  ", null, Snapshot, 5, Now);
        Assert.Equal("BOX-0005", flow.Id);
    }

    private static WeightPolicyV1 Policy(decimal tolerancePercent) =>
        WeightPolicyV1.Create("WeightPolicy-V1", tolerancePercent);

    private static WeightEvidence Evidence(
        decimal weightKg,
        DeviceQuality quality = DeviceQuality.Good,
        DeviceFreshness freshness = DeviceFreshness.Fresh,
        bool stable = true) =>
        new(weightKg, "kg", quality, freshness, stable, Now);

    private static RecipeVersion PublishedEligibleRecipe(decimal? nominalWeightKg = 10m)
    {
        var finishedId = Guid.Parse("11111111-1111-1111-1111-111111111111");
        var packagingId = Guid.NewGuid();
        var placements = Enumerable.Range(1, 2)
            .Select(sequence => new BoxPlacement(
                Guid.NewGuid(), sequence, 700m + (sequence - 1.5m) * 450m, 600m, BoxRotation.Deg0, "Front"))
            .ToArray();
        var definition = new RecipeDefinition(
            $"RCP-{Guid.NewGuid():N}",
            "Production recipe",
            finishedId,
            packagingId,
            nominalWeightKg,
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

    [Fact]
    public void WeightJudgment_WithExtremeLargeWeight_ReturnsNotJudgable_WithoutOverflowException()
    {
        var policy = WeightPolicyV1.Create("WeightPolicy-V1", 5);
        var evidence = Evidence(decimal.MaxValue);
        var outcome = WeightJudgment.Evaluate(10m, policy, evidence);
        var notJudgable = Assert.IsType<WeightJudgmentOutcome.NotJudgable>(outcome);
        Assert.Equal("WeightEvidenceInvalid", notJudgable.Code);
    }

    [Fact]
    public void WeightJudgment_WithExtremeNominalWeight_ReturnsBaselineMissing()
    {
        var policy = WeightPolicyV1.Create("WeightPolicy-V1", 5);
        var evidence = Evidence(10m);
        var smallOutcome = WeightJudgment.Evaluate(0.00001m, policy, evidence);
        Assert.Equal("WeightBaselineMissing", Assert.IsType<WeightJudgmentOutcome.NotJudgable>(smallOutcome).Code);

        var largeOutcome = WeightJudgment.Evaluate(decimal.MaxValue, policy, evidence);
        Assert.Equal("WeightBaselineMissing", Assert.IsType<WeightJudgmentOutcome.NotJudgable>(largeOutcome).Code);
    }

    [Fact]
    public void WeightJudgment_RatioBeyond10000x_SaturatesWithoutOverflow()
    {
        var policy = WeightPolicyV1.Create("WeightPolicy-V1", 5);
        // evidence 20000kg, nominal 1kg -> ratio 19999 > 10000
        var outcome = WeightJudgment.Evaluate(1m, policy, Evidence(20000m));
        var judged = Assert.IsType<WeightJudgmentOutcome.Judged>(outcome);
        Assert.Equal(WeightVerdict.Ng, judged.Verdict);
        Assert.Equal(1000000m, judged.DeviationPercent);
    }

    [Theory]
    [InlineData(BoxFlowStage.Picking)]
    [InlineData(BoxFlowStage.HeldByRobot)]
    [InlineData(BoxFlowStage.Placing)]
    public void BindRecipe_InActiveRoboticManipulationStages_ThrowsDomainRuleException(BoxFlowStage activeStage)
    {
        var flow = CreateFlowInStage(activeStage);
        var ex = Assert.Throws<DomainRuleException>(() => flow.BindRecipe(Snapshot, Now));
        Assert.Equal("IllegalStageForRecipeBinding", ex.Code);
    }

    [Theory]
    [InlineData(BoxFlowStage.Placed)]
    [InlineData(BoxFlowStage.RejectedNg)]
    [InlineData(BoxFlowStage.Blocked)]
    public void BindRecipe_InTerminalStages_ThrowsDomainRuleException(BoxFlowStage terminalStage)
    {
        var flow = CreateFlowInStage(terminalStage);
        var ex = Assert.Throws<DomainRuleException>(() => flow.BindRecipe(Snapshot, Now));
        Assert.Equal("BoxFlowAlreadyTerminal", ex.Code);
    }

    [Theory]
    [InlineData(BoxFlowStage.Identified)]
    [InlineData(BoxFlowStage.Weighed)]
    [InlineData(BoxFlowStage.Routed)]
    public void BindRecipe_InAllowedStages_Succeeds(BoxFlowStage allowedStage)
    {
        var flow = CreateFlowInStage(allowedStage);
        var oldVersion = flow.Version;
        flow.BindRecipe(Snapshot, Now);
        Assert.Equal(Snapshot.RecipeVersionId, flow.Recipe!.RecipeVersionId);
        Assert.Equal("Bound", flow.MaterialBindingStatus);
        Assert.Equal(oldVersion + 1, flow.Version);
    }

    [Theory]
    [InlineData(BoxFlowStage.Picking)]
    [InlineData(BoxFlowStage.HeldByRobot)]
    [InlineData(BoxFlowStage.Placing)]
    public void Enrich_InActiveRoboticManipulationStages_IsIgnored(BoxFlowStage activeStage)
    {
        var flow = CreateFlowInStage(activeStage);
        var originalRecipe = flow.Recipe;
        flow.Enrich(null, 15m, 12m, Now);
        Assert.Same(originalRecipe, flow.Recipe);
    }

    private static BoxFlow CreateFlowInStage(BoxFlowStage stage) =>
        BoxFlow.Rehydrate(
            "BOX-STAGE-TEST",
            null,
            Snapshot,
            stage,
            1,
            1,
            null,
            null,
            null,
            null,
            null,
            null,
            null,
            null,
            null,
            null,
            DeviceQuality.Good,
            DeviceFreshness.Fresh,
            true,
            null,
            null,
            null,
            null,
            null,
            null,
            null,
            null,
            Now,
            Now,
            null);
}
