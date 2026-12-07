using Domec.DPS.Domain.Common;

namespace Domec.DPS.Domain.Production;

public enum PalletRouteDomain { Upper, Lower, ManualOrAgv }

public enum PalletDispatchMode { Auto, Locked }

public sealed record PalletStationConfiguration(
    PalletRouteDomain RouteDomain,
    string ZoneName,
    int DisplayOrder,
    int? PlcIndex,
    bool IsEnabled,
    PalletDispatchMode DispatchMode,
    string? LockedMaterialCode,
    Guid? PalletId = null)
{
    public PalletStationConfiguration Normalize()
    {
        var zone = ZoneName?.Trim();
        var material = LockedMaterialCode?.Trim();
        if (zone is null or { Length: 0 or > 64 } || DisplayOrder < 0 ||
            !Enum.IsDefined(RouteDomain) || !Enum.IsDefined(DispatchMode))
        {
            throw new DomainRuleException("InvalidStationConfiguration", "请填写有效的工区、执行域、排序和调度模式。");
        }
        if (DispatchMode == PalletDispatchMode.Locked && material is null or { Length: 0 or > 128 })
        {
            throw new DomainRuleException("LockedMaterialRequired", "锁定调度需要指定有效的成品物料编码。");
        }
        var normalizedPalletId = PalletId == Guid.Empty ? null : PalletId;
        return this with
        {
            ZoneName = zone,
            LockedMaterialCode = DispatchMode == PalletDispatchMode.Locked ? material : null,
            PalletId = normalizedPalletId,
        };
    }
}

public sealed record PalletCycleMaterial(Guid? Id, string Code, string? Name);

/// <summary>
/// 托盘周期固化绑定的托盘主数据快照。
/// </summary>
public sealed record PalletCyclePalletSnapshot(
    Guid? PalletId,
    string Code,
    string Name,
    decimal? LengthMm,
    decimal? WidthMm,
    decimal? HeightMm,
    decimal? MaxLoadKg);

/// <summary>
/// 工位当前关联的托盘主数据投影（用于生产管理展示与自动开工继承）。
/// </summary>
public sealed record PalletStationPalletBinding(
    Guid PalletId,
    string Code,
    string Name,
    string Area,
    decimal? LengthMm,
    decimal? WidthMm,
    decimal? HeightMm,
    decimal? MaxLoadKg);
