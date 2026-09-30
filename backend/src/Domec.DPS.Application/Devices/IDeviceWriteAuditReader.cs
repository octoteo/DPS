namespace Domec.DPS.Application.Devices;

/// <summary>
/// 设备写操作审计查询结果模型（含持久化主键 audit_id，用于稳定排序）。
/// </summary>
public sealed record DeviceWriteAuditRecord(
    string AuditId,
    string DeviceId,
    string LogicalKey,
    string OperationKind,
    string ValueSummary,
    string Protocol,
    string? CorrelationId,
    string CommandId,
    string? User,
    DateTimeOffset RequestedAtUtc,
    DateTimeOffset CompletedAtUtc,
    int DurationMs,
    string ResultTransportStatus,
    string? ProtocolStatus);

/// <summary>
/// 设备写操作审计读取端口（文档 #44/#45）。
/// 仅支持单设备过滤，硬上限 50 条，按 requested_at_utc DESC, audit_id DESC 稳定排序。
/// </summary>
public interface IDeviceWriteAuditReader
{
    ValueTask<IReadOnlyList<DeviceWriteAuditRecord>> ReadLatestByDeviceAsync(
        string deviceId,
        int limit,
        CancellationToken cancellationToken);
}
