using Domec.DPS.Application.Devices;
using Domec.DPS.Communication.Abstractions.Auditing;
using Domec.DPS.Communication.Runtime.Auditing;
using SqlSugar;

namespace Domec.DPS.Persistence.SqlSugar.Devices;

/// <summary>
/// 设备写操作审计记录器（迁移 0006，文档 #47）：由 DeviceRuntime 队列消费路径经
/// IDeviceWriteAuditSink 调用，写入 device_write_audit 表；仅记录值摘要与结果状态，
/// 不含密码/证书私钥等敏感凭证。
/// </summary>
internal sealed class SqlSugarDeviceWriteAuditRecorder(ISqlSugarClient database)
    : IDeviceWriteAuditRecorder, IDeviceWriteAuditSink
{
    public ValueTask AppendAsync(DeviceWriteAuditEntry entry, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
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
        return ValueTask.CompletedTask;
    }

    /// <inheritdoc cref="IDeviceWriteAuditSink.RecordAsync" />
    public ValueTask RecordAsync(DeviceWriteAuditEntry entry, CancellationToken cancellationToken) =>
        AppendAsync(entry, cancellationToken);
}
