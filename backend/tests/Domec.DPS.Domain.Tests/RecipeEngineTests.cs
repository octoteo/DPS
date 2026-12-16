using Domec.DPS.Domain.Common;
using Domec.DPS.Domain.Recipes;

namespace Domec.DPS.Domain.Tests;

public sealed class RecipeEngineTests
{
    private static readonly DateTimeOffset Now = new(2026, 8, 26, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Auto_layout_candidates_are_deterministic_and_stably_ranked()
    {
        var request = new AutoLayoutRequest(1400m, 1200m, 400m, 300m, 0m, "Front");

        var first = DeterministicLayoutGenerator.Generate(request);
        var second = DeterministicLayoutGenerator.Generate(request);

        Assert.NotEmpty(first);
        Assert.Equal(Signatures(first), Signatures(second));
        Assert.Equal(first.OrderByDescending(x => x.Placements.Count).ThenBy(x => x.Key, StringComparer.Ordinal), first);
        Assert.All(first.SelectMany(x => x.Placements), placement =>
            Assert.True(placement.Rotation is BoxRotation.Deg0 or BoxRotation.Deg90));
        var orthogonal = Assert.Single(first, candidate => candidate.Key == "ORTHO-ROWS-0-90");
        Assert.Contains(orthogonal.Placements, placement => placement.Rotation == BoxRotation.Deg0);
        Assert.Contains(orthogonal.Placements, placement => placement.Rotation == BoxRotation.Deg90);
        var compilation = RecipeCompiler.Compile(
            Definition([orthogonal], new LayerRule(LayerRuleKind.SinglePatternRepeat, orthogonal.Key, null, 1)),
            Dependencies(400, 300, 250),
            RecipeSiteConstraints.Unconfigured,
            "recipe-rules/1");
        Assert.False(compilation.HasBlockingIssues);
    }

    [Fact]
    public void Alternating_rule_expands_continuous_global_order_and_layer_height()
    {
        var definition = Definition(
            [
                Pattern("A", Placement(1, 200, 150, BoxRotation.Deg0)),
                Pattern("B", Placement(1, 150, 200, BoxRotation.Deg90)),
            ],
            new LayerRule(LayerRuleKind.Alternating, "A", "B", 3));

        var compilation = RecipeCompiler.Compile(
            definition,
            Dependencies(400, 300, 250),
            RecipeSiteConstraints.Unconfigured,
            "recipe-rules/1");

        Assert.False(compilation.HasBlockingIssues);
        Assert.Equal(3, compilation.Layout.TotalBoxes);
        Assert.Equal(750m, compilation.Layout.TotalHeightMm);
        Assert.Equal(["A", "B", "A"], compilation.Layout.Placements.Select(x => x.PatternKey));
        Assert.Equal([1, 2, 3], compilation.Layout.Placements.Select(x => x.GlobalSequence));
        Assert.Equal([0m, 250m, 500m], compilation.Layout.Placements.Select(x => x.ZMm));
        Assert.Equal(ProductionEligibilityStatus.NotEvaluated, compilation.Eligibility.Status);
        Assert.Contains("SITE-008", compilation.Eligibility.ReasonCodes);
        Assert.Contains("SITE-009", compilation.Eligibility.ReasonCodes);
    }

    [Fact]
    public void Geometry_sequence_and_capability_violations_are_blocking()
    {
        var definition = Definition(
            [
                Pattern("A",
                    Placement(1, 100, 100, BoxRotation.Deg0),
                    Placement(3, 100, 100, BoxRotation.Deg0),
                    Placement(3, 1390, 1190, BoxRotation.Deg0)),
            ],
            new LayerRule(LayerRuleKind.SinglePatternRepeat, "A", null, 1));

        var compilation = RecipeCompiler.Compile(
            definition,
            Dependencies(500, 400, 250, capabilityMaximumLength: 450),
            RecipeSiteConstraints.Unconfigured,
            "recipe-rules/1");

        Assert.True(compilation.HasBlockingIssues);
        Assert.Equal(ProductionEligibilityStatus.Ineligible, compilation.Eligibility.Status);
        Assert.Contains(compilation.Issues, issue => issue.Code == "LayerSequenceInvalid");
        Assert.Contains(compilation.Issues, issue => issue.Code == "PlacementOverlap");
        Assert.Contains(compilation.Issues, issue => issue.Code == "PlacementOutsideNominalPallet");
        Assert.Contains(compilation.Issues, issue => issue.Code == "PackagingDimensionsOutsideOperationalCapability");
    }

    [Fact]
    public void Compilation_hash_is_stable_and_changes_with_frozen_dependency_revision()
    {
        var definition = Definition(
            [Pattern("A", Placement(1, 200, 150, BoxRotation.Deg0))],
            new LayerRule(LayerRuleKind.SinglePatternRepeat, "A", null, 2));
        var first = RecipeCompiler.Compile(
            definition, Dependencies(400, 300, 250), RecipeSiteConstraints.Unconfigured, "recipe-rules/1");
        var repeated = RecipeCompiler.Compile(
            definition, Dependencies(400, 300, 250), RecipeSiteConstraints.Unconfigured, "recipe-rules/1");
        var changedDependency = RecipeCompiler.Compile(
            definition,
            Dependencies(400, 300, 250) with
            {
                PackagingMaterial = Dependencies(400, 300, 250).PackagingMaterial with { Version = 2 },
            },
            RecipeSiteConstraints.Unconfigured,
            "recipe-rules/1");

        Assert.Equal(first.ContentHash, repeated.ContentHash);
        Assert.Equal(64, first.ContentHash.Length);
        Assert.NotEqual(first.ContentHash, changedDependency.ContentHash);
    }

    [Fact]
    public void Carton_nominal_weight_above_confirmed_29kg_limit_is_blocking()
    {
        var definition = Definition(
            [Pattern("A", Placement(1, 200, 150, BoxRotation.Deg0))],
            new LayerRule(LayerRuleKind.SinglePatternRepeat, "A", null, 1)) with
        {
            NominalPackedUnitWeightKg = 29.001m,
        };
        var constraints = new RecipeSiteConstraints(
            "vacuum-gripper/v1", ["Front", "Back", "Left", "Right"], 0.75m, 500m, null, 0m, 29m);

        var compilation = RecipeCompiler.Compile(
            definition, Dependencies(500, 400, 300), constraints, "recipe-rules/1");

        Assert.Contains(compilation.Issues, issue => issue.Code == "CartonNominalWeightExceedsSiteLimit");
        Assert.True(compilation.HasBlockingIssues);
        Assert.Contains("29 kg", compilation.Issues.Single(issue => issue.Code == "CartonNominalWeightExceedsSiteLimit").Message);

        var boundary = RecipeCompiler.Compile(
            definition with { NominalPackedUnitWeightKg = 29m }, Dependencies(500, 400, 300), constraints, "recipe-rules/1");
        Assert.DoesNotContain(boundary.Issues, issue => issue.Code == "CartonNominalWeightExceedsSiteLimit");
    }

    [Fact]
    public void Published_version_is_immutable_and_revision_preserves_history()
    {
        var definition = Definition(
            [Pattern("A", Placement(1, 200, 150, BoxRotation.Deg0))],
            new LayerRule(LayerRuleKind.SinglePatternRepeat, "A", null, 2));
        var recipe = RecipeVersion.CreateDraft(
            Guid.NewGuid(), Guid.NewGuid(), 1, definition, "engineer", Now);
        recipe.SaveDraft(definition, RecipeLifecycle.ReviewReady, Now.AddMinutes(1));
        recipe.SaveDraft(definition, RecipeLifecycle.Approved, Now.AddMinutes(2));
        var compilation = RecipeCompiler.Compile(
            definition, Dependencies(400, 300, 250), RecipeSiteConstraints.Unconfigured, "recipe-rules/1");

        recipe.Publish(compilation, "publisher", "approved for engineering verification", Now.AddMinutes(3));

        Assert.Equal(RecipeLifecycle.Published, recipe.Lifecycle);
        Assert.Equal(compilation.ContentHash, recipe.ContentHash);
        Assert.Equal(ProductionEligibilityStatus.NotEvaluated, recipe.ProductionEligibility!.Status);
        var immutable = Assert.Throws<DomainRuleException>(() =>
            recipe.SaveDraft(definition with { Name = "changed" }, RecipeLifecycle.Draft, Now.AddMinutes(4)));
        Assert.Equal("PublishedRecipeImmutable", immutable.Code);

        var revision = recipe.CreateRevision(Guid.NewGuid(), "engineer", Now.AddMinutes(5));
        Assert.Equal(RecipeLifecycle.Draft, revision.Lifecycle);
        Assert.Equal(2, revision.Revision);
        Assert.Equal(recipe.RecipeId, revision.RecipeId);
        Assert.Null(revision.ContentHash);
        Assert.Equal("DPS-RCP-01", recipe.Definition.Code);
    }

    [Fact]
    public void Published_dependency_change_marks_revalidation_without_mutating_frozen_snapshot()
    {
        var definition = Definition(
            [Pattern("A", Placement(1, 200, 150, BoxRotation.Deg0))],
            new LayerRule(LayerRuleKind.SinglePatternRepeat, "A", null, 2));
        var recipe = RecipeVersion.CreateDraft(
            Guid.NewGuid(), Guid.NewGuid(), 1, definition, "engineer", Now);
        recipe.SaveDraft(definition, RecipeLifecycle.ReviewReady, Now.AddMinutes(1));
        recipe.SaveDraft(definition, RecipeLifecycle.Approved, Now.AddMinutes(2));
        var publication = RecipeCompiler.Compile(
            definition, Dependencies(400, 300, 250), RecipeSiteConstraints.Unconfigured, "recipe-rules/1");
        recipe.Publish(publication, "publisher", "verified", Now.AddMinutes(3));
        var publishedVersion = recipe.Version;

        recipe.MarkNeedsRevalidation(Now.AddMinutes(4));

        Assert.Equal(RecipeLifecycle.NeedsRevalidation, recipe.Lifecycle);
        Assert.Equal(publishedVersion + 1, recipe.Version);
        Assert.Same(publication, recipe.Publication);
        Assert.Equal(publication.ContentHash, recipe.ContentHash);
        Assert.Equal(Now.AddMinutes(4), recipe.UpdatedAt);
    }

    private static RecipeDefinition Definition(
        IReadOnlyList<LayerPattern> patterns,
        LayerRule rule) => new(
        "DPS-RCP-01",
        "Standard carton",
        Guid.Parse("11111111-1111-1111-1111-111111111111"),
        Guid.Parse("22222222-2222-2222-2222-222222222222"),
        12.5m,
        patterns,
        rule);

    private static LayerPattern Pattern(string key, params BoxPlacement[] placements) => new(key, placements);

    private static string[] Signatures(IReadOnlyList<LayerPattern> patterns) => patterns
        .Select(pattern => string.Join('|',
            pattern.Key,
            string.Join(';', pattern.Placements.Select(placement =>
                $"{placement.PlacementId:D},{placement.Sequence},{placement.XMm},{placement.YMm},{(int)placement.Rotation},{placement.LabelFace}"))))
        .ToArray();

    private static BoxPlacement Placement(
        int sequence,
        decimal xMm,
        decimal yMm,
        BoxRotation rotation) => new(Guid.NewGuid(), sequence, xMm, yMm, rotation, "Front");

    private static RecipeDependencySnapshot Dependencies(
        decimal length,
        decimal width,
        decimal height,
        decimal capabilityMaximumLength = 1000) => new(
        new MaterialRevisionSnapshot(
            Guid.Parse("11111111-1111-1111-1111-111111111111"),
            3,
            "FG-01",
            "Finished",
            "FinishedGoods",
            "Active"),
        new PackagingMaterialRevisionSnapshot(
            Guid.Parse("22222222-2222-2222-2222-222222222222"),
            1,
            "PKG-01",
            "Carton",
            "Packaging",
            "Active",
            length,
            width,
            height,
            true),
        new CapabilityRevisionSnapshot(
            Guid.Parse("33333333-3333-3333-3333-333333333333"),
            4,
            2,
            "AxisLocked",
            1,
            capabilityMaximumLength,
            1,
            1000,
            1,
            1000));
}
