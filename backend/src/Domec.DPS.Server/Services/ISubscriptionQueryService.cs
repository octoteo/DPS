using Domec.DPS.Contracts.Devices;

namespace Domec.DPS.Server.Services;

/// <summary>
/// 订阅列表总览查询参数。
/// </summary>
public sealed record SubscriptionOverviewQuery(
    int Page = 1,
    int PageSize = 50,
    string? Keyword = null,
    string? Status = null,
    string? DeviceId = null);

/// <summary>
/// 订阅点位明细查询参数。
/// </summary>
public sealed record SubscriptionPointsQuery(
    int Page = 1,
    int PageSize = 50,
    string? Keyword = null,
    string? Quality = null,
    bool AbnormalOnly = false,
    string? DeviceId = null);

/// <summary>
/// OPC UA 订阅聚合查询与诊断服务接口（PRD §可观测性与订阅管理）。
/// </summary>
public interface ISubscriptionQueryService
{
    /// <summary>获取订阅看板与分页列表。</summary>
    ValueTask<SubscriptionPageResponse> GetOverviewAsync(SubscriptionOverviewQuery query, CancellationToken cancellationToken);

    /// <summary>获取指定订阅的详细信息。</summary>
    ValueTask<SubscriptionDetailResponse?> GetDetailAsync(string subscriptionId, CancellationToken cancellationToken);

    /// <summary>分页查询指定订阅下的监控点位及其数据质量。</summary>
    ValueTask<SubscriptionPointsPageResponse> GetPointsAsync(string subscriptionId, SubscriptionPointsQuery query, CancellationToken cancellationToken);

    /// <summary>查询指定订阅的协商采集参数三态对比。</summary>
    ValueTask<SubscriptionParametersResponse?> GetParametersAsync(string subscriptionId, CancellationToken cancellationToken);

    /// <summary>分页查询指定订阅的操作审计历史记录。</summary>
    ValueTask<SubscriptionAuditsPageResponse> GetAuditsAsync(string subscriptionId, int page, int pageSize, CancellationToken cancellationToken);

    /// <summary>生成脱敏 Markdown 诊断快照报告。</summary>
    ValueTask<SubscriptionDiagnosticsExportResponse?> ExportDiagnosticsAsync(string subscriptionId, bool abnormalOnly, CancellationToken cancellationToken);
}
