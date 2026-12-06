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
    string? LockedMaterialCode)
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
        return this with { ZoneName = zone, LockedMaterialCode = DispatchMode == PalletDispatchMode.Locked ? material : null };
    }
}

public sealed record PalletCycleMaterial(Guid? Id, string Code, string? Name);
