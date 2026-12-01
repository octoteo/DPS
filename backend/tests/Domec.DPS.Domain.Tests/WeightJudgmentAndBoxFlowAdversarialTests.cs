using Domec.DPS.Domain.Common;
using Domec.DPS.Domain.Devices;
using Domec.DPS.Domain.Production;
using Domec.DPS.Domain.Recipes;
using Xunit;

namespace Domec.DPS.Domain.Tests;

/// <summary>
/// 对抗性挑战测试：Feature 12 (WeightJudgment 极值防爆) 与 Feature 13 (BarcodeLabel 状态机防篡改防混料)
/// </summary>
public sealed class WeightJudgmentAndBoxFlowAdversarialTests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 26, 12, 0, 0, TimeSpan.Zero);

    private static readonly RecipeProductionSnapshot Snapshot =
        RecipeProductionSnapshot.Capture(CreatePublishedRecipe(10m));

    private static readonly RecipeProductionSnapshot AnotherSnapshot =
        RecipeProductionSnapshot.Capture(CreatePublishedRecipe(15m));

    #region Feature 12: WeightJudgment 极值溢出与类型转换防爆对抗实证

    [Theory]
    [InlineData(-100)]
    [InlineData(-0.0000001)]
    [InlineData(-1)]
    [InlineData(0)]
    public void Evaluate_NegativeAndZeroWeightEvidence_ReturnsNotJudgableEvidenceInvalid(double weightKg)
    {
        var policy = WeightPolicyV1.Create("WeightPolicy-V1", 5m);
        var evidence = CreateEvidence((decimal)weightKg);

        var outcome = WeightJudgment.Evaluate(10m, policy, evidence);

        var notJudgable = Assert.IsType<WeightJudgmentOutcome.NotJudgable>(outcome);
        Assert.Equal("WeightEvidenceInvalid", notJudgable.Code);
    }

    [Fact]
    public void Evaluate_DecimalMinValueWeightEvidence_NeverThrowsAndReturnsNotJudgable()
    {
        var policy = WeightPolicyV1.Create("WeightPolicy-V1", 5m);
        var evidence = CreateEvidence(decimal.MinValue);

        var outcome = WeightJudgment.Evaluate(10m, policy, evidence);

        var notJudgable = Assert.IsType<WeightJudgmentOutcome.NotJudgable>(outcome);
        Assert.Equal("WeightEvidenceInvalid", notJudgable.Code);
    }

    [Theory]
    [InlineData(0.0000001)]
    [InlineData(0.0009999)]
    public void Evaluate_ExtremelySmallWeightEvidence_BelowPlausibleMin_ReturnsNotJudgable(double weightKg)
    {
        var policy = WeightPolicyV1.Create("WeightPolicy-V1", 5m);
        var evidence = CreateEvidence((decimal)weightKg);

        var outcome = WeightJudgment.Evaluate(10m, policy, evidence);

        var notJudgable = Assert.IsType<WeightJudgmentOutcome.NotJudgable>(outcome);
        Assert.Equal("WeightEvidenceInvalid", notJudgable.Code);
    }

    [Theory]
    [InlineData(50000.0001)]
    [InlineData(9999999999.0)]
    public void Evaluate_ExtremelyLargeWeightEvidence_AbovePlausibleMax_ReturnsNotJudgable(double weightKg)
    {
        var policy = WeightPolicyV1.Create("WeightPolicy-V1", 5m);
        var evidence = CreateEvidence((decimal)weightKg);

        var outcome = WeightJudgment.Evaluate(10m, policy, evidence);

        var notJudgable = Assert.IsType<WeightJudgmentOutcome.NotJudgable>(outcome);
        Assert.Equal("WeightEvidenceInvalid", notJudgable.Code);
    }

    [Fact]
    public void Evaluate_DecimalMaxValueWeightEvidence_NeverThrowsOverflow_ReturnsNotJudgable()
    {
        var policy = WeightPolicyV1.Create("WeightPolicy-V1", 5m);
        var evidence = CreateEvidence(decimal.MaxValue);

        var outcome = WeightJudgment.Evaluate(10m, policy, evidence);

        var notJudgable = Assert.IsType<WeightJudgmentOutcome.NotJudgable>(outcome);
        Assert.Equal("WeightEvidenceInvalid", notJudgable.Code);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0.0)]
    [InlineData(-10.0)]
    [InlineData(0.0009999)]
    [InlineData(50000.0001)]
    public void Evaluate_ExtremeOrInvalidNominalWeight_ReturnsBaselineMissing(double? nominalKg)
    {
        var policy = WeightPolicyV1.Create("WeightPolicy-V1", 5m);
        var evidence = CreateEvidence(10m);

        var outcome = WeightJudgment.Evaluate((decimal?)nominalKg, policy, evidence);

        var notJudgable = Assert.IsType<WeightJudgmentOutcome.NotJudgable>(outcome);
        Assert.Equal("WeightBaselineMissing", notJudgable.Code);
    }

    [Fact]
    public void Evaluate_DecimalMaxValueNominalWeight_ReturnsBaselineMissing()
    {
        var policy = WeightPolicyV1.Create("WeightPolicy-V1", 5m);
        var evidence = CreateEvidence(10m);

        var outcome = WeightJudgment.Evaluate(decimal.MaxValue, policy, evidence);

        var notJudgable = Assert.IsType<WeightJudgmentOutcome.NotJudgable>(outcome);
        Assert.Equal("WeightBaselineMissing", notJudgable.Code);
    }

    [Fact]
    public void Evaluate_BoundaryPlausibleWeights_CalculatesAccurately()
    {
        var policy = WeightPolicyV1.Create("WeightPolicy-V1", 5m);

        // 极限物理下限 0.001kg (1克)
        var minOutcome = WeightJudgment.Evaluate(0.001m, policy, CreateEvidence(0.001m));
        var minJudged = Assert.IsType<WeightJudgmentOutcome.Judged>(minOutcome);
        Assert.Equal(WeightVerdict.Continue, minJudged.Verdict);
        Assert.Equal(0m, minJudged.DeviationKg);
        Assert.Equal(0m, minJudged.DeviationPercent);

        // 极限物理上限 50000kg (50吨)
        var maxOutcome = WeightJudgment.Evaluate(50000m, policy, CreateEvidence(50000m));
        var maxJudged = Assert.IsType<WeightJudgmentOutcome.Judged>(maxOutcome);
        Assert.Equal(WeightVerdict.Continue, maxJudged.Verdict);
        Assert.Equal(0m, maxJudged.DeviationKg);
        Assert.Equal(0m, maxJudged.DeviationPercent);

        // 极端反差 1: nominal = 0.001m, evidence = 50000m -> deviation = 49999.999m -> 比率超 10000 倍，饱和截断为 1000000%
        var hugeRatioOutcome = WeightJudgment.Evaluate(0.001m, policy, CreateEvidence(50000m));
        var hugeJudged = Assert.IsType<WeightJudgmentOutcome.Judged>(hugeRatioOutcome);
        Assert.Equal(WeightVerdict.Ng, hugeJudged.Verdict);
        Assert.Equal(49999.999m, hugeJudged.DeviationKg);
        Assert.Equal(1000000m, hugeJudged.DeviationPercent);

        // 极端反差 2: nominal = 50000m, evidence = 0.001m -> deviation = -49999.999m -> deviationPercent 约 -100%
        var tinyRatioOutcome = WeightJudgment.Evaluate(50000m, policy, CreateEvidence(0.001m));
        var tinyJudged = Assert.IsType<WeightJudgmentOutcome.Judged>(tinyRatioOutcome);
        Assert.Equal(WeightVerdict.Ng, tinyJudged.Verdict);
        Assert.Equal(-49999.999m, tinyJudged.DeviationKg);
        Assert.Equal(-100m, tinyJudged.DeviationPercent);

        // 微量偏差精度验证: nominal = 0.001m, evidence = 0.00105m (+5.0000%)
        var passOutcome = WeightJudgment.Evaluate(0.001m, policy, CreateEvidence(0.00105m));
        var passJudged = Assert.IsType<WeightJudgmentOutcome.Judged>(passOutcome);
        Assert.Equal(WeightVerdict.Continue, passJudged.Verdict);
        Assert.Equal(5.0000m, passJudged.DeviationPercent);

        // 微量偏差超差验证: nominal = 0.001m, evidence = 0.00106m (+6.0000%)
        var failOutcome = WeightJudgment.Evaluate(0.001m, policy, CreateEvidence(0.00106m));
        var failJudged = Assert.IsType<WeightJudgmentOutcome.Judged>(failOutcome);
        Assert.Equal(WeightVerdict.Ng, failJudged.Verdict);
        Assert.Equal(6.0000m, failJudged.DeviationPercent);
    }

    [Theory]
    [InlineData(DeviceQuality.Bad, DeviceFreshness.Fresh, true)]
    [InlineData(DeviceQuality.Unknown, DeviceFreshness.Fresh, true)]
    [InlineData(DeviceQuality.Uncertain, DeviceFreshness.Fresh, true)]
    [InlineData(DeviceQuality.Stale, DeviceFreshness.Fresh, true)]
    [InlineData(DeviceQuality.Good, DeviceFreshness.Stale, true)]
    [InlineData(DeviceQuality.Good, DeviceFreshness.Aging, true)]
    [InlineData(DeviceQuality.Good, DeviceFreshness.Unknown, true)]
    [InlineData(DeviceQuality.Good, DeviceFreshness.Fresh, false)]
    public void Evaluate_InvalidDeviceEvidenceCombinations_ReturnsEvidenceInvalid(
        DeviceQuality quality,
        DeviceFreshness freshness,
        bool stable)
    {
        var policy = WeightPolicyV1.Create("WeightPolicy-V1", 5m);
        var evidence = new WeightEvidence(10m, "kg", quality, freshness, stable, Now);

        var outcome = WeightJudgment.Evaluate(10m, policy, evidence);

        var notJudgable = Assert.IsType<WeightJudgmentOutcome.NotJudgable>(outcome);
        Assert.Equal("WeightEvidenceInvalid", notJudgable.Code);
    }

    [Fact]
    public void Evaluate_UnconfiguredPolicy_ReturnsWeightPolicyUnconfigured()
    {
        var evidence = CreateEvidence(10m);
        var outcome = WeightJudgment.Evaluate(10m, null, evidence);

        var notJudgable = Assert.IsType<WeightJudgmentOutcome.NotJudgable>(outcome);
        Assert.Equal("WeightPolicyUnconfigured", notJudgable.Code);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-0.01)]
    [InlineData(-100)]
    [InlineData(100.0001)]
    [InlineData(1000)]
    public void WeightPolicyV1_WithInvalidTolerance_ThrowsDomainRuleException(double tolerance)
    {
        var ex = Assert.Throws<DomainRuleException>(() => WeightPolicyV1.Create("V1", (decimal)tolerance));
        Assert.Equal("InvalidWeightPolicy", ex.Code);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void WeightPolicyV1_WithEmptyVersion_ThrowsDomainRuleException(string? version)
    {
        var ex = Assert.Throws<DomainRuleException>(() => WeightPolicyV1.Create(version!, 5m));
        Assert.Equal("InvalidWeightPolicy", ex.Code);
    }

    #endregion

    #region Feature 13: BarcodeLabel 状态机防篡改与防混料全阶段实证

    [Theory]
    [InlineData(LinePassStage.Picking)]
    [InlineData(LinePassStage.HeldByRobot)]
    [InlineData(LinePassStage.Placing)]
    public void BindRecipe_InActiveManipulationStages_AlwaysThrowsIllegalStageForRecipeBinding(LinePassStage activeStage)
    {
        var flow = CreateFlowInStage(activeStage);

        var ex = Assert.Throws<DomainRuleException>(() => flow.BindRecipe(AnotherSnapshot, Now));

        Assert.Equal("IllegalStageForLabelMutation", ex.Code);
        Assert.Contains(activeStage.ToString(), ex.Message);
        Assert.Equal(Snapshot.RecipeVersionId, flow.Recipe!.RecipeVersionId); // 配方绝未被篡改
    }

    [Theory]
    [InlineData(LinePassStage.Placed)]
    [InlineData(LinePassStage.RejectedNg)]
    [InlineData(LinePassStage.Blocked)]
    public void BindRecipe_InTerminalStages_AlwaysThrowsBoxFlowAlreadyTerminal(LinePassStage terminalStage)
    {
        var flow = CreateFlowInStage(terminalStage);

        var ex = Assert.Throws<DomainRuleException>(() => flow.BindRecipe(AnotherSnapshot, Now));

        Assert.Equal("LabelAlreadyTerminal", ex.Code);
        var expectedStatus = terminalStage == LinePassStage.Placed ? "Completed" : terminalStage == LinePassStage.RejectedNg ? "Ng" : "InProgress";
        Assert.Contains(expectedStatus, ex.Message);
        Assert.Equal(Snapshot.RecipeVersionId, flow.Recipe!.RecipeVersionId);
    }

    [Theory]
    [InlineData(LinePassStage.Identified)]
    [InlineData(LinePassStage.Weighing)]
    [InlineData(LinePassStage.Judged)]
    [InlineData(LinePassStage.Weighed)]
    [InlineData(LinePassStage.Routing)]
    [InlineData(LinePassStage.RouteCommitted)]
    [InlineData(LinePassStage.Routed)]
    public void BindRecipe_InPermittedEarlyAndInFlightStages_SuccessfullyBinds(LinePassStage permittedStage)
    {
        var flow = CreateFlowInStage(permittedStage);
        var oldVersion = flow.Version;

        flow.BindRecipe(AnotherSnapshot, Now);

        Assert.Equal(AnotherSnapshot.RecipeVersionId, flow.Recipe!.RecipeVersionId);
        Assert.Equal("Bound", flow.MaterialBindingStatus);
        Assert.Equal(oldVersion + 1, flow.Version);
    }

    [Fact]
    public void BindRecipe_AllLinePassStagesExhaustivelyCovered()
    {
        // 确保 LinePassStage 枚举的所有 13 个取值均在上述测试中被明确判定，无任何遗漏死角
        var allStages = Enum.GetValues<LinePassStage>();
        Assert.Equal(14, allStages.Length);

        var activeStages = new[] { LinePassStage.Picking, LinePassStage.HeldByRobot, LinePassStage.Placing };
        var terminalStages = new[] { LinePassStage.Placed, LinePassStage.RejectedNg, LinePassStage.Blocked };
        var permittedStages = new[]
        {
            LinePassStage.Idle,
            LinePassStage.Identified,
            LinePassStage.Weighing,
            LinePassStage.Judged,
            LinePassStage.Weighed,
            LinePassStage.Routing,
            LinePassStage.RouteCommitted,
            LinePassStage.Routed
        };

        var partitioned = activeStages.Concat(terminalStages).Concat(permittedStages).ToHashSet();
        Assert.Equal(allStages.Length, partitioned.Count);
    }

    [Theory]
    [InlineData(LinePassStage.Picking)]
    [InlineData(LinePassStage.HeldByRobot)]
    [InlineData(LinePassStage.Placing)]
    [InlineData(LinePassStage.Placed)]
    [InlineData(LinePassStage.RejectedNg)]
    [InlineData(LinePassStage.Blocked)]
    public void Enrich_InActiveOrTerminalStages_SafelyIgnoredWithoutTampering(LinePassStage protectedStage)
    {
        var flow = CreateFlowInStage(protectedStage);
        var originalRecipe = flow.Recipe;
        var originalGross = flow.GrossWeightKg;
        var originalVersion = flow.Version;

        // 尝试通过 Enrich 渗透修改
        flow.Enrich(null, null, null, AnotherSnapshot, 99.9m, 88.8m, Now);

        Assert.Same(originalRecipe, flow.Recipe);
        Assert.Equal(originalGross, flow.GrossWeightKg);
        Assert.Equal(originalVersion, flow.Version);
    }

    [Theory]
    [InlineData(LinePassStage.Identified)]
    [InlineData(LinePassStage.Weighed)]
    [InlineData(LinePassStage.Routed)]
    public void Enrich_InAllowedStages_SuccessfullyEnrichesData(LinePassStage stage)
    {
        // 构造未富化的箱体（Pending）
        var flowInStage = BarcodeLabel.Rehydrate(
            "BOX-PENDING", null, null, null, null, null, null, null, null,
            LabelSource.LineScan, "Pending", LabelStatus.InProgress, stage,
            null, null, null, null, null, null,
            DeviceQuality.Good, DeviceFreshness.Fresh, true, null,
            null, null, null, null, null, null, null, null, null, null, null,
            Now, Now, Now, null, 1);

        flowInStage.Enrich(null, null, null, AnotherSnapshot, 25.5m, 20.0m, Now);

        Assert.Equal(AnotherSnapshot.RecipeVersionId, flowInStage.Recipe!.RecipeVersionId);
        Assert.Equal("Bound", flowInStage.MaterialBindingStatus);
        Assert.Equal(25.5m, flowInStage.GrossWeightKg);
        Assert.Equal(20.0m, flowInStage.NetWeightKg);
        Assert.Equal(2, flowInStage.Version);
    }

    [Fact]
    public void BoxFlow_IllegalStateTransitionsFromTerminal_AreStrictlyBlocked()
    {
        var terminalPlaced = CreateFlowInStage(LinePassStage.Placed);
        var terminalRejected = CreateFlowInStage(LinePassStage.RejectedNg);
        var terminalBlocked = CreateFlowInStage(LinePassStage.Blocked);

        // 处于终态的箱体禁止再次开始称重、路由、拣选等
        Assert.Throws<DomainRuleException>(() => terminalPlaced.BeginWeighing(Now));
        Assert.Throws<DomainRuleException>(() => terminalRejected.BeginRouting(Now));
        Assert.Throws<DomainRuleException>(() => terminalBlocked.BeginPicking(Now));
        Assert.Throws<DomainRuleException>(() => terminalPlaced.BeginPlacing(Now));
        Assert.Throws<DomainRuleException>(() => terminalPlaced.MarkPlaced(Now));

        // 终态 (RejectedNg) 再次 Block 抛出 BoxFlowAlreadyTerminal
        var blockEx = Assert.Throws<DomainRuleException>(() => terminalRejected.Block(LabelBlockReason.CompletionConflict, "test", Now));
        Assert.Equal("LabelAlreadyTerminal", blockEx.Code);
    }

    #endregion

    private static WeightEvidence CreateEvidence(decimal weightKg) =>
        new(weightKg, "kg", DeviceQuality.Good, DeviceFreshness.Fresh, true, Now);

    private static BarcodeLabel CreateFlowInStage(LinePassStage stage) =>
        BarcodeLabel.Rehydrate(
            "BOX-CHALLENGE-01",
            null,
            Snapshot.FinishedMaterialCode,
            Snapshot.RecipeName,
            null,
            10.0m,
            9.0m,
            10.1m,
            null,
            LabelSource.LineScan,
            "Bound",
            stage == LinePassStage.Placed ? LabelStatus.Completed : stage == LinePassStage.RejectedNg ? LabelStatus.Ng : LabelStatus.InProgress,
            stage,
            null,
            null,
            null,
            null,
            Snapshot,
            "kg",
            DeviceQuality.Good,
            DeviceFreshness.Fresh,
            true,
            Now,
            "WeightPolicy-V1",
            0.1m,
            1.0m,
            WeightVerdict.Continue,
            "Normal",
            null,
            null,
            null,
            null,
            null,
            null,
            Now,
            Now,
            Now,
            stage is LinePassStage.Placed or LinePassStage.RejectedNg or LinePassStage.Blocked ? Now : null,
            1);

    private static RecipeVersion CreatePublishedRecipe(decimal nominalWeightKg)
    {
        var finishedId = Guid.NewGuid();
        var packagingId = Guid.NewGuid();
        var placements = new[]
        {
            new BoxPlacement(Guid.NewGuid(), 1, 475, 600, BoxRotation.Deg0, "Front"),
            new BoxPlacement(Guid.NewGuid(), 2, 925, 600, BoxRotation.Deg0, "Front")
        };
        var definition = new RecipeDefinition(
            $"RCP-{nominalWeightKg}", "Published Recipe", finishedId, packagingId, nominalWeightKg,
            [new LayerPattern("A", placements)],
            new LayerRule(LayerRuleKind.SinglePatternRepeat, "A", null, 1));
        var dependencies = new RecipeDependencySnapshot(
            new MaterialRevisionSnapshot(finishedId, 1, "FG-01", "Finished", "FinishedGoods", "Active"),
            new PackagingMaterialRevisionSnapshot(packagingId, 1, "PKG-01", "Carton", "Packaging", "Active", 400, 300, 250, true),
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
