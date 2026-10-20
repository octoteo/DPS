namespace Domec.DPS.Runtime.Devices;

/// <summary>
/// 解析后的 PLC 报警位信息。
/// </summary>
public sealed record ParsedAlarmBit(
    string Area,
    string AlarmType, // "Stop" | "Warning"
    int BitIndex,
    string Code,
    string Severity, // "Critical" | "Warning"
    string Description,
    DateTimeOffset RaisedAt);

/// <summary>
/// 码垛机器人 PLC 报警数组解析与状态管理服务契约。
/// </summary>
public interface IPalletizerAlarmParserService
{
    /// <summary>
    /// 获取指定工区当前活动报警集合。
    /// </summary>
    IReadOnlyList<ParsedAlarmBit> GetActiveAlarms(string area);

    /// <summary>
    /// 指定工区当前是否存在活动的停机报警。
    /// </summary>
    bool HasActiveStopAlarms(string area);

    /// <summary>
    /// 解析停机报警数组（Critical）。
    /// </summary>
    IReadOnlyList<ParsedAlarmBit> ParseStopAlarms(string area, bool[]? bits);

    /// <summary>
    /// 解析警告报警数组（Warning）。
    /// </summary>
    IReadOnlyList<ParsedAlarmBit> ParseWarningAlarms(string area, bool[]? bits);

    /// <summary>
    /// 报警激活事件（上升沿）。
    /// </summary>
    event Action<ParsedAlarmBit>? OnAlarmRaised;

    /// <summary>
    /// 报警清除事件（下降沿）。
    /// </summary>
    event Action<ParsedAlarmBit>? OnAlarmCleared;
}
