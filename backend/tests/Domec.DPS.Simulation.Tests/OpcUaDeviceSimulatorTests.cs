using System.Net.Sockets;
using Domec.DPS.Simulation.OpcUa;
using Opc.Ua;

namespace Domec.DPS.Simulation.Tests;

/// <summary>OPC UA Server 模拟器冒烟：起停+预置变量、SetVariable+Request.Seq 握手剧本、质量注入与停止/重启。</summary>
public sealed class OpcUaDeviceSimulatorTests
{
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

        // 原本不存在的点位，通过 EnsureVariable 或 SetVariable 动态注入
        simulator.EnsureVariable(unknownPoint, 10.0d);
        Assert.Equal(10.0d, simulator.GetVariableValue(unknownPoint));
        Assert.Equal(StatusCodes.Good, simulator.GetVariableStatusCode(unknownPoint).Code);

        // 再次通过 SetVariable 修改该新点位
        simulator.SetVariable(unknownPoint, 25.5d);
        Assert.Equal(25.5d, simulator.GetVariableValue(unknownPoint));

        // 直接 SetVariable 一个完全未初始化的新点位
        const string anotherPoint = "Camera.Confidence";
        simulator.SetVariable(anotherPoint, 98.6f);
        Assert.Equal(98.6f, simulator.GetVariableValue(anotherPoint));
        Assert.Equal(StatusCodes.Good, simulator.GetVariableStatusCode(anotherPoint).Code);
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
    public async Task 首次读未预置点位_智能推导类型并赋予合规初始默认值()
    {
        await using var simulator = await OpcUaDeviceSimulator.StartAsync(Options());

        // 布尔语义点位推导为 bool false
        simulator.EnsureVariable("Status.SafetyDoorLocked");
        var boolVal = simulator.GetVariableValue("Status.SafetyDoorLocked");
        Assert.IsType<bool>(boolVal);
        Assert.False((bool)boolVal);

        // 浮点语义点位推导为 double 0.0
        simulator.EnsureVariable("Spindle.Temperature");
        var doubleVal = simulator.GetVariableValue("Spindle.Temperature");
        Assert.IsType<double>(doubleVal);
        Assert.Equal(0.0d, (double)doubleVal);
    }
}

