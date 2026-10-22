namespace Domec.DPS.Domain.Production;

/// <summary>
/// 托盘工位标定与抓取基准仓储契约。
/// </summary>
public interface IPalletStationCalibrationRepository
{
    /// <summary>
    /// 根据主键 ID 获取标定记录。
    /// </summary>
    ValueTask<PalletStationCalibration?> FindByIdAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>
    /// 获取指定工位标定原点 (X0, Y0, Z0, R0)。
    /// </summary>
    ValueTask<PalletStationCalibration?> GetByStationAsync(string stationId, CancellationToken cancellationToken = default);

    /// <summary>
    /// 获取指定区域输送线抓取点基准绝对坐标 (Xpick, Ypick, Zpick, Rpick)。
    /// </summary>
    ValueTask<PalletStationCalibration?> GetPickBaselineAsync(PalletRoute area, CancellationToken cancellationToken = default);

    /// <summary>
    /// 获取指定区域输送线抓取点基准绝对坐标（"A" 或 "B"）。
    /// </summary>
    ValueTask<PalletStationCalibration?> GetPickBaselineAsync(string area, CancellationToken cancellationToken = default);

    /// <summary>
    /// 读取全部标定列表（20工位 + 2抓取基准）。
    /// </summary>
    ValueTask<IReadOnlyList<PalletStationCalibration>> ReadAllAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// 按区域读取标定列表。
    /// </summary>
    ValueTask<IReadOnlyList<PalletStationCalibration>> ReadByAreaAsync(PalletRoute area, CancellationToken cancellationToken = default);

    /// <summary>
    /// 按区域代码读取标定列表（"A" 或 "B"）。
    /// </summary>
    ValueTask<IReadOnlyList<PalletStationCalibration>> ReadByAreaAsync(string area, CancellationToken cancellationToken = default);

    /// <summary>
    /// 保存或更新标定（支持 CAS 乐观并发检查）。
    /// </summary>
    ValueTask SaveAsync(PalletStationCalibration calibration, long? expectedVersion, CancellationToken cancellationToken = default);
}
