using Domec.DPS.Application.Recipes;
using Domec.DPS.Domain.Recipes;
using Microsoft.Extensions.Options;

namespace Domec.DPS.Runtime.Recipes;

/// <summary>
/// 配方编译用的现场约束源。默认 Unconfigured（fail-closed：SITE-008/SITE-009
/// 使配方保持 NotEvaluated，不能投产）；部署侧可经
/// Recipes:SiteConstraints 配置节显式提供已冻结的现场约束
/// （本地产线仿真用）。未配置 PalletSpecification 时仍视为 Unconfigured。
/// </summary>
public sealed class RecipeSiteConstraintsOptions
{
    public const string SectionName = "Recipes:SiteConstraints";

    public string? GripperAndLabelRulesVersion { get; set; }

    public IReadOnlyList<string>? AllowedLabelFaces { get; set; }

    public decimal? MinimumSupportRatio { get; set; }

    public decimal? MinimumBoxGapMm { get; set; }

    public decimal? MaximumCenterOfMassOffsetMm { get; set; }

    /// <summary>现场允许的满箱标称毛重上限（kg），默认取最新确认的 29kg。</summary>
    public decimal? MaximumCartonWeightKg { get; set; } = 29m;

    public PalletSpecificationOptions? PalletSpecification { get; set; }

    public sealed class PalletSpecificationOptions
    {
        public string? Version { get; set; }
        public decimal? UsableLengthMm { get; set; }
        public decimal? UsableWidthMm { get; set; }
        public decimal? MaximumHeightMm { get; set; }
        public decimal? MaximumLoadKg { get; set; }
    }
}

internal sealed class ConfiguredRecipeConstraintSource(
    IOptions<RecipeSiteConstraintsOptions> options) : IRecipeConstraintSource
{
    public static bool IsConfigured(RecipeSiteConstraintsOptions value)
    {
        // 托盘规格不再由配置提供（改读托盘主数据），此处仅校验核心工艺约束。
        return PalletBackedRecipeConstraintSource.IsCoreConstraintsConfigured(value);
    }

    public ValueTask<RecipeSiteConstraints> ReadAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var value = options.Value;
        if (!IsConfigured(value))
        {
            return ValueTask.FromResult(RecipeSiteConstraints.Unconfigured);
        }
        var pallet = value.PalletSpecification!;
        return ValueTask.FromResult(new RecipeSiteConstraints(
            value.GripperAndLabelRulesVersion,
            value.AllowedLabelFaces ?? [],
            value.MinimumSupportRatio,
            value.MaximumCenterOfMassOffsetMm,
            new PalletSpecificationSnapshot(
                pallet.Version!,
                pallet.UsableLengthMm!.Value,
                pallet.UsableWidthMm!.Value,
                pallet.MaximumHeightMm!.Value,
                pallet.MaximumLoadKg!.Value), value.MinimumBoxGapMm, value.MaximumCartonWeightKg));
    }
}
