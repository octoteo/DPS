namespace Domec.DPS.Contracts.Devices;

/// <summary>
/// 订阅管理全局统计看板指标（受关键字/设备筛选过滤，不受状态单选过滤）。
/// </summary>
public sealed record SubscriptionMetrics(
    int TotalPlanned,
    int EstablishedCount,
    int AbnormalCount,
    int UnestablishedCount);

/// <summary>
/// 订阅关联的逻辑设备简要信息。
/// </summary>
public sealed record SubscriptionAssociatedDevice(
    string DeviceId,
    string DeviceName,
    string DeviceType,
    int Revision,
    int? ActiveRevision,
    bool HasDraft);

/// <summary>
/// 计划订阅列表看板条目（按物理连接归并，1 连接 = 1 计划订阅）。
/// </summary>
public sealed record SubscriptionItem(
    string SubscriptionId,
    string SubscriptionName,
    string EndpointUrl,
    IReadOnlyList<SubscriptionAssociatedDevice> AssociatedDevices,
    string Status,
    string StatusText,
    int ActivePointsCount,
    int TotalPointsCount,
    int PublishingIntervalMs,
    DateTimeOffset? LastPublishTimeUtc,
    bool HasPendingDraft);

/// <summary>
/// 订阅看板分页响应。
/// </summary>
public sealed record SubscriptionPageResponse(
    SubscriptionMetrics Metrics,
    IReadOnlyList<SubscriptionItem> Items,
    int Page,
    int PageSize,
    int Total);

/// <summary>
/// 订阅详情响应。
/// </summary>
public sealed record SubscriptionDetailResponse(
    string SubscriptionId,
    string SubscriptionName,
    string EndpointUrl,
    string Status,
    string StatusText,
    IReadOnlyList<SubscriptionAssociatedDevice> AssociatedDevices,
    int ActivePointsCount,
    int TotalPointsCount,
    int PublishingIntervalMs,
    int KeepAliveCount,
    int LifetimeCount,
    int MaxNotificationsPerPublish,
    DateTimeOffset? LastPublishTimeUtc,
    bool HasPendingDraft,
    string? PendingDraftSummary,
    string? ConnectionEpoch,
    string? LastError);

/// <summary>
/// 订阅点位状态明细。
/// </summary>
public sealed record SubscriptionPointItem(
    string PointId,
    string PointName,
    string NodeId,
    string DataType,
    string Quality,
    string QualityText,
    object? Value,
    int SamplingIntervalMs,
    IReadOnlyList<string> AssignedDevices,
    bool IsRequired,
    bool IsAbnormal,
    string? FailureReason,
    DateTimeOffset? LastUpdatedUtc);

/// <summary>
/// 订阅点位分页响应。
/// </summary>
public sealed record SubscriptionPointsPageResponse(
    IReadOnlyList<SubscriptionPointItem> Items,
    int Page,
    int PageSize,
    int Total);

/// <summary>
/// 采集参数三态对比条目（配置值、Revised 协商值、草稿待生效值）。
/// </summary>
public sealed record SubscriptionParameterItem(
    string Name,
    string DisplayName,
    object? ActiveValue,
    object? RevisedValue,
    object? DraftValue,
    string Unit,
    string Description);

/// <summary>
/// 采集参数详情响应。
/// </summary>
public sealed record SubscriptionParametersResponse(
    string SubscriptionId,
    IReadOnlyList<SubscriptionParameterItem> Parameters);

/// <summary>
/// 订阅操作历史审计记录。
/// </summary>
public sealed record SubscriptionAuditItem(
    string AuditId,
    DateTimeOffset TimestampUtc,
    string Operator,
    string ActionType,
    string Reason,
    string Scope,
    string Result,
    string Detail);

/// <summary>
/// 订阅操作审计分页响应。
/// </summary>
public sealed record SubscriptionAuditsPageResponse(
    IReadOnlyList<SubscriptionAuditItem> Items,
    int Page,
    int PageSize,
    int Total);

/// <summary>
/// 订阅诊断脱敏报告导出响应。
/// </summary>
public sealed record SubscriptionDiagnosticsExportResponse(
    string SubscriptionId,
    string Content,
    string FileName,
    DateTimeOffset ExportedAtUtc);
