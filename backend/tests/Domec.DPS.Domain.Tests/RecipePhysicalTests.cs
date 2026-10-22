using Domec.DPS.Domain.Recipes;
using Domec.DPS.Domain.Production;
using Domec.DPS.Domain.Common;

namespace Domec.DPS.Domain.Tests;

public sealed class RecipePhysicalTests
{
    private static BoxPlacement Box(int sequence, decimal x, decimal y, BoxRotation rotation = BoxRotation.Deg0) =>
        new(Guid.NewGuid(), sequence, x, y, rotation, "Right");

    private static RecipeCompilationResult Compile(LayerPattern[] patterns, LayerRule rule, RecipeSiteConstraints? site = null, string? version = null)
    {
        var finished = Guid.NewGuid(); var packaging = Guid.NewGuid();
        var definition = new RecipeDefinition("PHYSICAL", "物理校验", finished, packaging, 10, patterns, rule);
        var dependencies = new RecipeDependencySnapshot(
            new(finished, 1, "FG", "成品", "FinishedGoods", "Active"),
            new(packaging, 1, "PK", "包装", "Packaging", "Active", 400, 300, 200, true, "Right"),
            new(Guid.NewGuid(), 1, 1, "AxisLocked", 1, 1000, 1, 1000, 1, 1000));
        return RecipeCompiler.Compile(definition, dependencies, site ?? Site(), version ?? RecipeGeometry.RuleSetVersion);
    }

    private static RecipeSiteConstraints Site(decimal? gap = 0, decimal support = 0.75m, decimal offset = 500) =>
        new("现场规则", ["Right"], support, offset, new("托盘规则", 1400, 1200, 3000, 3000), gap);

    [Fact]
    public void Production_capture_rejects_old_rules_without_mutating_the_publication()
    {
        var finished = Guid.NewGuid(); var packaging = Guid.NewGuid();
        var definition = new RecipeDefinition("OLD", "历史规则", finished, packaging, 10, [new("A", [Box(1, 700, 600)])], new(LayerRuleKind.SinglePatternRepeat, "A", null, 1));
        var dependencies = new RecipeDependencySnapshot(new(finished, 1, "FG", "成品", "FinishedGoods", "Active"), new(packaging, 1, "PK", "包装", "Packaging", "Active", 400, 300, 200, true, "Right"), new(Guid.NewGuid(), 1, 1, "AxisLocked", 1, 1000, 1, 1000, 1, 1000));
        var publication = RecipeCompiler.Compile(definition, dependencies, Site(), "recipe-rules/1.0.0");
        var recipe = RecipeVersion.CreateDraft(Guid.NewGuid(), Guid.NewGuid(), 1, definition, "测试", DateTimeOffset.UnixEpoch);
        recipe.SaveDraft(definition, RecipeLifecycle.ReviewReady, DateTimeOffset.UnixEpoch);
        recipe.SaveDraft(definition, RecipeLifecycle.Approved, DateTimeOffset.UnixEpoch);
        recipe.Publish(publication, "测试", "历史冻结", DateTimeOffset.UnixEpoch);
        var error = Assert.Throws<DomainRuleException>(() => RecipeProductionSnapshot.Capture(recipe));
        Assert.Equal("RecipeRuleSetRevalidationRequired", error.Code);
        Assert.Same(publication, recipe.Publication);
        Assert.Equal(publication.ContentHash, recipe.ContentHash);
    }

    [Fact]
    public void Positive_gap_is_enforced_and_missing_gap_is_not_evaluated()
    {
        var patterns = new[] { new LayerPattern("A", [Box(1, 400, 600, BoxRotation.Deg180), Box(2, 810, 600)]) };
        var rule = new LayerRule(LayerRuleKind.SinglePatternRepeat, "A", null, 1);
        Assert.Contains(Compile(patterns, rule, Site(20)).Issues, i => i.Code == "PlacementGapInsufficient");
        Assert.Equal(ProductionEligibilityStatus.Eligible, Compile(patterns, rule, Site(10)).Eligibility.Status);
        Assert.Equal(ProductionEligibilityStatus.NotEvaluated, Compile(patterns, rule, Site(null)).Eligibility.Status);
    }

    [Fact]
    public void Alternating_upper_box_crosses_a_lower_seam_with_full_support()
    {
        var result = Compile([new("A", [Box(1, 500, 600, BoxRotation.Deg180), Box(2, 900, 600)]), new("B", [Box(1, 700, 600)])], new(LayerRuleKind.Alternating, "A", "B", 2), Site(support: 1));
        Assert.Equal(ProductionEligibilityStatus.Eligible, result.Eligibility.Status);
        Assert.Equal(3, result.Layout.TotalBoxes);
        Assert.Equal([1, 1, 2], result.Layout.Placements.Select(p => p.LayerNumber));
        Assert.Equal([1, 2, 3], result.Layout.Placements.Select(p => p.GlobalSequence));
    }

    [Fact]
    public void Actual_support_and_center_offset_are_checked()
    {
        var patterns = new[] { new LayerPattern("A", [Box(1, 600, 600)]), new LayerPattern("B", [Box(1, 800, 600)]) };
        var result = Compile(patterns, new(LayerRuleKind.Alternating, "A", "B", 2));
        Assert.Contains(result.Issues, i => i.Code == "PlacementSupportInsufficient");
        var offset = Compile([new("A", [Box(1, 400, 600)])], new(LayerRuleKind.SinglePatternRepeat, "A", null, 1), Site(offset: 100));
        Assert.Contains(offset.Issues, i => i.Code == "LayerCenterOfMassOffsetExceeded");
    }

    [Fact]
    public void Support_union_does_not_double_count_and_can_cross_a_seam()
    {
        var box = new RecipeGeometry.Footprint(0, 400, 0, 300);
        Assert.Equal(box.Area, RecipeGeometry.SupportedArea(box, [new(0, 250, 0, 300), new(150, 400, 0, 300)]));
        Assert.Equal(60000, RecipeGeometry.SupportedArea(box, [new(0, 200, 0, 300), new(0, 200, 0, 300)]));
    }

    [Fact]
    public void Known_physical_label_face_is_checked_even_when_site_thresholds_are_missing()
    {
        var result = Compile([new("A", [Box(1, 400, 600), Box(2, 810, 600)])], new(LayerRuleKind.SinglePatternRepeat, "A", null, 1), RecipeSiteConstraints.Unconfigured);
        Assert.Equal(ProductionEligibilityStatus.Ineligible, result.Eligibility.Status);
        Assert.Contains(result.Issues, issue => issue.Code == "LabelNotOutward");
        Assert.Contains(result.Issues, issue => issue.Code == "SITE-022");
    }

    [Fact]
    public void Outer_labels_are_checked_without_changing_the_physical_face()
    {
        var result = Compile([new("A", [Box(1, 400, 600), Box(2, 810, 600)])], new(LayerRuleKind.SinglePatternRepeat, "A", null, 1));
        Assert.Contains(result.Issues, i => i.Code == "LabelNotOutward");
    }

    [Fact]
    public void Target_count_and_remaining_column_region_are_preserved()
    {
        var request = new AutoLayoutRequest(1400, 1200, 500, 240, 0, "Right", 12);
        var candidates = DeterministicLayoutGenerator.Generate(request);
        Assert.NotEmpty(candidates);
        Assert.All(candidates, c => Assert.Equal(12, c.Placements.Count));
        Assert.Contains(candidates, c => c.Key == "ORTHO-COLUMNS-0-90");
        Assert.Empty(DeterministicLayoutGenerator.Generate(request with { TargetBoxesPerLayer = 100 }));
    }
}
