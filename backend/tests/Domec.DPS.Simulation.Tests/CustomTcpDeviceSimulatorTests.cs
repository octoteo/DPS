using System.Net.Sockets;
using System.Text.Json;
using Domec.DPS.Simulation.Tcp;

namespace Domec.DPS.Simulation.Tests;

/// <summary>Custom TCP 设备模拟器冒烟：起停+read/write、CodeReader/Scale 剧本、故障注入生效。</summary>
public sealed class CustomTcpDeviceSimulatorTests
{
    private static string ReadFrame(string source, long id = 1) =>
        $"{{\"cmd\":\"read\",\"id\":{id},\"payload\":{{\"source\":\"{source}\"}}}}";

    private static string WriteFrame(string source, string valueJson, long id = 2) =>
        $"{{\"cmd\":\"write\",\"id\":{id},\"payload\":{{\"source\":\"{source}\",\"value\":{valueJson}}}}}";

    private static string OperationFrame(string command, long id = 3) =>
        $"{{\"cmd\":\"{command}\",\"id\":{id}}}";

    private static JsonElement ParseFrame(string frame)
    {
        using var document = JsonDocument.Parse(frame);
        return document.RootElement.Clone();
    }

    [Fact]
    public async Task 起停_read写入点与write回写_Echo剧本基础读写()
    {
        await using var simulator = await CustomTcpDeviceSimulator.StartAsync(new CustomTcpDeviceSimulatorOptions
        {
            DeviceId = "CAM-T01",
            Preset = CustomTcpPreset.Echo,
            InitialValues = new Dictionary<string, JsonElement>
            {
                ["speed"] = JsonDocument.Parse("1.5").RootElement.Clone(),
            },
        });
        using var client = new TcpClient();
        await client.ConnectAsync("127.0.0.1", simulator.Port);

        // read 初始值。
        var readResponse = ParseFrame(await SimulationTestKit.SendLineAndReceiveAsync(client, ReadFrame("speed")));
        Assert.Equal("read", readResponse.GetProperty("cmd").GetString());
        Assert.Equal(1, readResponse.GetProperty("id").GetInt64());
        Assert.Equal(1.5, readResponse.GetProperty("payload").GetProperty("value").GetDouble());

        // write 后回读。
        var writeResponse = ParseFrame(await SimulationTestKit.SendLineAndReceiveAsync(client, WriteFrame("speed", "2.75")));
        Assert.Equal("write", writeResponse.GetProperty("cmd").GetString());
        var readBack = ParseFrame(await SimulationTestKit.SendLineAndReceiveAsync(client, ReadFrame("speed")));
        Assert.Equal(2.75, readBack.GetProperty("payload").GetProperty("value").GetDouble());
        Assert.Equal(2.75, simulator.GetPointValue("speed"));
    }

    [Fact]
    public async Task CodeReader与Scale剧本_Trigger返回递增code_ReadStable返回稳定重量()
    {
        await using var codeReader = await CustomTcpDeviceSimulator.StartAsync(new CustomTcpDeviceSimulatorOptions
        {
            DeviceId = "CAM-T02",
            Preset = CustomTcpPreset.CodeReader,
        });
        using var readerClient = new TcpClient();
        await readerClient.ConnectAsync("127.0.0.1", codeReader.Port);

        // Trigger 两次 → 递增 code（DPS000001/DPS000002），Data.LastCode 同步更新。
        var first = ParseFrame(await SimulationTestKit.SendLineAndReceiveAsync(readerClient, OperationFrame("trigger")));
        Assert.Equal("DPS000001", first.GetProperty("payload").GetProperty("value").GetString());
        var second = ParseFrame(await SimulationTestKit.SendLineAndReceiveAsync(readerClient, OperationFrame("trigger")));
        Assert.Equal("DPS000002", second.GetProperty("payload").GetProperty("value").GetString());
        var lastCode = ParseFrame(await SimulationTestKit.SendLineAndReceiveAsync(readerClient, ReadFrame("Data.LastCode")));
        Assert.Equal("DPS000002", lastCode.GetProperty("payload").GetProperty("value").GetString());

        // 未知命令 → 设备拒绝（顶层 error）。
        var unknown = ParseFrame(await SimulationTestKit.SendLineAndReceiveAsync(readerClient, OperationFrame("brewCoffee")));
        Assert.True(unknown.TryGetProperty("error", out _));

        await using var scale = await CustomTcpDeviceSimulator.StartAsync(new CustomTcpDeviceSimulatorOptions
        {
            DeviceId = "SCALE-T01",
            Preset = CustomTcpPreset.Scale,
        });
        using var scaleClient = new TcpClient();
        await scaleClient.ConnectAsync("127.0.0.1", scale.Port);

        // ReadStable：返回目标重量 ±0.01 且置稳定标志。
        var stable = ParseFrame(await SimulationTestKit.SendLineAndReceiveAsync(scaleClient, OperationFrame("readStable")));
        var stableWeight = stable.GetProperty("payload").GetProperty("value").GetDouble();
        Assert.InRange(stableWeight, 24.99, 25.01);
        Assert.True((bool)scale.GetPointValue("Status.Stable")!);
    }

    [Fact]
    public async Task 故障注入_不应答N次生效_第N加一个请求恢复应答()
    {
        await using var simulator = await CustomTcpDeviceSimulator.StartAsync(new CustomTcpDeviceSimulatorOptions
        {
            DeviceId = "SCALE-T02",
            Preset = CustomTcpPreset.Scale,
        });
        using var client = new TcpClient();
        await client.ConnectAsync("127.0.0.1", simulator.Port);

        // 注入 noreply=2：前两个请求静默丢弃（短超时读到 EOF/超时），第三个请求正常应答。
        simulator.InjectNoReply(2);
        using var firstCts = new CancellationTokenSource(TimeSpan.FromSeconds(1));
        await client.GetStream().WriteAsync(
            System.Text.Encoding.UTF8.GetBytes(ReadFrame("Data.Weight") + "\n"), firstCts.Token);
        var buffer = new byte[1024];
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => client.GetStream().ReadAsync(buffer, firstCts.Token).AsTask());

        using var secondCts = new CancellationTokenSource(TimeSpan.FromSeconds(1));
        await client.GetStream().WriteAsync(
            System.Text.Encoding.UTF8.GetBytes(ReadFrame("Data.Weight", id: 9) + "\n"), secondCts.Token);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => client.GetStream().ReadAsync(buffer, secondCts.Token).AsTask());

        var recovered = ParseFrame(await SimulationTestKit.SendLineAndReceiveAsync(client, ReadFrame("Data.Unit", id: 10)));
        Assert.Equal("kg", recovered.GetProperty("payload").GetProperty("value").GetString());
    }

    [Fact]
    public async Task 停机_延迟处理中的写或控制命令立即取消_不污染停机状态()
    {
        await using var simulator = await CustomTcpDeviceSimulator.StartAsync(new CustomTcpDeviceSimulatorOptions
        {
            DeviceId = "SCALE-T03",
            Preset = CustomTcpPreset.Scale,
        });
        using var client = new TcpClient();
        await client.ConnectAsync("127.0.0.1", simulator.Port);

        // 注入 400ms 延迟
        simulator.InjectReplyDelay(TimeSpan.FromMilliseconds(400));

        // 异步发送写入点位请求（例如设置重量为 99.0）
        _ = SimulationTestKit.SendLineAndReceiveAsync(client, WriteFrame("Data.Weight", "99.0"));

        // 50ms 后设备停机
        await Task.Delay(50);
        simulator.Stop();
        Assert.False(simulator.IsRunning);

        // 等待超过延迟周期
        await Task.Delay(500);

        // 验证：点位值依然为 25.0（Scale 默认目标值），绝未在停机后被修改为 99.0
        Assert.NotEqual(99.0, Convert.ToDouble(simulator.GetPointValue("Data.Weight"), System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public async Task 旧写跨越停机生命周期_交错恢复与停止后_旧写作废且新值保留()
    {
        await using var simulator = await CustomTcpDeviceSimulator.StartAsync(new CustomTcpDeviceSimulatorOptions
        {
            DeviceId = "SCALE-T04",
            Preset = CustomTcpPreset.Echo,
            InitialValues = new Dictionary<string, JsonElement>
            {
                ["val"] = JsonDocument.Parse("0").RootElement.Clone(),
            },
        });
        using var client = new TcpClient();
        await client.ConnectAsync("127.0.0.1", simulator.Port);

        // 注入 300ms 延迟
        simulator.InjectReplyDelay(TimeSpan.FromMilliseconds(300));

        // 异步发送写入 99.0
        _ = SimulationTestKit.SendLineAndReceiveAsync(client, WriteFrame("val", "99.0"));

        // 复现交错序列：延迟中先 Resume -> 随后 Stop -> 随后再次 Resume -> 设置新值 7.0
        await Task.Delay(40);
        simulator.Resume();
        await Task.Delay(40);
        simulator.Stop();
        Assert.False(simulator.IsRunning);

        // 测试停机状态下尝试设值：必须返回 false 拒绝
        var stoppedSetOk = simulator.TrySetPointValue("val", 88.0, out var stoppedSetMsg);
        Assert.False(stoppedSetOk);
        Assert.Contains("停机状态", stoppedSetMsg);

        await Task.Delay(40);
        simulator.Resume();
        Assert.True(simulator.IsRunning);

        // 在恢复后设置新值 7.0
        simulator.SetPointValue("val", 7.0);
        Assert.Equal(7.0, Convert.ToDouble(simulator.GetPointValue("val"), System.Globalization.CultureInfo.InvariantCulture));

        // 等待旧请求可能唤醒的时间（400ms）
        await Task.Delay(400);

        // 断言：值依然保持为 7.0，绝未被旧请求覆盖为 99.0！
        Assert.Equal(7.0, Convert.ToDouble(simulator.GetPointValue("val"), System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public async Task 设值线程等待点位锁期间设备停机_随后获取锁时被正确拒绝且未修改值()
    {
        await using var simulator = await CustomTcpDeviceSimulator.StartAsync(new CustomTcpDeviceSimulatorOptions
        {
            DeviceId = "SCALE-LOCK-WAIT",
            Preset = CustomTcpPreset.Echo,
            InitialValues = new Dictionary<string, JsonElement>
            {
                ["val"] = JsonDocument.Parse("0").RootElement.Clone(),
            },
        });

        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var gate = typeof(CustomTcpDeviceSimulator).GetField("_scriptGate", flags)!.GetValue(simulator)!;

        bool setSuccess = false;
        string setMessage = string.Empty;
        var setStarted = new ManualResetEventSlim(false);

        lock (gate)
        {
            var task = Task.Run(() =>
            {
                setStarted.Set();
                setSuccess = simulator.TrySetPointValue("val", 99.0, out setMessage);
            });

            setStarted.Wait(1000);
            // 确保任务线程已在等待 gate 锁
            Thread.Sleep(50);

            // 在持有 gate 锁期间停机
            simulator.Stop();
        }

        // 释放 gate 后，等待任务完成
        await Task.Delay(100);

        // 断言：设值返回 false，报告停机状态，且值未被修改为 99.0
        Assert.False(setSuccess);
        Assert.Contains("停机状态", setMessage);
        Assert.Equal(0.0, Convert.ToDouble(simulator.GetPointValue("val"), System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public async Task 真实TCP协议写等待点位锁期间经历停机恢复与设新值_释放锁后旧写被作废且新值保留()
    {
        await using var simulator = await CustomTcpDeviceSimulator.StartAsync(new CustomTcpDeviceSimulatorOptions
        {
            DeviceId = "TCP-LOCK-RACE",
            Preset = CustomTcpPreset.Echo,
            InitialValues = new Dictionary<string, JsonElement>
            {
                ["probe"] = JsonDocument.Parse("0").RootElement.Clone(),
            },
        });

        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var gate = typeof(CustomTcpDeviceSimulator).GetField("_scriptGate", flags)!.GetValue(simulator)!;

        using var client = new TcpClient();
        await client.ConnectAsync("127.0.0.1", simulator.Port);

        lock (gate)
        {
            var data = System.Text.Encoding.UTF8.GetBytes("{\"cmd\":\"write\",\"id\":1,\"payload\":{\"source\":\"probe\",\"value\":99}}\n");
            client.GetStream().Write(data);
            Thread.Sleep(100);

            // 在旧写等待锁期间，执行 停止 -> 恢复 -> 写入新值 7
            simulator.Stop();
            simulator.Resume();
            var setOk = simulator.TrySetPointValue("probe", 7, out _);
            Assert.True(setOk);
            Assert.Equal(7, Convert.ToInt32(simulator.GetPointValue("probe"), System.Globalization.CultureInfo.InvariantCulture));
        }

        // 释放 gate 锁，旧协议写线程获取锁
        await Task.Delay(200);

        // 断言：旧协议写被作废，probe 的值依然保持为新值 7，绝对未被覆盖为 99！
        Assert.Equal(7, Convert.ToInt32(simulator.GetPointValue("probe"), System.Globalization.CultureInfo.InvariantCulture));
    }
}

