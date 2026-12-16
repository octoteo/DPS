namespace Domec.DPS.Application.Production;

/// <summary>
/// 供监视界面使用的 PLC 托盘在位只读观察。null 表示当前没有合格且新鲜的垛状态读数。
/// 它不代表 DPS 已确认的开工资格；后者仍以工位的 IsPalletPresent 为准。
/// </summary>
public interface IPalletPresenceObservationStore
{
    void Record(string palletStationId, bool? observedPresent, DateTimeOffset observedAt);

    bool? GetObservedPresent(string palletStationId);
}
