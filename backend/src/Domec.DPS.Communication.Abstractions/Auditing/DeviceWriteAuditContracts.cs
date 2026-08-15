namespace Domec.DPS.Communication.Abstractions.Auditing;

/// <summary>
/// 设备写操作审计条目（文档 #47）：每次受控 Write/Invoke 至少记录一条；
/// 仅携带值摘要与结果状态，禁止包含密码、证书私钥等敏感凭证。
/// </summary>
public sealed record DeviceWriteAuditEntry(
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
