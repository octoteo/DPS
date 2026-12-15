using Domec.DPS.Application.Pallets;
using Domec.DPS.Domain.Common;
using Domec.DPS.Domain.Pallets;
using Domec.DPS.Domain.Production;

namespace Domec.DPS.Runtime.Commands;

/// <summary>
/// 生产管理与托盘管理联动校验及快照构建辅助类。
/// </summary>
internal static class PalletBindingHelper
{
    public static async ValueTask<PalletCyclePalletSnapshot> RequireActivePalletSnapshotAsync(
        IPalletRepository palletRepository,
        Guid? palletId,
        CancellationToken cancellationToken,
        string actionLabel = "开工")
    {
        if (palletId is null || palletId == Guid.Empty)
        {
            throw new DomainRuleException(
                "ActivePalletRequiredForStart",
                $"{actionLabel}前必须从「托盘管理」中选中一个启用状态的托盘。");
        }

        var pallet = await palletRepository.FindAsync(palletId.Value, cancellationToken).ConfigureAwait(false);
        if (pallet is null || pallet.Status != PalletStatus.Active)
        {
            throw new DomainRuleException(
                "ActivePalletRequiredForStart",
                $"所选托盘不存在或未启用，请在「托盘管理」中确认后再{actionLabel}。");
        }

        return ToSnapshot(pallet);
    }

    public static async ValueTask EnsureOptionalActivePalletAsync(
        IPalletRepository? palletRepository,
        Guid? palletId,
        CancellationToken cancellationToken)
    {
        if (palletRepository is null || palletId is null || palletId == Guid.Empty)
        {
            return;
        }

        var pallet = await palletRepository.FindAsync(palletId.Value, cancellationToken).ConfigureAwait(false);
        if (pallet is null || pallet.Status != PalletStatus.Active)
        {
            throw new DomainRuleException(
                "InvalidStationPalletSelection",
                "所选托盘不存在或未启用，请在「托盘管理」中启用后再关联。");
        }
    }

    public static async ValueTask<PalletCyclePalletSnapshot?> ResolveOptionalActivePalletSnapshotAsync(
        IPalletRepository? palletRepository,
        Guid? palletId,
        CancellationToken cancellationToken)
    {
        if (palletRepository is null || palletId is null || palletId == Guid.Empty)
        {
            return null;
        }

        var pallet = await palletRepository.FindAsync(palletId.Value, cancellationToken).ConfigureAwait(false);
        return pallet is not null && pallet.Status == PalletStatus.Active
            ? ToSnapshot(pallet)
            : null;
    }

    private static PalletCyclePalletSnapshot ToSnapshot(Pallet pallet) => new(
        pallet.Id,
        pallet.Code,
        pallet.Name,
        pallet.LengthMm,
        pallet.WidthMm,
        pallet.HeightMm,
        pallet.MaxLoadKg);
}
