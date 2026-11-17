namespace Domec.DPS.Runtime.Watchdog;

/// <summary>
/// 设备看门狗心跳脉冲统一管理门面接口。
/// </summary>
public interface IWatchdogPulseManager
{
    /// <summary>
    /// 查询指定设备的心跳是否处于健康状态（连续失败次数小于阈值）。
    /// </summary>
    bool IsHealthy(string deviceId);

    /// <summary>
    /// 获取指定设备当前的连续写入失败次数。
    /// </summary>
    int GetConsecutiveFailures(string deviceId);

    /// <summary>
    /// 获取指定设备的实时看门狗遥测数据。
    /// </summary>
    PulseTargetTelemetry? GetTelemetry(string deviceId);

    /// <summary>
    /// 获取所有受管设备的看门狗遥测快照字典。
    /// </summary>
    IReadOnlyDictionary<string, PulseTargetTelemetry> GetAllTelemetries();
}
