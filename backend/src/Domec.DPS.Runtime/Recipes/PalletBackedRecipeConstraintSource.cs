using Domec.DPS.Application.Pallets;
using Domec.DPS.Application.Recipes;
using Domec.DPS.Domain.Pallets;
using Domec.DPS.Domain.Recipes;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Domec.DPS.Runtime.Recipes;

/// <summary>
/// 以托盘主数据为权威来源的配方现场约束源。
///
/// 与 <see cref="ConfiguredRecipeConstraintSource"/> 的差异：托盘规格
/// （可用长、可用宽、码垛限高、最大载重）不再取自 appsettings，而是取自
/// <c>pallets</c> 表中启用状态的托盘。夹爪、标签朝向、支撑比、质心偏移与
/// 箱间距等工艺约束仍来自配置节。
///
/// 基准托盘规则（方案 C）：
/// 配方编译器只接受单一全局托盘规格（<see cref="IRecipeConstraintSource.ReadAsync"/>
/// 无托盘参数，配方实体也不绑定托盘）。因此要求全部启用托盘的几何与承载规格
/// 完全一致；只要存在不一致或缺少启用托盘，即返回 Unconfigured，
/// 由配方编译器以 SITE-009 fail-closed，避免基准静默漂移导致配方无故失效。
/// </summary>
internal sealed partial class PalletBackedRecipeConstraintSource(
    IPalletRepository palletRepository,
    IOptions<RecipeSiteConstraintsOptions> options,
    ILogger<PalletBackedRecipeConstraintSource> logger) : IRecipeConstraintSource
{
    /// <summary>
    /// 判断配置节是否已提供除托盘规格外的核心工艺约束。
    /// 托盘规格不在此校验，改由托盘主数据判定。
    /// </summary>
    public static bool IsCoreConstraintsConfigured(RecipeSiteConstraintsOptions value) =>
        value.GripperAndLabelRulesVersion is not null &&
        value.MinimumBoxGapMm is >= 0 and <= 500 &&
        value.MaximumCartonWeightKg is > 0 and <= 10000 &&
        value.MinimumSupportRatio is not null &&
        value.MaximumCenterOfMassOffsetMm is not null;

    public async ValueTask<RecipeSiteConstraints> ReadAsync(CancellationToken cancellationToken)
    {
        var config = options.Value;
        if (!IsCoreConstraintsConfigured(config))
        {
            return RecipeSiteConstraints.Unconfigured;
        }

        var actives = await palletRepository.ReadActiveAsync(cancellationToken).ConfigureAwait(false);
        if (actives.Count == 0)
        {
            LogNoActivePallet(logger);
            return RecipeSiteConstraints.Unconfigured;
        }

        var baseline = actives[0];
        if (!IsSpecificationComplete(baseline))
        {
            LogPalletSpecIncomplete(logger, baseline.Code);
            return RecipeSiteConstraints.Unconfigured;
        }

        foreach (var pallet in actives.Skip(1))
        {
            if (!IsSpecificationComplete(pallet))
            {
                LogPalletSpecIncomplete(logger, pallet.Code);
                return RecipeSiteConstraints.Unconfigured;
            }

            if (!HasSameSpecification(baseline, pallet))
            {
                LogSpecificationMismatch(
                    logger,
                    pallet.Code,
                    baseline.Code,
                    $"{baseline.LengthMm}x{baseline.WidthMm}x{baseline.MaxStackHeightMm}/{baseline.MaxLoadKg}kg",
                    $"{pallet.LengthMm}x{pallet.WidthMm}x{pallet.MaxStackHeightMm}/{pallet.MaxLoadKg}kg");
                return RecipeSiteConstraints.Unconfigured;
            }
        }

        return new RecipeSiteConstraints(
            config.GripperAndLabelRulesVersion,
            config.AllowedLabelFaces ?? [],
            config.MinimumSupportRatio,
            config.MaximumCenterOfMassOffsetMm,
            new PalletSpecificationSnapshot(
                // 版本号随基准托盘修订号演进，使内容哈希能感知托盘规格变更。
                $"pallet-unified-r{baseline.Version}",
                baseline.LengthMm!.Value,
                baseline.WidthMm!.Value,
                baseline.MaxStackHeightMm!.Value,
                baseline.MaxLoadKg!.Value),
            config.MinimumBoxGapMm,
            config.MaximumCartonWeightKg);
    }

    /// <summary>四项规格必须齐备，否则无法作为编译基准。</summary>
    private static bool IsSpecificationComplete(Pallet pallet) =>
        pallet.LengthMm is not null &&
        pallet.WidthMm is not null &&
        pallet.MaxStackHeightMm is not null &&
        pallet.MaxLoadKg is not null;

    /// <summary>方案 C：几何与承载四项必须完全一致。</summary>
    private static bool HasSameSpecification(Pallet a, Pallet b) =>
        a.LengthMm == b.LengthMm &&
        a.WidthMm == b.WidthMm &&
        a.MaxStackHeightMm == b.MaxStackHeightMm &&
        a.MaxLoadKg == b.MaxLoadKg;

    [LoggerMessage(
        EventId = 5101,
        Level = LogLevel.Warning,
        Message = "配方编译 fail-closed：当前没有启用状态的托盘，无法确定托盘基准规格。")]
    private static partial void LogNoActivePallet(ILogger logger);

    [LoggerMessage(
        EventId = 5102,
        Level = LogLevel.Warning,
        Message = "配方编译 fail-closed：托盘 {Code} 缺少完整规格（长/宽/码垛限高/载重）。")]
    private static partial void LogPalletSpecIncomplete(ILogger logger, string code);

    [LoggerMessage(
        EventId = 5103,
        Level = LogLevel.Error,
        Message = "配方编译 fail-closed：启用托盘规格不统一，{Code}({Current}) 与基准 {BaselineCode}({Baseline}) 不一致。")]
    private static partial void LogSpecificationMismatch(
        ILogger logger,
        string code,
        string baselineCode,
        string current,
        string baseline);
}
