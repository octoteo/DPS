using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using Domec.DPS.Contracts;
using Domec.DPS.Contracts.Commands;
using Domec.DPS.Identity.Model;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Domec.DPS.Tests.E2E.Infrastructure;

/// <summary>
/// 端到端黑盒测试夹具：引导完整的 DPS Web 宿主，提供完全黑盒的 HTTP/REST API、
/// 命令网关及仿真数据访问通道，杜绝直接访问内部私有实现。
/// </summary>
public sealed class E2ETestFixture : WebApplicationFactory<Program>
{
    private readonly string _dataDirectory;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private HttpClient? _client;
    private string? _authToken;

    public E2ETestFixture()
    {
        _dataDirectory = Path.Combine(
            Path.GetTempPath(),
            "DPS.E2E.Tests",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dataDirectory);
    }

    public string DataDirectory => _dataDirectory;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("Paths:DataRoot", _dataDirectory);
        builder.UseSetting("Persistence:Dps:DatabasePath", Path.Combine(_dataDirectory, "dps.db"));
        builder.UseSetting("Persistence:Identity:DatabasePath", Path.Combine(_dataDirectory, "identity.db"));
        builder.UseSetting("Security:DataProtectionKeysPath", Path.Combine(_dataDirectory, "data-protection-keys"));

        builder.ConfigureAppConfiguration((_, configuration) =>
        {
            var testConfig = new Dictionary<string, string?>
            {
                ["Paths:DataRoot"] = _dataDirectory,
                ["Security:SessionLifetimeMinutes"] = "480",
                ["Persistence:Dps:DatabasePath"] = Path.Combine(_dataDirectory, "dps.db"),
                ["Persistence:Dps:BusyTimeoutSeconds"] = "5",
                ["Persistence:Identity:DatabasePath"] = Path.Combine(_dataDirectory, "identity.db"),
                ["Persistence:Identity:PasswordRequiredLength"] = "12",
                ["Persistence:Identity:MaxFailedAccessAttempts"] = "5",
                ["Persistence:Identity:LockoutMinutes"] = "15",
                ["Persistence:Identity:BusyTimeoutSeconds"] = "5",
                ["Release:ServerReleaseId"] = "2.7.0-e2e-suite",
                ["Release:HmiReleaseId"] = "2.7.0-e2e-suite",
                ["Release:ApiContractVersion"] = "3.1.0-candidate",
                ["Release:RealtimeContractVersion"] = "2.1.0-candidate",
                ["Runtime:Projection:OperatingMode"] = "Manual",
                ["Runtime:Projection:RuntimeState"] = "Ready",
                ["Runtime:Projection:OperationalReady"] = "true",
                ["Runtime:ProductionQueueCapacity"] = "32",
                ["Runtime:ExecutionQueueCapacity"] = "8",
                ["Runtime:OutboxBatchSize"] = "64",
                ["Runtime:OutboxPollIntervalMilliseconds"] = "10",
                ["Runtime:OutboxHealthStaleAfterMilliseconds"] = "1000",
                ["Security:TransportMode"] = "HttpLan",
                ["Security:DataProtectionKeysPath"] = Path.Combine(_dataDirectory, "data-protection-keys"),
                ["DatabaseStartup:Mode"] = "Migrate",
            };
            configuration.AddInMemoryCollection(testConfig);
        });
    }

    /// <summary>
    /// 获取或创建具有完整操作权限的已认证 HTTP 客户端
    /// </summary>
    public async Task<HttpClient> GetAuthenticatedClientAsync()
    {
        if (_client is not null) return _client;

        var client = CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true,
        });
        await SeedOperatorAndAuthenticateAsync(client);
        _client = client;
        return _client;
    }

    private static async Task SetAntiforgeryAsync(HttpClient client)
    {
        try
        {
            var token = await client.GetFromJsonAsync<Domec.DPS.Contracts.Auth.AntiforgeryTokenResponse>("/api/v1/security/antiforgery");
            if (token is not null)
            {
                client.DefaultRequestHeaders.Remove(token.HeaderName);
                client.DefaultRequestHeaders.Add(token.HeaderName, token.RequestToken);
            }
        }
        catch
        {
            // 在测试环境下降级处理
        }
    }

    private async Task SeedOperatorAndAuthenticateAsync(HttpClient client)
    {
        using var scope = Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<DpsUser>>();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<DpsRole>>();

        const string roleName = "E2E-Full-Operator-Role";
        var role = await roleManager.FindByNameAsync(roleName);
        if (role is null)
        {
            role = new DpsRole
            {
                Name = roleName,
                DisplayName = "E2E Full Operator Role",
                IsSystemRole = true,
            };
            var roleResult = await roleManager.CreateAsync(role);
            if (!roleResult.Succeeded)
            {
                throw new InvalidOperationException($"Failed to create role: {string.Join(", ", roleResult.Errors.Select(e => e.Description))}");
            }

            // 赋予完整操作权限（生产、系统、设备、标定、配方、批次、托盘、报警等）
            var permissions = new[]
            {
                Permissions.ProductionRead,
                Permissions.ProductionControl,
                Permissions.SystemRead,
                Permissions.SystemConfigure,
                Permissions.DeviceRead,
                Permissions.DeviceDebug,
                Permissions.DeviceControl,
                Permissions.DeviceConfigure,
                Permissions.RecipeRead,
                Permissions.RecipeEdit,
                Permissions.RecipePublish,
                Permissions.BatchRead,
                Permissions.BatchEdit,
                Permissions.PalletRead,
                Permissions.PalletChange,
                Permissions.AlarmAcknowledge,
                Permissions.AlarmReset,
                Permissions.AuditRead,
                "Calibration.Read",
                "Calibration.Edit",
            };

            foreach (var perm in permissions)
            {
                await roleManager.AddClaimAsync(role, new Claim(Permissions.ClaimType, perm));
            }
        }

        const string userName = "e2e-operator";
        const string password = "E2E-Passw0rd-Strong!";
        var user = await userManager.FindByNameAsync(userName);
        if (user is null)
        {
            user = new DpsUser
            {
                UserName = userName,
                DisplayName = "E2E Operator",
                Email = "operator@e2e.domec",
                IsDisabled = false,
                RequiresPasswordChange = false,
                CreatedAt = DateTimeOffset.UtcNow,
            };
            var createResult = await userManager.CreateAsync(user, password);
            if (!createResult.Succeeded)
            {
                throw new InvalidOperationException($"Failed to create user: {string.Join(", ", createResult.Errors.Select(e => e.Description))}");
            }
            await userManager.AddToRoleAsync(user, roleName);
        }

        // 调用登录端点获取 Session Token
        await SetAntiforgeryAsync(client);
        var loginResponse = await client.PostAsJsonAsync("/api/v1/auth/login", new
        {
            userName,
            password,
        });

        if (loginResponse.IsSuccessStatusCode)
        {
            var content = await loginResponse.Content.ReadFromJsonAsync<JsonElement>();
            if (content.TryGetProperty("token", out var tokenProp))
            {
                _authToken = tokenProp.GetString();
                client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", _authToken);
            }

            // 执行二次重认证，满足高风险工程命令门禁要求
            await SetAntiforgeryAsync(client);
            var reauthResponse = await client.PostAsJsonAsync(
                "/api/v1/auth/reauthenticate",
                new Domec.DPS.Contracts.Auth.ReauthenticateRequest(password));
            if (reauthResponse.IsSuccessStatusCode)
            {
                await SetAntiforgeryAsync(client);
            }
        }
    }

    /// <summary>
    /// 等待受控命令流转至终态 (Completed / Failed / Unknown)
    /// </summary>
    public async Task<CommandStatusResponse> WaitForCommandTerminalAsync(Guid commandId, int maxWaitMs = 5000)
    {
        var client = await GetAuthenticatedClientAsync();
        var start = DateTimeOffset.UtcNow;
        while ((DateTimeOffset.UtcNow - start).TotalMilliseconds < maxWaitMs)
        {
            var response = await client.GetFromJsonAsync<CommandStatusResponse>($"/api/v1/commands/{commandId:D}");
            if (response is not null && response.State is CommandState.Completed or CommandState.Failed or CommandState.Unknown)
            {
                return response;
            }
            await Task.Delay(50);
        }
        throw new TimeoutException($"Command {commandId} did not reach terminal state within {maxWaitMs}ms.");
    }

    /// <summary>
    /// 黑盒提交受控命令到 /api/v1/commands 并获取 HTTP 响应与状态回执
    /// </summary>
    public async Task<HttpResponseMessage> SubmitCommandRawAsync(
        string commandType,
        object payload,
        long? expectedVersion = null,
        string? reason = "E2E Test Execution")
    {
        var client = await GetAuthenticatedClientAsync();
        var commandId = Guid.NewGuid();
        var payloadElement = JsonSerializer.SerializeToElement(payload, JsonOptions);

        var request = new CommandRequest(
            commandId,
            expectedVersion,
            reason,
            DateTimeOffset.UtcNow,
            payloadElement);

        await SetAntiforgeryAsync(client);
        return await client.PostAsJsonAsync($"/api/v1/commands/{Uri.EscapeDataString(commandType)}", request);
    }

    /// <summary>
    /// 黑盒查询 API 统一辅助
    /// </summary>
    public async Task<HttpResponseMessage> GetApiRawAsync(string relativeUrl)
    {
        var client = await GetAuthenticatedClientAsync();
        return await client.GetAsync(relativeUrl);
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
        {
            try
            {
                if (Directory.Exists(_dataDirectory))
                {
                    Directory.Delete(_dataDirectory, recursive: true);
                }
            }
            catch
            {
                // 忽略测试清理时的文件占用
            }
        }
    }
}
