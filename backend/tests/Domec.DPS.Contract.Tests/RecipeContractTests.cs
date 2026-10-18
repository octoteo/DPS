using System.Reflection;
using System.Text.Json;
using Domec.DPS.Contracts.Recipes;

namespace Domec.DPS.Contract.Tests;

public sealed class RecipeContractTests
{
    [Fact]
    public void Physical_constraints_and_target_count_are_compatible_optional_fields()
    {
        var legacy = JsonSerializer.Deserialize<RecipeConstraintSnapshotResponse>(
            """{"gripperAndLabelRulesVersion":null,"allowedLabelFaces":[],"minimumSupportRatio":null,"maximumCenterOfMassOffsetMm":null,"palletSpecification":null}""", ContractJson.Options);
        Assert.NotNull(legacy);
        Assert.Null(legacy.MinimumBoxGapMm);
        Assert.Null(new AutoLayoutRequest(Guid.NewGuid(), 0, "Right").TargetBoxesPerLayer);
        Assert.Contains("\"minimumBoxGapMm\":5", JsonSerializer.Serialize(legacy with { MinimumBoxGapMm = 5 }, ContractJson.Options), StringComparison.Ordinal);
    }

    [Fact]
    public void Recipe_wire_enums_are_closed_and_explicit()
    {
        Assert.Equal(
            ["Draft", "ReviewReady", "Approved", "Published", "NeedsRevalidation", "Disabled"],
            Enum.GetNames<RecipeLifecycle>());
        Assert.Equal(["SinglePatternRepeat", "Alternating"], Enum.GetNames<LayerRuleKind>());
        Assert.Equal(["Eligible", "Ineligible", "NotEvaluated"], Enum.GetNames<ProductionEligibilityStatus>());
    }

    [Fact]
    public void Published_recipe_projection_exposes_frozen_layout_dependencies_and_hash()
    {
        AssertProperties<RecipeVersionResponse>(
            ("Id", typeof(Guid)),
            ("RecipeId", typeof(Guid)),
            ("Revision", typeof(long)),
            ("Version", typeof(long)),
            ("Code", typeof(string)),
            ("Name", typeof(string)),
            ("Lifecycle", typeof(RecipeLifecycle)),
            ("FinishedMaterialId", typeof(Guid)),
            ("PackagingMaterialId", typeof(Guid)),
            ("NominalPackedUnitWeightKg", typeof(decimal?)),
            ("Patterns", typeof(IReadOnlyList<LayerPatternResponse>)),
            ("LayerRule", typeof(LayerRuleResponse)),
            ("Publication", typeof(RecipePublicationResponse)),
            ("CurrentEvaluation", typeof(RecipePublicationResponse)),
            ("CreatedBy", typeof(string)),
            ("PublishedBy", typeof(string)),
            ("PublishReason", typeof(string)),
            ("CreatedAt", typeof(DateTimeOffset)),
            ("UpdatedAt", typeof(DateTimeOffset)),
            ("PublishedAt", typeof(DateTimeOffset?)));

        AssertProperties<RecipePublicationResponse>(
            ("RuleSetVersion", typeof(string)),
            ("Dependencies", typeof(RecipeDependencySnapshotResponse)),
            ("Constraints", typeof(RecipeConstraintSnapshotResponse)),
            ("Layout", typeof(ExpandedPalletLayoutResponse)),
            ("Issues", typeof(IReadOnlyList<RecipeValidationIssueResponse>)),
            ("ProductionEligibility", typeof(ProductionEligibilityResponse)),
            ("ContentHash", typeof(string)));
    }

    [Fact]
    public void Recipe_changed_event_contains_projection_identity_and_eligibility()
    {
        var changed = new RecipeVersionChanged(
            Guid.Parse("11111111-1111-1111-1111-111111111111"),
            Guid.Parse("22222222-2222-2222-2222-222222222222"),
            3,
            7,
            RecipeLifecycle.Published,
            ProductionEligibilityStatus.NotEvaluated,
            "ABCDEF",
            DateTimeOffset.UnixEpoch);
        var json = JsonSerializer.Serialize(changed, ContractJson.Options);

        Assert.Contains("\"lifecycle\":\"Published\"", json, StringComparison.Ordinal);
        Assert.Contains("\"productionEligibility\":\"NotEvaluated\"", json, StringComparison.Ordinal);
        Assert.Contains("\"contentHash\":\"ABCDEF\"", json, StringComparison.Ordinal);
    }

    [Fact]
    public void AutoLayoutCandidateResponse_exposes_paired_interlocking_properties()
    {
        AssertProperties<AutoLayoutCandidateResponse>(
            ("Key", typeof(string)),
            ("DisplayName", typeof(string)),
            ("TopologyFamily", typeof(string)),
            ("BoxCount", typeof(int)),
            ("AreaUtilizationRatio", typeof(decimal?)),
            ("CenterOfMassOffsetMm", typeof(decimal?)),
            ("Diagnostics", typeof(IReadOnlyList<string>)),
            ("Placements", typeof(IReadOnlyList<BoxPlacementResponse>)),
            ("AlternatePlacements", typeof(IReadOnlyList<BoxPlacementResponse>)),
            ("InterlockingRatio", typeof(decimal?)),
            ("InterlockingDescription", typeof(string)));
    }

    private static void AssertProperties<T>(params (string Name, Type Type)[] expected)
    {
        var actual = typeof(T)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .ToDictionary(property => property.Name, property => property.PropertyType, StringComparer.Ordinal);
        Assert.Equal(expected.Length, actual.Count);
        foreach (var (name, type) in expected)
        {
            Assert.True(actual.TryGetValue(name, out var actualType), $"Missing public field '{name}' on {typeof(T).Name}.");
            Assert.Equal(type, actualType);
        }
    }
}
