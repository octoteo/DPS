using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Contracts.Auth;
using Domec.DPS.Contracts.Commands;
using Domec.DPS.Contracts.Production;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Domec.DPS.Server.IntegrationTests;

/// <summary>
/// 系统参数域集成测试：验证 SystemConfig.Save 与 SystemConfig.Delete 命令的
/// 高风险门禁、乐观并发控制、内置保护策略，以及部署配置只读投影与安全参数热消费闭环。
/// </summary>
public sealed class SystemConfigCommandTests
{
    private const string AdminName = "sysconfig-admin";
    private const string AdminPassword = "SysConfig-Admin-Passw0rd!";
    private const string OperatorName = "sysconfig-operator";
    private const string OperatorPassword = "SysConfig-Operator-Passw0rd!";

    /// <summary>
    /// 初始化测试环境：配置 Maintenance 模式投影并预置拥有 System.Configure 与 System.Read 的管理员客户端。
    /// </summary>
    private static async Task<(DpsWebApplicationFactory Factory, HttpClient Client)> CreateAdminClientAsync()
    {
        var factory = new DpsWebApplicationFactory(services =>
        {
            services.AddSingleton<IRuntimeProjectionReader, MaintenanceRuntimeProjectionReader>();
        });
        await factory.SeedOperatorAsync(
            AdminName,
            AdminPassword,
            includeSystemConfigure: true,
            includeSystemRead: true);

        var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true,
        });

        await SetAntiforgeryAsync(client);
        using var login = await client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest(AdminName, AdminPassword));
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);

        await SetAntiforgeryAsync(client);
        using var reauth = await client.PostAsJsonAsync(
            "/api/v1/auth/reauthenticate",
            new ReauthenticateRequest(AdminPassword));
        Assert.Equal(HttpStatusCode.OK, reauth.StatusCode);

        await SetAntiforgeryAsync(client);
        return (factory, client);
    }

    /// <summary>
    /// 初始化无 System.Configure 和 System.Read 权限的普通操作员客户端。
    /// </summary>
    private static async Task<(DpsWebApplicationFactory Factory, HttpClient Client)> CreateUnprivilegedClientAsync()
    {
        var factory = new DpsWebApplicationFactory(services =>
        {
            services.AddSingleton<IRuntimeProjectionReader, MaintenanceRuntimeProjectionReader>();
        });
        await factory.SeedOperatorAsync(
            OperatorName,
            OperatorPassword,
            includeProductionRead: true,
            includeSystemRead: false,
            includeSystemConfigure: false);

        var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true,
        });

        await SetAntiforgeryAsync(client);
        using var login = await client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest(OperatorName, OperatorPassword));
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        await SetAntiforgeryAsync(client);
        return (factory, client);
    }

    private static async Task SetAntiforgeryAsync(HttpClient client)
    {
        var token = await client.GetFromJsonAsync<AntiforgeryTokenResponse>("/api/v1/security/antiforgery");
        client.DefaultRequestHeaders.Remove(token!.HeaderName);
        client.DefaultRequestHeaders.Add(token.HeaderName, token.RequestToken);
    }

    private static async Task<CommandStatusResponse> WaitForTerminalAsync(
        HttpClient client,
        Guid commandId)
    {
        for (var attempt = 0; attempt < 300; attempt++)
        {
            var status = await client.GetFromJsonAsync<CommandStatusResponse>($"/api/v1/commands/{commandId}");
            if (status is not null && status.State is not
                (CommandState.Accepted or CommandState.Executing or CommandState.Requested or CommandState.Validating))
            {
                return status;
            }
            await Task.Delay(50);
        }
        throw new TimeoutException($"Command {commandId} did not reach a terminal state.");
    }

    [Fact]
    public async Task SystemConfigSave_CreatesAndUpdatesCustomConfig_LifecycleSucceeds()
    {
        var (_, client) = await CreateAdminClientAsync();
        const string testCode = "hmi.custom.pageSize";

        // 1. 新增自定义参数（无 expectedVersion）
        var createCommandId = Guid.NewGuid();
        using var createResponse = await client.PostAsJsonAsync(
            "/api/v1/commands/SystemConfig.Save",
            new
            {
                commandId = createCommandId,
                clientTimestamp = DateTimeOffset.UtcNow,
                reason = "initial page size config",
                payload = new SystemConfigSavePayload(
                    testCode,
                    "默认分页大小",
                    "50",
                    "hmi",
                    10,
                    "HMI 自定义分页配置"),
            });

        Assert.Equal(HttpStatusCode.Accepted, createResponse.StatusCode);
        var createResult = await WaitForTerminalAsync(client, createCommandId);
        Assert.Equal(CommandState.Completed, createResult.State);

        // 验证读取到刚创建的参数，version 应为 1
        var configs = await client.GetFromJsonAsync<SystemConfigsResponse>("/api/v1/system/configs?search=hmi.custom");
        Assert.NotNull(configs);
        var created = Assert.Single(configs!.Items, item => item.Code == testCode);
        Assert.Equal("50", created.Value);
        Assert.Equal(1, created.Version);
        Assert.False(created.IsSystem);

        // 2. 更新自定义参数（必须携带匹配的 expectedVersion: 1）
        var updateCommandId = Guid.NewGuid();
        using var updateResponse = await client.PostAsJsonAsync(
            "/api/v1/commands/SystemConfig.Save",
            new
            {
                commandId = updateCommandId,
                clientTimestamp = DateTimeOffset.UtcNow,
                expectedVersion = 1L,
                reason = "adjust page size to 100",
                payload = new SystemConfigSavePayload(
                    testCode,
                    "默认分页大小",
                    "100",
                    "hmi",
                    10,
                    "更新为 100"),
            });

        Assert.Equal(HttpStatusCode.Accepted, updateResponse.StatusCode);
        var updateResult = await WaitForTerminalAsync(client, updateCommandId);
        Assert.Equal(CommandState.Completed, updateResult.State);

        // 验证更新后 version 推进为 2，值为 100
        var updatedConfigs = await client.GetFromJsonAsync<SystemConfigsResponse>("/api/v1/system/configs?search=hmi.custom");
        var updated = Assert.Single(updatedConfigs!.Items, item => item.Code == testCode);
        Assert.Equal("100", updated.Value);
        Assert.Equal(2, updated.Version);

        // 3. 删除自定义参数
        var deleteCommandId = Guid.NewGuid();
        using var deleteResponse = await client.PostAsJsonAsync(
            "/api/v1/commands/SystemConfig.Delete",
            new
            {
                commandId = deleteCommandId,
                clientTimestamp = DateTimeOffset.UtcNow,
                reason = "cleanup test config",
                payload = new SystemConfigDeletePayload(testCode),
            });

        Assert.Equal(HttpStatusCode.Accepted, deleteResponse.StatusCode);
        var deleteResult = await WaitForTerminalAsync(client, deleteCommandId);
        Assert.Equal(CommandState.Completed, deleteResult.State);

        // 验证删除后不再存在
        var afterDelete = await client.GetFromJsonAsync<SystemConfigsResponse>("/api/v1/system/configs?search=hmi.custom");
        Assert.DoesNotContain(afterDelete!.Items, item => item.Code == testCode);
    }

    [Fact]
    public async Task SystemConfigSave_WithVersionConflict_FailsTargetGate()
    {
        var (_, client) = await CreateAdminClientAsync();
        const string testCode = "conflict.test.key";

        // 先创建参数
        var createCommandId = Guid.NewGuid();
        using var createResponse = await client.PostAsJsonAsync(
            "/api/v1/commands/SystemConfig.Save",
            new
            {
                commandId = createCommandId,
                clientTimestamp = DateTimeOffset.UtcNow,
                reason = "setup conflict test",
                payload = new SystemConfigSavePayload(testCode, "冲突测试", "1", "test", 10, null),
            });
        Assert.Equal(HttpStatusCode.Accepted, createResponse.StatusCode);
        var createResult = await WaitForTerminalAsync(client, createCommandId);
        Assert.Equal(CommandState.Completed, createResult.State);

        // 使用不匹配的 expectedVersion (999) 更新，门禁应当拒绝
        using var conflictResponse = await client.PostAsJsonAsync(
            "/api/v1/commands/SystemConfig.Save",
            new
            {
                commandId = Guid.NewGuid(),
                clientTimestamp = DateTimeOffset.UtcNow,
                expectedVersion = 999L,
                reason = "update with wrong version",
                payload = new SystemConfigSavePayload(testCode, "冲突测试", "2", "test", 10, null),
            });

        // 门禁拒绝返回 409 Conflict，并在 detail 中指出 SystemConfigVersionConflict
        Assert.Equal(HttpStatusCode.Conflict, conflictResponse.StatusCode);
        var problem = await conflictResponse.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("SystemConfigVersionConflict", problem.GetProperty("code").GetString());
    }

    [Fact]
    public async Task SystemConfigSave_UpdatesBuiltInConfig_Succeeds()
    {
        var (_, client) = await CreateAdminClientAsync();
        const string builtInCode = "security.session.lifetimeMinutes";

        // 获取内置参数当前版本
        var currentConfigs = await client.GetFromJsonAsync<SystemConfigsResponse>($"/api/v1/system/configs?search={builtInCode}");
        var current = Assert.Single(currentConfigs!.Items, item => item.Code == builtInCode);
        Assert.True(current.IsSystem);
        var currentVersion = current.Version;

        // 更新内置参数的值（允许修改值与说明，但保持内置身份）
        var commandId = Guid.NewGuid();
        using var response = await client.PostAsJsonAsync(
            "/api/v1/commands/SystemConfig.Save",
            new
            {
                commandId,
                clientTimestamp = DateTimeOffset.UtcNow,
                expectedVersion = currentVersion,
                reason = "update built-in session lifetime",
                payload = new SystemConfigSavePayload(
                    builtInCode,
                    "会话时长（分钟）",
                    "360",
                    "security",
                    10,
                    "调整为 6 小时"),
            });

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var result = await WaitForTerminalAsync(client, commandId);
        Assert.Equal(CommandState.Completed, result.State);

        // 验证新版本生效且保持内置身份
        var updatedConfigs = await client.GetFromJsonAsync<SystemConfigsResponse>($"/api/v1/system/configs?search={builtInCode}");
        var updated = Assert.Single(updatedConfigs!.Items, item => item.Code == builtInCode);
        Assert.Equal("360", updated.Value);
        Assert.Equal(currentVersion + 1, updated.Version);
        Assert.True(updated.IsSystem);
    }

    [Fact]
    public async Task SystemConfigDelete_BuiltInConfig_FailsSystemConfigIsProtected()
    {
        var (_, client) = await CreateAdminClientAsync();
        const string builtInCode = "security.session.lifetimeMinutes";

        // 尝试删除内置参数，门禁必须 fail-closed 拦截并拒绝
        using var response = await client.PostAsJsonAsync(
            "/api/v1/commands/SystemConfig.Delete",
            new
            {
                commandId = Guid.NewGuid(),
                clientTimestamp = DateTimeOffset.UtcNow,
                reason = "attempt delete built-in",
                payload = new SystemConfigDeletePayload(builtInCode),
            });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("SystemConfigIsProtected", problem.GetProperty("code").GetString());
    }

    [Fact]
    public async Task SystemConfig_RequiresSystemConfigureAndSystemReadPermissions()
    {
        var (_, operatorClient) = await CreateUnprivilegedClientAsync();

        // 1. 无 System.Read 权限访问查询端点，返回 403
        using var queryConfigs = await operatorClient.GetAsync("/api/v1/system/configs");
        Assert.Equal(HttpStatusCode.Forbidden, queryConfigs.StatusCode);

        using var queryDeployment = await operatorClient.GetAsync("/api/v1/system/deployment-settings");
        Assert.Equal(HttpStatusCode.Forbidden, queryDeployment.StatusCode);

        // 2. 无 System.Configure 权限提交写命令，返回 403
        using var saveCommand = await operatorClient.PostAsJsonAsync(
            "/api/v1/commands/SystemConfig.Save",
            new
            {
                commandId = Guid.NewGuid(),
                clientTimestamp = DateTimeOffset.UtcNow,
                reason = "unprivileged save attempt",
                payload = new SystemConfigSavePayload("test.forbidden", "禁止", "1", null, 10, null),
            });
        Assert.Equal(HttpStatusCode.Forbidden, saveCommand.StatusCode);

        using var deleteCommand = await operatorClient.PostAsJsonAsync(
            "/api/v1/commands/SystemConfig.Delete",
            new
            {
                commandId = Guid.NewGuid(),
                clientTimestamp = DateTimeOffset.UtcNow,
                reason = "unprivileged delete attempt",
                payload = new SystemConfigDeletePayload("security.session.lifetimeMinutes"),
            });
        Assert.Equal(HttpStatusCode.Forbidden, deleteCommand.StatusCode);
    }

    [Fact]
    public async Task SystemConfigEndpoints_QueryWithFilterAndDeploymentProjection()
    {
        var (_, client) = await CreateAdminClientAsync();

        // 1. 分组与关键字过滤测试
        var securityConfigs = await client.GetFromJsonAsync<SystemConfigsResponse>("/api/v1/system/configs?group=security");
        Assert.NotNull(securityConfigs);
        Assert.All(securityConfigs!.Items, item => Assert.Equal("security", item.GroupCode));

        var searchConfigs = await client.GetFromJsonAsync<SystemConfigsResponse>("/api/v1/system/configs?search=singleDevice");
        Assert.NotNull(searchConfigs);
        Assert.Contains(searchConfigs!.Items, item => item.Code == "security.login.singleDeviceEnabled");

        // 2. 部署参数只读投影测试
        var deployment = await client.GetFromJsonAsync<DeploymentSettingsResponse>("/api/v1/system/deployment-settings");
        Assert.NotNull(deployment);
        Assert.Equal("HttpLan", deployment!.TransportMode);
        Assert.True(deployment.SessionLifetimeMinutesDefault > 0);
        Assert.NotEmpty(deployment.ServerReleaseId);
        Assert.NotEmpty(deployment.HmiReleaseId);
        Assert.NotEmpty(deployment.ApiContractVersion);
    }

    [Fact]
    public async Task SystemConfig_SingleDeviceLogin_RevokesPreviousSession()
    {
        var (factory, adminClient) = await CreateAdminClientAsync();
        const string singleDeviceUser = "single-device-operator";
        const string singleDevicePassword = "Single-Device-Passw0rd!";

        // 1. 创建普通操作员账号
        await factory.SeedOperatorAsync(
            singleDeviceUser,
            singleDevicePassword,
            includeProductionRead: true);

        // 2. 将 security.login.singleDeviceEnabled 设置为 true
        var currentConfigs = await adminClient.GetFromJsonAsync<SystemConfigsResponse>("/api/v1/system/configs?search=security.login.singleDeviceEnabled");
        var current = Assert.Single(currentConfigs!.Items, item => item.Code == "security.login.singleDeviceEnabled");

        var enableCommandId = Guid.NewGuid();
        using var enableResponse = await adminClient.PostAsJsonAsync(
            "/api/v1/commands/SystemConfig.Save",
            new
            {
                commandId = enableCommandId,
                clientTimestamp = DateTimeOffset.UtcNow,
                expectedVersion = current.Version,
                reason = "enable single device login for test",
                payload = new SystemConfigSavePayload(
                    "security.login.singleDeviceEnabled",
                    "单设备登录",
                    "true",
                    "security",
                    20,
                    "开启单设备互斥"),
            });
        Assert.Equal(HttpStatusCode.Accepted, enableResponse.StatusCode);
        var enableResult = await WaitForTerminalAsync(adminClient, enableCommandId);
        Assert.Equal(CommandState.Completed, enableResult.State);

        // 3. 第一个客户端 clientA 登录
        var clientA = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true,
        });
        await SetAntiforgeryAsync(clientA);
        using var loginA = await clientA.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest(singleDeviceUser, singleDevicePassword));
        Assert.Equal(HttpStatusCode.OK, loginA.StatusCode);

        // 确认 clientA 能正常访问受保护端点
        await SetAntiforgeryAsync(clientA);
        using var probeA1 = await clientA.GetAsync("/api/v1/runtime/snapshot");
        Assert.Equal(HttpStatusCode.OK, probeA1.StatusCode);

        // 4. 第二个客户端 clientB 使用同一账号登录（此时应触发撤销 clientA 的会话）
        var clientB = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true,
        });
        await SetAntiforgeryAsync(clientB);
        using var loginB = await clientB.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest(singleDeviceUser, singleDevicePassword));
        Assert.Equal(HttpStatusCode.OK, loginB.StatusCode);

        // clientB 能够正常访问
        await SetAntiforgeryAsync(clientB);
        using var probeB = await clientB.GetAsync("/api/v1/runtime/snapshot");
        Assert.Equal(HttpStatusCode.OK, probeB.StatusCode);

        // 5. 验证 clientA 再次访问时被撤销会话，返回 401 Unauthorized
        using var probeA2 = await clientA.GetAsync("/api/v1/runtime/snapshot");
        Assert.Equal(HttpStatusCode.Unauthorized, probeA2.StatusCode);
    }

    [Fact]
    public async Task SystemConfig_SessionLifetimeHotConsumption_OverridesCookieExpiration()
    {
        var (factory, adminClient) = await CreateAdminClientAsync();
        const string lifetimeUser = "lifetime-test-operator";
        const string lifetimePassword = "Lifetime-Test-Passw0rd!";

        var userId = await factory.SeedOperatorAsync(
            lifetimeUser,
            lifetimePassword,
            includeProductionRead: true);

        // 1. 获取内置参数 security.session.lifetimeMinutes 当前版本并修改为 60 分钟
        var currentConfigs = await adminClient.GetFromJsonAsync<SystemConfigsResponse>(
            "/api/v1/system/configs?search=security.session.lifetimeMinutes");
        var current = Assert.Single(currentConfigs!.Items, item => item.Code == "security.session.lifetimeMinutes");

        var updateCommandId = Guid.NewGuid();
        using var updateResponse = await adminClient.PostAsJsonAsync(
            "/api/v1/commands/SystemConfig.Save",
            new
            {
                commandId = updateCommandId,
                clientTimestamp = DateTimeOffset.UtcNow,
                expectedVersion = current.Version,
                reason = "override session lifetime to 60 minutes",
                payload = new SystemConfigSavePayload(
                    "security.session.lifetimeMinutes",
                    "会话时长（分钟）",
                    "60",
                    "security",
                    10,
                    "热消费测试：60分钟"),
            });
        Assert.Equal(HttpStatusCode.Accepted, updateResponse.StatusCode);
        var updateResult = await WaitForTerminalAsync(adminClient, updateCommandId);
        Assert.Equal(CommandState.Completed, updateResult.State);

        // 2. 普通操作员使用 lifetimeUser 登录
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true,
        });
        await SetAntiforgeryAsync(client);
        using var login = await client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest(lifetimeUser, lifetimePassword));
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);

        // 3. 直接验证持久化存储中的 session 有效时长是否被精准覆盖为 60 分钟
        using var scope = factory.Services.CreateScope();
        var contextFactory = scope.ServiceProvider.GetRequiredService<Microsoft.EntityFrameworkCore.IDbContextFactory<Domec.DPS.Identity.Persistence.DpsIdentityDbContext>>();
        await using var dbContext = await contextFactory.CreateDbContextAsync();
        var session = Assert.Single(dbContext.Sessions.Where(s => s.UserId == userId));
        var duration = session.ExpiresAt - session.IssuedAt;
        Assert.Equal(TimeSpan.FromMinutes(60), duration);
    }

    /// <summary>测试替身：Maintenance 模式投影。</summary>
    private sealed class MaintenanceRuntimeProjectionReader : IRuntimeProjectionReader
    {
        public ValueTask<RuntimeProjection> GetSnapshotAsync(CancellationToken cancellationToken) =>
            ValueTask.FromResult(new RuntimeProjection(
                "sysconfig-test-epoch", 1, 0, DateTimeOffset.UtcNow,
                "Unknown", "Maintenance",
                ServiceReady: true, OperationalReady: false,
                Array.Empty<string>(), 0, false, Array.Empty<RuntimeCommandProjection>()));
    }
}
