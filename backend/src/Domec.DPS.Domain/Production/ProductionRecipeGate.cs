using Domec.DPS.Domain.Common;
using Domec.DPS.Domain.Recipes;

namespace Domec.DPS.Domain.Production;

/// <summary>
/// 生产配方准入判定（单一事实来源）。
///
/// 存在理由（Why）：此前「可开单成品下拉」只按 BOM 包装物料是否存在已发布配方来筛选，
/// 而「开工命令」还要做几何匹配、最优配方选择与箱规一致性校验。两套规则不一致会导致：
/// 1. 下拉里选得到的成品，提交开单时被拒绝；
/// 2. 下拉显示的配方编码与最终实际采用的配方不同。
///
/// 因此把判定逻辑收敛到这里，由候选查询与开工命令共同调用，保证「列出的必然能开单」。
/// </summary>
public static class ProductionRecipeGate
{
    /// <summary>通用失败码：无可用配方、几何不匹配或箱规不一致。</summary>
    public const string DefaultFailureCode = "PublishedRecipeRequiredForProduction";

    /// <summary>
    /// 在给定已发布配方集合中，为指定 BOM 解析出可用于生产的配方快照。
    /// </summary>
    /// <param name="publishedRecipes">该 BOM 包装物料下的全部已发布配方。</param>
    /// <param name="bomPackagingMaterialId">BOM 指向的包装物料。</param>
    /// <param name="bomLengthMm">BOM 包装长度（mm）。</param>
    /// <param name="bomWidthMm">BOM 包装宽度（mm）。</param>
    /// <param name="bomHeightMm">BOM 包装高度（mm）。</param>
    /// <param name="failureCode">
    /// 解析失败时的失败码。若失败源自配方自身的领域规则（如规则集版本过期），
    /// 则原样透传该领域异常码，避免把「配方需重新验证」错误地统一成「缺少配方」，
    /// 从而保住操作员可执行的处置指引。
    /// </param>
    /// <param name="failureReason">解析失败时的中文原因，用于区分「无配方」与「箱规不符」。</param>
    /// <returns>可用于生产的配方快照；不可用时为 <c>null</c>。</returns>
    public static RecipeProductionSnapshot? TryResolve(
        IEnumerable<RecipeVersion> publishedRecipes,
        Guid bomPackagingMaterialId,
        decimal? bomLengthMm,
        decimal? bomWidthMm,
        decimal? bomHeightMm,
        out string failureCode,
        out string failureReason)
    {
        ArgumentNullException.ThrowIfNull(publishedRecipes);

        var published = publishedRecipes as IReadOnlyList<RecipeVersion> ?? [.. publishedRecipes];
        if (published.Count == 0)
        {
            failureCode = DefaultFailureCode;
            failureReason = "该包装规格尚无已发布配方。";
            return null;
        }

        // 与开工完全一致的几何匹配与多候选优选（容差 ±5mm、允许水平 90° 旋转）。
        var selected = AdaptiveRecipeResolver.SelectBestRecipe(
            published, bomLengthMm, bomWidthMm, bomHeightMm);
        if (selected is null)
        {
            failureCode = DefaultFailureCode;
            failureReason = "已发布配方的箱规与包装清单不一致。";
            return null;
        }

        RecipeProductionSnapshot snapshot;
        try
        {
            snapshot = RecipeProductionSnapshot.Capture(selected);
        }
        catch (DomainRuleException exception)
        {
            // 配方虽已发布但缺少固化垛型/内容哈希，或发布规则集已过期，属于不可用于生产的脏数据。
            // 此处必须透传原始领域码：例如 RecipeRuleSetRevalidationRequired 会告诉操作员
            // 「创建新修订并重新发布」；若压成 PublishedRecipeRequiredForProduction，
            // 操作员会误以为配方不存在，实际是配方需要重新验证。
            failureCode = exception.Code;
            failureReason = exception.Message;
            return null;
        }

        // 箱规一致性：配方快照声明的包装物料与三维尺寸必须与 BOM 完全一致。
        // 几何匹配允许 ±5mm 容差，但实际投产必须严格相等，否则实物箱型与配方不符。
        if (snapshot.PackagingMaterialId != bomPackagingMaterialId ||
            snapshot.PackagingMaterialLengthMm != bomLengthMm ||
            snapshot.PackagingMaterialWidthMm != bomWidthMm ||
            snapshot.PackagingMaterialHeightMm != bomHeightMm)
        {
            failureCode = DefaultFailureCode;
            failureReason = "已发布配方的箱规与包装清单不一致。";
            return null;
        }

        failureCode = string.Empty;
        failureReason = string.Empty;
        return snapshot;
    }
}
