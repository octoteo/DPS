namespace Domec.DPS.Domain.Recipes;

/// <summary>
/// 物理外箱几何尺寸容差与水平 90° 旋转等价性匹配规则。
/// 默认优先级 Priority = 100。
/// 支持配置尺寸公差（默认 ±5mm）、水平 90° 旋转等价（长宽互换）以及曼哈顿距离偏差评分。
/// </summary>
public sealed class GeometricToleranceAndRotationRule : IRecipeMatchingRule
{
    public int Priority => 100;
    public string Name => "几何尺寸容差与旋转等价规则";

    public RecipeMatchResult Evaluate(RecipeVersion recipe, RecipeMatchingContext context)
    {
        ArgumentNullException.ThrowIfNull(recipe);
        ArgumentNullException.ThrowIfNull(context);

        // 若未提供有效三维目标尺寸，中立放行
        if (!context.HasTargetDimensions)
        {
            return RecipeMatchResult.Neutral(Name, "未指定目标测量几何尺寸，中立跳过几何检验");
        }

        var packaging = recipe.Publication?.Dependencies.PackagingMaterial;
        if (packaging is null)
        {
            return RecipeMatchResult.Reject(Name, "配方未定义关联包装物料规格或未发布编译产物");
        }

        var targetL = context.TargetLengthMm!.Value;
        var targetW = context.TargetWidthMm!.Value;
        var targetH = context.TargetHeightMm!.Value;
        var tolerance = Math.Max(0m, context.ToleranceMm);

        var rL = packaging.LengthMm;
        var rW = packaging.WidthMm;
        var rH = packaging.HeightMm;

        // 1. 高度刚性判定（高度不可旋转互换）
        var diffH = Math.Abs(rH - targetH);
        if (diffH > tolerance)
        {
            return RecipeMatchResult.Reject(Name, $"高度偏差 {diffH:F1}mm 超出允许容差 ±{tolerance:F1}mm (标称: {rH}mm, 实测: {targetH}mm)");
        }

        // 2. 直接对齐几何判定（0°/180°）
        var diffLDirect = Math.Abs(rL - targetL);
        var diffWDirect = Math.Abs(rW - targetW);
        var directMatch = diffLDirect <= tolerance && diffWDirect <= tolerance;

        // 3. 水平 90° 旋转对齐几何判定（90°/270°，长宽互换）
        var diffLRotated = Math.Abs(rL - targetW);
        var diffWRotated = Math.Abs(rW - targetL);
        var rotatedMatch = context.AllowHorizontalRotation && (diffLRotated <= tolerance && diffWRotated <= tolerance);

        if (!directMatch && !rotatedMatch)
        {
            return RecipeMatchResult.Reject(Name, $"长宽尺寸超出容差 ±{tolerance:F1}mm (标称: {rL}x{rW}mm, 实测: {targetL}x{targetW}mm, 允许旋转: {context.AllowHorizontalRotation})");
        }

        // 4. 计算有效最小曼哈顿距离偏差 (L1 Norm)
        decimal minDeviation;
        string matchDesc;
        if (directMatch && rotatedMatch)
        {
            var directDev = diffLDirect + diffWDirect + diffH;
            var rotatedDev = diffLRotated + diffWRotated + diffH;
            if (directDev <= rotatedDev)
            {
                minDeviation = directDev;
                matchDesc = "直接对齐匹配";
            }
            else
            {
                minDeviation = rotatedDev;
                matchDesc = "水平90°旋转对齐匹配";
            }
        }
        else if (directMatch)
        {
            minDeviation = diffLDirect + diffWDirect + diffH;
            matchDesc = "直接对齐匹配";
        }
        else
        {
            minDeviation = diffLRotated + diffWRotated + diffH;
            matchDesc = "水平90°旋转对齐匹配";
        }

        // 5. 归一化评分计算：最大理论偏差为 3 * tolerance
        var maxDev = 3m * tolerance;
        var score = maxDev > 0m
            ? Math.Clamp(1.0m - (minDeviation / (maxDev + 0.0001m)), 0m, 1.0m)
            : (minDeviation == 0m ? 1.0m : 0m);

        return RecipeMatchResult.Pass(Name, score, minDeviation, matchDesc);
    }
}
