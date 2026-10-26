using Domec.DPS.Domain.Common;
using Domec.DPS.Domain.Recipes;
using Xunit;

namespace Domec.DPS.Domain.Tests;

public sealed class AdaptiveRecipeResolutionTests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 26, 8, 0, 0, TimeSpan.Zero);

    [Fact]
    public void RecipeVersion_SetDefault_UpdatesFlagAndAdvancesVersion()
    {
        var recipe = CreateDraftRecipe();
        Assert.False(recipe.IsDefault);
        Assert.Equal(1, recipe.Version);

        recipe.SetDefault(true, Now.AddMinutes(5));

        Assert.True(recipe.IsDefault);
        Assert.Equal(2, recipe.Version);
        Assert.Equal(Now.AddMinutes(5), recipe.UpdatedAt);
    }

    [Fact]
    public void AdaptiveMatching_WhenExactMaterialAndDimensionsMatch_SelectsExactRecipe()
    {
        var finishedId = Guid.NewGuid();
        var packagingId = Guid.NewGuid();
        var recipeExact = CreateRecipeWithPackaging("RCP-EXACT", finishedId, packagingId, length: 400, width: 300, height: 250, isDefault: false);
        var recipeDefault = CreateRecipeWithPackaging("RCP-DEFAULT", finishedId, packagingId, length: 380, width: 280, height: 200, isDefault: true);

        var recipes = new[] { recipeExact, recipeDefault };

        // 真实自适应解析器规则：优先 (L, W, H)，精确匹配命中时优先选出对应配方
        var matched = AdaptiveRecipeResolver.SelectBestRecipe(recipes, targetLengthMm: 400, targetWidthMm: 300, targetHeightMm: 250);

        Assert.NotNull(matched);
        Assert.Equal("RCP-EXACT", matched!.Definition.Code);
    }

    [Fact]
    public void AdaptiveMatching_WhenDimensionsDoNotMatchExact_FallsBackToDefaultRecipe()
    {
        var finishedId = Guid.NewGuid();
        var packagingId = Guid.NewGuid();
        var recipeExact = CreateRecipeWithPackaging("RCP-EXACT", finishedId, packagingId, length: 400, width: 300, height: 250, isDefault: false);
        var recipeDefault = CreateRecipeWithPackaging("RCP-DEFAULT", finishedId, packagingId, length: 500, width: 400, height: 350, isDefault: true);

        var recipes = new[] { recipeExact, recipeDefault };

        // 现场纸箱尺寸变化 (450, 320, 260) 不精确匹配任何已设定配方，自适应回退到 Default
        var matched = AdaptiveRecipeResolver.SelectBestRecipe(recipes, targetLengthMm: 450, targetWidthMm: 320, targetHeightMm: 260);

        Assert.NotNull(matched);
        Assert.Equal("RCP-DEFAULT", matched!.Definition.Code);
    }

    [Fact]
    public void AdaptiveMatching_WhenNoRecipesProvided_ReturnsNull()
    {
        var matched = AdaptiveRecipeResolver.SelectBestRecipe([], targetLengthMm: 400, targetWidthMm: 300, targetHeightMm: 250);
        Assert.Null(matched);
    }

    [Fact]
    public void AdaptiveMatching_WhenMultipleMatchDimensions_PrefersDefaultThenHigherRevision()
    {
        var finishedId = Guid.NewGuid();
        var packagingId = Guid.NewGuid();
        var recipe1 = CreateRecipeWithPackaging("RCP-DIM-1", finishedId, packagingId, length: 400, width: 300, height: 250, isDefault: false);
        var recipe2Default = CreateRecipeWithPackaging("RCP-DIM-2-DEF", finishedId, packagingId, length: 400, width: 300, height: 250, isDefault: true);

        var recipes = new[] { recipe1, recipe2Default };

        var matched = AdaptiveRecipeResolver.SelectBestRecipe(recipes, targetLengthMm: 400, targetWidthMm: 300, targetHeightMm: 250);

        Assert.NotNull(matched);
        Assert.Equal("RCP-DIM-2-DEF", matched!.Definition.Code);
    }

    private static RecipeVersion CreateDraftRecipe()
    {
        var definition = new RecipeDefinition(
            "RCP-TEST", "Test", Guid.NewGuid(), Guid.NewGuid(), 10m,
            [new LayerPattern("A", [new BoxPlacement(Guid.NewGuid(), 1, 100, 100, BoxRotation.Deg0, "Front")])],
            new LayerRule(LayerRuleKind.SinglePatternRepeat, "A", null, 1));
        return RecipeVersion.CreateDraft(Guid.NewGuid(), Guid.NewGuid(), 1, definition, "engineer", Now);
    }

    private static RecipeVersion CreateRecipeWithPackaging(
        string code,
        Guid finishedId,
        Guid packagingId,
        int length,
        int width,
        int height,
        bool isDefault)
    {
        var definition = new RecipeDefinition(
            code, code, finishedId, packagingId, 10m,
            [new LayerPattern("A", [new BoxPlacement(Guid.NewGuid(), 1, 700, 600, BoxRotation.Deg0, "Front")])],
            new LayerRule(LayerRuleKind.SinglePatternRepeat, "A", null, 1));
        var dependencies = new RecipeDependencySnapshot(
            new MaterialRevisionSnapshot(finishedId, 1, "FG-01", "Finished", "FinishedGoods", "Active"),
            new PackagingMaterialRevisionSnapshot(packagingId, 1, "PKG-01", "Carton", "Packaging", "Active", length, width, height, true),
            new CapabilityRevisionSnapshot(Guid.NewGuid(), 1, 1, "AxisLocked", 1, 1000, 1, 1000, 1, 1000));
        var constraints = new RecipeSiteConstraints(
            "gripper-rules/1", ["Front"], 0.5m, 500m,
            new PalletSpecificationSnapshot("pallet/1", 1400, 1200, 3000, 2000), 0m);
        var compilation = RecipeCompiler.Compile(definition, dependencies, constraints, RecipeGeometry.RuleSetVersion);
        var recipe = RecipeVersion.CreateDraft(Guid.NewGuid(), Guid.NewGuid(), 1, definition, "engineer", Now);
        recipe.SaveDraft(definition, RecipeLifecycle.ReviewReady, Now);
        recipe.SaveDraft(definition, RecipeLifecycle.Approved, Now);
        recipe.Publish(compilation, "publisher", "verified", Now);
        if (isDefault)
        {
            recipe.SetDefault(true, Now);
        }
        return recipe;
    }
}
