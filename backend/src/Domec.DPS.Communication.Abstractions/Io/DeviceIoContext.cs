namespace Domec.DPS.Communication.Abstractions.Io;

/// <summary>
/// 设备 I/O 优先级（文档 #36），用于每设备有界队列调度。
/// 安全边界：Emergency Stop / 安全门 / 安全停止不通过此软件队列实现安全功能，
/// 必须继续属于安全 PLC / 安全回路边界。
/// </summary>
public enum DeviceIoPriority
{
    /// <summary>P0：系统/紧急软件级操作（非安全功能）。</summary>
    P0System = 0,

    /// <summary>P1：控制命令。</summary>
    P1Control = 1,

    /// <summary>P2：确认读（写后回读确认）。</summary>
    P2ConfirmRead = 2,

    /// <summary>P3：观察（订阅/受控周期轮询数据流）。</summary>
    P3Observation = 3,

    /// <summary>P4：诊断。</summary>
    P4Diagnostic = 4,
}

/// <summary>
/// 设备 I/O 调用上下文：写/调用必须携带的审计与关联信息。
/// </summary>
public sealed record DeviceIoContext(
    Guid? CommandId = null,
    string? CorrelationId = null,
    string? User = null,
    DeviceIoPriority Priority = DeviceIoPriority.P1Control);
