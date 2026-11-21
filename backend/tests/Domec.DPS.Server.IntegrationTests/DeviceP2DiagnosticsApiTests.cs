using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Contracts;
using Domec.DPS.Contracts.Auth;
using Domec.DPS.Contracts.Devices;
using Domec.DPS.Contracts.Runtime;
using Domec.DPS.Runtime.Devices;
using Domec.DPS.Server.Endpoints;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Domec.DPS.Server.IntegrationTests;

public sealed class DeviceP2DiagnosticsApiTests
{
    private const string UserName = "p2-operator";
    private const string Password = "P2-Diagnostics-Passw0rd!";
    private static readonly JsonSerializerOptions WebJson = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task GetTelemetry_ReturnsSuccess_WhenNormal()
    {
        using var factory = new DpsWebApplicationFactory();
        await factory.SeedOperatorAsync(UserName, Password, includeDeviceRead: true);
        using var client = Client(factory);
        await LoginAsync(client, UserName, Password);

        // 显式设置急停回路正常（常闭通电 true），故障字为 0，运行状态为 1 (待机)
        var channel = factory.Services.GetRequiredService<IDeviceWriteChannel>();
        await channel.WritePointAsync("Robot1", PalletizerRobotProfile.IOAInput.EmergencyStop, true, Guid.NewGuid());
        await channel.WritePointAsync("Robot1", PalletizerRobotProfile.TaskA.ErrorCode, 0, Guid.NewGuid());
        await channel.WritePointAsync("Robot1", PalletizerRobotProfile.Status.ARunState, 1, Guid.NewGuid());

        var response = await client.GetAsync("/api/v1/devices/Robot1/telemetry");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var telemetry = await response.Content.ReadFromJsonAsync<DeviceTelemetryResponse>(WebJson);
        Assert.NotNull(telemetry);
        Assert.Equal(PalletizerErrorCodes.Success, telemetry.ErrorCode);
        Assert.False(telemetry.Error);
        Assert.False(telemetry.EmergencyStop);
    }

    [Fact]
    public async Task GetTelemetry_ReturnsRealPlcErrorCode_WhenPlcErrorSet()
    {
        using var factory = new DpsWebApplicationFactory();
        await factory.SeedOperatorAsync(UserName, Password, includeDeviceRead: true);
        using var client = Client(factory);
        await LoginAsync(client, UserName, Password);

        // 急停未拍下（常闭回路正常通电 true），但真实 PLC 任务回复错误字 120 (取料位坐标错误或超出软限位)
        var channel = factory.Services.GetRequiredService<IDeviceWriteChannel>();
        await channel.WritePointAsync("Robot1", PalletizerRobotProfile.IOAInput.EmergencyStop, true, Guid.NewGuid());
        await channel.WritePointAsync("Robot1", PalletizerRobotProfile.TaskA.ErrorCode, 120, Guid.NewGuid());

        var response = await client.GetAsync("/api/v1/devices/Robot1/telemetry");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var telemetry = await response.Content.ReadFromJsonAsync<DeviceTelemetryResponse>(WebJson);
        Assert.NotNull(telemetry);
        Assert.Equal(120, telemetry.ErrorCode);
        Assert.True(telemetry.Error);
    }

    [Fact]
    public async Task GetTelemetry_Returns1001_WhenEmergencyStopActive()
    {
        using var factory = new DpsWebApplicationFactory();
        await factory.SeedOperatorAsync(UserName, Password, includeDeviceRead: true);
        using var client = Client(factory);
        await LoginAsync(client, UserName, Password);

        // 模拟硬件急停回路断开（常闭掉电 false）
        var channel = factory.Services.GetRequiredService<IDeviceWriteChannel>();
        await channel.WritePointAsync("Robot1", PalletizerRobotProfile.IOAInput.EmergencyStop, false, Guid.NewGuid());

        var response = await client.GetAsync("/api/v1/devices/Robot1/telemetry");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var telemetry = await response.Content.ReadFromJsonAsync<DeviceTelemetryResponse>(WebJson);
        Assert.NotNull(telemetry);
        Assert.True(telemetry.EmergencyStop);
        Assert.Equal(PalletizerErrorCodes.EmergencyStopTripped, telemetry.ErrorCode);
        Assert.True(telemetry.Error);
    }

    [Fact]
    public async Task GetTelemetry_InMotion_ReflectsPlcRunStateRunning()
    {
        using var factory = new DpsWebApplicationFactory();
        await factory.SeedOperatorAsync(UserName, Password, includeDeviceRead: true);
        using var client = Client(factory);
        await LoginAsync(client, UserName, Password);

        var channel = factory.Services.GetRequiredService<IDeviceWriteChannel>();
        // 无急停（常闭回路通电 true），使能轴（现场西门子 PLC 物理反逻辑：写入 false 代表使能开启）并设置 RunState == 2 (作业中)
        await channel.WritePointAsync("Robot1", PalletizerRobotProfile.IOAInput.EmergencyStop, true, Guid.NewGuid());
        await channel.WritePointAsync("Robot1", PalletizerRobotProfile.ManualControl.AAxisEnable, false, Guid.NewGuid());
        await channel.WritePointAsync("Robot1", PalletizerRobotProfile.Status.ARunState, 2, Guid.NewGuid());

        var response = await client.GetAsync("/api/v1/devices/Robot1/telemetry");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var telemetry = await response.Content.ReadFromJsonAsync<DeviceTelemetryResponse>(WebJson);
        Assert.NotNull(telemetry);
        Assert.True(telemetry.ServoEnabled);
        Assert.True(telemetry.InMotion);

        // 验证切断使能（写入 true）时，遥测 ServoEnabled 为 false 且 InMotion 判定为 false
        await channel.WritePointAsync("Robot1", PalletizerRobotProfile.ManualControl.AAxisEnable, true, Guid.NewGuid());
        var disabledResponse = await client.GetAsync("/api/v1/devices/Robot1/telemetry");
        var disabledTelemetry = await disabledResponse.Content.ReadFromJsonAsync<DeviceTelemetryResponse>(WebJson);
        Assert.NotNull(disabledTelemetry);
        Assert.False(disabledTelemetry.ServoEnabled);
        Assert.False(disabledTelemetry.InMotion);
    }

    [Fact]
    public async Task GetPoints_ReturnsAllDataTypes_WithoutNullOrError()
    {
        using var factory = new DpsWebApplicationFactory();
        await factory.SeedOperatorAsync(UserName, Password, includeDeviceRead: true);
        using var client = Client(factory);
        await LoginAsync(client, UserName, Password);

        var response = await client.GetAsync("/api/v1/devices/Robot1/points");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var pointsRes = await response.Content.ReadFromJsonAsync<DevicePointsResponse>(WebJson);
        Assert.NotNull(pointsRes);
        Assert.True(pointsRes.TotalCount > 50);

        var dataTypes = pointsRes.Points.Select(p => p.DataType).Distinct().ToHashSet();
        Assert.Contains("Boolean", dataTypes);
        Assert.Contains("Double", dataTypes);
        Assert.Contains("Int32", dataTypes);
        Assert.Contains("String", dataTypes);
        Assert.Contains("Boolean[]", dataTypes);

        // 校验每个点位均带有合法的 Access 与 Quality
        string[] allowedAccess = ["ReadOnly", "WriteOnly", "ReadWrite"];
        string[] allowedQuality = ["Good", "Unknown"];
        foreach (var p in pointsRes.Points)
        {
            Assert.Contains(p.Access, allowedAccess);
            Assert.Contains(p.Quality, allowedQuality);
        }
    }

    [Fact]
    public async Task SetOperatingMode_SwitchesMode_AndUpdatesRuntimeSnapshot()
    {
        using var factory = new DpsWebApplicationFactory();
        await factory.SeedOperatorAsync(UserName, Password, includeDeviceControl: true, includeSystemRead: true);
        using var client = Client(factory);
        await LoginAsync(client, UserName, Password);
        await SetAntiforgeryAsync(client);

        // 1. 切换为 Automatic
        var updateRes = await client.PostAsJsonAsync("/api/v1/runtime/operating-mode", new { Mode = "Automatic" });
        Assert.Equal(HttpStatusCode.OK, updateRes.StatusCode);

        var updateBody = await updateRes.Content.ReadFromJsonAsync<OperatingModeUpdateResponse>(WebJson);
        Assert.NotNull(updateBody);
        Assert.Equal("Automatic", updateBody.CurrentMode);

        // 2. 检查 RuntimeSnapshot 同步更新为 Automatic
        var snapshotRes = await client.GetAsync("/api/v1/runtime/snapshot");
        Assert.Equal(HttpStatusCode.OK, snapshotRes.StatusCode);

        var snapshot = await snapshotRes.Content.ReadFromJsonAsync<RuntimeSnapshotResponse>(WebJson);
        Assert.NotNull(snapshot);
        Assert.Equal(OperatingMode.Automatic, snapshot.OperatingMode);

        // 3. 切换回 Manual
        var backRes = await client.PostAsJsonAsync("/api/v1/runtime/operating-mode", new { Mode = "Manual" });
        Assert.Equal(HttpStatusCode.OK, backRes.StatusCode);

        var backBody = await backRes.Content.ReadFromJsonAsync<OperatingModeUpdateResponse>(WebJson);
        Assert.NotNull(backBody);
        Assert.Equal("Manual", backBody.CurrentMode);

        // 4. 提交非法模式应返回 400 Bad Request
        var invalidRes = await client.PostAsJsonAsync("/api/v1/runtime/operating-mode", new { Mode = "InvalidSuperMode" });
        Assert.Equal(HttpStatusCode.BadRequest, invalidRes.StatusCode);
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
