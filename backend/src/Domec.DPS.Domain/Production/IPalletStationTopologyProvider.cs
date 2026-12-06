namespace Domec.DPS.Domain.Production;

/// <summary>
/// 托盘工位拓扑与 PLC 下标映射提供器接口。
/// 解耦物理工位编号（如 A101~A110, B101~B110）与 PLC 底层寄存器 1-based 下标，
/// 逻辑工位与 PLC 槽位独立，扩展工位可以没有物理绑定。
/// </summary>
public interface IPalletStationTopologyProvider
{
    /// <summary>
    /// 获取当前产线所声明的全部托盘工位编号列表。
    /// </summary>
    IReadOnlyList<string> GetAllStationIds();

    /// <summary>获取已绑定 PLC 槽位的工位编号。</summary>
    IReadOnlyList<string> GetBoundStationIds() =>
        GetAllStationIds().Where(id => TryGetIndex(id, out _)).ToArray();

    /// <summary>
    /// 尝试根据工位编号获取对应的 PLC 下标。
    /// </summary>
    bool TryGetIndex(string? stationId, out int index);

    /// <summary>
    /// 获取工位编号对应的 PLC 下标，若不存在则抛出异常。
    /// </summary>
    int GetIndex(string? stationId);

    /// <summary>
    /// 根据 PLC 下标获取对应的工位编号。
    /// </summary>
    string GetStationId(int index);

    /// <summary>
    /// 检查指定下标是否在有效范围内。
    /// </summary>
    bool IsValidIndex(int index);
}
