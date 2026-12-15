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

/// <summary>
/// 人工确认后重新采集抓取位当前到位数据（用于身份冲突且 DataReady 持续高电平的恢复）。
/// </summary>
public sealed record RecollectPickArrivalIntent(
    string Barcode,
    PalletRoute Area,
    bool PhysicalBoxConfirmed);

