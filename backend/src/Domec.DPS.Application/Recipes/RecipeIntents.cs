using Domec.DPS.Domain.Recipes;

namespace Domec.DPS.Application.Recipes;

public sealed record RecipeSaveDraftIntent(
    Guid? RecipeVersionId,
    Guid? RecipeId,
    RecipeLifecycle Lifecycle,
    string Code,
    string Name,
    Guid FinishedMaterialId,
    Guid PackagingMaterialId,
    decimal? NominalPackedUnitWeightKg,
    IReadOnlyList<LayerPattern> Patterns,
    LayerRule LayerRule)
{
    public RecipeDefinition ToDefinition() => new(
        Code,
        Name,
        FinishedMaterialId,
        PackagingMaterialId,
        NominalPackedUnitWeightKg,
        Patterns,
        LayerRule);
}

public sealed record RecipeCreateRevisionIntent(Guid SourceRecipeVersionId);

public sealed record RecipePublishIntent(Guid RecipeVersionId);
