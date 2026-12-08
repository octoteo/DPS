using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Domec.DPS.Domain.Devices;

namespace Domec.DPS.Application.Devices;

/// <summary>
/// 设备通信与交互日志顶栏统计指标。
/// </summary>
public sealed record DeviceLogStatistics(
    int TodayTotal,
    int AvgScanLatencyMs,
    int AvgScaleLatencyMs,
    int WatchdogRescueCount);

/// <summary>
/// 设备通信与交互日志持久化存储契约（批量异步落库、滚动淘汰与时间线查询）。
/// </summary>
public interface IDeviceInteractionLogStore
{
    /// <summary>批量原子异步写入日志条目（由后台 Flush Worker 调用）。</summary>
    ValueTask AppendBatchAsync(IReadOnlyList<DeviceInteractionEntry> entries, CancellationToken cancellationToken);

    /// <summary>多维条件分页查询历史交互日志。</summary>
    ValueTask<(IReadOnlyList<DeviceInteractionEntry> Items, int TotalCount)> QueryLogsAsync(
        string? deviceId,
        string? stationId,
        string? correlationId,
        string? barcode,
        string? status,
        DateTimeOffset? fromUtc,
        DateTimeOffset? toUtc,
        int page,
        int pageSize,
        CancellationToken cancellationToken);

    /// <summary>按关联标识（如纸箱条码 / 流水号）检索完整的双向握手时间线时序链路。</summary>
    ValueTask<IReadOnlyList<DeviceInteractionEntry>> GetTimelineByCorrelationIdAsync(string correlationId, CancellationToken cancellationToken);

    /// <summary>按时间窗口 (TTL) 物理清理过期旧日志。</summary>
    ValueTask<int> CleanupExpiredLogsAsync(TimeSpan retentionWindow, CancellationToken cancellationToken);

    /// <summary>执行最大行数硬上限熔断（若超过 maxRows 则按 FIFO 分批淘汰最早的 batchDeleteCount 条）。</summary>
    ValueTask<int> EnforceMaxRowCountAsync(int maxRows, int batchDeleteCount, CancellationToken cancellationToken);

    /// <summary>获取今日关键指标统计（总交互、平均扫码耗时、平均称重耗时、看门狗自愈数）。</summary>
    ValueTask<DeviceLogStatistics> GetStatisticsAsync(DateTimeOffset todayStartUtc, CancellationToken cancellationToken);

    /// <summary>分批流式导出待归档的过期日志条目（供 RetentionWorker 压缩落盘为 gzip 归档包）。</summary>
    ValueTask<int> ExportExpiredLogsAsync(
        TimeSpan retentionWindow,
        Func<IReadOnlyList<DeviceInteractionEntry>, Task> chunkHandler,
        CancellationToken cancellationToken);

    /// <summary>执行增量物理整理 (PRAGMA incremental_vacuum)，主动向工控机操作系统归还释放的物理磁盘页。</summary>
    ValueTask<int> VacuumIncrementalAsync(int pageCount = 1000, CancellationToken cancellationToken = default);
}
