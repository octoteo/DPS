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
/// 单据编辑意图。
///
/// 为何用 null 表示「不修改」：前端表单允许只改其中一项（例如只改备注），
/// 若用空字符串表示不改，就无法表达「显式清空备注」这个合法诉求。
/// 因此备注用 ClearRemark 显式区分。
/// </summary>
public sealed record PalletUpdateOrderIntent(
    Guid PalletCycleId,
    Guid? PalletId,
    string? FinishedMaterialCode,
    string? Remark,
    bool ClearRemark);

public sealed record PalletDeleteOrderIntent(
    Guid PalletCycleId,
    bool PhysicalDelete,
    string? Reason);

public sealed record PalletBatchDeleteOrderEntry(Guid PalletCycleId, long ExpectedVersion);

public sealed record PalletBatchDeleteOrdersIntent(
    IReadOnlyList<PalletBatchDeleteOrderEntry> Orders,
    bool PhysicalDelete,
    string? Reason);

/// <summary>
/// 人工确认后重新采集抓取位当前到位数据（用于身份冲突且 DataReady 持续高电平的恢复）。
/// </summary>
public sealed record RecollectPickArrivalIntent(
    string Barcode,
    PalletRoute Area,
    bool PhysicalBoxConfirmed);
