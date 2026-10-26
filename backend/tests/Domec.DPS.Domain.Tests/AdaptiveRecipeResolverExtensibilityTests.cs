using Domec.DPS.Domain.Common;
using Domec.DPS.Domain.Recipes;
using Xunit;

namespace Domec.DPS.Domain.Tests;

/// <summary>
/// Feature 9: 自适应配方匹配器几何容差、90° 旋转等价与规则链扩展性测试套件。
/// </summary>
public sealed class AdaptiveRecipeResolverExtensibilityTests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 26, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public void SelectBestRecipe_WhenDimensionsExactlyMatch_SelectsRecipe()
    {
        var finishedId = Guid.NewGuid();
        var packagingId = Guid.NewGuid();
        var recipe = CreateRecipe("RCP-EXACT", finishedId, packagingId, length: 400, width: 300, height: 250);

        var matched = AdaptiveRecipeResolver.SelectBestRecipe(
            [recipe],
            targetLengthMm: 400,
            targetWidthMm: 300,
            targetHeightMm: 250);

        Assert.NotNull(matched);
        Assert.Equal("RCP-EXACT", matched!.Definition.Code);
    }

    [Theory]
    [InlineData(405, 305, 255)] // 正上限 +5mm
    [InlineData(395, 295, 245)] // 负下限 -5mm
    [InlineData(403, 298, 251)] // 混合微小形变
    public void SelectBestRecipe_Within5mmTolerance_MatchesSuccessfully(decimal l, decimal w, decimal h)
    {
        var finishedId = Guid.NewGuid();
        var packagingId = Guid.NewGuid();
        var recipe = CreateRecipe("RCP-TOLERANCE", finishedId, packagingId, length: 400, width: 300, height: 250, isDefault: false);
        var fallbackDefault = CreateRecipe("RCP-DEFAULT", finishedId, packagingId, length: 600, width: 400, height: 300, isDefault: true);

        var matched = AdaptiveRecipeResolver.SelectBestRecipe(
            [recipe, fallbackDefault],
            targetLengthMm: l,
            targetWidthMm: w,
            targetHeightMm: h);

        Assert.NotNull(matched);
        Assert.Equal("RCP-TOLERANCE", matched!.Definition.Code);
    }

    [Fact]
    public void SelectBestRecipe_Exceeds5mmTolerance_FallsBackToDefault()
    {
        var finishedId = Guid.NewGuid();
        var packagingId = Guid.NewGuid();
        // 标称 400x300x250
        var recipe = CreateRecipe("RCP-TOLERANCE", finishedId, packagingId, length: 400, width: 300, height: 250, isDefault: false);
        var fallbackDefault = CreateRecipe("RCP-DEFAULT", finishedId, packagingId, length: 600, width: 400, height: 300, isDefault: true);

        // 长度偏差 +5.1mm 超出默认 ±5mm 容差
        var matched = AdaptiveRecipeResolver.SelectBestRecipe(
            [recipe, fallbackDefault],
            targetLengthMm: 405.1m,
            targetWidthMm: 300,
            targetHeightMm: 250);

        Assert.NotNull(matched);
        Assert.Equal("RCP-DEFAULT", matched!.Definition.Code);
    }

    [Fact]
    public void SelectBestRecipe_Rotated90Degrees_MatchesOrthogonally()
    {
        var finishedId = Guid.NewGuid();
        var packagingId = Guid.NewGuid();
        // 标称 长 400, 宽 300, 高 250
        var recipe = CreateRecipe("RCP-ROTATED", finishedId, packagingId, length: 400, width: 300, height: 250, isDefault: false);
        var fallbackDefault = CreateRecipe("RCP-DEFAULT", finishedId, packagingId, length: 500, width: 350, height: 200, isDefault: true);

        // 纸箱在辊筒上旋转 90° 进料：读取长为 300, 宽为 400, 高保持 250
        var matched = AdaptiveRecipeResolver.SelectBestRecipe(
            [recipe, fallbackDefault],
            targetLengthMm: 300,
            targetWidthMm: 400,
            targetHeightMm: 250);

        Assert.NotNull(matched);
        Assert.Equal("RCP-ROTATED", matched!.Definition.Code);
    }

    [Fact]
    public void SelectBestRecipe_Rotated90Degrees_WithTolerance_MatchesSuccessfully()
    {
        var finishedId = Guid.NewGuid();
        var packagingId = Guid.NewGuid();
        var recipe = CreateRecipe("RCP-ROT-TOL", finishedId, packagingId, length: 400, width: 300, height: 250, isDefault: false);
        var fallbackDefault = CreateRecipe("RCP-DEFAULT", finishedId, packagingId, length: 500, width: 350, height: 200, isDefault: true);

        // 旋转 90° 进料（长宽互换）并伴随 ±3mm 测量误差：长 303, 宽 397, 高 252
        var matched = AdaptiveRecipeResolver.SelectBestRecipe(
            [recipe, fallbackDefault],
            targetLengthMm: 303,
            targetWidthMm: 397,
            targetHeightMm: 252);

        Assert.NotNull(matched);
        Assert.Equal("RCP-ROT-TOL", matched!.Definition.Code);
    }

    [Fact]
    public void SelectBestRecipe_MultipleToleranceCandidates_SelectsMinimalManhattanDeviation()
    {
        var finishedId = Guid.NewGuid();
        var packagingId = Guid.NewGuid();
        // 候选 1：400x300x250 (标称与测量 401x299x250 的曼哈顿偏差为 1+1+0 = 2mm)
        var recipeCloser = CreateRecipe("RCP-CLOSER", finishedId, packagingId, length: 400, width: 300, height: 250, isDefault: false, revision: 1);
        // 候选 2：404x296x250 (标称与测量 401x299x250 的曼哈顿偏差为 3+3+0 = 6mm)
        var recipeFarther = CreateRecipe("RCP-FARTHER", finishedId, packagingId, length: 404, width: 296, height: 250, isDefault: false, revision: 2);

        var recipes = new[] { recipeFarther, recipeCloser };

        var matched = AdaptiveRecipeResolver.SelectBestRecipe(
            recipes,
            targetLengthMm: 401,
            targetWidthMm: 299,
            targetHeightMm: 250);

        Assert.NotNull(matched);
        // 尽管 recipeFarther 修订号更高，但由于几何偏差更大，得分更低，应优先优选几何最贴合的 recipeCloser
        Assert.Equal("RCP-CLOSER", matched!.Definition.Code);
    }

    [Fact]
    public void Resolve_WhenHorizontalRotationDisabled_RejectsRotatedInput()
    {
        var finishedId = Guid.NewGuid();
        var packagingId = Guid.NewGuid();
        var recipe = CreateRecipe("RCP-NOROTATE", finishedId, packagingId, length: 400, width: 300, height: 250, isDefault: false);
        var fallbackDefault = CreateRecipe("RCP-DEFAULT", finishedId, packagingId, length: 500, width: 350, height: 200, isDefault: true);

        // 上下文中明确禁用 90° 旋转匹配
        var context = RecipeMatchingContext.FromDimensions(
            lengthMm: 300,
            widthMm: 400,
            heightMm: 250,
            toleranceMm: 5.0m,
            allowHorizontalRotation: false,
            fallbackToDefaultIfNoMatch: true);

        var matched = AdaptiveRecipeResolver.Default.Resolve([recipe, fallbackDefault], context);

        Assert.NotNull(matched);
        // 禁用旋转后，300x400 无法直接匹配 400x300，回退默认配方
        Assert.Equal("RCP-DEFAULT", matched!.Definition.Code);
    }

    [Fact]
    public void CustomRuleChain_CanInjectDomainConstraints()
    {
        var finishedId = Guid.NewGuid();
        var packagingId = Guid.NewGuid();
        var recipe1 = CreateRecipe("RCP-ALLOWED", finishedId, packagingId, length: 400, width: 300, height: 250);
        var recipe2 = CreateRecipe("RCP-BLOCKED", finishedId, packagingId, length: 400, width: 300, height: 250);

        // 注入自定义工况规则：例如禁止选 RCP-BLOCKED
        var customRule = new SpecificCodeFilterRule("RCP-BLOCKED");
        var customResolver = new AdaptiveRecipeResolver([
            new GeometricToleranceAndRotationRule(),
            customRule
        ]);

        var context = RecipeMatchingContext.FromDimensions(400, 300, 250, fallbackToDefaultIfNoMatch: false);
        var matched = customResolver.Resolve([recipe2, recipe1], context);

        Assert.NotNull(matched);
        Assert.Equal("RCP-ALLOWED", matched!.Definition.Code);
    }

    private static RecipeVersion CreateRecipe(
        string code,
        Guid finishedGoodId,
        Guid packagingMaterialId,
        decimal length,
        decimal width,
        decimal height,
        bool isDefault = false,
        int revision = 1)
    {
        var definition = new RecipeDefinition(
            code, code, finishedGoodId, packagingMaterialId, 10m,
            [new LayerPattern("A", [new BoxPlacement(Guid.NewGuid(), 1, 700, 600, BoxRotation.Deg0, "Front")])],
            new LayerRule(LayerRuleKind.SinglePatternRepeat, "A", null, 1));
        var dependencies = new RecipeDependencySnapshot(
            new MaterialRevisionSnapshot(finishedGoodId, 1, "FG-01", "Finished", "FinishedGoods", "Active"),
            new PackagingMaterialRevisionSnapshot(packagingMaterialId, 1, "PKG-01", "Carton", "Packaging", "Active", (int)length, (int)width, (int)height, true),
            new CapabilityRevisionSnapshot(Guid.NewGuid(), 1, 1, "AxisLocked", 1, 1000, 1, 1000, 1, 1000));
        var constraints = new RecipeSiteConstraints(
            "gripper-rules/1", ["Front"], 0.5m, 500m,
            new PalletSpecificationSnapshot("pallet/1", 1400, 1200, 3000, 2000), 0m);
        var compilation = RecipeCompiler.Compile(definition, dependencies, constraints, RecipeGeometry.RuleSetVersion);
        var recipe = RecipeVersion.CreateDraft(Guid.NewGuid(), Guid.NewGuid(), revision, definition, "engineer", Now);
        recipe.SaveDraft(definition, RecipeLifecycle.ReviewReady, Now);
        recipe.SaveDraft(definition, RecipeLifecycle.Approved, Now);
        recipe.Publish(compilation, "publisher", "verified", Now);
        if (isDefault)
        {
            recipe.SetDefault(true, Now);
        }
        return recipe;
    }

    private sealed class SpecificCodeFilterRule(string blockedCode) : IRecipeMatchingRule
    {
        public int Priority => 50;
        public string Name => "特定配方阻断规则";

        public RecipeMatchResult Evaluate(RecipeVersion recipe, RecipeMatchingContext context)
        {
            if (recipe.Definition.Code == blockedCode)
            {
                return RecipeMatchResult.Reject(Name, $"显式阻断配方: {blockedCode}");
            }
            return RecipeMatchResult.Pass(Name, 1.0m, 0m);
        }
    }
}
