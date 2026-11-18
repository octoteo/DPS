using System;
using System.Threading;
using System.Threading.Tasks;
using Domec.DPS.Runtime.Inspection;

namespace Domec.DPS.Runtime.Devices.Camera;

/// <summary>
/// 相机触发与读码执行状态。
/// </summary>
public enum CameraExecutionStatus
{
    /// <summary>成功识别到有效条码。</summary>
    Success,

    /// <summary>相机完成曝光拍摄，但画面中未识读到条码 (NoRead)。</summary>
    OpticalNoRead,

    /// <summary>物理网络不可达、端口被拒绝或底层套接字断开 (Hardware Disconnected)。</summary>
    HardwareDisconnected,

    /// <summary>软触发指令超时或轮询等待读码结果超时 (Trigger/Poll Timeout)。</summary>
    TriggerTimeout,

    /// <summary>Modbus 协议错误或报文解码校验失败 (Protocol Error)。</summary>
    ProtocolError
}

/// <summary>
/// 相机执行结果数据契约。
/// </summary>
public sealed record CameraExecutionResult(
    CameraExecutionStatus Status,
    string? Barcode,
    long LatencyMs,
    string? Detail)
{
    /// <summary>是否属于物理可用的条码身份。</summary>
    public bool IsUsableBarcode => Status == CameraExecutionStatus.Success && !string.IsNullOrWhiteSpace(Barcode) && !string.Equals(Barcode, "NoRead", StringComparison.OrdinalIgnoreCase);

    /// <summary>是否应当向输送线 PLC 标记为正常放行（成功放行或废箱放行，不发生物理死锁）。</summary>
    public bool ShouldReleasePlc => Status is CameraExecutionStatus.Success or CameraExecutionStatus.OpticalNoRead;
}

/// <summary>
/// 海康读码相机长连接会话抽象（长连接保活、单机并发互斥与自动重连）。
/// </summary>
public interface IHikvisionCameraSession : IAsyncDisposable
{
    /// <summary>
    /// 在受管长连接上原子执行清零水印、软触发与结果拉取解码。
    /// </summary>
    ValueTask<CameraExecutionResult> ExecuteTriggerAndReadAsync(
        string host,
        CameraHardwareOptions options,
        int unitId,
        CancellationToken cancellationToken);
}
