using System.Text.Json.Serialization;
using Domec.DPS.Contracts.Runtime;

namespace Domec.DPS.Contracts.Devices;

[JsonConverter(typeof(JsonStringEnumConverter<DeviceLedgerCriticality>))]
public enum DeviceLedgerCriticality { Normal, Critical }

/// <summary>设备台账条目投影（文档 #7）：描述现场安装的设备及其当前协议连接。</summary>
public sealed record DeviceLedgerItem(
    string DeviceId,
    string Name,
    string DeviceType,
    string DeviceProfile,
    string Protocol,
    string ConnectionProfile,
    string BindingProfile,
    string TimingProfile,
    bool Enabled,
    DeviceLedgerCriticality Criticality,
    int Revision,
    int? ActiveRevision,
    string? ConfigurationSha256,
    string ActivationPhase,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc);

/// <summary>设备台账分页响应。</summary>
public sealed record DeviceLedgerPageResponse(
    IReadOnlyList<DeviceLedgerItem> Items,
    int Page,
    int PageSize,
    int Total);

/// <summary>设备健康诊断详情响应（不含前端向操作员暴露的内部技术 Version）。</summary>
public sealed record DeviceDiagnosticsResponse(
    string DeviceId,
    string Name,
    string DeviceType,
    string Protocol,
    int? ActiveRevision,
    string? ConfigurationSha256,
    string RuntimeState,
    DataQuality Quality,
    FreshnessState Freshness,
    bool Connected,
    int ReconnectCount,
    int ConsecutiveFailures,
    DateTimeOffset? LastHeartbeatUtc,
    double LatencyMs,
    string? LastError,
    bool IsSuspended,
    IReadOnlyList<DeviceWriteAuditItem> LatestWriteAudits);

/// <summary>设备写审计摘要条目（限量 50 条按请求时间降序与 audit_id 稳定排序；公开 DTO 属性名无 nodeId 或 payload）。</summary>
public sealed record DeviceWriteAuditItem(
    string AuditId,
    string DeviceId,
    string OperationKind,
    string LogicalKey,
    string ValueSummary,
    string ResultTransportStatus,
    string? ProtocolStatus,
    DateTimeOffset RequestedAtUtc,
    long DurationMs);

/// <summary>系统支持的设备配置 Profile 模板响应。</summary>
public sealed record DeviceProfilesResponse(
    IReadOnlyList<DeviceProfileTemplate> Templates);

/// <summary>设备 Profile 预设模板。</summary>
public sealed record DeviceProfileTemplate(
    string ProfileId,
    string DeviceType,
    string Protocol,
    string DefaultConnectionJson,
    string DefaultBindingJson,
    string? DefaultTimingJson);
