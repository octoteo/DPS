using System.Net;
using System.Net.Http.Json;
using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Communication.Runtime.Health;
using Domec.DPS.Communication.Runtime.Ledger;
using Domec.DPS.Communication.Runtime.Runtime;
using Domec.DPS.Contracts.Auth;
using Domec.DPS.Contracts.Devices;
using Domec.DPS.Contracts.Runtime;
using Domec.DPS.Server.Endpoints;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Domec.DPS.Server.IntegrationTests;

/// <summary>
/// 设备工程诊断（Device Diagnostics）与时效性评估端到端测试：
/// 验证不再硬编码 0、最后心跳时效评估逻辑（新鲜度保持在 Fresh 而非错误的老化）
/// 以及真实通信延迟与重连统计的透传。
/// </summary>
public sealed class DeviceDiagnosticsApiTests
{
    private const string UserName = "device-diag-tester";
    private const string Password = "Device-Tester-Passw0rd!";

    [Fact]
    public void Evaluator_KeepsFreshness_WhenHeartbeatIsActive_EvenIfConnectedSinceIsLongAgo()
    {
        var startTime = new DateTimeOffset(2026, 10, 31, 10, 0, 0, TimeSpan.Zero);
        var testTime = new TestTimeProvider(startTime);

        // 模拟设备已连接 10 分钟（600 秒）
        var connectedSince = startTime - TimeSpan.FromMinutes(10);
        // 但最后一次心跳/数据活动发生在 5 秒前
        var lastHeartbeat = startTime - TimeSpan.FromSeconds(5);

        var entry = new DeviceRuntimeHealthEntry(
            new DeviceId("ROBOT-01"),
            "opc.tcp",
            DeviceRuntimeState.Ready,
            ConnectionEpoch: 1,
            QueueDepth: 0,
            LastError: null,
            ConnectedSince: connectedSince,
            ReconnectCount: 2,
            ConsecutiveFailures: 0,
            LastHeartbeatUtc: lastHeartbeat,
            LatencyMs: 8.5);

        var evaluated = DeviceHealthAndFreshnessEvaluator.Evaluate(entry, testTime);

        // 核心事实校验：活跃通信时必须保持 Fresh，严禁退化为 Aging
        Assert.Equal(DataQuality.Good, evaluated.Quality);
        Assert.Equal(FreshnessState.Fresh, evaluated.Freshness);
        Assert.Equal(lastHeartbeat, evaluated.SourceTimestamp);
    }

    [Fact]
    public void Evaluator_MarksAging_WhenHeartbeatExceeds30Seconds()
    {
        var startTime = new DateTimeOffset(2026, 10, 31, 10, 0, 0, TimeSpan.Zero);
        var testTime = new TestTimeProvider(startTime);

        // 模拟最后心跳已过去 35 秒
        var connectedSince = startTime - TimeSpan.FromMinutes(10);
        var lastHeartbeat = startTime - TimeSpan.FromSeconds(35);

        var entry = new DeviceRuntimeHealthEntry(
            new DeviceId("ROBOT-01"),
            "opc.tcp",
            DeviceRuntimeState.Ready,
            ConnectionEpoch: 1,
            QueueDepth: 0,
            LastError: null,
            ConnectedSince: connectedSince,
            ReconnectCount: 2,
            ConsecutiveFailures: 0,
            LastHeartbeatUtc: lastHeartbeat,
            LatencyMs: 8.5);

        var evaluated = DeviceHealthAndFreshnessEvaluator.Evaluate(entry, testTime);

        // 超过 30 秒无通信活动判定为 Aging
        Assert.Equal(DataQuality.Good, evaluated.Quality);
        Assert.Equal(FreshnessState.Aging, evaluated.Freshness);
    }

    [Fact]
    public async Task GetDiagnosticsAsync_ReturnsRealMetrics_InsteadOfHardcodedZeros()
    {
        var expectedHeartbeat = DateTimeOffset.UtcNow.AddSeconds(-2);
        const double expectedLatency = 14.8;
        const int expectedReconnects = 5;
        const int expectedFailures = 2;

        var stubHealthReader = new StubDeviceRuntimeHealthReader(
            new DeviceRuntimeHealthEntry(
                new DeviceId("ROBOT-01"),
                "opc.tcp",
                DeviceRuntimeState.Ready,
                ConnectionEpoch: 3,
                QueueDepth: 1,
                LastError: null,
                ConnectedSince: DateTimeOffset.UtcNow.AddHours(-1),
                ReconnectCount: expectedReconnects,
                ConsecutiveFailures: expectedFailures,
                LastHeartbeatUtc: expectedHeartbeat,
                LatencyMs: expectedLatency));

        using var factory = new DpsWebApplicationFactory(services =>
        {
            services.AddSingleton<IDeviceRuntimeHealthReader>(stubHealthReader);
        });

        await factory.SeedOperatorAsync(UserName, Password, includeDeviceRead: true, includeDeviceConfigure: true, includeDeviceDebug: true);
        using (var scope = factory.Services.CreateScope())
        {
            var userManager = scope.ServiceProvider.GetRequiredService<Microsoft.AspNetCore.Identity.UserManager<Domec.DPS.Identity.Model.DpsUser>>();
            var user = await userManager.FindByNameAsync(UserName);
            Assert.NotNull(user);
            await userManager.AddClaimAsync(user, new System.Security.Claims.Claim(Domec.DPS.Contracts.Permissions.ClaimType, Domec.DPS.Contracts.Permissions.DeviceDebug));
        }
        using var client = Client(factory);
        await LoginAsync(client, UserName, Password);

        // 调用工程诊断接口
        var diagResponse = await client.GetFromJsonAsync<DeviceDiagnosticsResponse>("/api/v1/devices/ROBOT-01/diagnostics");
        Assert.NotNull(diagResponse);

        // 证据级断言：验证不再是硬编码的 0，必须忠实透传底层真实链路指标
        Assert.Equal("ROBOT-01", diagResponse.DeviceId);
        Assert.Equal(expectedReconnects, diagResponse.ReconnectCount);
        Assert.Equal(expectedFailures, diagResponse.ConsecutiveFailures);
        Assert.Equal(expectedLatency, diagResponse.LatencyMs);
        Assert.NotNull(diagResponse.LastHeartbeatUtc);
        Assert.Equal(expectedHeartbeat.ToUnixTimeSeconds(), diagResponse.LastHeartbeatUtc.Value.ToUnixTimeSeconds());
        Assert.Equal(DataQuality.Good, diagResponse.Quality);
        Assert.Equal(FreshnessState.Fresh, diagResponse.Freshness);
    }

    private static HttpClient Client(DpsWebApplicationFactory factory) =>
        factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true,
        });

    private static async Task LoginAsync(HttpClient client, string userName, string password)
    {
        await SetAntiforgeryAsync(client);
        var response = await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(userName, password));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private static async Task SetAntiforgeryAsync(HttpClient client)
    {
        var token = await client.GetFromJsonAsync<AntiforgeryTokenResponse>("/api/v1/security/antiforgery");
        Assert.NotNull(token);
        client.DefaultRequestHeaders.Remove(token.HeaderName);
        client.DefaultRequestHeaders.Add(token.HeaderName, token.RequestToken);
    }

    private sealed class TestTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }

    private sealed class StubDeviceRuntimeHealthReader(DeviceRuntimeHealthEntry entry) : IDeviceRuntimeHealthReader
    {
        public DeviceRuntimeHealthSnapshot CaptureSnapshot()
        {
            return new DeviceRuntimeHealthSnapshot(DateTimeOffset.UtcNow, [entry]);
        }
    }
}
