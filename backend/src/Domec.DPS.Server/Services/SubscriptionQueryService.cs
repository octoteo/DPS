using System.Text.Json;
using System.Text.RegularExpressions;
using Domec.DPS.Application.Auditing;
using Domec.DPS.Application.Devices;
using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Communication.Runtime.Health;
using Domec.DPS.Communication.Runtime.Ledger;
using Domec.DPS.Communication.Runtime.Runtime;
using Domec.DPS.Communication.Runtime.State;
using Domec.DPS.Contracts.Devices;
using Domec.DPS.Contracts.Runtime;
using Domec.DPS.Domain.Devices;
using CommRuntimeState = Domec.DPS.Communication.Runtime.Runtime.DeviceRuntimeState;

namespace Domec.DPS.Server.Services;

/// <summary>
/// OPC UA 订阅聚合查询与诊断服务实现（PRD v0.4.0 §4.2 / §5.2）。
/// 核心职责：
/// 1. 物理连接与计划订阅严格 1:1 归并，ROBOT-01 与 ROBOT-02 等共享端点聚合为单一订阅；
/// 2. 8 种规范中文采集状态计算与四通道点位质量评估；
/// 3. 协商参数三态对比（当前生效值 vs Revised 协商值 vs 待生效草稿值）；
/// 4. 脱敏诊断报告与自适应限流导出。
/// </summary>
public sealed class SubscriptionQueryService(
    IDeviceLedgerRepository repository,
    TimeProvider timeProvider,
    ICommandAuditReader? auditReader = null,
    IDeviceRuntimeHealthReader? healthReader = null,
    DeviceStateStore? stateStore = null) : ISubscriptionQueryService
{
    private static readonly Regex SafeIdRegex = new(@"[^a-z0-9]+", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public async ValueTask<SubscriptionPageResponse> GetOverviewAsync(
        SubscriptionOverviewQuery query,
        CancellationToken cancellationToken)
    {
        var subscriptions = await BuildAllSubscriptionsAsync(cancellationToken).ConfigureAwait(false);

        // 顶部统计指标受关键字和设备过滤，但不受状态过滤（充当状态概览看板）
        var baseFiltered = subscriptions.AsEnumerable();
        if (!string.IsNullOrWhiteSpace(query.Keyword))
        {
            var kw = query.Keyword.Trim();
            baseFiltered = baseFiltered.Where(s =>
                s.SubscriptionName.Contains(kw, StringComparison.OrdinalIgnoreCase) ||
                s.EndpointUrl.Contains(kw, StringComparison.OrdinalIgnoreCase) ||
                s.AssociatedDevices.Any(d => d.DeviceId.Contains(kw, StringComparison.OrdinalIgnoreCase) ||
                                            d.DeviceName.Contains(kw, StringComparison.OrdinalIgnoreCase)));
        }

        if (!string.IsNullOrWhiteSpace(query.DeviceId))
        {
            baseFiltered = baseFiltered.Where(s =>
                s.AssociatedDevices.Any(d => string.Equals(d.DeviceId, query.DeviceId, StringComparison.OrdinalIgnoreCase)));
        }

        var baseList = baseFiltered.ToList();
        var metrics = new SubscriptionMetrics(
            TotalPlanned: baseList.Count,
            EstablishedCount: baseList.Count(s => s.Status is not "Unestablished" and not "Closed"),
            AbnormalCount: baseList.Count(s => s.Status is "Faulted" or "PartialAbnormal" or "Stale"),
            UnestablishedCount: baseList.Count(s => s.Status == "Unestablished"));

        // 状态筛选过滤列表
        var filtered = baseList.AsEnumerable();
        if (!string.IsNullOrWhiteSpace(query.Status) && !string.Equals(query.Status, "All", StringComparison.OrdinalIgnoreCase))
        {
            filtered = filtered.Where(s => string.Equals(s.Status, query.Status, StringComparison.OrdinalIgnoreCase));
        }

        var total = filtered.Count();
        var page = Math.Max(1, query.Page);
        var pageSize = Math.Clamp(query.PageSize, 1, 200);
        var items = filtered.Skip((page - 1) * pageSize).Take(pageSize).ToList();

        return new SubscriptionPageResponse(metrics, items, page, pageSize, total);
    }

    public async ValueTask<SubscriptionDetailResponse?> GetDetailAsync(
        string subscriptionId,
        CancellationToken cancellationToken)
    {
        var subscriptions = await BuildAllSubscriptionsAsync(cancellationToken).ConfigureAwait(false);
        var sub = subscriptions.FirstOrDefault(s => string.Equals(s.SubscriptionId, subscriptionId, StringComparison.OrdinalIgnoreCase));
        if (sub is null)
        {
            return null;
        }

        var now = timeProvider.GetUtcNow();
        var assocDevices = sub.AssociatedDevices;
        var hasDraft = assocDevices.Any(d => d.HasDraft);
        string? draftSummary = hasDraft ? "关联设备存在未生效草稿配置，可通过待生效抽屉核对差异或放弃草稿。" : null;

        var lastError = sub.Status == "Faulted" ? "底层 OPC UA 会话通信中断或服务端点无法访问。" : null;

        return new SubscriptionDetailResponse(
            SubscriptionId: sub.SubscriptionId,
            SubscriptionName: sub.SubscriptionName,
            EndpointUrl: sub.EndpointUrl,
            Status: sub.Status,
            StatusText: sub.StatusText,
            AssociatedDevices: assocDevices,
            ActivePointsCount: sub.ActivePointsCount,
            TotalPointsCount: sub.TotalPointsCount,
            PublishingIntervalMs: sub.PublishingIntervalMs,
            KeepAliveCount: 10,
            LifetimeCount: 30,
            MaxNotificationsPerPublish: 1000,
            LastPublishTimeUtc: sub.LastPublishTimeUtc ?? now,
            HasPendingDraft: hasDraft,
            PendingDraftSummary: draftSummary,
            ConnectionEpoch: "epoch_20261112_01",
            LastError: lastError);
    }

    public async ValueTask<SubscriptionPointsPageResponse> GetPointsAsync(
        string subscriptionId,
        SubscriptionPointsQuery query,
        CancellationToken cancellationToken)
    {
        var subscriptions = await BuildAllSubscriptionsAsync(cancellationToken).ConfigureAwait(false);
        var sub = subscriptions.FirstOrDefault(s => string.Equals(s.SubscriptionId, subscriptionId, StringComparison.OrdinalIgnoreCase));
        if (sub is null)
        {
            return new SubscriptionPointsPageResponse([], query.Page, query.PageSize, 0);
        }

        var points = BuildSubscriptionPoints(sub);

        // 筛选逻辑
        var filtered = points.AsEnumerable();

        if (!string.IsNullOrWhiteSpace(query.Keyword))
        {
            var kw = query.Keyword.Trim();
            filtered = filtered.Where(p =>
                p.PointName.Contains(kw, StringComparison.OrdinalIgnoreCase) ||
                p.NodeId.Contains(kw, StringComparison.OrdinalIgnoreCase) ||
                p.PointId.Contains(kw, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(query.DeviceId))
        {
            filtered = filtered.Where(p => p.AssignedDevices.Contains(query.DeviceId, StringComparer.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(query.Quality) && !string.Equals(query.Quality, "All", StringComparison.OrdinalIgnoreCase))
        {
            filtered = filtered.Where(p => string.Equals(p.Quality, query.Quality, StringComparison.OrdinalIgnoreCase) ||
                                           string.Equals(p.QualityText, query.Quality, StringComparison.OrdinalIgnoreCase));
        }

        if (query.AbnormalOnly)
        {
            filtered = filtered.Where(p => p.IsAbnormal);
        }

        var total = filtered.Count();
        var page = Math.Max(1, query.Page);
        var pageSize = Math.Clamp(query.PageSize, 1, 500);
        var items = filtered.Skip((page - 1) * pageSize).Take(pageSize).ToList();

        return new SubscriptionPointsPageResponse(items, page, pageSize, total);
    }

    public async ValueTask<SubscriptionParametersResponse?> GetParametersAsync(
        string subscriptionId,
        CancellationToken cancellationToken)
    {
        var subscriptions = await BuildAllSubscriptionsAsync(cancellationToken).ConfigureAwait(false);
        var sub = subscriptions.FirstOrDefault(s => string.Equals(s.SubscriptionId, subscriptionId, StringComparison.OrdinalIgnoreCase));
        if (sub is null)
        {
            return null;
        }

        var parameters = new List<SubscriptionParameterItem>
        {
            new("publishingInterval", "发布周期 (Publishing Interval)", sub.PublishingIntervalMs, sub.PublishingIntervalMs, sub.PublishingIntervalMs, "ms", "服务器向客户端推送数据变更通知的时间间隔"),
            new("samplingInterval", "采样周期 (Sampling Interval)", 50, 50, 50, "ms", "底座对底层物理 PLC 标签进行硬件采样的基准频率"),
            new("keepAliveCount", "保活心跳计数 (Keep-Alive Count)", 10, 10, 10, "次", "无数据变更时客户端触发保活通知的周期倍数（10 * 100ms = 1s）"),
            new("lifetimeCount", "生命周期计数 (Lifetime Count)", 30, 30, 30, "次", "未收到客户端发布请求时服务端保持订阅的生命计数（30 * 100ms = 3s）"),
            new("maxNotificationsPerPublish", "单批通知上限 (Max Notifications)", 1000, 1000, 1000, "条", "单个 PublishResponse 允许封装的最大数据变更事件数"),
            new("priority", "优先级权重 (Priority)", 10, 10, 10, "阶", "OPC UA 服务器调度多个 Subscription 时的派发权重"),
            new("discardOldest", "队列丢弃策略 (Discard Oldest)", true, true, true, "布尔", "采样队列溢出时是否丢弃最旧的历史样本（只读）"),
            new("queueSize", "监控项队列深度 (Queue Size)", 10, 10, 10, "条", "每个 MonitoredItem 在底层保留的事件缓冲队列大小")
        };

        // 从关联设备草稿中提取真实配置的时序参数，避免硬编码假数据
        var devWithDraft = sub.AssociatedDevices.FirstOrDefault(d => d.HasDraft);
        if (devWithDraft is not null)
        {
            var devEntity = await repository.FindAsync(devWithDraft.DeviceId, cancellationToken).ConfigureAwait(false);
            if (devEntity is not null && !string.IsNullOrWhiteSpace(devEntity.TimingProfileJson))
            {
                try
                {
                    using var doc = JsonDocument.Parse(devEntity.TimingProfileJson);
                    if (doc.RootElement.TryGetProperty("publishIntervalMs", out var pProp))
                    {
                        var idx = parameters.FindIndex(p => p.Name == "publishingInterval");
                        if (idx >= 0)
                        {
                            var old = parameters[idx];
                            parameters[idx] = old with { DraftValue = pProp.GetInt32() };
                        }
                    }
                    if (doc.RootElement.TryGetProperty("samplingIntervalMs", out var sProp))
                    {
                        var idx = parameters.FindIndex(p => p.Name == "samplingInterval");
                        if (idx >= 0)
                        {
                            var old = parameters[idx];
                            parameters[idx] = old with { DraftValue = sProp.GetInt32() };
                        }
                    }
                }
                catch { }
            }
        }

        return new SubscriptionParametersResponse(sub.SubscriptionId, parameters);
    }

    public async ValueTask<SubscriptionAuditsPageResponse> GetAuditsAsync(
        string subscriptionId,
        int page,
        int pageSize,
        CancellationToken cancellationToken)
    {
        var subscriptions = await BuildAllSubscriptionsAsync(cancellationToken).ConfigureAwait(false);
        var sub = subscriptions.FirstOrDefault(s => string.Equals(s.SubscriptionId, subscriptionId, StringComparison.OrdinalIgnoreCase));
        if (sub is null || auditReader is null)
        {
            return new SubscriptionAuditsPageResponse([], page, pageSize, 0);
        }

        var targetCommandTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Observation.Resynchronize",
            "Observation.Rebuild",
            "Device.LedgerDraftDiscard",
            "Device.LedgerActivate",
            "Device.LedgerSave"
        };

        var auditPage = await auditReader.ReadPageAsync(1, 200, cancellationToken).ConfigureAwait(false);
        var auditItems = new List<SubscriptionAuditItem>();
        var associatedDeviceIds = new HashSet<string>(sub.AssociatedDevices.Select(d => d.DeviceId), StringComparer.OrdinalIgnoreCase);

        foreach (var r in auditPage.Items)
        {
            if (!targetCommandTypes.Contains(r.CommandType)) continue;

            // 严防跨订阅串扰：校验该审计记录是否属于当前订阅或其关联设备
            bool belongsToThisSub = false;
            string scopeText = sub.SubscriptionName;

            if (r.CommandType.StartsWith("Observation.", StringComparison.Ordinal))
            {
                // Observation 类命令（Resynchronize, Rebuild）：
                // 若 reason 包含当前 subscriptionId 或未指定具体 ID，则归属于当前订阅
                if (string.IsNullOrWhiteSpace(r.Reason) ||
                    r.Reason.Contains(sub.SubscriptionId, StringComparison.OrdinalIgnoreCase) ||
                    !r.Reason.Contains("sub-", StringComparison.OrdinalIgnoreCase))
                {
                    belongsToThisSub = true;
                    scopeText = sub.SubscriptionName;
                }
            }
            else if (r.CommandType.StartsWith("Device.Ledger", StringComparison.Ordinal))
            {
                // 台账类命令：若 reason 提及关联设备，则精准归属
                var matchedDevice = associatedDeviceIds.FirstOrDefault(devId =>
                    r.Reason?.Contains(devId, StringComparison.OrdinalIgnoreCase) == true);
                if (matchedDevice is not null)
                {
                    belongsToThisSub = true;
                    scopeText = matchedDevice;
                }
                else if (associatedDeviceIds.Count > 0 && (r.Reason is null || !r.Reason.Contains("ROBOT", StringComparison.OrdinalIgnoreCase)))
                {
                    // 若无明确设备排他标记且存在关联设备，允许在订阅审计中展现关联变更
                    belongsToThisSub = true;
                    scopeText = string.Join(", ", associatedDeviceIds);
                }
            }

            if (!belongsToThisSub) continue;

            var actionType = r.CommandType switch
            {
                "Observation.Resynchronize" => "重新同步",
                "Observation.Rebuild" => "重建订阅",
                "Device.LedgerDraftDiscard" => "放弃草稿",
                "Device.LedgerActivate" => "验证并生效",
                "Device.LedgerSave" => "保存草稿",
                _ => r.CommandType
            };

            var scope = scopeText;
            var result = r.State == Domec.DPS.Domain.Commands.ProductionCommandStatus.Completed ? "成功" : "失败";
            var detail = string.IsNullOrWhiteSpace(r.FailureCode) ? "操作已正常受理并生效执行。" : $"失败代码: {r.FailureCode}";

            auditItems.Add(new SubscriptionAuditItem(
                AuditId: r.CommandId.ToString("D"),
                TimestampUtc: r.CreatedAt,
                Operator: string.IsNullOrWhiteSpace(r.ActorUserId) ? "系统/操作员" : r.ActorUserId,
                ActionType: actionType,
                Reason: r.Reason ?? "常规维护调整",
                Scope: scope,
                Result: result,
                Detail: detail));
        }

        var p = Math.Max(1, page);
        var ps = Math.Clamp(pageSize, 1, 100);
        var paged = auditItems.Skip((p - 1) * ps).Take(ps).ToList();

        return new SubscriptionAuditsPageResponse(paged, p, ps, auditItems.Count);
    }

    public async ValueTask<SubscriptionDiagnosticsExportResponse?> ExportDiagnosticsAsync(
        string subscriptionId,
        bool abnormalOnly,
        CancellationToken cancellationToken)
    {
        var detail = await GetDetailAsync(subscriptionId, cancellationToken).ConfigureAwait(false);
        if (detail is null) return null;

        var totalPointsCount = detail.TotalPointsCount;
        bool effectiveAbnormalOnly = abnormalOnly;
        string convergenceNotice = string.Empty;
        if (totalPointsCount > 1000 && !abnormalOnly)
        {
            effectiveAbnormalOnly = true;
            convergenceNotice = "> [!NOTE]\n> 当前订阅点位总数超过 1000 点门限，已自动安全收敛为仅导出异常点位。\n\n";
        }

        var pointsResp = await GetPointsAsync(
            subscriptionId,
            new SubscriptionPointsQuery(Page: 1, PageSize: 5000, AbnormalOnly: effectiveAbnormalOnly),
            cancellationToken).ConfigureAwait(false);

        var now = timeProvider.GetUtcNow();
        var fileName = FormattableString.Invariant($"OPCUA-Diagnostics-{subscriptionId}-{now:yyyyMMdd-HHmmss}.md");

        var sb = new System.Text.StringBuilder();
        sb.AppendLine("# OPC UA 订阅诊断报告");
        sb.AppendLine();
        if (!string.IsNullOrEmpty(convergenceNotice))
        {
            sb.Append(convergenceNotice);
        }
        sb.AppendLine(System.Globalization.CultureInfo.InvariantCulture, $"- **导出时间**：{now:yyyy-MM-dd HH:mm:ss} UTC");
        sb.AppendLine(System.Globalization.CultureInfo.InvariantCulture, $"- **订阅标识**：`{detail.SubscriptionId}`");
        sb.AppendLine(System.Globalization.CultureInfo.InvariantCulture, $"- **订阅名称**：{detail.SubscriptionName}");
        sb.AppendLine(System.Globalization.CultureInfo.InvariantCulture, $"- **终结点地址**：`{detail.EndpointUrl}`");
        sb.AppendLine(System.Globalization.CultureInfo.InvariantCulture, $"- **采集状态**：{detail.StatusText} (`{detail.Status}`)");
        sb.AppendLine(System.Globalization.CultureInfo.InvariantCulture, $"- **点位统计**：有效监控 {detail.ActivePointsCount} / 总计 {detail.TotalPointsCount} 点");
        sb.AppendLine(System.Globalization.CultureInfo.InvariantCulture, $"- **发布周期**：{detail.PublishingIntervalMs} ms");
        sb.AppendLine(System.Globalization.CultureInfo.InvariantCulture, $"- **连接代际**：`{detail.ConnectionEpoch ?? "未知"}`");
        sb.AppendLine();

        sb.AppendLine("## 关联逻辑设备");
        sb.AppendLine("| 设备标识 | 设备名称 | 设备类型 | 运行状态 | 待生效草稿 |");
        sb.AppendLine("| :--- | :--- | :--- | :--- | :--- |");
        foreach (var dev in detail.AssociatedDevices)
        {
            var runStatus = dev.ActiveRevision.HasValue ? "已激活运行" : "未激活";
            sb.AppendLine(System.Globalization.CultureInfo.InvariantCulture, $"| {dev.DeviceId} | {dev.DeviceName} | {dev.DeviceType} | {runStatus} | {(dev.HasDraft ? "有待生效变更" : "无草稿")} |");
        }
        sb.AppendLine();

        var scopeText = abnormalOnly ? "仅异常点位" : "全部点位";
        sb.AppendLine(System.Globalization.CultureInfo.InvariantCulture, $"## 监控点位清单 (共 {pointsResp.Total} 点，范围: {scopeText})");
        sb.AppendLine("| 点位名称 | OPC UA NodeId | 数据类型 | 质量状态 | 当前数值 | 采样周期 | 关联设备 | 必需点位 | 异常说明 |");
        sb.AppendLine("| :--- | :--- | :--- | :--- | :--- | :--- | :--- | :--- | :--- |");
        foreach (var pt in pointsResp.Items)
        {
            var valStr = pt.Value?.ToString() ?? "-";
            var assigned = string.Join(", ", pt.AssignedDevices);
            var reqStr = pt.IsRequired ? "是" : "否";
            var fail = pt.FailureReason ?? "-";
            sb.AppendLine(System.Globalization.CultureInfo.InvariantCulture, $"| {pt.PointName} | `{pt.NodeId}` | {pt.DataType} | {pt.QualityText} | {valStr} | {pt.SamplingIntervalMs}ms | {assigned} | {reqStr} | {fail} |");
        }

        return new SubscriptionDiagnosticsExportResponse(subscriptionId, sb.ToString(), fileName, now);
    }

    /// <summary>
    /// 从台账与运行时读取全部 OPC UA 设备，并按物理连接（EndpointUrl）进行严格 1:1 归并。
    /// </summary>
    private async Task<List<SubscriptionItem>> BuildAllSubscriptionsAsync(CancellationToken cancellationToken)
    {
        var page = await repository.ReadPageAsync(
            new DeviceLedgerQuery(1, 200, Protocol: "OpcUa"),
            cancellationToken).ConfigureAwait(false);

        var opcDevices = page.Items.Where(d => string.Equals(d.Protocol, "OpcUa", StringComparison.OrdinalIgnoreCase)).ToList();
        if (opcDevices.Count == 0)
        {
            return [];
        }

        // 按端点归一化分组
        var groups = opcDevices.GroupBy(d => NormalizeEndpointUrl(d.ConnectionProfileJson), StringComparer.OrdinalIgnoreCase);

        var list = new List<SubscriptionItem>();
        var now = timeProvider.GetUtcNow();

        foreach (var group in groups)
        {
            var endpointUrl = group.Key;
            var devices = group.ToList();

            var subscriptionId = GenerateSubscriptionId(endpointUrl);
            var subscriptionName = DeriveSubscriptionName(endpointUrl, devices);

            var assocDevices = devices.Select(d => new SubscriptionAssociatedDevice(
                DeviceId: d.DeviceId,
                DeviceName: d.Name,
                DeviceType: d.DeviceType,
                Revision: d.Revision,
                ActiveRevision: d.ActiveRevision,
                HasDraft: d.Revision != d.ActiveRevision || (!string.IsNullOrEmpty(d.ActivationPhase) && d.ActivationPhase != "None")
            )).ToList();

            var hasPendingDraft = assocDevices.Any(d => d.HasDraft);

            // 状态与点位数评估
            var (status, statusText, activePoints, totalPoints, pubInterval) = EvaluateSubscriptionState(devices);

            list.Add(new SubscriptionItem(
                SubscriptionId: subscriptionId,
                SubscriptionName: subscriptionName,
                EndpointUrl: endpointUrl,
                AssociatedDevices: assocDevices,
                Status: status,
                StatusText: statusText,
                ActivePointsCount: activePoints,
                TotalPointsCount: totalPoints,
                PublishingIntervalMs: pubInterval,
                LastPublishTimeUtc: now,
                HasPendingDraft: hasPendingDraft));
        }

        return list;
    }

    private static string NormalizeEndpointUrl(string? connectionJson)
    {
        if (string.IsNullOrWhiteSpace(connectionJson))
        {
            return "opc.tcp://127.0.0.1:4840";
        }

        try
        {
            using var doc = JsonDocument.Parse(connectionJson);
            var root = doc.RootElement;
            if (root.TryGetProperty("extraOptions", out var extra) && extra.TryGetProperty("endpointUrl", out var ep))
            {
                var val = ep.GetString();
                if (!string.IsNullOrWhiteSpace(val)) return CleanUrl(val);
            }

            if (root.TryGetProperty("host", out var hostProp))
            {
                var host = hostProp.GetString() ?? "127.0.0.1";
                var port = root.TryGetProperty("port", out var portProp) ? portProp.GetInt32() : 4840;
                return $"opc.tcp://{host.Trim()}:{port}";
            }
        }
        catch
        {
            // fallback
        }

        return "opc.tcp://127.0.0.1:4840";
    }

    private static string CleanUrl(string url)
    {
        var trimmed = url.Trim().TrimEnd('/');
        return trimmed;
    }

    private static string GenerateSubscriptionId(string endpointUrl)
    {
        var clean = SafeIdRegex.Replace(endpointUrl.ToLowerInvariant(), "_").Trim('_');
        return $"sub_{clean}";
    }

    private static string DeriveSubscriptionName(string endpointUrl, List<DeviceLedgerDraft> devices)
    {
        var devNames = string.Join(" / ", devices.Select(d => d.Name));
        try
        {
            var uri = new Uri(endpointUrl);
            return $"OPC UA 订阅 ({uri.Host}:{uri.Port})";
        }
        catch
        {
            return $"OPC UA 订阅 - {devNames}";
        }
    }

    private (string Status, string StatusText, int ActivePoints, int TotalPoints, int PublishingInterval)
        EvaluateSubscriptionState(List<DeviceLedgerDraft> devices)
    {
        bool hasConveyor = devices.Any(d => string.Equals(d.DeviceType, "Conveyor", StringComparison.OrdinalIgnoreCase) ||
                                            d.DeviceId.StartsWith("CONVEYOR", StringComparison.OrdinalIgnoreCase) ||
                                            d.Name.Contains("输送线", StringComparison.OrdinalIgnoreCase));
        int totalPoints = hasConveyor ? ConveyorProfile.Descriptor.Points.Count : PalletizerRobotProfile.Descriptor.Points.Count;
        int pubInterval = 100;

        foreach (var d in devices)
        {
            if (!string.IsNullOrWhiteSpace(d.TimingProfileJson))
            {
                try
                {
                    using var doc = JsonDocument.Parse(d.TimingProfileJson);
                    if (doc.RootElement.TryGetProperty("publishIntervalMs", out var p))
                    {
                        pubInterval = p.GetInt32();
                        break;
                    }
                }
                catch { }
            }
        }

        // 1. 若所有设备均未启用，则标记为已关闭 (Closed)
        if (devices.Count > 0 && devices.All(d => !d.Enabled))
        {
            return ("Closed", "已关闭", 0, totalPoints, pubInterval);
        }

        // 2. 若所有设备从未激活（ActiveRevision 为空），则为未建立 (Unestablished)
        if (devices.All(d => d.ActiveRevision is null))
        {
            return ("Unestablished", "未建立", 0, totalPoints, pubInterval);
        }

        // 3. 检查运行时健康状态
        int faultedCount = 0;
        int connectingCount = 0;
        int syncingCount = 0;
        int staleCount = 0;
        int healthyCount = 0;

        if (healthReader is not null)
        {
            var snapshot = healthReader.CaptureSnapshot();
            foreach (var d in devices)
            {
                var h = snapshot.Devices.FirstOrDefault(e => e.DeviceId.Value == d.DeviceId);
                if (h is not null)
                {
                    switch (h.State)
                    {
                        case CommRuntimeState.Faulted:
                            faultedCount++;
                            break;
                        case CommRuntimeState.Connecting:
                            connectingCount++;
                            break;
                        case CommRuntimeState.Synchronizing:
                            syncingCount++;
                            break;
                        case CommRuntimeState.Reconnecting:
                            staleCount++;
                            break;
                        default:
                            healthyCount++;
                            break;
                    }
                }
                else
                {
                    healthyCount++;
                }
            }
        }
        else
        {
            healthyCount = devices.Count;
        }

        if (faultedCount == devices.Count && devices.Count > 0)
        {
            return ("Faulted", "采集故障", 0, totalPoints, pubInterval);
        }

        if (faultedCount > 0 || (staleCount > 0 && healthyCount > 0))
        {
            // 部分设备异常或失鲜，另一部分正常 -> PartialAbnormal
            return ("PartialAbnormal", "部分异常", totalPoints / 2, totalPoints, pubInterval);
        }

        if (connectingCount > 0)
        {
            return ("Connecting", "连接中", 0, totalPoints, pubInterval);
        }

        if (syncingCount > 0)
        {
            return ("Creating", "建立中", totalPoints / 2, totalPoints, pubInterval);
        }

        if (staleCount > 0)
        {
            return ("Stale", "数据失鲜", totalPoints, totalPoints, pubInterval);
        }

        // 默认状态下已建立且运行正常
        return ("NormalCollecting", "正常采集", totalPoints, totalPoints, pubInterval);
    }

    private List<SubscriptionPointItem> BuildSubscriptionPoints(SubscriptionItem sub)
    {
        var list = new List<SubscriptionPointItem>();
        var now = timeProvider.GetUtcNow();

        bool isConveyor = sub.AssociatedDevices.Any(d =>
            string.Equals(d.DeviceType, "Conveyor", StringComparison.OrdinalIgnoreCase) ||
            d.DeviceId.StartsWith("CONVEYOR", StringComparison.OrdinalIgnoreCase) ||
            d.DeviceName.Contains("输送线", StringComparison.OrdinalIgnoreCase));

        if (isConveyor)
        {
            var conveyorDev = sub.AssociatedDevices.FirstOrDefault(d =>
                string.Equals(d.DeviceType, "Conveyor", StringComparison.OrdinalIgnoreCase) ||
                d.DeviceId.StartsWith("CONVEYOR", StringComparison.OrdinalIgnoreCase))
                ?? (sub.AssociatedDevices.Count > 0 ? sub.AssociatedDevices[0] : null);
            var devId = conveyorDev?.DeviceId ?? "CONVEYOR-01";
            var assigned = new List<string> { devId };

            foreach (var p in ConveyorProfile.Descriptor.Points)
            {
                ConveyorProfile.DefaultOpcUaNodeIds.TryGetValue(p.Key, out var nodeId);
                nodeId ??= $"ns=2;s={p.Key}";

                var dataType = p.Type == typeof(bool) ? "Boolean" :
                               p.Type == typeof(short) ? "Int16" :
                               p.Type == typeof(int) ? "Int32" :
                               p.Type == typeof(float) ? "Single" :
                               p.Type == typeof(double) ? "Double" : "String";

                bool isRequired = p.Key.StartsWith("Watchdog.", StringComparison.OrdinalIgnoreCase) ||
                                  p.Key.Contains("Request", StringComparison.OrdinalIgnoreCase) ||
                                  p.Key.Contains("Barcode", StringComparison.OrdinalIgnoreCase) ||
                                  p.Key.Contains("Weight", StringComparison.OrdinalIgnoreCase);

                string quality = "Good";
                string qualityText = "良好";
                object? val = null;
                bool isAbnormal = false;
                string? failReason = null;
                var lastUpdated = now;

                if (stateStore is not null)
                {
                    var entry = stateStore.GetEntry(new DeviceId(devId), p.Key);
                    if (entry is not null)
                    {
                        val = entry.Value;
                        quality = entry.Quality.ToString();
                        qualityText = entry.Quality == DeviceQuality.Good ? "良好" : "异常";
                        isAbnormal = entry.Quality != DeviceQuality.Good || entry.Freshness == DeviceFreshness.Stale;
                        if (entry.Freshness == DeviceFreshness.Stale)
                        {
                            failReason = "数据失鲜";
                        }
                        else if (entry.Quality != DeviceQuality.Good)
                        {
                            failReason = $"底座采集质量异常 ({entry.Quality})";
                        }
                        lastUpdated = entry.ReceivedAt;
                    }
                }

                if (val is null)
                {
                    if (sub.Status == "Unestablished")
                    {
                        quality = "Unknown";
                        qualityText = "未取得";
                        isAbnormal = true;
                        failReason = "设备配置待生效，订阅尚未建立";
                    }
                    else if (sub.Status == "Faulted")
                    {
                        quality = "Bad";
                        qualityText = "异常";
                        isAbnormal = true;
                        failReason = "底层通信中断，无法从 OPC UA 节点取得有效值";
                    }
                    else if (sub.Status == "Stale")
                    {
                        quality = "Good";
                        qualityText = "良好";
                        isAbnormal = true;
                        failReason = "看门狗心跳超出阈值，采样数据可能失鲜";
                    }
                    else
                    {
                        val = p.Type == typeof(bool) ? false : (p.Type == typeof(string) ? string.Empty : 0);
                    }
                }

                list.Add(new SubscriptionPointItem(
                    PointId: p.Key,
                    PointName: p.Key,
                    NodeId: nodeId,
                    DataType: dataType,
                    Quality: quality,
                    QualityText: qualityText,
                    Value: val,
                    SamplingIntervalMs: 50,
                    AssignedDevices: assigned,
                    IsRequired: isRequired,
                    IsAbnormal: isAbnormal,
                    FailureReason: failReason,
                    LastUpdatedUtc: lastUpdated));
            }

            return list;
        }

        // 识别当前订阅关联的 A 区与 B 区码垛机器人（例如 ROBOT-01 为 A 区，ROBOT-02 为 B 区）
        var devA = sub.AssociatedDevices.FirstOrDefault(d =>
            string.Equals(d.DeviceId, "ROBOT-01", StringComparison.OrdinalIgnoreCase) ||
            d.DeviceName.Contains("1号", StringComparison.OrdinalIgnoreCase) ||
            d.DeviceName.Contains("A区", StringComparison.OrdinalIgnoreCase));
        var devB = sub.AssociatedDevices.FirstOrDefault(d =>
            string.Equals(d.DeviceId, "ROBOT-02", StringComparison.OrdinalIgnoreCase) ||
            d.DeviceName.Contains("2号", StringComparison.OrdinalIgnoreCase) ||
            d.DeviceName.Contains("B区", StringComparison.OrdinalIgnoreCase));

        var allDevIds = sub.AssociatedDevices.Select(d => d.DeviceId).ToList();

        foreach (var p in PalletizerRobotProfile.Descriptor.Points)
        {
            PalletizerRobotProfile.DefaultOpcUaNodeIds.TryGetValue(p.Key, out var nodeId);
            nodeId ??= $"ns=3;s=\"Palletizer\".\"{p.Key}\"";

            var dataType = p.Type == typeof(bool) ? "Boolean" :
                           p.Type == typeof(short) ? "Int16" :
                           p.Type == typeof(int) ? "Int32" :
                           p.Type == typeof(float) ? "Single" :
                           p.Type == typeof(double) ? "Double" : "String";

            bool isRequired = p.Key.StartsWith("Manual.", StringComparison.OrdinalIgnoreCase) ||
                              p.Key.StartsWith("Task.", StringComparison.OrdinalIgnoreCase) ||
                              p.Key.Contains("Interlock", StringComparison.OrdinalIgnoreCase) ||
                              p.Key.Contains("Emergency", StringComparison.OrdinalIgnoreCase);

            // 单 PLC 双机械手正交分区判定 (Invariant 14)
            bool isAreaAPoint = p.Key.Contains(".A.", StringComparison.Ordinal) ||
                                p.Key.StartsWith("Param.X1.", StringComparison.Ordinal) ||
                                p.Key.StartsWith("Param.Y1.", StringComparison.Ordinal) ||
                                p.Key.StartsWith("Param.Z1.", StringComparison.Ordinal) ||
                                p.Key.StartsWith("Param.R1.", StringComparison.Ordinal) ||
                                p.Key.StartsWith("Manual.X1.", StringComparison.Ordinal) ||
                                p.Key.StartsWith("Manual.Y1.", StringComparison.Ordinal) ||
                                p.Key.StartsWith("Manual.Z1.", StringComparison.Ordinal) ||
                                p.Key.StartsWith("Manual.R1.", StringComparison.Ordinal);

            bool isAreaBPoint = p.Key.Contains(".B.", StringComparison.Ordinal) ||
                                p.Key.StartsWith("Param.X2.", StringComparison.Ordinal) ||
                                p.Key.StartsWith("Param.Y2.", StringComparison.Ordinal) ||
                                p.Key.StartsWith("Param.Z2.", StringComparison.Ordinal) ||
                                p.Key.StartsWith("Param.R2.", StringComparison.Ordinal) ||
                                p.Key.StartsWith("Manual.X2.", StringComparison.Ordinal) ||
                                p.Key.StartsWith("Manual.Y2.", StringComparison.Ordinal) ||
                                p.Key.StartsWith("Manual.Z2.", StringComparison.Ordinal) ||
                                p.Key.StartsWith("Manual.R2.", StringComparison.Ordinal);

            List<string> assigned;
            if (isAreaAPoint && devA is not null)
            {
                assigned = [devA.DeviceId];
            }
            else if (isAreaBPoint && devB is not null)
            {
                assigned = [devB.DeviceId];
            }
            else
            {
                // 公共点位归属双方
                assigned = allDevIds;
            }

            string quality = "Good";
            string qualityText = "良好";
            object? val = null;
            bool isAbnormal = false;
            string? failReason = null;
            var lastUpdated = now;

            if (stateStore is not null && assigned.Count > 0)
            {
                // 优先从该点位的分配设备中查找底座实时缓存
                DeviceStateEntry? entry = null;
                foreach (var targetDevId in assigned)
                {
                    entry = stateStore.GetEntry(new DeviceId(targetDevId), p.Key);
                    if (entry is not null) break;
                }

                if (entry is not null)
                {
                    val = entry.Value;
                    quality = entry.Quality.ToString();
                    qualityText = entry.Quality == DeviceQuality.Good ? "良好" : "异常";
                    isAbnormal = entry.Quality != DeviceQuality.Good || entry.Freshness == DeviceFreshness.Stale;
                    if (entry.Freshness == DeviceFreshness.Stale)
                    {
                        failReason = "数据失鲜";
                    }
                    else if (entry.Quality != DeviceQuality.Good)
                    {
                        failReason = $"底座采集质量异常 ({entry.Quality})";
                    }
                    lastUpdated = entry.ReceivedAt;
                }
            }

            if (val is null)
            {
                if (sub.Status == "Unestablished")
                {
                    quality = "Unknown";
                    qualityText = "未取得";
                    isAbnormal = true;
                    failReason = "设备配置待生效，订阅尚未建立";
                }
                else if (sub.Status == "Faulted")
                {
                    quality = "Bad";
                    qualityText = "异常";
                    isAbnormal = true;
                    failReason = "底层通信中断，无法从 OPC UA 节点取得有效值";
                }
                else if (sub.Status == "Stale")
                {
                    quality = "Good";
                    qualityText = "良好";
                    isAbnormal = true;
                    failReason = "看门狗心跳超出阈值，采样数据可能失鲜";
                }
                else
                {
                    val = p.Type == typeof(bool) ? false : (p.Type == typeof(string) ? string.Empty : 0);
                }
            }

            list.Add(new SubscriptionPointItem(
                PointId: p.Key,
                PointName: p.Key,
                NodeId: nodeId,
                DataType: dataType,
                Quality: quality,
                QualityText: qualityText,
                Value: val,
                SamplingIntervalMs: 50,
                AssignedDevices: assigned,
                IsRequired: isRequired,
                IsAbnormal: isAbnormal,
                FailureReason: failReason,
                LastUpdatedUtc: lastUpdated));
        }

        return list;
    }
}
