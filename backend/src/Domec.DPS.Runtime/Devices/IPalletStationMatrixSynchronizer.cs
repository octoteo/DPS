using Domec.DPS.Domain.Production;

namespace Domec.DPS.Runtime.Devices;

/// <summary>
/// 20 工位状态矩阵快照模型（5 大一维数组，长度固定为 21，1-based 索引）。
/// 垛状态由 PLC 维护并由 DPS 只读，不属于 DPS 输出快照。
/// </summary>
public sealed record StationMatrixSnapshot(
    string[] Codes,
    int[] TotalLayers,
    int[] TotalBoxes,
    int[] CurrentLayers,
    int[] CurrentBoxes);

/// <summary>
/// 20 托盘工位基线状态矩阵同步器接口 (Feature 13)。
/// 负责在系统启动及单箱码放、层满推进等状态迁移时，将其余 5 组输出数组同步至 PLC。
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
    /// 换托复位完成，清零指定工位的层数与箱数计数并同步至 PLC；不改写 PLC 维护的垛状态。
    /// </summary>
    ValueTask ResetStationCountersAsync(string stationId, CancellationToken cancellationToken = default);

    /// <summary>
    /// 获取当前内部镜像矩阵快照副本。
    /// </summary>
    StationMatrixSnapshot GetMatrixSnapshot();
}
