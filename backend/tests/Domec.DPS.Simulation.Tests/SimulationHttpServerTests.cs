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
        // 动态分配所有虚拟设备端口，避免并发测试或历史端口 TIME_WAIT 导致绑定冲突
        var dynamicDevices = config.Devices.Select(d => d with { Port = FindFreePort() }).ToList();
        config = config with { Devices = dynamicDevices };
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

        // 3. POST /api/sim/set (新点位缺失 dataType 必须被拒绝，不再隐式推断类型)
        var setPost = await client.PostAsJsonAsync(
            "/api/sim/set",
            new { deviceId = "ROBOT-01", path = "LaserSensor.Distance", value = "18.5" },
            cts.Token);
        Assert.Equal(HttpStatusCode.BadRequest, setPost.StatusCode);
        var setBody = await setPost.Content.ReadFromJsonAsync<JsonElement>(cts.Token);
        Assert.Contains("须指定明确有效的数据类型", setBody.GetProperty("message").GetString());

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

        // 本地非白名单高位端口必须被 403 严格拦截（防本地跨应用穿透）
        using var localHighPortRequest = new HttpRequestMessage(HttpMethod.Get, "/api/sim/status");
        localHighPortRequest.Headers.Add("Origin", "http://localhost:9999");
        var localHighPortResponse = await client.SendAsync(localHighPortRequest, cts.Token);
        Assert.Equal(HttpStatusCode.Forbidden, localHighPortResponse.StatusCode);

        // 8. CustomTcp 持续停止故障测试：新连接持续拒绝且 DTO running=false
        var camStop = await client.PostAsJsonAsync(
            "/api/sim/fault",
            new { deviceId = "CAM-01", kind = "stop" },
            cts.Token);
        Assert.Equal(HttpStatusCode.OK, camStop.StatusCode);

        var statusAfterCamStop = await client.GetFromJsonAsync<JsonElement>("/api/sim/status", cts.Token);
        var camStopped = statusAfterCamStop.GetProperty("devices")
            .EnumerateArray()
            .First(d => d.GetProperty("id").GetString() == "CAM-01");
        Assert.False(camStopped.GetProperty("running").GetBoolean(), "stop 后 CAM-01 running 应为 false");

        // 新建 Tcp 连接应立即被关闭拒绝
        var camPort = camStopped.GetProperty("port").GetInt32();
        using (var tcpClient = new System.Net.Sockets.TcpClient())
        {
            var connectTask = tcpClient.ConnectAsync(IPAddress.Loopback, camPort);
            await Task.WhenAny(connectTask, Task.Delay(2000, cts.Token));
            if (tcpClient.Connected)
            {
                var stream = tcpClient.GetStream();
                var buffer = new byte[128];
                var read = await stream.ReadAsync(buffer, cts.Token);
                Assert.Equal(0, read); // 连接已被服务端拒绝并关闭
            }
        }

        // 恢复 CAM-01 运行状态
        var camResume = await client.PostAsJsonAsync(
            "/api/sim/resume",
            new { deviceId = "CAM-01" },
            cts.Token);
        Assert.Equal(HttpStatusCode.OK, camResume.StatusCode);

        var statusAfterCamResume = await client.GetFromJsonAsync<JsonElement>("/api/sim/status", cts.Token);
        var camResumed = statusAfterCamResume.GetProperty("devices")
            .EnumerateArray()
            .First(d => d.GetProperty("id").GetString() == "CAM-01");
        Assert.True(camResumed.GetProperty("running").GetBoolean(), "resume 后 CAM-01 running 应恢复为 true");
    }

    [Fact]
    public async Task HttpServer_StartAsync端口被占用时向上传播异常()
    {
        var port = FindFreePort();
        using var blocker = new System.Net.Sockets.TcpListener(IPAddress.Loopback, port);
        blocker.Start();

        var config = SimulationConfiguration.Parse("""{"devices":[{"id":"ROBOT","type":"OpcUa","port":0}]}""");
        await using var host = await SimulationHost.StartAsync(config, NullLogger.Instance, CancellationToken.None);
        await using var server = new SimulationHttpServer(host, port, NullLogger.Instance);

        await Assert.ThrowsAnyAsync<Exception>(() => server.StartAsync());
    }

    [Fact]
    public async Task 畸形恢复请求返回400且不恢复任何设备()
    {
        var config = SimulationConfiguration.Parse("""
        {
          "devices": [
            { "id": "DEV-01", "type": "ModbusTcp", "port": 0 },
            { "id": "DEV-02", "type": "CustomTcp", "port": 0 }
          ]
        }
        """);
        var logger = NullLogger.Instance;
        await using var host = await SimulationHost.StartAsync(config, logger, CancellationToken.None);
        var port = FindFreePort();
        await using var server = new SimulationHttpServer(host, port, logger);
        await server.StartAsync();

        using var client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}/") };

        // 给两台设备都注入故障
        await client.PostAsJsonAsync("/api/sim/fault", new { deviceId = "DEV-01", kind = "bad" });
        await client.PostAsJsonAsync("/api/sim/fault", new { deviceId = "DEV-02", kind = "bad" });

        // 发送非法 JSON "{"
        var contentMalformed = new StringContent("{", System.Text.Encoding.UTF8, "application/json");
        var malformedResp = await client.PostAsync("/api/sim/resume", contentMalformed);
        Assert.Equal(HttpStatusCode.BadRequest, malformedResp.StatusCode);

        // 发送空 JSON 对象 "{}"（未指定 deviceId 且未指定 all: true）
        var contentEmptyObj = new StringContent("{}", System.Text.Encoding.UTF8, "application/json");
        var emptyResp = await client.PostAsync("/api/sim/resume", contentEmptyObj);
        Assert.Equal(HttpStatusCode.BadRequest, emptyResp.StatusCode);

        // 验证两台设备的故障完好无损，绝未被隐式恢复
        var status = await client.GetFromJsonAsync<JsonElement>("/api/sim/status");
        foreach (var dev in status.GetProperty("devices").EnumerateArray())
        {
            Assert.NotEmpty(dev.GetProperty("injectedFaults").EnumerateArray());
        }

        // 显式传入 all: true 时正常恢复全部
        var resumeAllResp = await client.PostAsJsonAsync("/api/sim/resume", new { all = true });
        Assert.Equal(HttpStatusCode.OK, resumeAllResp.StatusCode);

        var statusAfterAll = await client.GetFromJsonAsync<JsonElement>("/api/sim/status");
        foreach (var dev in statusAfterAll.GetProperty("devices").EnumerateArray())
        {
            Assert.Empty(dev.GetProperty("injectedFaults").EnumerateArray());
        }
    }

    [Fact]
    public async Task Modbus持续停止通过HTTP注入_新连接持续拒绝且DTO_running为false()
    {
        var config = SimulationConfiguration.Parse("""
        {
          "devices": [
            { "id": "MB-01", "type": "ModbusTcp", "port": 0, "holdingRegisters": { "100": 8888 } }
          ]
        }
        """);
        var logger = NullLogger.Instance;
        await using var host = await SimulationHost.StartAsync(config, logger, CancellationToken.None);
        var port = FindFreePort();
        await using var server = new SimulationHttpServer(host, port, logger);
        await server.StartAsync();

        using var client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}/") };

        // 1. 注入 stop
        var stopResp = await client.PostAsJsonAsync("/api/sim/fault", new { deviceId = "MB-01", kind = "stop" });
        Assert.Equal(HttpStatusCode.OK, stopResp.StatusCode);

        // 2. 检查 DTO running 状态
        var status = await client.GetFromJsonAsync<JsonElement>("/api/sim/status");
        var mbDev = status.GetProperty("devices").EnumerateArray().First(d => d.GetProperty("id").GetString() == "MB-01");
        Assert.False(mbDev.GetProperty("running").GetBoolean(), "Modbus 停机后 DTO running 应为 false");

        // 3. 新 TCP 连接应被拒绝关闭
        var mbPort = mbDev.GetProperty("port").GetInt32();
        using (var tcp = new System.Net.Sockets.TcpClient())
        {
            await tcp.ConnectAsync("127.0.0.1", mbPort);
            var buffer = new byte[64];
            var read = await tcp.GetStream().ReadAsync(buffer);
            Assert.Equal(0, read);
        }

        // 4. 恢复
        var resumeResp = await client.PostAsJsonAsync("/api/sim/resume", new { deviceId = "MB-01" });
        Assert.Equal(HttpStatusCode.OK, resumeResp.StatusCode);

        var statusAfter = await client.GetFromJsonAsync<JsonElement>("/api/sim/status");
        var mbDevAfter = statusAfter.GetProperty("devices").EnumerateArray().First(d => d.GetProperty("id").GetString() == "MB-01");
        Assert.True(mbDevAfter.GetProperty("running").GetBoolean(), "Modbus 恢复后 DTO running 应为 true");
    }

    [Fact]
    public async Task 故障标签按类别覆盖替换_避免脏历史追加()
    {
        var config = SimulationConfiguration.Parse("""
        {
          "devices": [
            { "id": "ROBOT-01", "type": "OpcUa", "port": 0 }
          ]
        }
        """);
        var logger = NullLogger.Instance;
        await using var host = await SimulationHost.StartAsync(config, logger, CancellationToken.None);
        var port = FindFreePort();
        await using var server = new SimulationHttpServer(host, port, logger);
        await server.StartAsync();

        using var client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}/") };

        // 先注入 delay 500ms
        await client.PostAsJsonAsync("/api/sim/fault", new { deviceId = "ROBOT-01", kind = "delay", parameter = "500" });
        // 再注入 delay 2000ms
        await client.PostAsJsonAsync("/api/sim/fault", new { deviceId = "ROBOT-01", kind = "delay", parameter = "2000" });

        var status = await client.GetFromJsonAsync<JsonElement>("/api/sim/status");
        var robot = status.GetProperty("devices").EnumerateArray().First();
        var faults = robot.GetProperty("injectedFaults").EnumerateArray().Select(f => f.GetString()).ToList();

        // 只能包含唯一的 delay=2000，旧的 delay=500 必须被替换
        Assert.Single(faults);
        Assert.Equal("delay=2000", faults[0]);
    }

    [Fact]
    public async Task 点位强类型与字符串条码保真()
    {
        var config = SimulationConfiguration.Parse("""
        {
          "devices": [
            { "id": "CAM-01", "type": "CustomTcp", "preset": "CodeReader", "port": 0 },
            { "id": "ROBOT-01", "type": "OpcUa", "port": 0 }
          ]
        }
        """);
        var logger = NullLogger.Instance;
        await using var host = await SimulationHost.StartAsync(config, logger, CancellationToken.None);
        var port = FindFreePort();
        await using var server = new SimulationHttpServer(host, port, logger);
        await server.StartAsync();

        using var client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}/") };

        // 1. 设置相机条码 "001234"，前导零必须完整保留，不得变为数值 1234
        var setBarcodeResp = await client.PostAsJsonAsync("/api/sim/set", new
        {
            deviceId = "CAM-01",
            path = "Data.LastCode",
            value = "001234"
        });
        Assert.Equal(HttpStatusCode.OK, setBarcodeResp.StatusCode);

        // 2. 向 OPC UA 节点设置非法类型（给布尔节点设非布尔文本，或指定类型冲突）
        var setIllegalResp = await client.PostAsJsonAsync("/api/sim/set", new
        {
            deviceId = "ROBOT-01",
            path = "Status.Ready",
            value = "not_a_bool"
        });
        Assert.Equal(HttpStatusCode.BadRequest, setIllegalResp.StatusCode);
    }

    [Fact]
    public async Task 新点位设值_必须携带显式有效数据类型()
    {
        var config = SimulationConfiguration.Parse("""
        {
          "devices": [
            { "id": "ROBOT-01", "type": "OpcUa", "port": 0 }
          ]
        }
        """);
        var logger = NullLogger.Instance;
        await using var host = await SimulationHost.StartAsync(config, logger, CancellationToken.None);
        var port = FindFreePort();
        await using var server = new SimulationHttpServer(host, port, logger);
        await server.StartAsync();

        using var client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}/") };

        // 1. 新点位 + 有效显式 dataType → 200，按声明类型挂载
        var okResp = await client.PostAsJsonAsync("/api/sim/set", new
        {
            deviceId = "ROBOT-01",
            path = "LaserSensor.Distance",
            value = "18.5",
            dataType = "Double"
        });
        Assert.Equal(HttpStatusCode.OK, okResp.StatusCode);

        // 2. 新点位 + 非法类型名 → 400
        var badTypeResp = await client.PostAsJsonAsync("/api/sim/set", new
        {
            deviceId = "ROBOT-01",
            path = "LaserSensor.Width",
            value = "1.5",
            dataType = "NoSuchType"
        });
        Assert.Equal(HttpStatusCode.BadRequest, badTypeResp.StatusCode);
        var badTypeBody = await badTypeResp.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Contains("须指定明确有效的数据类型", badTypeBody.GetProperty("message").GetString());

        // 3. 新点位 + Variant → 400（与"未指定明确类型"同语义）
        var variantResp = await client.PostAsJsonAsync("/api/sim/set", new
        {
            deviceId = "ROBOT-01",
            path = "LaserSensor.Width",
            value = "1.5",
            dataType = "Variant"
        });
        Assert.Equal(HttpStatusCode.BadRequest, variantResp.StatusCode);

        // 4. 已声明点位不带 dataType → 200（按节点类型强校验）
        var declaredResp = await client.PostAsJsonAsync("/api/sim/set", new
        {
            deviceId = "ROBOT-01",
            path = "Position.X",
            value = "1888.5"
        });
        Assert.Equal(HttpStatusCode.OK, declaredResp.StatusCode);

        // 5. 已声明点位带非法值 → 400（FormatException）
        var declaredBadResp = await client.PostAsJsonAsync("/api/sim/set", new
        {
            deviceId = "ROBOT-01",
            path = "Position.X",
            value = "not_a_number",
            dataType = "Double"
        });
        Assert.Equal(HttpStatusCode.BadRequest, declaredBadResp.StatusCode);
    }

    [Fact]
    public async Task 停机态设值_返回400且提示模拟器尚未启动()
    {
        var config = SimulationConfiguration.Parse("""
        {
          "devices": [
            { "id": "ROBOT-01", "type": "OpcUa", "port": 0 }
          ]
        }
        """);
        var logger = NullLogger.Instance;
        await using var host = await SimulationHost.StartAsync(config, logger, CancellationToken.None);
        var port = FindFreePort();
        await using var server = new SimulationHttpServer(host, port, logger);
        await server.StartAsync();

        using var client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}/") };

        var stopResp = await client.PostAsJsonAsync("/api/sim/fault", new { deviceId = "ROBOT-01", kind = "stop" });
        Assert.Equal(HttpStatusCode.OK, stopResp.StatusCode);

        var setResp = await client.PostAsJsonAsync("/api/sim/set", new
        {
            deviceId = "ROBOT-01",
            path = "Position.X",
            value = "100.0"
        });
        Assert.Equal(HttpStatusCode.BadRequest, setResp.StatusCode);
        var setBody = await setResp.Content.ReadFromJsonAsync<JsonElement>();
        var msg = setBody.GetProperty("message").GetString();
        Assert.NotNull(msg);
        Assert.True(msg.Contains("停机状态") || msg.Contains("模拟器尚未启动"));
    }

    [Fact]
    public async Task 停机态设值_CustomTcp与Modbus返回400且报告停机错误()
    {
        var config = SimulationConfiguration.Parse("""
        {
          "devices": [
            { "id": "SCALE-01", "type": "CustomTcp", "preset": "Scale", "port": 0 },
            { "id": "CONV-01", "type": "ModbusTcp", "port": 0 }
          ]
        }
        """);
        var logger = NullLogger.Instance;
        await using var host = await SimulationHost.StartAsync(config, logger, CancellationToken.None);
        var port = FindFreePort();
        await using var server = new SimulationHttpServer(host, port, logger);
        await server.StartAsync();

        using var client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}/") };

        // 1. 停机 SCALE-01 并尝试设值
        var stopScale = await client.PostAsJsonAsync("/api/sim/fault", new { deviceId = "SCALE-01", kind = "stop" });
        Assert.Equal(HttpStatusCode.OK, stopScale.StatusCode);

        var setScaleResp = await client.PostAsJsonAsync("/api/sim/set", new
        {
            deviceId = "SCALE-01",
            path = "Data.Weight",
            value = "99.0"
        });
        Assert.Equal(HttpStatusCode.BadRequest, setScaleResp.StatusCode);
        var scaleBody = await setScaleResp.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(scaleBody.GetProperty("success").GetBoolean());
        Assert.Contains("停机状态", scaleBody.GetProperty("message").GetString());

        // 2. 停机 CONV-01 并尝试设值
        var stopConv = await client.PostAsJsonAsync("/api/sim/fault", new { deviceId = "CONV-01", kind = "stop" });
        Assert.Equal(HttpStatusCode.OK, stopConv.StatusCode);

        var setConvResp = await client.PostAsJsonAsync("/api/sim/set", new
        {
            deviceId = "CONV-01",
            path = "holding[100]",
            value = "99"
        });
        Assert.Equal(HttpStatusCode.BadRequest, setConvResp.StatusCode);
        var convBody = await setConvResp.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(convBody.GetProperty("success").GetBoolean());
        Assert.Contains("停机状态", convBody.GetProperty("message").GetString());
    }

    [Fact]
    public async Task 设值与并发重启循环_不产生500且恢复后点位与类型正确()
    {
        var config = SimulationConfiguration.Parse("""
        {
          "devices": [
            { "id": "ROBOT-01", "type": "OpcUa", "port": 0 }
          ]
        }
        """);
        var logger = NullLogger.Instance;
        await using var host = await SimulationHost.StartAsync(config, logger, CancellationToken.None);
        var port = FindFreePort();
        await using var server = new SimulationHttpServer(host, port, logger);
        await server.StartAsync();

        using var client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}/") };

        // 并发交替：停机（fault stop）、恢复（resume）、合法设值、非法类型设值
        var stops = Enumerable.Range(0, 5).Select(_ => client.PostAsJsonAsync(
            "/api/sim/fault", new { deviceId = "ROBOT-01", kind = "stop" }));
        var resumes = Enumerable.Range(0, 5).Select(_ => client.PostAsJsonAsync(
            "/api/sim/resume", new { deviceId = "ROBOT-01" }));
        var validSets = Enumerable.Range(0, 5).Select(i => client.PostAsJsonAsync(
            "/api/sim/set",
            new { deviceId = "ROBOT-01", path = $"LaserSensor.Channel{i}", value = $"{i * 10}", dataType = "Int32" }));
        var invalidSets = Enumerable.Range(0, 5).Select(i => client.PostAsJsonAsync(
            "/api/sim/set",
            new { deviceId = "ROBOT-01", path = $"InvalidSensor.Channel{i}", value = "invalid", dataType = "999" }));

        var responses = await Task.WhenAll(stops.Concat(resumes).Concat(validSets).Concat(invalidSets));
        foreach (var response in responses)
        {
            Assert.NotEqual(HttpStatusCode.InternalServerError, response.StatusCode);
            Assert.True(response.StatusCode is HttpStatusCode.OK or HttpStatusCode.BadRequest,
                $"意外状态码 {response.StatusCode}");
        }

        // 并发完成后，明确调用全量恢复，确保设备恢复运行并在控制门内处于正常状态
        var finalResume = await client.PostAsJsonAsync("/api/sim/resume", new { deviceId = "ROBOT-01" });
        Assert.Equal(HttpStatusCode.OK, finalResume.StatusCode);

        // 验证设备运行状态为 Running = true
        var status = await client.GetFromJsonAsync<JsonElement>("/api/sim/status");
        var robot = status.GetProperty("devices").EnumerateArray().First(d => d.GetProperty("id").GetString() == "ROBOT-01");
        Assert.True(robot.GetProperty("running").GetBoolean(), "设备恢复后 Running 必须为 true");

        // 验证恢复后能够正常设置并读取合法点位，且非法类型持续被拒绝
        var validSetPostResume = await client.PostAsJsonAsync("/api/sim/set", new
        {
            deviceId = "ROBOT-01",
            path = "LaserSensor.Channel99",
            value = "990",
            dataType = "Int32"
        });
        Assert.Equal(HttpStatusCode.OK, validSetPostResume.StatusCode);

        var invalidSetPostResume = await client.PostAsJsonAsync("/api/sim/set", new
        {
            deviceId = "ROBOT-01",
            path = "LaserSensor.InvalidChannel",
            value = "bad",
            dataType = "999"
        });
        Assert.Equal(HttpStatusCode.BadRequest, invalidSetPostResume.StatusCode);
    }

    [Theory]
    [InlineData("999", "123")]
    [InlineData("Null", "null")]
    [InlineData("Guid", "00000000-0000-0000-0000-000000000000")]
    [InlineData("ByteString", "AQIDBA==")]
    [InlineData("UnknownType", "test")]
    public async Task 新点位未支持与非法类型_拒绝写入并返回400(string dataType, string value)
    {
        var config = SimulationConfiguration.Parse("""
        {
          "devices": [
            { "id": "ROBOT-01", "type": "OpcUa", "port": 0 }
          ]
        }
        """);
        var logger = NullLogger.Instance;
        await using var host = await SimulationHost.StartAsync(config, logger, CancellationToken.None);
        var port = FindFreePort();
        await using var server = new SimulationHttpServer(host, port, logger);
        await server.StartAsync();

        using var client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}/") };

        var resp = await client.PostAsJsonAsync("/api/sim/set", new
        {
            deviceId = "ROBOT-01",
            path = $"InvalidPoint.{dataType}",
            value = value,
            dataType = dataType
        });

        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
        var body = await resp.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(body.GetProperty("success").GetBoolean());
        Assert.Contains("不支持", body.GetProperty("message").GetString());
    }

    [Fact]
    public async Task 恢复不存在的设备_返回400并返回明确错误()
    {
        var config = SimulationConfiguration.Parse("""
        {
          "devices": [
            { "id": "ROBOT-01", "type": "OpcUa", "port": 0 }
          ]
        }
        """);
        var logger = NullLogger.Instance;
        await using var host = await SimulationHost.StartAsync(config, logger, CancellationToken.None);
        var port = FindFreePort();
        await using var server = new SimulationHttpServer(host, port, logger);
        await server.StartAsync();

        using var client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}/") };

        var resp = await client.PostAsJsonAsync("/api/sim/resume", new { deviceId = "NON-EXISTENT" });
        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
        var body = await resp.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(body.GetProperty("success").GetBoolean());
        Assert.Contains("未找到设备", body.GetProperty("message").GetString());
    }

    [Fact]
    public async Task 排队停止后恢复_控制门内执行且Running保持True()
    {
        var config = SimulationConfiguration.Parse("""
        {
          "devices": [
            { "id": "ROBOT-01", "type": "OpcUa", "port": 0 }
          ]
        }
        """);
        var logger = NullLogger.Instance;
        await using var host = await SimulationHost.StartAsync(config, logger, CancellationToken.None);
        var port = FindFreePort();
        await using var server = new SimulationHttpServer(host, port, logger);
        await server.StartAsync();

        using var client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}/") };

        // 先停止，再恢复（并发排队进入控制门）
        var stopTask = client.PostAsJsonAsync("/api/sim/fault", new { deviceId = "ROBOT-01", kind = "stop" });
        var resumeTask = client.PostAsJsonAsync("/api/sim/resume", new { deviceId = "ROBOT-01" });
        await Task.WhenAll(stopTask, resumeTask);

        // 最终调用全量 resume
        var finalResume = await client.PostAsJsonAsync("/api/sim/resume", new { deviceId = "ROBOT-01" });
        Assert.Equal(HttpStatusCode.OK, finalResume.StatusCode);

        var status = await client.GetFromJsonAsync<JsonElement>("/api/sim/status");
        var robot = status.GetProperty("devices").EnumerateArray().First(d => d.GetProperty("id").GetString() == "ROBOT-01");
        Assert.True(robot.GetProperty("running").GetBoolean(), "排队恢复后状态必须保持 Running=true");
    }

    [Fact]
    public async Task 一次性TCP故障_注入后状态呈现待触发_消费后消失()
    {
        var config = SimulationConfiguration.Parse("""
        {
          "devices": [
            { "id": "CAM-01", "type": "CustomTcp", "preset": "CodeReader", "port": 0 }
          ]
        }
        """);
        var logger = NullLogger.Instance;
        await using var host = await SimulationHost.StartAsync(config, logger, CancellationToken.None);
        var port = FindFreePort();
        await using var server = new SimulationHttpServer(host, port, logger);
        await server.StartAsync();

        using var client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}/") };

        // 1. 注入 garbage（一次性）：注入成功
        var injectResp = await client.PostAsJsonAsync("/api/sim/fault", new { deviceId = "CAM-01", kind = "garbage" });
        Assert.Equal(HttpStatusCode.OK, injectResp.StatusCode);

        // 2. 状态查询：查询时刻合并呈现待触发（不在持久标签，但已武装）
        JsonElement GetCamStatus()
        {
            var status = client.GetFromJsonAsync<JsonElement>("/api/sim/status").GetAwaiter().GetResult();
            return status.GetProperty("devices")
                .EnumerateArray()
                .First(d => d.GetProperty("id").GetString() == "CAM-01");
        }

        var camAfterInject = GetCamStatus();
        var faultsAfterInject = camAfterInject.GetProperty("injectedFaults")
            .EnumerateArray().Select(f => f.GetString()).ToList();
        Assert.Contains("garbage", faultsAfterInject);

        // 3. 通过 TCP 请求消费该故障（收到垃圾帧），随后状态中不再呈现
        var tcpPort = camAfterInject.GetProperty("port").GetInt32();
        using var tcpClient = new System.Net.Sockets.TcpClient();
        await tcpClient.ConnectAsync("127.0.0.1", tcpPort);
        await tcpClient.GetStream().WriteAsync(System.Text.Encoding.UTF8.GetBytes(
            "{\"cmd\":\"read\",\"id\":1,\"payload\":{\"source\":\"Data.LastCode\"}}\n"));
        var buffer = new byte[1024];
        var read = await tcpClient.GetStream().ReadAsync(buffer);
        var received = System.Text.Encoding.UTF8.GetString(buffer, 0, read);
        Assert.Contains("\uFFFD\uFFFD", received); // 0xFF 0xFE 0x7B 0x9C 垃圾帧（含无效 UTF-8 字节）

        var camAfterConsume = GetCamStatus();
        var faultsAfterConsume = camAfterConsume.GetProperty("injectedFaults")
            .EnumerateArray().Select(f => f.GetString()).ToList();
        Assert.DoesNotContain("garbage", faultsAfterConsume);
    }

    [Fact]
    public async Task 一次性TCP故障别名_bad与timeout消费后不残留持久标签()
    {
        var config = SimulationConfiguration.Parse("""
        {
          "devices": [
            { "id": "CAM-01", "type": "CustomTcp", "preset": "CodeReader", "port": 0 }
          ]
        }
        """);
        var logger = NullLogger.Instance;
        await using var host = await SimulationHost.StartAsync(config, logger, CancellationToken.None);
        var port = FindFreePort();
        await using var server = new SimulationHttpServer(host, port, logger);
        await server.StartAsync();

        using var client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}/") };

        JsonElement GetCamStatus()
        {
            var status = client.GetFromJsonAsync<JsonElement>("/api/sim/status").GetAwaiter().GetResult();
            return status.GetProperty("devices")
                .EnumerateArray()
                .First(d => d.GetProperty("id").GetString() == "CAM-01");
        }

        // 1. 注入别名 "bad"
        var badResp = await client.PostAsJsonAsync("/api/sim/fault", new { deviceId = "CAM-01", kind = "bad" });
        Assert.Equal(HttpStatusCode.OK, badResp.StatusCode);

        var camAfterBad = GetCamStatus();
        var faultsAfterBad = camAfterBad.GetProperty("injectedFaults")
            .EnumerateArray().Select(f => f.GetString()).ToList();
        Assert.True(faultsAfterBad.Contains("bad") || faultsAfterBad.Contains("garbage"));

        // 通过 TCP 消费 bad 故障
        var tcpPort = camAfterBad.GetProperty("port").GetInt32();
        using (var tcpClient = new System.Net.Sockets.TcpClient())
        {
            await tcpClient.ConnectAsync("127.0.0.1", tcpPort);
            await tcpClient.GetStream().WriteAsync(System.Text.Encoding.UTF8.GetBytes(
                "{\"cmd\":\"read\",\"id\":1,\"payload\":{\"source\":\"Data.LastCode\"}}\n"));
            var buffer = new byte[1024];
            var bytesRead = await tcpClient.GetStream().ReadAsync(buffer);
            Assert.True(bytesRead > 0);
        }

        // 消费后不再残留
        var camAfterBadConsume = GetCamStatus();
        var faultsAfterBadConsume = camAfterBadConsume.GetProperty("injectedFaults")
            .EnumerateArray().Select(f => f.GetString()).ToList();
        Assert.DoesNotContain("bad", faultsAfterBadConsume);
        Assert.DoesNotContain("garbage", faultsAfterBadConsume);

        // 2. 注入别名 "timeout"
        var timeoutResp = await client.PostAsJsonAsync("/api/sim/fault", new { deviceId = "CAM-01", kind = "timeout" });
        Assert.Equal(HttpStatusCode.OK, timeoutResp.StatusCode);

        var camAfterTimeout = GetCamStatus();
        var faultsAfterTimeout = camAfterTimeout.GetProperty("injectedFaults")
            .EnumerateArray().Select(f => f.GetString()).ToList();
        Assert.True(faultsAfterTimeout.Contains("timeout") || faultsAfterTimeout.Contains("noreply"));

        // 通过 TCP 消费 timeout 故障（连接并发送读指令，因无响应设置超时读取）
        using (var tcpClient = new System.Net.Sockets.TcpClient())
        {
            await tcpClient.ConnectAsync("127.0.0.1", tcpPort);
            await tcpClient.GetStream().WriteAsync(System.Text.Encoding.UTF8.GetBytes(
                "{\"cmd\":\"read\",\"id\":2,\"payload\":{\"source\":\"Data.LastCode\"}}\n"));
            var buffer = new byte[1024];
            using var readCts = new CancellationTokenSource(TimeSpan.FromMilliseconds(400));
            try
            {
                var timeoutBytesRead = await tcpClient.GetStream().ReadAsync(buffer, readCts.Token);
                _ = timeoutBytesRead;
            }
            catch (Exception ex) when (ex is OperationCanceledException or IOException)
            {
                // 超时属预期行为（设备注入了 noreply，不予应答）
            }
        }

        // 消费后不再残留
        var camAfterTimeoutConsume = GetCamStatus();
        var faultsAfterTimeoutConsume = camAfterTimeoutConsume.GetProperty("injectedFaults")
            .EnumerateArray().Select(f => f.GetString()).ToList();
        Assert.DoesNotContain("timeout", faultsAfterTimeoutConsume);
        Assert.DoesNotContain("noreply", faultsAfterTimeoutConsume);
    }

    [Fact]
    public void Program_ResolveConfigPath_跳过HttpPort参数值且不被误认为配置文件()
    {
        var result = Program.ResolveConfigPath(["--http-port", "15001"]);
        Assert.DoesNotContain("15001", result);
        Assert.True(result.EndsWith("simulation.json", StringComparison.OrdinalIgnoreCase) ||
                    result.EndsWith("simulation.sample.json", StringComparison.OrdinalIgnoreCase));

        var explicitConfig = Program.ResolveConfigPath(["--config", "my-config.json", "--http-port", "15001"]);
        Assert.EndsWith("my-config.json", explicitConfig, StringComparison.OrdinalIgnoreCase);

        var mixedOrder = Program.ResolveConfigPath(["--http-port", "15001", "--config", "my-config.json"]);
        Assert.EndsWith("my-config.json", mixedOrder, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task 进程启动_仅指定HttpPort且默认配置存在_可正常启动并响应HTTP请求()
    {
        var dllPath = typeof(SimulationHost).Assembly.Location;
        var freePort = FindFreePort();

        var psi = new System.Diagnostics.ProcessStartInfo
        {
            FileName = "dotnet",
            Arguments = $"\"{dllPath}\" --http-port {freePort} --headless",
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };

        using var process = System.Diagnostics.Process.Start(psi);
        Assert.NotNull(process);
        var stdoutTask = process.StandardOutput.ReadToEndAsync();
        var stderrTask = process.StandardError.ReadToEndAsync();
        var started = false;

        try
        {
            using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(2) };
            for (var i = 0; i < 20; i++)
            {
                await Task.Delay(300);
                if (process.HasExited)
                {
                    var stdout = await stdoutTask;
                    var stderr = await stderrTask;
                    Assert.Fail($"进程提前退出，退出码: {process.ExitCode}\nOut: {stdout}\nErr: {stderr}");
                }

                try
                {
                    var resp = await client.GetAsync($"http://127.0.0.1:{freePort}/api/sim/status");
                    if (resp.IsSuccessStatusCode)
                    {
                        started = true;
                        break;
                    }
                }
                catch
                {
                    // 尚未就绪，继续等待重试
                }
            }
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync();
            }
        }

        Assert.True(started, $"模拟器宿主进程在指定 --http-port 下应成功启动并提供 HTTP 服务\nOut: {await stdoutTask}\nErr: {await stderrTask}");
    }

    [Fact]
    public async Task FaultApi_停机设备注入坏质量_返回400且不虚假登记故障标签()
    {
        var samplePath = Path.Combine(AppContext.BaseDirectory, "simulation.sample.json");
        if (!File.Exists(samplePath))
        {
            samplePath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../src/Domec.DPS.Simulation/simulation.sample.json"));
        }

        var config = SimulationConfiguration.Load(samplePath);
        var dynamicDevices = config.Devices.Select(d => d with { Port = FindFreePort() }).ToList();
        config = config with { Devices = dynamicDevices };
        var logger = NullLogger.Instance;

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using var host = await SimulationHost.StartAsync(config, logger, cts.Token);

        var port = FindFreePort();
        await using var httpServer = new SimulationHttpServer(host, port, logger);
        await httpServer.StartAsync();

        using var client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}/") };

        // 1. 停机 ROBOT-01
        var stopResp = await client.PostAsJsonAsync("/api/sim/fault", new { deviceId = "ROBOT-01", kind = "stop" }, cts.Token);
        Assert.Equal(HttpStatusCode.OK, stopResp.StatusCode);

        // 2. 停机状态下尝试注入 bad 故障，应被拒绝并返回 400
        var badResp = await client.PostAsJsonAsync("/api/sim/fault", new { deviceId = "ROBOT-01", kind = "bad" }, cts.Token);
        Assert.Equal(HttpStatusCode.BadRequest, badResp.StatusCode);
        var badBody = await badResp.Content.ReadFromJsonAsync<JsonElement>(cts.Token);
        Assert.Contains("停机", badBody.GetProperty("message").GetString());

        // 3. 检查 status，injectedFaults 中绝不包含 bad 虚假标签
        var statusJson = await client.GetFromJsonAsync<JsonElement>("/api/sim/status", cts.Token);
        var robot = statusJson.GetProperty("devices").EnumerateArray().First(d => d.GetProperty("id").GetString() == "ROBOT-01");
        var faults = robot.GetProperty("injectedFaults").EnumerateArray().Select(f => f.GetString()).ToList();
        Assert.DoesNotContain("bad", faults);
    }

    [Fact]
    public async Task FaultApi_参数溢出与非法格式_返回400而非500()
    {
        var samplePath = Path.Combine(AppContext.BaseDirectory, "simulation.sample.json");
        if (!File.Exists(samplePath))
        {
            samplePath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../src/Domec.DPS.Simulation/simulation.sample.json"));
        }

        var config = SimulationConfiguration.Load(samplePath);
        var dynamicDevices = config.Devices.Select(d => d with { Port = FindFreePort() }).ToList();
        config = config with { Devices = dynamicDevices };
        var logger = NullLogger.Instance;

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using var host = await SimulationHost.StartAsync(config, logger, cts.Token);

        var port = FindFreePort();
        await using var httpServer = new SimulationHttpServer(host, port, logger);
        await httpServer.StartAsync();

        using var client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}/") };

        // 1. Modbus 异常码溢出："100" 溢出 byte 异常码范围或未定义
        var exceptionOverflow = await client.PostAsJsonAsync(
            "/api/sim/fault",
            new { deviceId = "CONVEYOR-01", kind = "exception", parameter = "100" },
            cts.Token);
        Assert.Equal(HttpStatusCode.BadRequest, exceptionOverflow.StatusCode);

        // 2. 延迟毫秒数溢出："2147483648" 超过 int.MaxValue
        var delayOverflow = await client.PostAsJsonAsync(
            "/api/sim/fault",
            new { deviceId = "ROBOT-01", kind = "delay", parameter = "2147483648" },
            cts.Token);
        Assert.Equal(HttpStatusCode.BadRequest, delayOverflow.StatusCode);

        // 3. 负数延迟或非数字参数
        var invalidParam = await client.PostAsJsonAsync(
            "/api/sim/fault",
            new { deviceId = "ROBOT-01", kind = "delay", parameter = "not-a-number" },
            cts.Token);
        Assert.Equal(HttpStatusCode.BadRequest, invalidParam.StatusCode);
    }
}
