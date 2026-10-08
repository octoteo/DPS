using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Domec.DPS.Simulation.Configuration;
using Domec.DPS.Simulation.Http;
using Microsoft.Extensions.Logging.Abstractions;

namespace Domec.DPS.Simulation.Tests;

public sealed class SimulationHttpServerTests
{
    private static int FindFreePort()
    {
        using var listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    [Fact]
    public async Task HttpServer_支持Status查询_故障注入_动态设值与恢复()
    {
        var samplePath = Path.Combine(AppContext.BaseDirectory, "simulation.sample.json");
        if (!File.Exists(samplePath))
        {
            samplePath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../src/Domec.DPS.Simulation/simulation.sample.json"));
        }

        var config = SimulationConfiguration.Load(samplePath);
        var logger = NullLogger.Instance;

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using var host = await SimulationHost.StartAsync(config, logger, cts.Token);

        var port = FindFreePort();
        await using var httpServer = new SimulationHttpServer(host, port, logger);
        await httpServer.StartAsync();

        using var client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}/") };

        // 0. GET / 返回控制台 HTML
        var rootResponse = await client.GetAsync("/", cts.Token);
        Assert.Equal(HttpStatusCode.OK, rootResponse.StatusCode);
        Assert.Equal("text/html; charset=utf-8", rootResponse.Content.Headers.ContentType?.ToString());
        var htmlContent = await rootResponse.Content.ReadAsStringAsync(cts.Token);
        Assert.Contains("Domec DPS", htmlContent);

        // 1. GET /api/sim/status
        var statusResponse = await client.GetAsync("/api/sim/status", cts.Token);
        Assert.Equal(HttpStatusCode.OK, statusResponse.StatusCode);
        var statusJson = await statusResponse.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: cts.Token);
        Assert.True(statusJson.GetProperty("isReady").GetBoolean());
        var devices = statusJson.GetProperty("devices");
        Assert.True(devices.GetArrayLength() >= 6, "至少应包含 6 台基线虚拟设备");

        // 2. POST /api/sim/fault (注入 ROBOT-01 bad 故障)
        var faultPost = await client.PostAsJsonAsync(
            "/api/sim/fault",
            new { deviceId = "ROBOT-01", kind = "bad" },
            cts.Token);
        Assert.Equal(HttpStatusCode.OK, faultPost.StatusCode);

        // 验证状态中已记录该故障
        var statusAfterFault = await client.GetFromJsonAsync<JsonElement>("/api/sim/status", cts.Token);
        var robot01 = statusAfterFault.GetProperty("devices")
            .EnumerateArray()
            .First(d => d.GetProperty("id").GetString() == "ROBOT-01");
        var faults = robot01.GetProperty("injectedFaults").EnumerateArray().Select(f => f.GetString()).ToList();
        Assert.Contains("bad", faults);

        // 3. POST /api/sim/set (动态自适应设置新点位)
        var setPost = await client.PostAsJsonAsync(
            "/api/sim/set",
            new { deviceId = "ROBOT-01", path = "LaserSensor.Distance", value = "18.5" },
            cts.Token);
        Assert.Equal(HttpStatusCode.OK, setPost.StatusCode);

        // 4. POST /api/sim/resume (清除故障)
        var resumePost = await client.PostAsJsonAsync(
            "/api/sim/resume",
            new { deviceId = "ROBOT-01" },
            cts.Token);
        Assert.Equal(HttpStatusCode.OK, resumePost.StatusCode);

        var statusAfterResume = await client.GetFromJsonAsync<JsonElement>("/api/sim/status", cts.Token);
        var robot01Resumed = statusAfterResume.GetProperty("devices")
            .EnumerateArray()
            .First(d => d.GetProperty("id").GetString() == "ROBOT-01");
        Assert.Empty(robot01Resumed.GetProperty("injectedFaults").EnumerateArray());

        // 5. 跨协议统一归一化故障测试：Modbus delay 与 delayMs 参数兼容
        var conveyorDelay = await client.PostAsJsonAsync(
            "/api/sim/fault",
            new { deviceId = "CONVEYOR-01", kind = "delay", delayMs = 1500 },
            cts.Token);
        Assert.Equal(HttpStatusCode.OK, conveyorDelay.StatusCode);

        // 6. 断线故障注入与真异步自愈恢复测试
        var robotStop = await client.PostAsJsonAsync(
            "/api/sim/fault",
            new { deviceId = "ROBOT-01", kind = "stop" },
            cts.Token);
        Assert.Equal(HttpStatusCode.OK, robotStop.StatusCode);

        var statusAfterStop = await client.GetFromJsonAsync<JsonElement>("/api/sim/status", cts.Token);
        var robotStopped = statusAfterStop.GetProperty("devices")
            .EnumerateArray()
            .First(d => d.GetProperty("id").GetString() == "ROBOT-01");
        Assert.False(robotStopped.GetProperty("running").GetBoolean(), "断线后 running 应为 false");

        // 执行恢复：必须真异步重启并重新就绪
        var resumeStop = await client.PostAsJsonAsync(
            "/api/sim/resume",
            new { deviceId = "ROBOT-01" },
            cts.Token);
        Assert.Equal(HttpStatusCode.OK, resumeStop.StatusCode);

        var statusAfterRecovery = await client.GetFromJsonAsync<JsonElement>("/api/sim/status", cts.Token);
        var robotRecovered = statusAfterRecovery.GetProperty("devices")
            .EnumerateArray()
            .First(d => d.GetProperty("id").GetString() == "ROBOT-01");
        Assert.True(robotRecovered.GetProperty("running").GetBoolean(), "自愈恢复后 running 应为 true");
        Assert.Empty(robotRecovered.GetProperty("injectedFaults").EnumerateArray());

        // 7. 安全来源与 CORS 白名单拦截测试
        using var devOriginRequest = new HttpRequestMessage(HttpMethod.Get, "/api/sim/status");
        devOriginRequest.Headers.Add("Origin", "http://localhost:4173");
        var devOriginResponse = await client.SendAsync(devOriginRequest, cts.Token);
        Assert.Equal(HttpStatusCode.OK, devOriginResponse.StatusCode);
        Assert.True(devOriginResponse.Headers.Contains("Access-Control-Allow-Origin"));

        using var evilOriginRequest = new HttpRequestMessage(HttpMethod.Get, "/api/sim/status");
        evilOriginRequest.Headers.Add("Origin", "http://evil-attacker.com");
        var evilOriginResponse = await client.SendAsync(evilOriginRequest, cts.Token);
        Assert.Equal(HttpStatusCode.Forbidden, evilOriginResponse.StatusCode);
    }
}
