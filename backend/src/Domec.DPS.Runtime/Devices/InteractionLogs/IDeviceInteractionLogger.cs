using System;
using System.Collections.Generic;
using System.Threading.Channels;
using Domec.DPS.Domain.Devices;

namespace Domec.DPS.Runtime.Devices.InteractionLogs;

/// <summary>
/// 设备通信与交互日志记录器端口（无锁内存通道 + 环形热区缓冲）。
/// 保证所有写操作零阻塞、零异常抛出，绝对不影响生产主流程。
/// </summary>
public interface IDeviceInteractionLogger
{
    /// <summary>记录一条工控设备交互时序日志。</summary>
    void Log(
        string deviceId,
        DeviceInteractionType interactionType,
        InteractionDirection direction,
        InteractionStatus status,
        int durationMs = 0,
        string? stationId = null,
        string? correlationId = null,
        string? payloadSummary = null,
        string? detail = null,
        string? barcode = null,
        string? rawData = null);

    /// <summary>记录一条领域实体交互日志。</summary>
    void Log(DeviceInteractionEntry entry);

    /// <summary>从内存常驻热区环形缓冲快速获取最近的交互日志（零数据库开销）。</summary>
    IReadOnlyList<DeviceInteractionEntry> GetRecentInMemory(int count = 50);

    /// <summary>供 FlushWorker 批量消费的通道读取端。</summary>
    ChannelReader<DeviceInteractionEntry> Reader { get; }

    /// <summary>累计被滑动窗口指纹去重器抑制的重复事件计数。</summary>
    long SuppressedCount { get; }
}
