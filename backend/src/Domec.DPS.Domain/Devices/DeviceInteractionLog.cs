using System;

namespace Domec.DPS.Domain.Devices;

/// <summary>
/// 设备通信与交互日志类型（工控设备与上位机双向握手时序一等公民）。
/// </summary>
public enum DeviceInteractionType
{
    /// <summary>工位到位请求上升沿信号到达 (3011, 3012, 3013 等)。</summary>
    ArrivalRequest,

    /// <summary>读码相机软触发与条码识别 (CAM-01 等)。</summary>
    TriggerRead,

    /// <summary>动态称重机稳定读数采集 (SCALE-01 等)。</summary>
    ScaleAcquire,

    /// <summary>上位机向 PLC 回写业务判定结果并置位完成标志 (ScanDone, ScaleDone 等)。</summary>
    ResultWriteback,

    /// <summary>工位请求信号下降沿到达，上位机清零复位完成标志 (四步握手闭环)。</summary>
    HandshakeClear,

    /// <summary>四步握手看门狗自愈巡检触发（超时残留完成标志强制清零，防气缸死锁）。</summary>
    WatchdogRescue,

    /// <summary>设备报警、异常停机或 PLC 拒绝。</summary>
    DeviceAlert,

    /// <summary>码垛机械手命令下发与参数注入（发送取放料坐标、层数、箱数、吸盘启用）。</summary>
    RobotCommand,

    /// <summary>码垛机械手状态回读、到位确认与任务状态应答。</summary>
    RobotFeedback,

    /// <summary>输送线分流摆臂导向控制与旁路溢流。</summary>
    ConveyorDivert,

    /// <summary>托盘工位就绪、满垛确认、清托与声光警示控制。</summary>
    PalletAction,

    /// <summary>底层关键业务点位受控写入。</summary>
    IoPointWrite,

    /// <summary>底层关键业务点位主动读取。</summary>
    IoPointRead,
}

/// <summary>
/// 交互信号传输方向。
/// </summary>
public enum InteractionDirection
{
    /// <summary>由外部 PLC / 传感器 / 硬件向 DPS 上位机输入。</summary>
    Inbound,

    /// <summary>由 DPS 上位机向外部 PLC / 相机 / 称重机输出。</summary>
    Outbound,

    /// <summary>DPS 内部状态判定、看门狗巡检或防重清理。</summary>
    Internal,
}

/// <summary>
/// 交互执行状态结果。
/// </summary>
public enum InteractionStatus
{
    /// <summary>正常成功完成。</summary>
    Success,

    /// <summary>轻微抖动、重试中或光学未识读 (NoRead)。</summary>
    Warning,

    /// <summary>物理断开、超时或协议层拒绝。</summary>
    Failed,

    /// <summary>由看门狗卫兵成功兜底自愈。</summary>
    Rescued,
}

/// <summary>
/// 紧凑高效的设备通信与交互日志条目（领域模型）。
/// </summary>
public sealed record DeviceInteractionEntry(
    long LogId,
    string? CorrelationId,
    string DeviceId,
    string? StationId,
    DeviceInteractionType InteractionType,
    InteractionDirection Direction,
    InteractionStatus Status,
    int DurationMs,
    string? PayloadSummary,
    string? Detail,
    DateTimeOffset OccurredAtUtc,
    string? Barcode = null,
    string? RawData = null);
