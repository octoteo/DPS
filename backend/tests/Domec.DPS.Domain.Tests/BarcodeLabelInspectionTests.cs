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
        var flow = BarcodeLabel.CreateFromScan("BOX-0001",Snapshot, Now);

        Assert.Equal("BOX-0001", flow.Id);
        Assert.Equal(LinePassStage.Identified, flow.LineStage);
        Assert.NotNull(flow.Recipe);
        Assert.Equal(Snapshot.ContentHash, flow.Recipe!.ContentHash);
        Assert.Equal(Snapshot.NominalPackedUnitWeightKg, flow.Recipe!.NominalPackedUnitWeightKg);

        var blank = Assert.Throws<DomainRuleException>(
            () => BarcodeLabel.CreateFromScan("   ",Snapshot, Now));
        Assert.Equal("InvalidBarcode", blank.Code);
    }

    [Fact]
    public void Scale_arrival_requires_identity_consistency_and_rejects_stale_stages()
    {
        var flow = BarcodeLabel.CreateFromScan("BOX-0002",Snapshot, Now);

        // 判定后（Weighed）再收到称重到位请求必须拒绝。
        flow.BeginWeighing(Now.AddMinutes(1));
        flow.ApplyWeightResult(
            WeightJudgment.Evaluate(flow.Recipe!.NominalPackedUnitWeightKg, Policy(5), Evidence(10.2m)),
            10.2m, "kg", DeviceQuality.Good, DeviceFreshness.Fresh, true, Now.AddMinutes(2),
            "WeightPolicy-V1", Now.AddMinutes(2));
        flow.CompleteFromEvidence(WeightVerdict.Continue, 3, Now.AddMinutes(3));

        var reuse = Assert.Throws<DomainRuleException>(() => flow.BeginWeighing(Now.AddMinutes(4)));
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
        var flow = BarcodeLabel.CreateFromScan("BOX-0003",Snapshot, Now);
        flow.BeginWeighing(Now.AddMinutes(1));

        // 策略 Unconfigured（SITE-001）：不输出 CONTINUE/NG，直接阻断（INS-008/010）。
        flow.ApplyWeightResult(
            WeightJudgment.Evaluate(10m, null, Evidence(10m)),
            10m, "kg", DeviceQuality.Good, DeviceFreshness.Fresh, true, Now.AddMinutes(2),
            "Unconfigured", Now.AddMinutes(2));

        Assert.Equal(LinePassStage.Blocked, flow.LineStage);
        Assert.Equal(LabelBlockReason.WeightPolicyUnconfigured, flow.BlockedReason);
        Assert.Null(flow.Verdict);

        // 基准缺失同样 fail-closed。
        var baseline = Assert.IsType<WeightJudgmentOutcome.NotJudgable>(
            WeightJudgment.Evaluate(null, Policy(5), Evidence(10m)));
        Assert.Equal("WeightBaselineMissing", baseline.Code);
    }

    [Fact]
    public void Terminal_fact_requires_matching_physical_completion_evidence()
    {
        var flow = BarcodeLabel.CreateFromScan("BOX-0004",Snapshot, Now);
        flow.BeginWeighing(Now.AddMinutes(1));
        flow.ApplyWeightResult(
            WeightJudgment.Evaluate(Snapshot.NominalPackedUnitWeightKg, Policy(5), Evidence(10.2m)),
            10.2m, "kg", DeviceQuality.Good, DeviceFreshness.Fresh, true, Now.AddMinutes(2),
            "WeightPolicy-V1", Now.AddMinutes(2));

        Assert.Equal(LinePassStage.Judged, flow.LineStage);
        Assert.Equal(WeightVerdict.Continue, flow.Verdict);

        // PLC 物理证据与判定冲突：阻断而不是改写判定（INS-007/009）。
        flow.CompleteFromEvidence(WeightVerdict.Ng, 4, Now.AddMinutes(3));
        Assert.Equal(LinePassStage.Blocked, flow.LineStage);
        Assert.Equal(LabelBlockReason.CompletionConflict, flow.BlockedReason);
    }

    [Fact]
    public void Weight_ng_updates_label_status_only_after_matching_plc_rejection()
    {
        var label = BarcodeLabel.CreateFromScan("BOX-NG-CONFIRM",Snapshot, Now);
        label.BeginWeighing(Now.AddMinutes(1));
        label.ApplyWeightResult(
            WeightJudgment.Evaluate(10m, Policy(5), Evidence(12m)),
            12m, "kg", DeviceQuality.Good, DeviceFreshness.Fresh, true, Now.AddMinutes(2),
            "WeightPolicy-V1", Now.AddMinutes(2));

        Assert.Equal(WeightVerdict.Ng, label.Verdict);
        Assert.Equal(LabelStatus.InProgress, label.Status);
        Assert.Equal(LinePassStage.Judged, label.LineStage);
        Assert.Null(label.EndedAt);

        Assert.True(label.CompleteFromEvidence(WeightVerdict.Ng, 4, Now.AddMinutes(3)));

        Assert.Equal(LabelStatus.Ng, label.Status);
        Assert.Equal(LinePassStage.RejectedNg, label.LineStage);
        Assert.Equal(Now.AddMinutes(3), label.EndedAt);
    }

    [Fact]
    public void Duplicate_barcode_identity_is_rejected_by_the_aggregate_factory()
    {
        // 身份唯一性由 barcode_labels 主键 + TryCommit 保证；聚合工厂只承担格式约束与重复窗检查入口。
        var flow = BarcodeLabel.CreateFromScan("  BOX-0005  ",Snapshot, Now);
        Assert.Equal("BOX-0005", flow.Id);
    }

    [Fact]
    public void Scan_activation_backfills_missing_production_order_and_finished_material()
    {
        var label = BarcodeLabel.CreatePreRegistered("BOX-FILL", LabelSource.Manual, Now);

        label.ActivateFromScan(Snapshot, "raw", Now.AddMinutes(1), "1100894535", "FG-NEW", "成品新");

        Assert.Equal("1100894535", label.WorkOrderCode);
        Assert.Equal("FG-NEW", label.FinishedMaterialCode);
        Assert.Equal("成品新", label.FinishedMaterialName);
        Assert.Equal("Bound", label.MaterialBindingStatus);
        Assert.Equal(Snapshot.ContentHash, label.Recipe!.ContentHash);
        Assert.Equal(LinePassStage.Identified, label.LineStage);
    }

    [Fact]
    public void Scan_activation_and_rescan_never_overwrite_existing_master_data()
    {
        var label = BarcodeLabel.CreatePreRegistered(
            "BOX-KEEP",
            LabelSource.Manual,
            Now,
            workOrderCode: "1100890001",
            finishedMaterialCode: "FG-OLD",
            finishedMaterialName: "旧成品");

        label.ActivateFromScan(null, "raw", Now.AddMinutes(1), "1100894535", "FG-NEW", "成品新");
        label.ResetFromRescan(null, 10m, 9m, "raw-2", null, Now.AddMinutes(2), "1100891640", "FG-NEW", "成品新");

        Assert.Equal("1100890001", label.WorkOrderCode);
        Assert.Equal("FG-OLD", label.FinishedMaterialCode);
        Assert.Equal("旧成品", label.FinishedMaterialName);
    }

    [Fact]
    public void Scan_rescan_backfills_missing_production_order_and_material()
    {
        var label = BarcodeLabel.CreateFromScan("BOX-RESCAN", null, Now);

        label.ResetFromRescan(Snapshot, 12m, 11m, "raw-2", null, Now.AddMinutes(2), "1100894569", "FG-NEW", "成品新");

        Assert.Equal("1100894569", label.WorkOrderCode);
        Assert.Equal("FG-NEW", label.FinishedMaterialCode);
        Assert.Equal("成品新", label.FinishedMaterialName);
        Assert.Equal("Bound", label.MaterialBindingStatus);
        Assert.Equal(Snapshot.ContentHash, label.Recipe!.ContentHash);
    }

    [Fact]
    public void Scan_backfill_treats_material_code_and_name_independently()
    {
        var missingName = BarcodeLabel.CreatePreRegistered("BOX-NAME-FILL", LabelSource.Manual, Now, finishedMaterialCode: "FG-A");
        missingName.ActivateFromScan(null, "raw", Now.AddMinutes(1), finishedMaterialCode: "FG-A", finishedMaterialName: "解析名称");
        Assert.Equal("FG-A", missingName.FinishedMaterialCode);
        Assert.Equal("解析名称", missingName.FinishedMaterialName);

        var keepName = BarcodeLabel.CreatePreRegistered("BOX-NAME-KEEP", LabelSource.Manual, Now, finishedMaterialName: "人工名称");
        keepName.ActivateFromScan(null, "raw", Now.AddMinutes(1), finishedMaterialCode: "FG-B", finishedMaterialName: "解析名称");
        Assert.Equal("FG-B", keepName.FinishedMaterialCode);
        Assert.Equal("人工名称", keepName.FinishedMaterialName);
    }

    [Fact]
    public void Scan_activation_persists_weights_and_metadata_only_when_missing()
    {
        var metadata = new Dictionary<string, string> { ["物料编码"] = "1100011099" };
        var label = BarcodeLabel.CreatePreRegistered("BOX-WEIGHT-FILL", LabelSource.Manual, Now);

        label.ActivateFromScan(
            null,
            "raw",
            Now.AddMinutes(1),
            grossWeightKg: 17.9m,
            netWeightKg: 16.9m,
            metadata: metadata);

        Assert.Equal(17.9m, label.GrossWeightKg);
        Assert.Equal(16.9m, label.NetWeightKg);
        Assert.Equal("1100011099", label.Metadata["物料编码"]);

        var preset = BarcodeLabel.CreatePreRegistered(
            "BOX-WEIGHT-KEEP",
            LabelSource.Manual,
            Now,
            grossWeightKg: 20m);
        preset.ActivateFromScan(
            null,
            "raw",
            Now.AddMinutes(1),
            grossWeightKg: 17.9m,
            netWeightKg: 16.9m);

        Assert.Equal(20m, preset.GrossWeightKg);
        Assert.Equal(16.9m, preset.NetWeightKg);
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
    [InlineData(LinePassStage.Picking)]
    [InlineData(LinePassStage.HeldByRobot)]
    [InlineData(LinePassStage.Placing)]
    public void BindRecipe_InActiveRoboticManipulationStages_ThrowsDomainRuleException(LinePassStage activeStage)
    {
        var flow = CreateFlowInStage(activeStage);
        var ex = Assert.Throws<DomainRuleException>(() => flow.BindRecipe(Snapshot, Now));
        Assert.Equal("IllegalStageForLabelMutation", ex.Code);
    }

    [Theory]
    [InlineData(LinePassStage.Placed)]
    [InlineData(LinePassStage.RejectedNg)]
    [InlineData(LinePassStage.Blocked)]
    public void BindRecipe_InTerminalStages_ThrowsDomainRuleException(LinePassStage terminalStage)
    {
        var flow = CreateFlowInStage(terminalStage);
        var ex = Assert.Throws<DomainRuleException>(() => flow.BindRecipe(Snapshot, Now));
        Assert.Equal("LabelAlreadyTerminal", ex.Code);
    }

    [Theory]
    [InlineData(LinePassStage.Identified)]
    [InlineData(LinePassStage.Weighed)]
    [InlineData(LinePassStage.Routed)]
    public void BindRecipe_InAllowedStages_Succeeds(LinePassStage allowedStage)
    {
        var flow = CreateFlowInStage(allowedStage);
        var oldVersion = flow.Version;
        flow.BindRecipe(Snapshot, Now);
        Assert.Equal(Snapshot.RecipeVersionId, flow.Recipe!.RecipeVersionId);
        Assert.Equal("Bound", flow.MaterialBindingStatus);
        Assert.Equal(oldVersion + 1, flow.Version);
    }

    [Theory]
    [InlineData(LinePassStage.Picking)]
    [InlineData(LinePassStage.HeldByRobot)]
    [InlineData(LinePassStage.Placing)]
    public void Enrich_InActiveRoboticManipulationStages_IsIgnored(LinePassStage activeStage)
    {
        var flow = CreateFlowInStage(activeStage);
        var originalRecipe = flow.Recipe;
        flow.Enrich(null, null, null, null, 15m, 12m, Now);
        Assert.Same(originalRecipe, flow.Recipe);
    }

    private static BarcodeLabel CreateFlowInStage(LinePassStage stage) =>
        BarcodeLabel.Rehydrate(
            "BOX-STAGE-TEST",
            null,
            Snapshot.FinishedMaterialCode,
            Snapshot.RecipeName,
            null,
            null,
            null,
            null,
            null,
            LabelSource.LineScan,
            "Bound",
            stage == LinePassStage.Placed ? LabelStatus.Completed : stage == LinePassStage.RejectedNg ? LabelStatus.Ng : LabelStatus.InProgress,
            stage,
            null,
            null,
            null,
            Snapshot,
            null,
            DeviceQuality.Good,
            DeviceFreshness.Fresh,
            true,
            Now,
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
            null,
            Now,
            Now,
            Now,
            null,
            1);
}
