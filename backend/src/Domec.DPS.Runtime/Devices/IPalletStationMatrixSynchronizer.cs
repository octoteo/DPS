using Domec.DPS.Domain.Production;

namespace Domec.DPS.Runtime.Devices;

/// <summary>
/// 20 工位状态矩阵快照模型（6 大一维数组，长度固定为 21，1-based 索引）。
/// </summary>
public sealed record StationMatrixSnapshot(
    string[] Codes,
    bool[] Statuses,
    int[] TotalLayers,
    int[] TotalBoxes,
    int[] CurrentLayers,
    int[] CurrentBoxes);

/// <summary>
/// 20 托盘工位基线状态矩阵同步器接口 (Feature 13)。
/// 负责在系统启动及单箱码放、层满推进、换托离线等状态迁移时，将 6 大状态数组原子同步至 PLC。
/// </summary>
public interface IPalletStationMatrixSynchronizer
{
    /// <summary>
    /// 系统启动或基线校准时，从仓储读取 20 工位全部数据并全量推送至 PLC。
    /// </summary>
    ValueTask SyncAllStationsAsync(CancellationToken cancellationToken = default);

    void EnqueueStation(PalletStation station);

    /// <summary>
    /// 单工位状态发生变更（如单箱放置完成、配方切换）后，从仓储读取最新工位状态进行增量同步。
    /// </summary>
    ValueTask SyncStationDeltaAsync(string stationId, CancellationToken cancellationToken = default);

    /// <summary>
    /// 直接以指定数值增量更新指定工位的当前箱数与层数，并同步至 PLC。
    /// </summary>
    ValueTask SyncStationDeltaAsync(string stationId, int currentBox, int currentLayer, CancellationToken cancellationToken = default);

    /// <summary>
    /// 更新指定工位的在线/离线状态（true = 在线运行中, false = 换托离线保护中）。
    /// </summary>
    ValueTask UpdateStationStatusAsync(string stationId, bool inService, CancellationToken cancellationToken = default);

    /// <summary>
    /// 换托复位完成，清零指定工位的层数与箱数计数，恢复在线状态并同步至 PLC。
    /// </summary>
    ValueTask ResetStationCountersAsync(string stationId, CancellationToken cancellationToken = default);

    /// <summary>
    /// 获取当前内部镜像矩阵快照副本。
    /// </summary>
    StationMatrixSnapshot GetMatrixSnapshot();
}
