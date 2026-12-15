namespace Domec.DPS.Tools.RecipeDependencyRepair;

/// <summary>
/// 导入脚本生成的配方依赖修复计划（只读意图，不代表已写入配方）。
/// </summary>
public sealed record RecipeRepairPlan(
    int SchemaVersion,
    IReadOnlyList<RecipeRepairPlanEntry> Recipes);

public sealed record RecipeRepairPlanEntry(
    string RecipeVersionId,
    string? RecipeId,
    long? Revision,
    string? Code,
    string? Lifecycle,
    string TargetFinishedMaterialId,
    string TargetPackagingMaterialId,
    string? Reason);

public sealed record RecipeDependencyFinding(
    Guid RecipeVersionId,
    Guid RecipeId,
    long Revision,
    string Code,
    long Version,
    bool IsPublished,
    bool IsLatestRevision,
    bool MakeDefault,
    IReadOnlyList<string> Reasons,
    Guid ColumnFinishedMaterialId,
    Guid ColumnPackagingMaterialId,
    Guid DefinitionFinishedMaterialId,
    Guid DefinitionPackagingMaterialId,
    string? PublicationContentHash,
    string? RowContentHash);

public sealed record RecipeRepairOutcome(
    Guid SourceRecipeVersionId,
    Guid RecipeId,
    long SourceRevision,
    string Code,
    string Status,
    Guid? NewRecipeVersionId,
    long? NewRevision,
    string? ContentHash,
    IReadOnlyList<string> Reasons,
    string? Message);
