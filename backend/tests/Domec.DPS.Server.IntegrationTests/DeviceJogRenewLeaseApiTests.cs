using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Domec.DPS.Contracts.Auth;
using Domec.DPS.Contracts.Devices;
using Domec.DPS.Runtime.Devices;

namespace Domec.DPS.Server.IntegrationTests;

/// <summary>
/// 点动安全看门狗续租 API (POST /api/v1/devices/{deviceId}/jog/renew-lease) 集成测试：
/// 验证未鉴权拦截 (401)、无活动租约 (404)、成功续租 (200)。
/// </summary>
public sealed class DeviceJogRenewLeaseApiTests
{
    private const string UserName = "jog-operator";
    private const string Password = "Jog-Operator-Passw0rd!";

    private static readonly JsonSerializerOptions WebJson = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task RenewJogLease_AnonymousRequest_ReturnsUnauthorized()
    {
        using var factory = new DpsWebApplicationFactory();
        using var anonymous = Client(factory);

        var response = await anonymous.PostAsync("/api/v1/devices/Robot1/jog/renew-lease", null);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task RenewJogLease_WithoutActiveLease_ReturnsNotFound()
    {
        JogWatchdogCoordinator.ClearAll();

        using var factory = new DpsWebApplicationFactory();
        await factory.SeedOperatorAsync(UserName, Password, includeDeviceControl: true);
        using var client = Client(factory);
        await LoginAsync(client, UserName, Password);
        await SetAntiforgeryAsync(client);

        var response = await client.PostAsync("/api/v1/devices/Robot1/jog/renew-lease", null);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);

        var res = await response.Content.ReadFromJsonAsync<DeviceJogRenewLeaseResponse>(WebJson);
        Assert.NotNull(res);
        Assert.False(res.Success);
        Assert.Equal(0, res.RemainingMs);
    }

    [Fact]
    public async Task RenewJogLease_WithActiveLease_ReturnsOkAndRenews()
    {
        JogWatchdogCoordinator.ClearAll();

        try
        {
            using var factory = new DpsWebApplicationFactory();
            await factory.SeedOperatorAsync(UserName, Password, includeDeviceControl: true);
            using var client = Client(factory);
            await LoginAsync(client, UserName, Password);
            await SetAntiforgeryAsync(client);

            var channel = new DeviceWriteChannel();
            JogWatchdogCoordinator.Register("Robot1", channel, TimeSpan.FromSeconds(5));
            var response = await client.PostAsync("/api/v1/devices/Robot1/jog/renew-lease", null);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            var res = await response.Content.ReadFromJsonAsync<DeviceJogRenewLeaseResponse>(WebJson);
            Assert.NotNull(res);
            Assert.True(res.Success);
            Assert.True(res.RemainingMs > 0);
            Assert.Contains("续期成功", res.Message);
        }
        finally
        {
            JogWatchdogCoordinator.ClearAll();
        }
    }

    private static HttpClient Client(DpsWebApplicationFactory factory) =>
        factory.CreateClient(new()
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false,
        });

    private static async Task LoginAsync(HttpClient client, string userName, string password)
    {
        await SetAntiforgeryAsync(client);
        var response = await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(userName, password), WebJson);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private static async Task SetAntiforgeryAsync(HttpClient client)
    {
        var response = await client.GetAsync("/api/v1/security/antiforgery");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var token = await response.Content.ReadFromJsonAsync<AntiforgeryTokenResponse>(WebJson);
        Assert.NotNull(token);
        client.DefaultRequestHeaders.Remove(token.HeaderName);
        client.DefaultRequestHeaders.Add(token.HeaderName, token.RequestToken);
    }
}
