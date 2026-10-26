namespace Domec.DPS.Domain.Recipes;

/// <summary>
/// 码垛配方自适应多维特征匹配器。
/// 依据 MaterialCode + (Length, Width, Height) + IsDefault 唯一确定最优适用配方。
/// </summary>
public static class AdaptiveRecipeResolver
{
    /// <summary>
    /// 从已发布的候选配方集合中，基于外箱几何尺寸（长、宽、高）与默认配方标记自适应挑选最匹配配方。
    /// 匹配规则：
    /// 1. 若提供了目标外箱几何尺寸（>0），优先在包装物料尺寸（LengthMm, WidthMm, HeightMm）全等匹配的配方中选择；
    /// 2. 在匹配集合（或无精确几何尺寸时全量已发布集合）内，优先挑选标记为默认配方（IsDefault == true）的版本；
    /// 3. 若默认状态一致，挑选修订版本号（Revision）最高的版本；
    /// 4. 若无精确尺寸匹配项，自适应回退到默认配方，再回退最高修订版本。
    /// </summary>
    public static RecipeVersion? SelectBestRecipe(
        IEnumerable<RecipeVersion> recipes,
        decimal? targetLengthMm = null,
        decimal? targetWidthMm = null,
        decimal? targetHeightMm = null)
    {
        ArgumentNullException.ThrowIfNull(recipes);

        var published = recipes.Where(r => r.Lifecycle == RecipeLifecycle.Published).ToList();
        if (published.Count == 0)
        {
            return null;
        }

        // 1. 若具备几何外箱尺寸，尝试精确匹配包装物料尺寸
        if (targetLengthMm > 0 && targetWidthMm > 0 && targetHeightMm > 0)
        {
            var dimMatches = published.Where(r =>
                r.Publication?.Dependencies.PackagingMaterial is { } pkg &&
                pkg.LengthMm == targetLengthMm &&
                pkg.WidthMm == targetWidthMm &&
                pkg.HeightMm == targetHeightMm).ToList();

            if (dimMatches.Count > 0)
            {
                return dimMatches
                    .OrderByDescending(r => r.IsDefault)
                    .ThenByDescending(r => r.Revision)
                    .FirstOrDefault();
            }
        }

        // 2. 无法精确匹配几何尺寸或未提供尺寸时，自适应回退到默认配方，再回退最高修订版本
        return published
            .OrderByDescending(r => r.IsDefault)
            .ThenByDescending(r => r.Revision)
            .FirstOrDefault();
    }
}
