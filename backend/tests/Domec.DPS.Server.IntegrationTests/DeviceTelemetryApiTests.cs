using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Domec.DPS.Application.Commands;
using Domec.DPS.Contracts.Auth;
using Domec.DPS.Contracts.Commands;
using Domec.DPS.Contracts.Devices;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Domec.DPS.Server.IntegrationTests;

/// <summary>
/// 设备实时遥测 API 端点 (GET /api/v1/devices/{deviceId}/telemetry) 集成测试：
/// 验证未鉴权拦截 (401)、未知设备 (404)、非机器人设备 (400) 以及机器人遥测数据 (200，含 MaterialPresent/SuctionCups/坐标等)。
/// </summary>
public sealed class DeviceTelemetryApiTests
{
    private const string UserName = "telemetry-operator";
    private const string Password = "Telemetry-Operator-Passw0rd!";

    private static readonly JsonSerializerOptions WebJson = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task GetTelemetry_AnonymousRequest_ReturnsUnauthorized()
    {
        using var factory = new DpsWebApplicationFactory();
        using var anonymous = Client(factory);

        var response = await anonymous.GetAsync("/api/v1/devices/Robot1/telemetry");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task GetTelemetry_KnownRobot_ReturnsTelemetryWithMaterialPresent()
    {
        using var factory = new DpsWebApplicationFactory();
        await factory.SeedOperatorAsync(UserName, Password, includeDeviceRead: true);
        using var client = Client(factory);
        await LoginAsync(client, UserName, Password);

        var response = await client.GetAsync("/api/v1/devices/Robot1/telemetry");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var telemetry = await response.Content.ReadFromJsonAsync<DeviceTelemetryResponse>(WebJson);
        Assert.NotNull(telemetry);
        Assert.Equal("Robot1", telemetry.DeviceId);
        Assert.Equal("Robot1", telemetry.RobotId);
        Assert.NotNull(telemetry.SuctionCups);
        Assert.Equal(3, telemetry.SuctionCups.Count);
        Assert.False(telemetry.MaterialPresent); // 默认无料在位
    }

    [Fact]
    public async Task GetTelemetry_Robot2_ReturnsTelemetry()
    {
        using var factory = new DpsWebApplicationFactory();
        await factory.SeedOperatorAsync(UserName, Password, includeDeviceRead: true);
        using var client = Client(factory);
        await LoginAsync(client, UserName, Password);

        var response = await client.GetAsync("/api/v1/devices/Robot2/telemetry");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var telemetry = await response.Content.ReadFromJsonAsync<DeviceTelemetryResponse>(WebJson);
        Assert.NotNull(telemetry);
        Assert.Equal("Robot2", telemetry.DeviceId);
        Assert.Equal("Robot2", telemetry.RobotId);
        Assert.NotNull(telemetry.SuctionCups);
        Assert.Equal(3, telemetry.SuctionCups.Count);
    }

    [Fact]
    public async Task GetTelemetry_UnknownDevice_ReturnsNotFound()
    {
        using var factory = new DpsWebApplicationFactory();
        await factory.SeedOperatorAsync(UserName, Password, includeDeviceRead: true);
        using var client = Client(factory);
        await LoginAsync(client, UserName, Password);

        var response = await client.GetAsync("/api/v1/devices/NON-EXISTENT-DEVICE-999/telemetry");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("Device not found", doc.RootElement.GetProperty("title").GetString());
    }

    [Fact]
    public async Task GetTelemetry_NonRobotDevice_ReturnsBadRequest()
    {
        using var factory = new DpsWebApplicationFactory();
        await factory.SeedOperatorAsync(UserName, Password, includeDeviceRead: true, includeDeviceConfigure: true);
        using var client = Client(factory);
        await LoginAsync(client, UserName, Password);
        await SetAntiforgeryAsync(client);

        // 创建非 Robot 类型设备 (Conveyor)
        const string conveyorId = "CONVEYOR-TEL-01";
        var saveId = Guid.NewGuid();
        var savePayload = new JsonObject
        {
            ["deviceId"] = conveyorId,
            ["name"] = "测试输送线",
            ["deviceType"] = "Conveyor",
            ["deviceProfile"] = "Conveyor.V1",
            ["protocol"] = "CustomTcp",
            ["connectionProfile"] = new JsonObject
            {
                ["protocol"] = "CustomTcp",
                ["host"] = "127.0.0.1",
                ["port"] = 502,
                ["extraOptions"] = new JsonObject(),
            },
            ["bindingProfile"] = new JsonObject
            {
                ["profileId"] = "Conveyor.V1",
                ["protocol"] = "CustomTcp",
                ["points"] = new JsonObject
                {
                    ["Status.Running"] = new JsonObject { ["kind"] = "Point", ["source"] = "status.running" },
                },
                ["operations"] = new JsonObject(),
            },
            ["timingProfile"] = new JsonObject
            {
                ["requestTimeoutMs"] = 500,
                ["pollIntervalMs"] = 200,
            },
            ["enabled"] = false,
            ["criticality"] = "Normal",
        };

        var request = new CommandRequest(
            saveId,
            null,
            "add test conveyor for telemetry test",
            DateTimeOffset.UtcNow,
            JsonSerializer.SerializeToElement(savePayload, WebJson));

        var saveRes = await client.PostAsJsonAsync($"/api/v1/commands/{CommandTypes.DeviceLedgerSave}", request);
        Assert.Equal(HttpStatusCode.Accepted, saveRes.StatusCode);

        // 等待命令执行完成
        while (true)
        {
            var status = await client.GetFromJsonAsync<CommandStatusResponse>($"/api/v1/commands/{saveId:D}");
            if (status?.State is CommandState.Completed) break;
            if (status?.State is CommandState.Failed) Assert.Fail($"Command failed: {status.FailureDetail}");
            await Task.Delay(10);
        }

        // 查询该 Conveyor 的遥测端点应返回 400 Bad Request
        var telRes = await client.GetAsync($"/api/v1/devices/{conveyorId}/telemetry");
        Assert.Equal(HttpStatusCode.BadRequest, telRes.StatusCode);

        using var doc = JsonDocument.Parse(await telRes.Content.ReadAsStringAsync());
        Assert.Equal("Invalid device type", doc.RootElement.GetProperty("title").GetString());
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
        Assert.Equal(HttpStatusCode.OK,
            (await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(userName, password))).StatusCode);
    }

    private static async Task SetAntiforgeryAsync(HttpClient client)
    {
        var token = await client.GetFromJsonAsync<AntiforgeryTokenResponse>("/api/v1/security/antiforgery");
        Assert.NotNull(token);
        client.DefaultRequestHeaders.Remove(token.HeaderName);
        client.DefaultRequestHeaders.Add(token.HeaderName, token.RequestToken);
    }
}
