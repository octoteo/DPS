using Domec.DPS.Domain.Production;

namespace Domec.DPS.Application.Production;

public sealed record StationConfigIntent(
    string PalletStationId,
    PalletRouteDomain RouteDomain,
    string ZoneName,
    int DisplayOrder,
    bool IsEnabled,
    PalletDispatchMode DispatchMode,
    string? LockedMaterialCode,
    Guid? PalletId = null)
{
    public PalletStationConfiguration Configuration(int? plcIndex) =>
        new(RouteDomain, ZoneName, DisplayOrder, plcIndex, IsEnabled, DispatchMode, LockedMaterialCode, PalletId);
}

public sealed record StationSetPalletPresenceIntent(string PalletStationId, bool IsPalletPresent, Guid? PalletId = null);

public sealed record PalletStartCycleIntent(string PalletStationId, string FinishedMaterialCode, Guid? PalletId = null);

public sealed record PalletRequestClearIntent(string PalletStationId);

public sealed record PalletConfirmClearedIntent(
    string PalletStationId,
    bool PhysicalPalletAbsentConfirmed,
    string PlcResult);

