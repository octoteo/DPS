using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Domec.DPS.Application.Commands;
using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Communication.Abstractions.Io;
using Domec.DPS.Contracts.Auth;
using Domec.DPS.Contracts.Commands;
using Domec.DPS.Contracts.Devices;
using Microsoft.Extensions.DependencyInjection;

namespace Domec.DPS.Server.IntegrationTests;

/// <summary>
/// OPC UA 订阅管理（Work Item: opcua-subscription-management）端到端集成测试：
/// 1. 匿名与权限防御（需 Device.Read / Device.Configure / Device.Debug）；
/// 2. 物理连接 1:1 归并与双机械手单连接共享测试；
/// 3. 规范中文采集状态计算与指标统计；
/// 4. 采集参数协商对比、点位多维筛选与审计记录查询；
/// 5. 诊断脱敏 Markdown 导出闭环；
/// 6. 放弃草稿 (Device.LedgerDraftDiscard)、重新同步 (Observation.Resynchronize) 与重建 (Observation.Rebuild) 命令执行。
/// </summary>
public sealed class SubscriptionApiTests
{
    private const string UserName = "subscription-engineer";
    private const string Password = "Subscription-Passw0rd!";
    private static readonly JsonSerializerOptions WebJson = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task SubscriptionQuery_RejectsAnonymous_And_RequiresDeviceRead()
    {
        using var factory = new DpsWebApplicationFactory();
        using var anonymous = Client(factory);

        var response = await anonymous.GetAsync("/api/v1/subscriptions");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);

        // 创建无 Device.Read 权限的操作员
        await factory.SeedOperatorAsync("no-device-reader", Password, includeDeviceRead: false);
        using var noPermClient = Client(factory);
        await LoginAsync(noPermClient, "no-device-reader", Password);

        var forbidden = await noPermClient.GetAsync("/api/v1/subscriptions");
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
    }

    [Fact]
    public async Task SubscriptionsOverview_MergesSharedConnection_And_CalculatesMetrics()
    {
        using var factory = new DpsWebApplicationFactory();
        await factory.SeedOperatorAsync(UserName, Password, includeDeviceRead: true, includeDeviceConfigure: true, includeDeviceDebug: true);
        using var client = Client(factory);
        await LoginAsync(client, UserName, Password);

        // 查询订阅概览
        var overview = await client.GetFromJsonAsync<SubscriptionPageResponse>("/api/v1/subscriptions");
        Assert.NotNull(overview);

        // 验证指标存在
        Assert.NotNull(overview.Metrics);
        Assert.True(overview.Metrics.TotalPlanned > 0);
        Assert.True(overview.Total > 0);

        // 检查是否存在共享端点的订阅（例如 ROBOT-01 与 ROBOT-02 共享同一连接）
        var sharedSub = overview.Items.FirstOrDefault(s => s.AssociatedDevices.Count >= 2);
        if (sharedSub is not null)
        {
            Assert.Contains(sharedSub.AssociatedDevices, d => d.DeviceId == "ROBOT-01");
            Assert.Contains(sharedSub.AssociatedDevices, d => d.DeviceId == "ROBOT-02");
        }

        // 验证台账列表中的 ObservationSummary 扩展字段
        var ledgerPage = await client.GetFromJsonAsync<DeviceLedgerPageResponse>("/api/v1/devices");
        Assert.NotNull(ledgerPage);
        Assert.NotEmpty(ledgerPage.Items);
        var opcUaDevice = ledgerPage.Items.FirstOrDefault(d => d.Protocol == "OpcUa");
        if (opcUaDevice is not null)
        {
            Assert.NotNull(opcUaDevice.ObservationSummary);
            Assert.False(string.IsNullOrWhiteSpace(opcUaDevice.ObservationSummary));
        }
    }

    [Fact]
    public async Task SubscriptionDetail_And_SubResources_ReturnStructuredData()
    {
        using var factory = new DpsWebApplicationFactory();
        await factory.SeedOperatorAsync(UserName, Password, includeDeviceRead: true, includeDeviceConfigure: true, includeDeviceDebug: true);
        using var client = Client(factory);
        await LoginAsync(client, UserName, Password);

        var overview = await client.GetFromJsonAsync<SubscriptionPageResponse>("/api/v1/subscriptions");
        Assert.NotNull(overview);
        Assert.NotEmpty(overview.Items);
        var firstSub = overview.Items[0];

        // 1. 订阅详情
        var detail = await client.GetFromJsonAsync<SubscriptionDetailResponse>($"/api/v1/subscriptions/{Uri.EscapeDataString(firstSub.SubscriptionId)}");
        Assert.NotNull(detail);
        Assert.Equal(firstSub.SubscriptionId, detail.SubscriptionId);
        Assert.NotNull(detail.StatusText);

        // 2. 采集参数（含协商值与状态）
        var parameters = await client.GetFromJsonAsync<SubscriptionParametersResponse>($"/api/v1/subscriptions/{Uri.EscapeDataString(firstSub.SubscriptionId)}/parameters");
        Assert.NotNull(parameters);
        Assert.NotEmpty(parameters.Parameters);

        // 3. 监控点位列表（支持筛选）
        var points = await client.GetFromJsonAsync<SubscriptionPointsPageResponse>($"/api/v1/subscriptions/{Uri.EscapeDataString(firstSub.SubscriptionId)}/points?page=1&pageSize=20");
        Assert.NotNull(points);
        Assert.NotNull(points.Items);

        // 4. 诊断日志与操作记录
        var audits = await client.GetFromJsonAsync<SubscriptionAuditsPageResponse>($"/api/v1/subscriptions/{Uri.EscapeDataString(firstSub.SubscriptionId)}/audits?page=1&pageSize=10");
        Assert.NotNull(audits);
        Assert.NotNull(audits.Items);
    }

    [Fact]
    public async Task SubscriptionDiagnosticsExport_GeneratesDesensitizedMarkdown()
    {
        using var factory = new DpsWebApplicationFactory();
        await factory.SeedOperatorAsync(UserName, Password, includeDeviceRead: true, includeDeviceConfigure: true, includeDeviceDebug: true);
        using var client = Client(factory);
        await LoginAsync(client, UserName, Password);

        var overview = await client.GetFromJsonAsync<SubscriptionPageResponse>("/api/v1/subscriptions");
        Assert.NotNull(overview);
        Assert.NotEmpty(overview.Items);
        var subId = overview.Items[0].SubscriptionId;

        // 导出脱敏 Markdown
        var export = await client.GetFromJsonAsync<SubscriptionDiagnosticsExportResponse>(
            $"/api/v1/subscriptions/{Uri.EscapeDataString(subId)}/diagnostics/export?abnormalOnly=false");

        Assert.NotNull(export);
        Assert.False(string.IsNullOrWhiteSpace(export.Content));
        Assert.EndsWith(".md", export.FileName, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("# OPC UA 订阅诊断报告", export.Content, StringComparison.Ordinal);
        Assert.Contains("## 关联逻辑设备", export.Content, StringComparison.Ordinal);
        Assert.Contains("## 监控点位清单", export.Content, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SubscriptionCommands_DiscardDraft_And_Resync_ExecuteSuccessfully()
    {
        using var factory = new DpsWebApplicationFactory(
            extraConfiguration: new Dictionary<string, string?>
            {
                ["Runtime:Projection:OperatingMode"] = "Manual",
                ["Runtime:Projection:RuntimeState"] = "Ready",
            });
        await factory.SeedOperatorAsync(UserName, Password, includeDeviceRead: true, includeDeviceConfigure: true, includeDeviceDebug: true);
        using var client = Client(factory);
        await LoginAsync(client, UserName, Password);

        var overview = await client.GetFromJsonAsync<SubscriptionPageResponse>("/api/v1/subscriptions");
        Assert.NotNull(overview);
        Assert.NotEmpty(overview.Items);
        var sub = overview.Items[0];
        Assert.NotEmpty(sub.AssociatedDevices);
        var targetDevice = sub.AssociatedDevices[0];

        await SetAntiforgeryAsync(client);

        var ledger = await client.GetFromJsonAsync<DeviceLedgerPageResponse>($"/api/v1/devices?search={Uri.EscapeDataString(targetDevice.DeviceId)}");
        Assert.NotNull(ledger);
        var deviceItem = ledger.Items.First(d => d.DeviceId == targetDevice.DeviceId);

        // 1. 先进行再认证，然后将设备激活，使其确立运行配置基线（具备 ActiveRevision）
        using (var reauthenticate = await client.PostAsJsonAsync(
            "/api/v1/auth/reauthenticate",
            new ReauthenticateRequest(Password)))
        {
            Assert.Equal(HttpStatusCode.OK, reauthenticate.StatusCode);
        }
        await SetAntiforgeryAsync(client);

        var activateCommandId = Guid.NewGuid();
        var activateResp = await client.PostAsJsonAsync(
            $"/api/v1/commands/{CommandTypes.DeviceLedgerActivate}",
            Request(activateCommandId, deviceItem.Revision, "激活初始设备确立运行配置基线", new { deviceId = targetDevice.DeviceId }));
        Assert.Equal(HttpStatusCode.Accepted, activateResp.StatusCode);
        var activateTerminal = await WaitForTerminalAsync(client, activateCommandId);
        Assert.Equal(CommandState.Completed, activateTerminal.State);

        // 重新获取激活后的设备版本
        ledger = await client.GetFromJsonAsync<DeviceLedgerPageResponse>($"/api/v1/devices?search={Uri.EscapeDataString(targetDevice.DeviceId)}");
        deviceItem = ledger!.Items.First(d => d.DeviceId == targetDevice.DeviceId);
        Assert.NotNull(deviceItem.ActiveRevision);

        // 2. 保存一份修改了采样时间的设备草稿配置
        var savePayload = new JsonObject
        {
            ["deviceId"] = deviceItem.DeviceId,
            ["name"] = deviceItem.Name,
            ["deviceType"] = deviceItem.DeviceType,
            ["deviceProfile"] = deviceItem.DeviceProfile,
            ["protocol"] = deviceItem.Protocol,
            ["connectionProfile"] = JsonNode.Parse(deviceItem.ConnectionProfile),
            ["bindingProfile"] = JsonNode.Parse(deviceItem.BindingProfile),
            ["timingProfile"] = new JsonObject
            {
                ["publishIntervalMs"] = 250,
                ["samplingIntervalMs"] = 100,
                ["queueSize"] = 20,
            },
            ["enabled"] = deviceItem.Enabled,
            ["criticality"] = deviceItem.Criticality.ToString(),
        };

        var saveCommandId = Guid.NewGuid();
        var saveResp = await client.PostAsJsonAsync(
            $"/api/v1/commands/{CommandTypes.DeviceLedgerSave}",
            Request(saveCommandId, deviceItem.Revision, "调整采样时间配置草稿", savePayload));
        Assert.Equal(HttpStatusCode.Accepted, saveResp.StatusCode);
        var saveTerminal = await WaitForTerminalAsync(client, saveCommandId);
        Assert.Equal(CommandState.Completed, saveTerminal.State);

        // 验证已有未生效草稿
        var updatedDetail = await client.GetFromJsonAsync<SubscriptionDetailResponse>($"/api/v1/subscriptions/{Uri.EscapeDataString(sub.SubscriptionId)}");
        Assert.NotNull(updatedDetail);
        Assert.True(updatedDetail.HasPendingDraft);

        // 3. 执行放弃草稿命令 (Device.LedgerDraftDiscard)
        var discardCommandId = Guid.NewGuid();
        var discardPayload = new { DeviceId = targetDevice.DeviceId };
        var discardResp = await client.PostAsJsonAsync(
            $"/api/v1/commands/{CommandTypes.DeviceLedgerDraftDiscard}",
            Request(discardCommandId, null, "放弃未生效采样时间草稿并还原当前配置", discardPayload));
        Assert.Equal(HttpStatusCode.Accepted, discardResp.StatusCode);
        var discardTerminal = await WaitForTerminalAsync(client, discardCommandId);
        Assert.True(discardTerminal.State == CommandState.Completed, $"discardTerminal: state={discardTerminal.State}, code={discardTerminal.FailureCode}, detail={discardTerminal.FailureDetail}");

        // 验证草稿已被丢弃，原子恢复为当前运行版本
        var restoredDetail = await client.GetFromJsonAsync<SubscriptionDetailResponse>($"/api/v1/subscriptions/{Uri.EscapeDataString(sub.SubscriptionId)}");
        Assert.NotNull(restoredDetail);
        Assert.False(restoredDetail.HasPendingDraft);

        // 4. 执行重新同步命令 (Observation.Resynchronize)
        var resyncCommandId = Guid.NewGuid();
        var resyncPayload = new { SubscriptionId = sub.SubscriptionId };
        var resyncResp = await client.PostAsJsonAsync(
            $"/api/v1/commands/{CommandTypes.ObservationResynchronize}",
            Request(resyncCommandId, null, "核对现有订阅与点位数据基线", resyncPayload));
        Assert.True(resyncResp.StatusCode == HttpStatusCode.Accepted, $"resync failed with {resyncResp.StatusCode}: {await ProblemCodeAsync(resyncResp)}");
        var resyncTerminal = await WaitForTerminalAsync(client, resyncCommandId);
        Assert.Equal(CommandState.Completed, resyncTerminal.State);

        // 5. 执行重建命令 (Observation.Rebuild)
        using (var reauthenticateRebuild = await client.PostAsJsonAsync(
            "/api/v1/auth/reauthenticate",
            new ReauthenticateRequest(Password)))
        {
            Assert.Equal(HttpStatusCode.OK, reauthenticateRebuild.StatusCode);
        }
        await SetAntiforgeryAsync(client);

        var rebuildCommandId = Guid.NewGuid();
        var rebuildPayload = new { SubscriptionId = sub.SubscriptionId };
        var rebuildResp = await client.PostAsJsonAsync(
            $"/api/v1/commands/{CommandTypes.ObservationRebuild}",
            Request(rebuildCommandId, null, "操作员高风险确认重建底层采集资源", rebuildPayload));
        Assert.Equal(HttpStatusCode.Accepted, rebuildResp.StatusCode);
        var rebuildTerminal = await WaitForTerminalAsync(client, rebuildCommandId);
        Assert.Equal(CommandState.Completed, rebuildTerminal.State);
    }

    [Fact]
    public async Task SubscriptionPoints_DistinguishesConveyorAndRobot_And_ReadsRealtimeValue()
    {
        using var factory = new DpsWebApplicationFactory();
        await factory.SeedOperatorAsync(UserName, Password, includeDeviceRead: true, includeDeviceConfigure: true, includeDeviceDebug: true);
        using var client = Client(factory);
        await LoginAsync(client, UserName, Password);

        var overview = await client.GetFromJsonAsync<SubscriptionPageResponse>("/api/v1/subscriptions");
        Assert.NotNull(overview);
        Assert.NotEmpty(overview.Items);

        // 1. 查找输送线订阅 (CONVEYOR-01)
        var conveyorSub = overview.Items.FirstOrDefault(s => s.AssociatedDevices.Any(d => d.DeviceId == "CONVEYOR-01"));
        if (conveyorSub is not null)
        {
            var conveyorPoints = await client.GetFromJsonAsync<SubscriptionPointsPageResponse>(
                $"/api/v1/subscriptions/{Uri.EscapeDataString(conveyorSub.SubscriptionId)}/points?page=1&pageSize=100");
            Assert.NotNull(conveyorPoints);
            // 验证输送线订阅中包含输送线专属点位，且关联设备为 CONVEYOR-01
            Assert.Contains(conveyorPoints.Items, p => p.PointId == "Station3011.ScanRequest" && p.AssignedDevices.Contains("CONVEYOR-01"));
            // 验证输送线订阅中绝不包含码垛机器人点位
            Assert.DoesNotContain(conveyorPoints.Items, p => p.PointId == "Task.A.Request");
        }

        // 2. 查找码垛机器人订阅 (ROBOT-01)
        var robotSub = overview.Items.FirstOrDefault(s => s.AssociatedDevices.Any(d => d.DeviceId == "ROBOT-01"));
        if (robotSub is not null)
        {
            var robotPoints = await client.GetFromJsonAsync<SubscriptionPointsPageResponse>(
                $"/api/v1/subscriptions/{Uri.EscapeDataString(robotSub.SubscriptionId)}/points?page=1&pageSize=300");
            Assert.NotNull(robotPoints);
            var reqPoint = robotPoints.Items.FirstOrDefault(p => p.PointId == "Task.A.Request");
            Assert.NotNull(reqPoint);
            Assert.Contains("ROBOT-01", reqPoint.AssignedDevices);

            // 3. 验证从 DeviceStateStore 实时读取点位值
            var store = factory.Services.GetService<Domec.DPS.Communication.Runtime.State.DeviceStateStore>();
            if (store is not null)
            {
                var change = new DeviceChange(
                    new DeviceId("ROBOT-01"),
                    new DevicePointKey("PalletizerRobot.V1", "Task.A.Request"),
                    true,
                    Domec.DPS.Domain.Devices.DeviceQuality.Good,
                    Domec.DPS.Domain.Devices.DeviceFreshness.Fresh,
                    DateTimeOffset.UtcNow,
                    DateTimeOffset.UtcNow,
                    100,
                    1);
                var updated = await store.UpdateAsync(change);
                Assert.True(updated, "DeviceStateStore.UpdateAsync returned false");

                // 重新查询点位
                var refreshedPoints = await client.GetFromJsonAsync<SubscriptionPointsPageResponse>(
                    $"/api/v1/subscriptions/{Uri.EscapeDataString(robotSub.SubscriptionId)}/points?page=1&pageSize=300");
                Assert.NotNull(refreshedPoints);
                var refreshedReq = refreshedPoints.Items.First(p => p.PointId == "Task.A.Request");
                Assert.True(refreshedReq.Value is not null && ((JsonElement)refreshedReq.Value).GetBoolean());
                Assert.Equal("良好", refreshedReq.QualityText);
            }
        }
    }

    private static CommandRequest Request<T>(
        Guid commandId,
        long? expectedVersion,
        string? reason,
        T payload) => new(
            commandId,
            expectedVersion,
            reason,
            DateTimeOffset.UtcNow,
            JsonSerializer.SerializeToElement(payload, WebJson));

    private static HttpClient Client(DpsWebApplicationFactory factory) =>
        factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true,
        });

    private static async Task LoginAsync(HttpClient client, string userName, string password)
    {
        await SetAntiforgeryAsync(client);
        var resp = await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(userName, password));
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
    }

    private static async Task SetAntiforgeryAsync(HttpClient client)
    {
        var token = await client.GetFromJsonAsync<AntiforgeryTokenResponse>("/api/v1/security/antiforgery");
        Assert.NotNull(token);
        client.DefaultRequestHeaders.Remove(token.HeaderName);
        client.DefaultRequestHeaders.Add(token.HeaderName, token.RequestToken);
    }

    private static async Task<CommandStatusResponse> WaitForTerminalAsync(
        HttpClient client,
        Guid commandId,
        int timeoutSeconds = 20)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSeconds));
        while (true)
        {
            var status = await client.GetFromJsonAsync<CommandStatusResponse>($"/api/v1/commands/{commandId:D}");
            if (status?.State is CommandState.Completed or CommandState.Failed or CommandState.Unknown) return status;
            await Task.Delay(10, timeout.Token);
        }
    }

    private static async Task<string?> ProblemCodeAsync(HttpResponseMessage response)
    {
        var content = await response.Content.ReadAsStringAsync();
        try
        {
            using var problem = JsonDocument.Parse(content);
            if (problem.RootElement.TryGetProperty("code", out var codeProp))
                return codeProp.GetString();
            if (problem.RootElement.TryGetProperty("detail", out var detailProp))
                return detailProp.GetString();
            if (problem.RootElement.TryGetProperty("title", out var titleProp))
                return titleProp.GetString();
        }
        catch { }
        return content;
    }
}