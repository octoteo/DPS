namespace Domec.DPS.Runtime.Devices;

/// <summary>
/// 码垛机器人双区 100 位停机报警与 100 位警告报警规范简体中文权威映射字典。
/// 严格遵守纯正中文规范，严禁向操作员界面暴露英文原始标识符或下划线。
/// </summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Naming", "CA1711:Identifiers should not have incorrect suffix", Justification = "PalletizerAlarmDictionary is the canonical domain name required by specification")]
public static class PalletizerAlarmDictionary
{
    // A区停机报警字典 (Critical)
    private static readonly Dictionary<int, string> ZoneAStopDescriptions = new()
    {
        [0] = "A区总线通信故障",
        [1] = "A区机械手主电源异常",
        [2] = "A区安全门连锁断开",
        [3] = "A区安全回路综合故障",
        [4] = "A区安全光栅遮挡保护",
        [5] = "A区硬件急停按钮按下",
        [6] = "A区安全光幕遮挡触发",
        [7] = "A区相机检测异常报警",
        [8] = "A区主气路进气压力严重不足",
        [9] = "A区气动真空发生器故障",
        [10] = "A区X1轴正向软限位越界",
        [11] = "A区X1轴负向软限位越界",
        [12] = "A区伺服驱动器过载报警",
        [13] = "A区Y1轴正向软限位越界",
        [14] = "A区Y1轴负向软限位越界",
        [15] = "A区Z1轴正向软限位越界",
        [16] = "A区Z1轴负向软限位越界",
        [17] = "A区R1轴正向旋转越界",
        [18] = "A区R1轴负向旋转越界",
        [19] = "A区机械手碰撞检测触发",
        [20] = "A区进料输送线电机过载",
        [21] = "A区进料光电检测超时",
        [22] = "A区取料下压感应异常",
        [23] = "A区吸盘气压丧失与物料脱落",
        [99] = "A区系统停机报警边界测试位",
        [100] = "A区末位停机报警保留测试位",
    };

    // A区警告报警字典 (Warning)
    private static readonly Dictionary<int, string> ZoneAWarningDescriptions = new()
    {
        [0] = "A区控制通信微小抖动提醒",
        [1] = "A区气源进气压力偏低预警",
        [2] = "A区气源进气压力波动预警",
        [3] = "A区负压气压偏低预警",
        [4] = "A区进料输送线接近满料预警",
        [5] = "A区气动吸盘管路保养提醒",
        [6] = "A区来料等待超时提示",
        [7] = "A区扫码器重试读码提醒",
        [8] = "A区吸盘微小漏气预警",
        [9] = "A区减速机润滑维护周期到期",
        [10] = "A区托盘工位接近满垛提醒",
        [99] = "A区系统警告报警边界测试位",
        [100] = "A区末位警告报警保留测试位",
    };

    // B区停机报警字典 (Critical)
    private static readonly Dictionary<int, string> ZoneBStopDescriptions = new()
    {
        [0] = "B区总线通信故障",
        [1] = "B区机械手主电源异常",
        [2] = "B区安全门连锁断开",
        [3] = "B区安全回路综合故障",
        [4] = "B区安全光栅遮挡保护",
        [5] = "B区硬件急停按钮按下",
        [6] = "B区安全光幕遮挡触发",
        [7] = "B区相机检测异常报警",
        [8] = "B区主气路进气压力严重不足",
        [9] = "B区气动真空发生器故障",
        [10] = "B区X2轴正向软限位越界",
        [11] = "B区X2轴负向软限位越界",
        [12] = "B区伺服驱动器过载报警",
        [13] = "B区Y2轴正向软限位越界",
        [14] = "B区Y2轴负向软限位越界",
        [15] = "B区Z2轴正向软限位越界",
        [16] = "B区Z2轴负向软限位越界",
        [17] = "B区R2轴正向旋转越界",
        [18] = "B区R2轴负向旋转越界",
        [19] = "B区机械手碰撞检测触发",
        [20] = "B区进料输送线电机过载",
        [21] = "B区进料光电检测超时",
        [22] = "B区取料下压感应异常",
        [23] = "B区吸盘气压丧失与物料脱落",
        [99] = "B区系统停机报警边界测试位",
        [100] = "B区末位停机报警保留测试位",
    };

    // B区警告报警字典 (Warning)
    private static readonly Dictionary<int, string> ZoneBWarningDescriptions = new()
    {
        [0] = "B区控制通信微小抖动提醒",
        [1] = "B区气源进气压力偏低预警",
        [2] = "B区气源进气压力波动预警",
        [3] = "B区负压气压偏低预警",
        [4] = "B区进料输送线接近满料预警",
        [5] = "B区气动吸盘管路保养提醒",
        [6] = "B区来料等待超时提示",
        [7] = "B区扫码器重试读码提醒",
        [8] = "B区吸盘微小漏气预警",
        [9] = "B区减速机润滑维护周期到期",
        [10] = "B区托盘工位接近满垛提醒",
        [99] = "B区系统警告报警边界测试位",
        [100] = "B区末位警告报警保留测试位",
    };

    private static bool IsZoneB(string area) =>
        string.Equals(area, "Lower", StringComparison.OrdinalIgnoreCase)
        || string.Equals(area, "B", StringComparison.OrdinalIgnoreCase)
        || string.Equals(area, "Robot2", StringComparison.OrdinalIgnoreCase)
        || string.Equals(area, "ZoneB", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 获取停机报警规范简体中文描述。
    /// </summary>
    public static string GetStopAlarmDescription(string area, int bitIndex)
    {
        bool isB = IsZoneB(area);
        var dict = isB ? ZoneBStopDescriptions : ZoneAStopDescriptions;
        string prefix = isB ? "B区" : "A区";
        return dict.TryGetValue(bitIndex, out var desc) ? desc : $"{prefix}机械手第{bitIndex}位停机报警";
    }

    /// <summary>
    /// 获取警告报警规范简体中文描述。
    /// </summary>
    public static string GetWarningAlarmDescription(string area, int bitIndex)
    {
        bool isB = IsZoneB(area);
        var dict = isB ? ZoneBWarningDescriptions : ZoneAWarningDescriptions;
        string prefix = isB ? "B区" : "A区";
        return dict.TryGetValue(bitIndex, out var desc) ? desc : $"{prefix}机械手第{bitIndex}位警告预警";
    }
}
