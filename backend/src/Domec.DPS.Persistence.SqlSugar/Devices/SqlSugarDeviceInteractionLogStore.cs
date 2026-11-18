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
internal sealed class SqlSugarDeviceInteractionLogStore(ISqlSugarClient database) : IDeviceInteractionLogStore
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
            OccurredAtUtc = e.OccurredAtUtc.ToString("O", CultureInfo.InvariantCulture),
        }).ToList();

        await database.Insertable(entities).ExecuteCommandAsync(cancellationToken).ConfigureAwait(false);
    }

    public async ValueTask<(IReadOnlyList<DeviceInteractionEntry> Items, int TotalCount)> QueryLogsAsync(
        string? deviceId,
        string? stationId,
        string? correlationId,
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

        if (!string.IsNullOrWhiteSpace(status))
        {
            var trimmedStatus = status.Trim();
            query = query.Where(item => item.Status == trimmedStatus);
        }

        if (fromUtc.HasValue)
        {
            var fromStr = fromUtc.Value.ToString("O", CultureInfo.InvariantCulture);
            query = query.Where(item => string.Compare(item.OccurredAtUtc, fromStr, StringComparison.Ordinal) >= 0);
        }

        if (toUtc.HasValue)
        {
            var toStr = toUtc.Value.ToString("O", CultureInfo.InvariantCulture);
            query = query.Where(item => string.Compare(item.OccurredAtUtc, toStr, StringComparison.Ordinal) <= 0);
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

        var entities = await database.Queryable<DeviceInteractionLogEntity>()
            .Where(item => item.CorrelationId == correlationId.Trim())
            .OrderBy(item => item.OccurredAtUtc, OrderByType.Asc)
            .OrderBy(item => item.LogId, OrderByType.Asc)
            .Take(100)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return entities.Select(MapToDomain).ToList();
    }

    public async ValueTask<int> CleanupExpiredLogsAsync(TimeSpan retentionWindow, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (retentionWindow <= TimeSpan.Zero) return 0;

        var cutoffUtc = DateTimeOffset.UtcNow.Subtract(retentionWindow).ToString("O", CultureInfo.InvariantCulture);
        return await database.Deleteable<DeviceInteractionLogEntity>()
            .Where(item => string.Compare(item.OccurredAtUtc, cutoffUtc, StringComparison.Ordinal) < 0)
            .ExecuteCommandAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    public async ValueTask<int> EnforceMaxRowCountAsync(int maxRows, int batchDeleteCount, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (maxRows <= 0 || batchDeleteCount <= 0) return 0;

        var count = await database.Queryable<DeviceInteractionLogEntity>().CountAsync(cancellationToken).ConfigureAwait(false);
        if (count <= maxRows) return 0;

        int excess = count - maxRows;
        int toDelete = Math.Min(excess + batchDeleteCount, 10000); // 一次最多分批清理 10000 条

        var oldestIds = await database.Queryable<DeviceInteractionLogEntity>()
            .OrderBy(item => item.LogId, OrderByType.Asc)
            .Take(toDelete)
            .Select(item => item.LogId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        if (oldestIds.Count == 0) return 0;

        return await database.Deleteable<DeviceInteractionLogEntity>()
            .In(oldestIds)
            .ExecuteCommandAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    public async ValueTask<DeviceLogStatistics> GetStatisticsAsync(DateTimeOffset todayStartUtc, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var todayStartStr = todayStartUtc.ToString("O", CultureInfo.InvariantCulture);

        var todayLogs = await database.Queryable<DeviceInteractionLogEntity>()
            .Where(item => string.Compare(item.OccurredAtUtc, todayStartStr, StringComparison.Ordinal) >= 0)
            .Select(item => new { item.InteractionType, item.DurationMs, item.Status })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        int totalCount = todayLogs.Count;
        var scanLogs = todayLogs.Where(l => l.InteractionType == nameof(DeviceInteractionType.TriggerRead) && l.DurationMs > 0).ToList();
        var scaleLogs = todayLogs.Where(l => l.InteractionType == nameof(DeviceInteractionType.ScaleAcquire) && l.DurationMs > 0).ToList();
        int rescueCount = todayLogs.Count(l => l.InteractionType == nameof(DeviceInteractionType.WatchdogRescue) || l.Status == nameof(InteractionStatus.Rescued));

        int avgScan = scanLogs.Count > 0 ? (int)scanLogs.Average(l => l.DurationMs) : 0;
        int avgScale = scaleLogs.Count > 0 ? (int)scaleLogs.Average(l => l.DurationMs) : 0;

        return new DeviceLogStatistics(totalCount, avgScan, avgScale, rescueCount);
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
            occurredAt);
    }
}
