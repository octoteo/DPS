using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Domec.DPS.Application.Devices;
using Domec.DPS.Domain.Devices;
using SqlSugar;

namespace Domec.DPS.Persistence.SqlSugar.Devices;

/// <summary>
/// 基于 SqlSugar 的设备通信与交互日志存储实现（双向握手、异步批量落库与双重滚动淘汰）。
/// </summary>
internal sealed class SqlSugarDeviceInteractionLogStore(ITelemetrySqlSugarClient database) : IDeviceInteractionLogStore
{
    public async ValueTask AppendBatchAsync(IReadOnlyList<DeviceInteractionEntry> entries, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (entries.Count == 0) return;

        var entities = entries.Select(e => new DeviceInteractionLogEntity
        {
            CorrelationId = e.CorrelationId,
            DeviceId = e.DeviceId,
            StationId = e.StationId,
            InteractionType = e.InteractionType.ToString(),
            Direction = e.Direction.ToString(),
            Status = e.Status.ToString(),
            DurationMs = e.DurationMs,
            PayloadSummary = e.PayloadSummary,
            Detail = e.Detail,
            Barcode = e.Barcode,
            RawData = e.RawData,
            OccurredAtUtc = e.OccurredAtUtc.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
        }).ToList();

        await database.Insertable(entities).ExecuteCommandAsync(cancellationToken).ConfigureAwait(false);
    }

    public async ValueTask<(IReadOnlyList<DeviceInteractionEntry> Items, int TotalCount)> QueryLogsAsync(
        string? deviceId,
        string? stationId,
        string? correlationId,
        string? barcode,
        string? status,
        DateTimeOffset? fromUtc,
        DateTimeOffset? toUtc,
        int page,
        int pageSize,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var safePage = Math.Max(1, page);
        var safePageSize = Math.Clamp(pageSize, 1, 100);

        var query = database.Queryable<DeviceInteractionLogEntity>();

        if (!string.IsNullOrWhiteSpace(deviceId))
        {
            var trimmedDev = deviceId.Trim();
            query = query.Where(item => item.DeviceId == trimmedDev);
        }

        if (!string.IsNullOrWhiteSpace(stationId))
        {
            var trimmedStation = stationId.Trim();
            query = query.Where(item => item.StationId == trimmedStation);
        }

        if (!string.IsNullOrWhiteSpace(correlationId))
        {
            var trimmedCorr = correlationId.Trim();
            query = query.Where(item => item.CorrelationId != null && item.CorrelationId.Contains(trimmedCorr));
        }

        if (!string.IsNullOrWhiteSpace(barcode))
        {
            var trimmedBarcode = barcode.Trim();
            query = query.Where(item => item.Barcode != null && item.Barcode.Contains(trimmedBarcode));
        }

        if (!string.IsNullOrWhiteSpace(status))
        {
            var trimmedStatus = status.Trim();
            query = query.Where(item => item.Status == trimmedStatus);
        }

        if (fromUtc.HasValue)
        {
            var fromStr = fromUtc.Value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);
            query = query.Where(item => item.OccurredAtUtc.CompareTo(fromStr) >= 0);
        }

        if (toUtc.HasValue)
        {
            var toStr = toUtc.Value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);
            query = query.Where(item => item.OccurredAtUtc.CompareTo(toStr) <= 0);
        }

        RefAsync<int> total = 0;
        var entities = await query
            .OrderBy(item => item.OccurredAtUtc, OrderByType.Desc)
            .OrderBy(item => item.LogId, OrderByType.Desc)
            .ToPageListAsync(safePage, safePageSize, total, cancellationToken)
            .ConfigureAwait(false);

        var domainItems = entities.Select(MapToDomain).ToList();
        return (domainItems, total.Value);
    }

    public async ValueTask<IReadOnlyList<DeviceInteractionEntry>> GetTimelineByCorrelationIdAsync(string correlationId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(correlationId)) return [];

        var key = correlationId.Trim();
        var traceIds = await database.Queryable<DeviceInteractionLogEntity>()
            .Where(item => item.Barcode == key && item.CorrelationId != null)
            .Select(item => item.CorrelationId!)
            .Distinct()
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        traceIds.Add(key);

        var entities = await database.Queryable<DeviceInteractionLogEntity>()
            .Where(item => item.CorrelationId != null && traceIds.Contains(item.CorrelationId))
            .OrderBy(item => item.OccurredAtUtc, OrderByType.Asc)
            .OrderBy(item => item.LogId, OrderByType.Asc)
            .Take(100)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return entities.Select(MapToDomain).ToList();
    }

    public async ValueTask<int> ExportExpiredLogsAsync(
        TimeSpan retentionWindow,
        Func<IReadOnlyList<DeviceInteractionEntry>, Task> chunkHandler,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (retentionWindow <= TimeSpan.Zero || chunkHandler is null) return 0;

        var cutoffUtc = DateTimeOffset.UtcNow.Subtract(retentionWindow).ToString("O", CultureInfo.InvariantCulture);
        var baseQuery = database.Queryable<DeviceInteractionLogEntity>()
            .Where(item => item.OccurredAtUtc.CompareTo(cutoffUtc) < 0)
            .OrderBy(item => item.LogId, OrderByType.Asc);

        var totalExpired = await baseQuery.CountAsync(cancellationToken).ConfigureAwait(false);
        if (totalExpired == 0) return 0;

        const int chunkSize = 1000;
        int page = 1;
        int exported = 0;

        while (!cancellationToken.IsCancellationRequested)
        {
            var entities = await baseQuery
                .ToPageListAsync(page, chunkSize, cancellationToken)
                .ConfigureAwait(false);

            if (entities.Count == 0) break;

            var domainItems = entities.Select(MapToDomain).ToList();
            await chunkHandler(domainItems).ConfigureAwait(false);

            exported += domainItems.Count;
            if (entities.Count < chunkSize) break;
            page++;
        }

        return exported;
    }

    public async ValueTask<int> CleanupExpiredLogsAsync(TimeSpan retentionWindow, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (retentionWindow <= TimeSpan.Zero) return 0;

        var cutoffUtc = DateTimeOffset.UtcNow.Subtract(retentionWindow).ToString("O", CultureInfo.InvariantCulture);
        return await database.Deleteable<DeviceInteractionLogEntity>()
            .Where(item => item.OccurredAtUtc.CompareTo(cutoffUtc) < 0)
            .ExecuteCommandAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    public async ValueTask<int> EnforceMaxRowCountAsync(int maxRows, int batchDeleteCount, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (maxRows <= 0 || batchDeleteCount <= 0) return 0;

        var count = await database.Queryable<DeviceInteractionLogEntity>().CountAsync(cancellationToken).ConfigureAwait(false);
        if (count <= maxRows) return 0;

        int totalDeleted = 0;
        int excess = count - maxRows;
        int chunkSize = Math.Min(batchDeleteCount, 2000); // 每次提交限制在 2000 条以内，释放 SQLite 写排他锁窗口

        while (excess > 0 && !cancellationToken.IsCancellationRequested)
        {
            int currentBatch = Math.Min(excess, chunkSize);
            var oldestIds = await database.Queryable<DeviceInteractionLogEntity>()
                .OrderBy(item => item.LogId, OrderByType.Asc)
                .Take(currentBatch)
                .Select(item => item.LogId)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            if (oldestIds.Count == 0) break;

            var deleted = await database.Deleteable<DeviceInteractionLogEntity>()
                .In(oldestIds)
                .ExecuteCommandAsync(cancellationToken)
                .ConfigureAwait(false);

            totalDeleted += deleted;
            excess -= deleted;

            // 若仍有待清理记录，短暂让出时间片，保障生产核心线程写入零排队
            if (excess > 0)
            {
                await Task.Yield();
            }
        }

        return totalDeleted;
    }

    public async ValueTask<DeviceLogStatistics> GetStatisticsAsync(DateTimeOffset todayStartUtc, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var todayStartStr = todayStartUtc.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);

        var baseQuery = database.Queryable<DeviceInteractionLogEntity>()
            .Where(item => item.OccurredAtUtc.CompareTo(todayStartStr) >= 0);

        var totalCount = await baseQuery.CountAsync(cancellationToken).ConfigureAwait(false);
        if (totalCount == 0)
        {
            return new DeviceLogStatistics(0, 0, 0, 0);
        }

        // 聚合下推：直接在 SQLite/数据库端计算平均值与计数，不将实体对象拉入应用层，避免大并发与高日志量下的 GC 抖动
        var avgScan = (int)await baseQuery
            .Where(item => item.InteractionType == nameof(DeviceInteractionType.TriggerRead) && item.DurationMs > 0)
            .AvgAsync(item => item.DurationMs)
            .ConfigureAwait(false);

        var avgScale = (int)await baseQuery
            .Where(item => item.InteractionType == nameof(DeviceInteractionType.ScaleAcquire) && item.DurationMs > 0)
            .AvgAsync(item => item.DurationMs)
            .ConfigureAwait(false);

        var rescueCount = await baseQuery
            .Where(item => item.InteractionType == nameof(DeviceInteractionType.WatchdogRescue) || item.Status == nameof(InteractionStatus.Rescued))
            .CountAsync(cancellationToken)
            .ConfigureAwait(false);

        return new DeviceLogStatistics(totalCount, avgScan, avgScale, rescueCount);
    }

    public async ValueTask<int> VacuumIncrementalAsync(int pageCount = 1000, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var safePages = Math.Clamp(pageCount, 100, 10000);
        return await database.Ado.ExecuteCommandAsync($"PRAGMA incremental_vacuum({safePages});", new List<SugarParameter>(), cancellationToken).ConfigureAwait(false);
    }

    private static DeviceInteractionEntry MapToDomain(DeviceInteractionLogEntity entity)
    {
        _ = Enum.TryParse<DeviceInteractionType>(entity.InteractionType, out var interType);
        _ = Enum.TryParse<InteractionDirection>(entity.Direction, out var direction);
        _ = Enum.TryParse<InteractionStatus>(entity.Status, out var status);
        _ = DateTimeOffset.TryParse(entity.OccurredAtUtc, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var occurredAt);

        return new DeviceInteractionEntry(
            entity.LogId,
            entity.CorrelationId,
            entity.DeviceId,
            entity.StationId,
            interType,
            direction,
            status,
            entity.DurationMs,
            entity.PayloadSummary,
            entity.Detail,
            occurredAt,
            entity.Barcode,
            entity.RawData);
    }
}
