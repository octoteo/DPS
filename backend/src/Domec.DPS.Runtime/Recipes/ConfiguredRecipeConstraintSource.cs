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
        var pallet = value.PalletSpecification;
        return value.GripperAndLabelRulesVersion is not null &&
            value.MinimumBoxGapMm is >= 0 and <= 500 &&
            value.MinimumSupportRatio is not null &&
            value.MaximumCenterOfMassOffsetMm is not null &&
            pallet?.Version is not null &&
            pallet.UsableLengthMm is not null &&
            pallet.UsableWidthMm is not null &&
            pallet.MaximumHeightMm is not null &&
            pallet.MaximumLoadKg is not null;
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
                pallet.MaximumLoadKg!.Value), value.MinimumBoxGapMm));
    }
}
