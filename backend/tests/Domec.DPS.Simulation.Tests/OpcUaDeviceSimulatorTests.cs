using System.Diagnostics;
using System.Net.Sockets;
using Domec.DPS.Simulation.OpcUa;
using Opc.Ua;
using Opc.Ua.Client;
using Opc.Ua.Configuration;

namespace Domec.DPS.Simulation.Tests;

/// <summary>OPC UA Server 模拟器冒烟：起停+预置变量、SetVariable+Request.Seq 握手剧本、质量注入与停止/重启。</summary>
public sealed class OpcUaDeviceSimulatorTests
{
    private static async Task<Session> CreateClientSessionAsync(OpcUaDeviceSimulator simulator)
    {
        var discoveryClient = await DiscoveryClient.CreateAsync(
            new Uri(simulator.EndpointUrl),
            telemetry: null!,
            DiagnosticsMasks.None,
            CancellationToken.None).ConfigureAwait(false);
        EndpointDescriptionCollection endpoints;
        try
        {
            endpoints = await discoveryClient.GetEndpointsAsync(null, CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            discoveryClient.Dispose();
        }

        var selected = endpoints.First(e => e.SecurityMode == MessageSecurityMode.None);
        var endpointConfig = EndpointConfiguration.Create();
        var configuredEndpoint = new ConfiguredEndpoint(null, selected, endpointConfig);

        var config = new ApplicationConfiguration
        {
            ApplicationName = "TestClient",
            ApplicationType = ApplicationType.Client,
            SecurityConfiguration = new SecurityConfiguration
            {
                ApplicationCertificate = new CertificateIdentifier(),
                AutoAcceptUntrustedCertificates = true,
            },
            TransportConfigurations = new TransportConfigurationCollection(),
            TransportQuotas = new TransportQuotas { OperationTimeout = 10000 },
            ClientConfiguration = new ClientConfiguration { DefaultSessionTimeout = 60000 },
        };

#pragma warning disable CS0618
        return await Session.Create(config, configuredEndpoint, false, "TestClientSession", 10000, new UserIdentity(), null).ConfigureAwait(false);
#pragma warning restore CS0618
    }
    private static OpcUaDeviceSimulatorOptions Options(int executionDelayMs = 100) => new()
    {
        DeviceId = "ROBOT-T01",
        ExecutionDelayMs = executionDelayMs,
        ValueOverrides = new Dictionary<string, object?>
        {
            ["Status.Ready"] = true,
            ["Position.X"] = 1250.5,
        },
    };

    [Fact]
    public async Task 启动_暴露GantryRobot预置变量并监听端口_停止后端口关闭()
    {
        await using var simulator = await OpcUaDeviceSimulator.StartAsync(Options());
        Assert.True(SimulationTestKit.IsPortListening(simulator.Port), "OPC UA 端口应监听");
        Assert.Equal(2, simulator.NamespaceIndex);

        // GantryRobot.V1 预置变量（含配置覆盖初值）。
        Assert.True((bool)simulator.GetVariableValue("Status.Ready")!);
        Assert.False((bool)simulator.GetVariableValue("Status.Fault")!);
        Assert.Equal(0u, simulator.GetVariableValue("Request.Seq"));
        Assert.Equal(1250.5, simulator.GetVariableValue("Position.X"));
        Assert.Equal(StatusCodes.Good, simulator.GetVariableStatusCode("Status.Ready").Code);

        // 停止（模拟断连）：端口停止监听。
        await simulator.StopAsync();
        await SimulationTestKit.WaitForAsync(
            () => !SimulationTestKit.IsPortListening(simulator.Port),
            context: "OPC UA 停止后端口关闭");
    }

    [Fact]
    public async Task RequestSeq握手剧本_AcceptedSeq立即跟随_DoneSeq延迟后追平()
    {
        await using var simulator = await OpcUaDeviceSimulator.StartAsync(Options(executionDelayMs: 200));
        simulator.SetVariable("Request.Seq", 7u);

        // AcceptedSeq 立即跟随，Running 置位。
        await SimulationTestKit.WaitForAsync(
            () => Equals(simulator.GetVariableValue("Response.AcceptedSeq"), 7u) &&
                 Equals(simulator.GetVariableValue("Status.Running"), true),
            context: "AcceptedSeq 跟随");

        // DoneSeq 在 ExecutionDelayMs 后追平，Running 复位。
        await SimulationTestKit.WaitForAsync(
            () => Equals(simulator.GetVariableValue("Execution.DoneSeq"), 7u) &&
                 Equals(simulator.GetVariableValue("Status.Running"), false),
            timeout: TimeSpan.FromSeconds(5),
            context: "DoneSeq 追平");
        Assert.Equal(7u, simulator.GetVariableValue("Request.Seq"));
    }

    [Fact]
    public async Task 质量注入_Uncertain与Bad生效_重启后恢复Good并重新监听()
    {
        await using var simulator = await OpcUaDeviceSimulator.StartAsync(Options());
        var pkiRoot = simulator.PkiRoot;

        simulator.InjectQualityForAll(OpcUaQualityMode.Uncertain);
        Assert.Equal(StatusCodes.UncertainLastUsableValue, simulator.GetVariableStatusCode("Status.Ready").Code);
        simulator.InjectQuality("Status.Fault", OpcUaQualityMode.Bad);
        Assert.Equal(StatusCodes.BadDeviceFailure, simulator.GetVariableStatusCode("Status.Fault").Code);
        Assert.Equal(StatusCodes.UncertainLastUsableValue, simulator.GetVariableStatusCode("Status.Ready").Code);
        simulator.InjectQuality("Status.Fault", OpcUaQualityMode.Good);
        Assert.Equal(StatusCodes.Good, simulator.GetVariableStatusCode("Status.Fault").Code);

        // 重启：复用同一端口与 PKI（同一证书），变量恢复初值。
        await simulator.RestartAsync();
        Assert.True(SimulationTestKit.IsPortListening(simulator.Port), "重启后端口应重新监听");
        Assert.Equal(2, simulator.NamespaceIndex);
        Assert.Equal(0u, simulator.GetVariableValue("Request.Seq"));
        Assert.Equal(StatusCodes.Good, simulator.GetVariableStatusCode("Status.Ready").Code);
        Assert.Equal(pkiRoot, simulator.PkiRoot);
    }

    [Fact]
    public async Task 自适应未知点位_动态创建并维护值与状态()
    {
        await using var simulator = await OpcUaDeviceSimulator.StartAsync(Options());
        const string unknownPoint = "LaserSensor.Distance";

        // 原本不存在的点位，通过 EnsureVariable（显式类型）动态注入
        simulator.EnsureVariable(unknownPoint, 10.0d);
        Assert.Equal(10.0d, simulator.GetVariableValue(unknownPoint));
        Assert.Equal(StatusCodes.Good, simulator.GetVariableStatusCode(unknownPoint).Code);

        // 再次通过 SetVariable 修改该新点位（已声明，按节点类型强校验）
        simulator.SetVariable(unknownPoint, 25.5d);
        Assert.Equal(25.5d, simulator.GetVariableValue(unknownPoint));

        // 直接 SetVariable 一个完全未初始化的新点位：拒绝自动推断创建
        const string anotherPoint = "Camera.Confidence";
        var ex = Assert.Throws<InvalidOperationException>(() => simulator.SetVariable(anotherPoint, 98.6f));
        Assert.Contains("未声明，拒绝自动推断创建", ex.Message);
        Assert.Null(simulator.GetVariableValue(anotherPoint));
    }

    [Fact]
    public async Task 自动建点_已有Method节点受到严格保护绝不被覆盖()
    {
        await using var simulator = await OpcUaDeviceSimulator.StartAsync(Options());
        // Command.Reset 是预置的 ResetMethod
        Assert.Throws<InvalidOperationException>(() =>
        {
            simulator.EnsureVariable("Command.Reset", 123);
        });
    }

    [Fact]
    public async Task 未声明点位且无法确定类型时_保留未配置状态拒绝隐式建点()
    {
        await using var simulator = await OpcUaDeviceSimulator.StartAsync(Options());

        var ex = Assert.Throws<InvalidOperationException>(() =>
            simulator.EnsureVariable("Inspection.DoneSeq"));
        Assert.Contains("未指定明确类型", ex.Message);
        Assert.Null(simulator.GetVariableValue("Inspection.DoneSeq"));
    }

    [Fact]
    public async Task 明确声明或带类型的创建请求_生成确切点位类型()
    {
        await using var simulator = await OpcUaDeviceSimulator.StartAsync(Options());

        simulator.EnsureVariable("Inspection.DoneSeq", 0u);
        simulator.EnsureVariable("Sensor.WeightReading", 0.0d);
        simulator.EnsureVariable("Camera.Barcode", string.Empty);

        Assert.IsType<uint>(simulator.GetVariableValue("Inspection.DoneSeq"));
        Assert.IsType<double>(simulator.GetVariableValue("Sensor.WeightReading"));
        Assert.IsType<string>(simulator.GetVariableValue("Camera.Barcode"));
    }

    [Fact]
    public async Task 握手延迟注入_产生真实可测量延迟并在恢复后清空()
    {
        await using var simulator = await OpcUaDeviceSimulator.StartAsync(Options(executionDelayMs: 50));
        simulator.InjectDelay(TimeSpan.FromMilliseconds(1000));

        var watch = Stopwatch.StartNew();
        simulator.SetVariable("Request.Seq", 1u);

        while (!Equals(simulator.GetVariableValue("Execution.DoneSeq"), 1u) && watch.ElapsedMilliseconds < 3000)
        {
            await Task.Delay(10);
        }

        watch.Stop();
        Assert.True(watch.ElapsedMilliseconds >= 950, $"注入 1000ms 延迟实际耗时应 >= 950ms，实测: {watch.ElapsedMilliseconds}ms");

        // 清除延迟后重测
        simulator.ClearDelay();
        watch.Restart();
        simulator.SetVariable("Request.Seq", 2u);

        while (!Equals(simulator.GetVariableValue("Execution.DoneSeq"), 2u) && watch.ElapsedMilliseconds < 1000)
        {
            await Task.Delay(10);
        }

        watch.Stop();
        Assert.True(watch.ElapsedMilliseconds < 400, $"清除延迟后耗时应迅速完成，实测: {watch.ElapsedMilliseconds}ms");
    }

    [Fact]
    public async Task 真实客户端_首次读取后再写入_验证类型契约且未配置点位返回BadNodeIdUnknown()
    {
        var options = new OpcUaDeviceSimulatorOptions
        {
            DeviceId = "ROBOT-CLIENT-TEST",
            Variables = new List<SimulatedOpcUaVariable>
            {
                new("Inspection.DoneSeq", BuiltInType.UInt32, 0u, Writable: true),
                new("Sensor.WeightReading", BuiltInType.Double, 0.0d, Writable: true),
                new("Camera.Barcode", BuiltInType.String, string.Empty, Writable: true),
                new("Status.Ready", BuiltInType.Boolean, true, Writable: true),
            }
        };

        await using var simulator = await OpcUaDeviceSimulator.StartAsync(options);
        var ns = simulator.NamespaceIndex;

        using var session = await CreateClientSessionAsync(simulator);
        Assert.True(session.Connected);

        // 1. 首次读取明确声明的点位
        var readDoneSeq = await session.ReadValueAsync(new NodeId("Inspection.DoneSeq", ns));
        Assert.Equal(StatusCodes.Good, readDoneSeq.StatusCode);
        Assert.Equal(0u, (uint)readDoneSeq.Value);

        var readWeight = await session.ReadValueAsync(new NodeId("Sensor.WeightReading", ns));
        Assert.Equal(StatusCodes.Good, readWeight.StatusCode);
        Assert.Equal(0.0d, (double)readWeight.Value);

        var readBarcode = await session.ReadValueAsync(new NodeId("Camera.Barcode", ns));
        Assert.Equal(StatusCodes.Good, readBarcode.StatusCode);
        Assert.Equal(string.Empty, (string)readBarcode.Value);

        // 2. 首次读取未声明、未配置的点位：必须返回 BadNodeIdUnknown，绝不隐式生成错误节点
        var ex = await Assert.ThrowsAsync<ServiceResultException>(
            () => session.ReadValueAsync(new NodeId("Unconfigured.Point", ns)));
        Assert.Equal(StatusCodes.BadNodeIdUnknown, ex.StatusCode);

        // 3. 真实客户端写入新值并回读验证
        var writeNodes = new WriteValueCollection
        {
            new() { NodeId = new NodeId("Inspection.DoneSeq", ns), AttributeId = Attributes.Value, Value = new DataValue(new Variant(42u)) },
            new() { NodeId = new NodeId("Sensor.WeightReading", ns), AttributeId = Attributes.Value, Value = new DataValue(new Variant(12.345d)) },
            new() { NodeId = new NodeId("Camera.Barcode", ns), AttributeId = Attributes.Value, Value = new DataValue(new Variant("DPS-BOX-999")) },
        };
        var writeResponse = await session.WriteAsync(null, writeNodes, CancellationToken.None);
        Assert.All(writeResponse.Results, r => Assert.Equal(StatusCodes.Good, r));

        // 回读验证
        var verifyDoneSeq = await session.ReadValueAsync(new NodeId("Inspection.DoneSeq", ns));
        Assert.Equal(42u, (uint)verifyDoneSeq.Value);

        var verifyWeight = await session.ReadValueAsync(new NodeId("Sensor.WeightReading", ns));
        Assert.Equal(12.345d, (double)verifyWeight.Value);

        var verifyBarcode = await session.ReadValueAsync(new NodeId("Camera.Barcode", ns));
        Assert.Equal("DPS-BOX-999", (string)verifyBarcode.Value);

        await session.CloseAsync();
    }

    [Fact]
    public async Task 真实客户端_订阅变量变更_收到数据变更通知()
    {
        await using var simulator = await OpcUaDeviceSimulator.StartAsync(Options());
        var ns = simulator.NamespaceIndex;

        using var session = await CreateClientSessionAsync(simulator);
        var subscription = new Subscription(session.DefaultSubscription) { PublishingInterval = 50 };
        session.AddSubscription(subscription);
        await subscription.CreateAsync();

        var tcs = new TaskCompletionSource<object?>();
        var monitoredItem = new MonitoredItem(subscription.DefaultItem)
        {
            StartNodeId = new NodeId("Position.X", ns),
            AttributeId = Attributes.Value,
            SamplingInterval = 50,
        };
        monitoredItem.Notification += (item, e) =>
        {
            if (e.NotificationValue is MonitoredItemNotification notification &&
                notification.Value.Value is double val && val > 1500.0)
            {
                tcs.TrySetResult(val);
            }
        };
        subscription.AddItem(monitoredItem);
        await subscription.ApplyChangesAsync();

        // 服务端改值并通知订阅者
        simulator.SetVariable("Position.X", 1888.5d);

        var completed = await Task.WhenAny(tcs.Task, Task.Delay(5000));
        Assert.Equal(tcs.Task, completed);
        Assert.Equal(1888.5d, await tcs.Task);

        await session.CloseAsync();
    }

    [Fact]
    public async Task 真实客户端_调用CommandReset方法_成功复位故障状态()
    {
        await using var simulator = await OpcUaDeviceSimulator.StartAsync(Options());
        var ns = simulator.NamespaceIndex;

        // 设置故障状态与拒绝序号
        simulator.SetVariable("Status.Fault", true);
        simulator.SetVariable("Response.RejectedSeq", 99u);
        simulator.SetVariable("Status.Running", true);

        using var session = await CreateClientSessionAsync(simulator);
        var objectId = new NodeId(OpcUaDeviceSimulator.DeviceObjectIdentifier, ns);
        var methodId = new NodeId(OpcUaDeviceSimulator.ResetMethodIdentifier, ns);

#pragma warning disable CS0618
        var outputs = session.Call(objectId, methodId);
        Assert.Empty(outputs);
#pragma warning restore CS0618

        // 验证服务端故障已复位
        Assert.False((bool)simulator.GetVariableValue("Status.Fault")!);
        Assert.Equal(0u, simulator.GetVariableValue("Response.RejectedSeq"));
        Assert.False((bool)simulator.GetVariableValue("Status.Running")!);

        await session.CloseAsync();
    }

    [Fact]
    public async Task 并发重启_串行锁保证端口正常重绑且旧剧本安全退出()
    {
        await using var simulator = await OpcUaDeviceSimulator.StartAsync(Options());
        Assert.True(SimulationTestKit.IsPortListening(simulator.Port));

        // 连续并发触发两次重启
        var restartTask1 = simulator.RestartAsync();
        var restartTask2 = simulator.RestartAsync();
        await Task.WhenAll(restartTask1, restartTask2);

        // 重启后端口依然正常监听且握手功能正常
        Assert.True(SimulationTestKit.IsPortListening(simulator.Port));
        simulator.SetVariable("Request.Seq", 100u);
        await SimulationTestKit.WaitForAsync(
            () => Equals(simulator.GetVariableValue("Response.AcceptedSeq"), 100u),
            context: "重启后剧本仍可正常接收新序号");
    }

    [Fact]
    public async Task 类型强校验_向Int64点位写入非法布尔值被拒绝且保留原值()
    {
        var opt = new OpcUaDeviceSimulatorOptions
        {
            DeviceId = "ROBOT-T01",
            Variables =
            [
                new SimulatedOpcUaVariable("PLC.DoneSeq", BuiltInType.Int64, 12345L, Writable: true),
            ],
        };
        await using var simulator = await OpcUaDeviceSimulator.StartAsync(opt);
        var ns = simulator.NamespaceIndex;

        // 尝试赋非法布尔值 "true" 或 true
        Assert.Throws<FormatException>(() => simulator.SetVariable("PLC.DoneSeq", "true"));
        Assert.Throws<FormatException>(() => simulator.SetVariable("PLC.DoneSeq", true));

        // 验证原值与节点类型完全未受篡改
        Assert.Equal(12345L, simulator.GetVariableValue("PLC.DoneSeq"));

        // 真实客户端回读验证：DataType 依然保持 Int64 且值不变
        using var session = await CreateClientSessionAsync(simulator);
        var readVal = await session.ReadValueAsync(new NodeId("PLC.DoneSeq", ns));
        Assert.Equal(StatusCodes.Good, readVal.StatusCode);
        Assert.Equal(12345L, (long)readVal.Value);

        await session.CloseAsync();
    }

    [Fact]
    public async Task 负数配置覆盖_Double点位安全解析不发生溢出异常()
    {
        var opt = new OpcUaDeviceSimulatorOptions
        {
            DeviceId = "ROBOT-T01",
            ValueOverrides = new Dictionary<string, object?>
            {
                ["Position.X"] = -10L, // 模拟 JSON 数字解析后的 long 负数
            },
        };
        await using var simulator = await OpcUaDeviceSimulator.StartAsync(opt);

        Assert.Equal(-10.0d, simulator.GetVariableValue("Position.X"));
    }

    [Fact]
    public async Task 动态延迟注入_在线注入立即延长握手完成时长()
    {
        await using var simulator = await OpcUaDeviceSimulator.StartAsync(Options(executionDelayMs: 50));

        // 注入 600ms 延迟
        simulator.InjectDelay(TimeSpan.FromMilliseconds(600));

        var sw = Stopwatch.StartNew();
        simulator.SetVariable("Request.Seq", 1u);

        await SimulationTestKit.WaitForAsync(
            () => Equals(simulator.GetVariableValue("Execution.DoneSeq"), 1u),
            timeout: TimeSpan.FromSeconds(5),
            context: "DoneSeq 完成");
        sw.Stop();

        Assert.True(sw.ElapsedMilliseconds >= 550, $"实际耗时 {sw.ElapsedMilliseconds}ms 应 >= 550ms");
    }

    [Fact]
    public async Task 保留节点防护_配置覆盖或在线设值试图覆盖保留节点被拒绝_且CommandReset方法保持有效()
    {
        var opt = new OpcUaDeviceSimulatorOptions
        {
            DeviceId = "ROBOT-T01",
            ValueOverrides = new Dictionary<string, object?>
            {
                ["Device"] = 88,
                ["Command.Reset"] = 1,
            },
        };
        await using var simulator = await OpcUaDeviceSimulator.StartAsync(opt);
        var ns = simulator.NamespaceIndex;

        // 在线设值拦截测试
        var (setDevSuccess, setDevMsg) = await simulator.TrySetVariableAsync("Device", "99", null);
        Assert.False(setDevSuccess);
        Assert.Contains("保留", setDevMsg);

        var (setCmdSuccess, setCmdMsg) = await simulator.TrySetVariableAsync("Command.Reset", "99", null);
        Assert.False(setCmdSuccess);
        Assert.Contains("保留", setCmdMsg);

        // 真实客户端会话：调用 Command.Reset 方法，必须正常成功，不返回 BadMethodInvalid
        using var session = await CreateClientSessionAsync(simulator);
        var deviceObjectId = new NodeId("Device", ns);
        var resetMethodId = new NodeId("Command.Reset", ns);

        var callResult = await session.CallAsync(deviceObjectId, resetMethodId, CancellationToken.None);
        Assert.NotNull(callResult);

        await session.CloseAsync();
    }

    [Fact]
    public async Task 配置合并_大小写不同NodeId不被静默去重_均能成功读取()
    {
        var opt = new OpcUaDeviceSimulatorOptions
        {
            DeviceId = "ROBOT-T01",
            ValueOverrides = new Dictionary<string, object?>
            {
                ["Sensor"] = 100,
                ["sensor"] = 200,
            },
        };
        await using var simulator = await OpcUaDeviceSimulator.StartAsync(opt);

        Assert.Equal(100L, Convert.ToInt64(simulator.GetVariableValue("Sensor"), System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(200L, Convert.ToInt64(simulator.GetVariableValue("sensor"), System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public async Task 通用Profile预设_支持Conveyor等任意已注册Profile自动挂载点位()
    {
        var opt = new OpcUaDeviceSimulatorOptions
        {
            DeviceId = "CONVEYOR-SIM",
            Script = "Conveyor.V1",
        };
        await using var simulator = await OpcUaDeviceSimulator.StartAsync(opt);

        // 验证输送线点位自动挂载成功 (使用 Conveyor.V1 权威定义的真实点位)
        var heartbeatVal = simulator.GetVariableValue("Watchdog.LocalHeartbeat");
        var scanReqVal = simulator.GetVariableValue("Station3011.ScanRequest");
        var boxLengthVal = simulator.GetVariableValue("Recipe.BoxLength");

        Assert.NotNull(heartbeatVal);
        Assert.NotNull(scanReqVal);
        Assert.NotNull(boxLengthVal);
        Assert.False((bool)heartbeatVal);
        Assert.False((bool)scanReqVal);
        Assert.Equal(0.0, Convert.ToDouble(boxLengthVal, System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public async Task 码垛机械手_支持命令号电平握手剧本闭环()
    {
        var opt = new OpcUaDeviceSimulatorOptions
        {
            DeviceId = "PALLETIZER-SIM",
            Script = "PalletizerRobot.V1",
            ExecutionDelayMs = 50,
        };
        await using var simulator = await OpcUaDeviceSimulator.StartAsync(opt);

        // 1. 下发 A 区取料命令 (5) 及坐标参数，置位请求
        await simulator.TrySetVariableAsync("A区命令发送.发送X轴取料位坐标", "1234.5", null);
        await simulator.TrySetVariableAsync("A区命令发送.发送箱号", "BOX-A001", null);
        await simulator.TrySetVariableAsync("A区命令发送.PC发送命令号", "5", null);
        await simulator.TrySetVariableAsync("A区命令发送.PC发送命令请求", "true", null);

        // 2. 轮询等待 PLC 握手置位并回读镜像参数
        var sw = Stopwatch.StartNew();
        var replied = false;
        while (sw.ElapsedMilliseconds < 2000)
        {
            var repReq = simulator.GetVariableValue("A区命令回复.PLC回复命令请求") as bool? ?? false;
            var repCmd = simulator.GetVariableValue("A区命令回复.PLC回复命令号");
            if (repReq && Convert.ToInt16(repCmd, System.Globalization.CultureInfo.InvariantCulture) == 5)
            {
                replied = true;
                break;
            }
            await Task.Delay(20);
        }
        Assert.True(replied, "PLC 应当响应 PC 命令请求并置位回复请求与命令号");

        // 验证镜像参数回写
        var echoX = Convert.ToDouble(simulator.GetVariableValue("A区命令回复.接收X轴取料位坐标"), System.Globalization.CultureInfo.InvariantCulture);
        var echoBox = simulator.GetVariableValue("A区命令回复.接收箱号") as string;
        Assert.Equal(1234.5, echoX);
        Assert.Equal("BOX-A001", echoBox);

        // 3. 轮询等待动作完成状态 (10 取料完成)
        var completed = false;
        while (sw.ElapsedMilliseconds < 3000)
        {
            var status = simulator.GetVariableValue("A区命令回复.PLC回复任务状态");
            if (status is not null && Convert.ToInt16(status, System.Globalization.CultureInfo.InvariantCulture) == 10)
            {
                completed = true;
                break;
            }
            await Task.Delay(20);
        }
        Assert.True(completed, "PLC 应当在动作完成后报告 10 (取料完成)");

        // 验证实时坐标跟随更新
        var actualX = Convert.ToDouble(simulator.GetVariableValue("PLC状态变量.X轴当前坐标"), System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal(1234.5, actualX);

        // 4. 上位机复位请求信号
        await simulator.TrySetVariableAsync("A区命令发送.PC发送命令请求", "false", null);

        // 5. 轮询等待 PLC 握手信号复位清零
        var reset = false;
        while (sw.ElapsedMilliseconds < 4000)
        {
            var repReq = simulator.GetVariableValue("A区命令回复.PLC回复命令请求") as bool? ?? false;
            var repCmd = Convert.ToInt16(simulator.GetVariableValue("A区命令回复.PLC回复命令号"), System.Globalization.CultureInfo.InvariantCulture);
            var repStatus = Convert.ToInt16(simulator.GetVariableValue("A区命令回复.PLC回复任务状态"), System.Globalization.CultureInfo.InvariantCulture);
            if (!repReq && repCmd == 0 && repStatus == 0)
            {
                reset = true;
                break;
            }
            await Task.Delay(20);
        }
        Assert.True(reset, "上位机撤销请求后，PLC 应当清零握手回复与任务状态");
    }
}


