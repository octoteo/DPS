using System.Globalization;
using Domec.DPS.Application.Devices;
using Domec.DPS.Communication.Abstractions.Auditing;
using Domec.DPS.Communication.Runtime.Auditing;
using SqlSugar;

namespace Domec.DPS.Persistence.SqlSugar.Devices;

/// <summary>
/// 设备写操作审计记录器与读取器（迁移 0006/0023，文档 #47）：
/// - AppendAsync: 由 DeviceRuntime 队列写入 device_write_audit 表；
/// - ReadLatestByDeviceAsync: 按设备过滤、限额 50 条、双列稳定排序（requested_at_utc DESC, audit_id DESC）。
/// </summary>
internal sealed class SqlSugarDeviceWriteAuditRecorder(ISqlSugarClient database)
    : IDeviceWriteAuditRecorder, IDeviceWriteAuditSink, IDeviceWriteAuditReader
{
    private readonly object _syncLock = new();

    public ValueTask AppendAsync(DeviceWriteAuditEntry entry, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_syncLock)
        {
            database.Insertable(new DeviceWriteAuditEntity
            {
                AuditId = Guid.NewGuid().ToString("D"),
                DeviceId = entry.DeviceId,
                LogicalKey = entry.LogicalKey,
                OperationKind = entry.OperationKind,
                ValueSummary = entry.ValueSummary,
                Protocol = entry.Protocol,
                CorrelationId = entry.CorrelationId,
                CommandId = entry.CommandId,
                User = entry.User,
                RequestedAtUtc = entry.RequestedAtUtc.ToString("O"),
                CompletedAtUtc = entry.CompletedAtUtc.ToString("O"),
                DurationMs = entry.DurationMs,
                ResultTransportStatus = entry.ResultTransportStatus,
                ProtocolStatus = entry.ProtocolStatus,
            }).ExecuteCommand();
        }
        return ValueTask.CompletedTask;
    }

    /// <inheritdoc cref="IDeviceWriteAuditSink.RecordAsync" />
    public ValueTask RecordAsync(DeviceWriteAuditEntry entry, CancellationToken cancellationToken) =>
        AppendAsync(entry, cancellationToken);

    public async ValueTask<IReadOnlyList<DeviceWriteAuditRecord>> ReadLatestByDeviceAsync(
        string deviceId,
        int limit,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (limit <= 0)
        {
            return [];
        }

        var safeLimit = Math.Min(limit, 50);
        List<DeviceWriteAuditEntity> entities;
        lock (_syncLock)
        {
            entities = database.Queryable<DeviceWriteAuditEntity>()
                .Where(item => item.DeviceId == deviceId)
                .OrderBy(item => item.RequestedAtUtc, OrderByType.Desc)
                .OrderBy(item => item.AuditId, OrderByType.Desc)
                .Take(safeLimit)
                .ToList();
        }

        return entities.Select(entity => new DeviceWriteAuditRecord(
            entity.AuditId,
            entity.DeviceId,
            entity.LogicalKey,
            entity.OperationKind,
            entity.ValueSummary,
            entity.Protocol,
            entity.CorrelationId,
            entity.CommandId,
            entity.User,
            DateTimeOffset.Parse(entity.RequestedAtUtc, CultureInfo.InvariantCulture),
            DateTimeOffset.Parse(entity.CompletedAtUtc, CultureInfo.InvariantCulture),
            entity.DurationMs,
            entity.ResultTransportStatus,
            entity.ProtocolStatus)).ToArray();
    }
}
