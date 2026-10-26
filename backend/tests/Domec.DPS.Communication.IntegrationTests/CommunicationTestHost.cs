using System.Collections.Concurrent;
using Domec.DPS.Communication.Abstractions.Auditing;
using Domec.DPS.Communication.Abstractions.Bindings;
using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Communication.Abstractions.Io;
using Domec.DPS.Communication.Modbus;
using Domec.DPS.Communication.OpcUa;
using Domec.DPS.Communication.Runtime;
using Domec.DPS.Communication.Runtime.Auditing;
using Domec.DPS.Communication.Runtime.Health;
using Domec.DPS.Communication.Runtime.Ledger;
using Domec.DPS.Communication.Runtime.Runtime;
using Domec.DPS.Communication.Tcp;
using Domec.DPS.Simulation.Modbus;
using Domec.DPS.Simulation.OpcUa;
using Domec.DPS.Simulation.Tcp;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Domec.DPS.Communication.IntegrationTests;

/// <summary>
/// 测试用写操作审计下沉（文档 #47）：内存收集 DeviceWriteAuditEntry，
/// 供性能基准统计入队→完成延迟（QueueDelay 上界观测）。
/// </summary>
internal sealed class TestDeviceWriteAuditSink : IDeviceWriteAuditSink
{
    private readonly ConcurrentQueue<DeviceWriteAuditEntry> _entries = new();

    public IReadOnlyList<DeviceWriteAuditEntry> Entries => _entries.ToArray();

    public int Count => _entries.Count;

    public ValueTask RecordAsync(DeviceWriteAuditEntry entry, CancellationToken cancellationToken)
    {
        _entries.Enqueue(entry);
        return ValueTask.CompletedTask;
    }
}

/// <summary>
/// 通信层集成测试宿主（文档 #58.2/#59）：Generic Host 组装完整链路——
/// DeviceRuntimeHost + BindingCompiler + DeviceCatalog + DeviceIoService + 三协议 Driver，
/// 台账用 InMemory 实现（台账 HTTP 激活路径由 DeviceLedgerApiTests 覆盖，本套件聚焦通信层），
/// 协议切换经 IDeviceCatalogReloader 触发在线重载（文档 #43 滚动替换）。
/// </summary>
internal sealed class CommunicationTestHost : IAsyncDisposable
{
    private readonly IHost _host;
    private readonly string _clientPkiRoot;
    private int _disposed;

    private CommunicationTestHost(IHost host, string clientPkiRoot)
    {
        _host = host;
        _clientPkiRoot = clientPkiRoot;
    }

    public IDeviceIo Io => _host.Services.GetRequiredService<IDeviceIo>();

    public IDeviceCatalogReloader Reloader => _host.Services.GetRequiredService<IDeviceCatalogReloader>();

    public IDeviceRuntimeHealthReader Health => _host.Services.GetRequiredService<IDeviceRuntimeHealthReader>();

    public InMemoryDeviceLedgerSource Ledger => _host.Services.GetRequiredService<InMemoryDeviceLedgerSource>();

    public TestDeviceWriteAuditSink AuditSink { get; private set; } = null!;

    /// <summary>组装并启动宿主：预填 InMemory 台账与 Profile 后 StartAsync（DeviceRuntimeHost 随宿主启动）。</summary>
    public static async Task<CommunicationTestHost> StartAsync(
        IReadOnlyList<DeviceLedgerEntry> ledgerEntries,
        IReadOnlyCollection<BindingProfile> bindingProfiles,
        IReadOnlyCollection<(string Reference, ConnectionProfileDescriptor Profile)> connectionProfiles,
        IReadOnlyCollection<(string Reference, TimingProfile Profile)>? timingProfiles = null,
        CancellationToken cancellationToken = default)
    {
        var clientPkiRoot = Path.Combine(Path.GetTempPath(), $"dps-comm-it-pki-{Guid.NewGuid():N}");
        var builder = Host.CreateApplicationBuilder();
        builder.Logging.ClearProviders();

        // 诊断开关：输出通信层日志（排查集成测试失败用）。
        var diagnosticLogPath = Environment.GetEnvironmentVariable("DPS_COMM_TEST_LOG");
        if (!string.IsNullOrEmpty(diagnosticLogPath))
        {
            // 排查挂起/失败时需要 Debug 级（状态转移/命令完成日志为 Debug 级）。
            builder.Logging.SetMinimumLevel(LogLevel.Debug);
            builder.Logging.AddProvider(new FileLoggerProvider(diagnosticLogPath));
        }

        var services = builder.Services;
        services.AddDpsCommunicationRuntime();
        services.AddDpsOpcUaDriver(options => options.PkiRootPath = clientPkiRoot);
        services.AddDpsModbusTcpDriver();
        services.AddDpsCustomTcpDriver();
        // 重连/队列时序保持 DeviceRuntimeOptions 生产默认（ReconnectMinMs=1000 等，文档 #40）；
        // 测试断言只依赖“自动重连收敛”，不依赖具体退避节奏。
        var auditSink = new TestDeviceWriteAuditSink();
        services.AddSingleton<IDeviceWriteAuditSink>(auditSink);

        // 台账/Profile 用测试侧 InMemory 实例接管（覆盖生产默认注册；测试运行中可改台账触发在线重载）。
        var ledger = new InMemoryDeviceLedgerSource();
        var profiles = new InMemoryCommunicationProfileSource();
        services.AddSingleton(ledger);
        services.AddSingleton<IDeviceLedgerSource>(ledger);
        services.AddSingleton(profiles);
        services.AddSingleton<ICommunicationProfileSource>(profiles);

        ledger.SetEntries(ledgerEntries);
        foreach (var binding in bindingProfiles)
        {
            profiles.RegisterBindingProfile(binding);
        }

        foreach (var (reference, connection) in connectionProfiles)
        {
            profiles.RegisterConnectionProfile(reference, connection);
        }

        foreach (var (reference, timing) in timingProfiles ?? [])
        {
            profiles.RegisterTimingProfile(reference, timing);
        }

        var host = builder.Build();
        var testHost = new CommunicationTestHost(host, clientPkiRoot) { AuditSink = auditSink };

        await host.StartAsync(cancellationToken);
        return testHost;
    }

    /// <summary>把 OPC UA 模拟器的服务端证书放入客户端 trusted 目录（模拟运维显式信任签署，文档 #46；模拟器侧自动信任客户端）。</summary>
    public void TrustOpcUaSimulatorCertificate(OpcUaDeviceSimulator simulator)
    {
        var serverOwnCerts = Path.Combine(simulator.PkiRoot, "own", "certs");
        if (!Directory.Exists(serverOwnCerts))
        {
            throw new DirectoryNotFoundException($"模拟器服务端证书目录不存在：{serverOwnCerts}");
        }

        var clientTrusted = Path.Combine(_clientPkiRoot, "trusted", "certs");
        Directory.CreateDirectory(clientTrusted);
        foreach (var certificateFile in Directory.EnumerateFiles(serverOwnCerts, "*.der"))
        {
            File.Copy(certificateFile, Path.Combine(clientTrusted, Path.GetFileName(certificateFile)), overwrite: true);
        }
    }

    /// <summary>等待设备进入 Ready/Degraded（超时抛 TimeoutException）。</summary>
    public async Task<DeviceRuntimeHealthEntry> WaitForReadyAsync(
        DeviceId device,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        var entry = await WaitForStateAsync(
            device,
            state => state is DeviceRuntimeState.Ready or DeviceRuntimeState.Degraded,
            timeout,
            cancellationToken);
        return entry;
    }

    /// <summary>轮询健康快照直到设备状态满足条件（超时抛 TimeoutException）。</summary>
    public async Task<DeviceRuntimeHealthEntry> WaitForStateAsync(
        DeviceId device,
        Func<DeviceRuntimeState, bool> predicate,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(timeout ?? TimeSpan.FromSeconds(30));
        while (true)
        {
            var entry = FindDevice(device);
            if (entry is not null && predicate(entry.State))
            {
                return entry;
            }

            try
            {
                await Task.Delay(50, cts.Token);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                throw new TimeoutException(
                    $"等待设备 {device} 状态超时（当前 {entry?.State.ToString() ?? "未注册"}，LastError={entry?.LastError ?? "无"}）");
            }
        }
    }

    /// <summary>取单设备健康条目（未激活返回 null）。</summary>
    public DeviceRuntimeHealthEntry? FindDevice(DeviceId device) =>
        Health.CaptureSnapshot().Devices.FirstOrDefault(entry => entry.DeviceId == device);

    /// <summary>显式停机（模拟 DPS 进程停止设备子系统）：逆序有序 Stop 全部 Runtime（文档 #42）。</summary>
    public Task StopAsync(CancellationToken cancellationToken = default) =>
        _host.StopAsync(cancellationToken);

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        await _host.StopAsync(TimeSpan.FromSeconds(10));
        _host.Dispose();
        TryDeleteDirectory(_clientPkiRoot);
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch (IOException)
        {
            // 临时 PKI 目录删除失败不影响测试结果。
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}

/// <summary>诊断文件日志（DPS_COMM_TEST_LOG 环境变量指定路径；并发追加写容忍多测试类共享，仅测试排查用）。</summary>
internal sealed class FileLoggerProvider(string path) : ILoggerProvider
{
    private static readonly Lock WriteLock = new();

    public ILogger CreateLogger(string categoryName) => new FileLogger(categoryName, path, WriteLock);

    public void Dispose()
    {
    }

    private sealed class FileLogger(string categoryName, string path, Lock writeLock) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Debug;

        public void Log<TState>(
            LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            lock (writeLock)
            {
                File.AppendAllText(
                    path,
                    $"{DateTimeOffset.Now:HH:mm:ss.fff} {logLevel} {categoryName} {formatter(state, exception)}{Environment.NewLine}");
                if (exception is not null)
                {
                    File.AppendAllText(path, $"    {exception.GetType().Name}: {exception.Message}{Environment.NewLine}");
                }
            }
        }
    }
}

/// <summary>三协议集成测试素材：CodeReader.V1 双协议绑定 + Conveyor.V1 Modbus 绑定（结构对齐 simulation.sample.json）。</summary>
internal static class CommunicationTestKit
{
    public static readonly DeviceId CamId = new("CAM-01");
    public static readonly DeviceId ConveyorId = new("CONVEYOR-01");
    public static readonly DeviceId RobotId = new("ROBOT-01");

    public const string CamCustomTcpBindingId = "CodeReader.V1.LineJson";
    public const string CamOpcUaBindingId = "CodeReader.V1.OpcUa";
    public const string ConveyorModbusBindingId = "Conveyor.V1.ModbusTcp";
    public const string ConveyorCustomTcpBindingId = "Conveyor.V1.CustomTcp";
    public const string RobotOpcUaBindingId = "GantryRobot.V1.OpcUa";

    public const string CamCustomTcpConnectionId = "CAM-01.CustomTcp";
    public const string CamOpcUaConnectionId = "CAM-01.OpcUa";
    public const string ConveyorModbusConnectionId = "CONVEYOR-01.ModbusTcp";
    public const string ConveyorCustomTcpConnectionId = "CONVEYOR-01.CustomTcp";
    public const string RobotOpcUaConnectionId = "ROBOT-01.OpcUa";

    public const string CamTimingId = "CAM-01.Timing";
    public const string ConveyorTimingId = "CONVEYOR-01.Timing";
    public const string RobotTimingId = "ROBOT-01.Timing";

    /// <summary>CodeReader.V1 的 CustomTcp（LineDelimitedJson）绑定。</summary>
    public static BindingProfile CodeReaderCustomTcpBinding() => new(
        CamCustomTcpBindingId,
        "CustomTcp",
        new Dictionary<string, PointBindingEntry>(StringComparer.Ordinal)
        {
            ["Status.Ready"] = PointBindingEntry.CustomTcp("Status.Ready"),
            ["Status.Fault"] = PointBindingEntry.CustomTcp("Status.Fault"),
            ["Data.LastCode"] = PointBindingEntry.CustomTcp("Data.LastCode"),
            ["Data.LastReadTime"] = PointBindingEntry.CustomTcp("Data.LastReadTime"),
        },
        new Dictionary<string, OperationBindingEntry>(StringComparer.Ordinal)
        {
            ["Operation.Trigger"] = OperationBindingEntry.CustomTcpCommand("trigger"),
            ["Operation.Reset"] = OperationBindingEntry.CustomTcpCommand("reset"),
            ["Operation.ChangeJob"] = OperationBindingEntry.CustomTcpCommand("changeJob"),
        });

    /// <summary>CodeReader.V1 的 OpcUa 绑定：点位映射模拟器预置变量，Trigger/Reset 映射模拟器 Command.Reset Method（NodeId 现场签署前以模拟器预置为准）。</summary>
    public static BindingProfile CodeReaderOpcUaBinding(ushort namespaceIndex) => new(
        CamOpcUaBindingId,
        "OpcUa",
        new Dictionary<string, PointBindingEntry>(StringComparer.Ordinal)
        {
            ["Status.Ready"] = PointBindingEntry.OpcUa($"ns={namespaceIndex};s=Status.Ready"),
            ["Status.Fault"] = PointBindingEntry.OpcUa($"ns={namespaceIndex};s=Status.Fault"),
            ["Data.LastCode"] = PointBindingEntry.OpcUa($"ns={namespaceIndex};s=Data.LastCode"),
            ["Data.LastReadTime"] = PointBindingEntry.OpcUa($"ns={namespaceIndex};s=Data.LastReadTime"),
        },
        new Dictionary<string, OperationBindingEntry>(StringComparer.Ordinal)
        {
            ["Operation.Trigger"] = OperationBindingEntry.OpcUaMethod(
                $"ns={namespaceIndex};s=Command.Reset", useRequestAsInput: false),
            ["Operation.Reset"] = OperationBindingEntry.OpcUaMethod($"ns={namespaceIndex};s=Command.Reset"),
            ["Operation.ChangeJob"] = OperationBindingEntry.OpcUaMethod(
                $"ns={namespaceIndex};s=Command.Reset", useRequestAsInput: false),
        });

    /// <summary>Conveyor.V1 的 Modbus 绑定（Speed = InputRegister 200 起 Float64，4 寄存器，与逻辑类型 double 对齐）。</summary>
    public static BindingProfile ConveyorModbusBinding()
    {
        var points = new Dictionary<string, PointBindingEntry>(StringComparer.Ordinal)
        {
            ["Status.Running"] = PointBindingEntry.Modbus(ModbusArea.Coil, 0, "Bool"),
            ["Status.Fault"] = PointBindingEntry.Modbus(ModbusArea.Coil, 1, "Bool"),
            ["Speed"] = PointBindingEntry.Modbus(ModbusArea.InputRegister, 200, "Float64"),
        };
        ushort coil = 2;
        ushort reg = 300;
        foreach (var p in ConveyorProfile.Descriptor.Points)
        {
            if (points.ContainsKey(p.Key)) continue;
            if (p.Type == typeof(bool))
            {
                points[p.Key] = PointBindingEntry.Modbus(ModbusArea.Coil, coil++, "Bool");
            }
            else if (p.Type == typeof(double))
            {
                points[p.Key] = PointBindingEntry.Modbus(ModbusArea.HoldingRegister, reg, "Float64");
                reg += 4;
            }
            else if (p.Type == typeof(float))
            {
                points[p.Key] = PointBindingEntry.Modbus(ModbusArea.HoldingRegister, reg, "Float32");
                reg += 2;
            }
            else if (p.Type == typeof(short))
            {
                points[p.Key] = PointBindingEntry.Modbus(ModbusArea.HoldingRegister, reg++, "Int16");
            }
            else if (p.Type == typeof(string))
            {
                points[p.Key] = PointBindingEntry.Modbus(ModbusArea.HoldingRegister, reg, "String");
                reg += 20;
            }
            else
            {
                points[p.Key] = PointBindingEntry.Modbus(ModbusArea.HoldingRegister, reg, "Int32");
                reg += 2;
            }
        }
        var operations = new Dictionary<string, OperationBindingEntry>(StringComparer.Ordinal)
        {
            // Unit 请求的命令语义：命令字寄存器 Holding 100 写 1=Start/2=Stop/3=Reset（writeValues 常量字值）。
            ["Command.Start"] = OperationBindingEntry.ModbusWriteSequence([100], [1]),
            ["Command.Stop"] = OperationBindingEntry.ModbusWriteSequence([100], [2]),
            ["Command.Reset"] = OperationBindingEntry.ModbusWriteSequence([100], [3]),
        };
        return new(ConveyorModbusBindingId, "ModbusTcp", points, operations);
    }

    /// <summary>Conveyor.V1 的 CustomTcp 绑定（source 同名；操作命令对齐 Echo 剧本空应答语义）。</summary>
    public static BindingProfile ConveyorCustomTcpBinding()
    {
        var points = new Dictionary<string, PointBindingEntry>(StringComparer.Ordinal);
        foreach (var p in ConveyorProfile.Descriptor.Points)
        {
            points[p.Key] = PointBindingEntry.CustomTcp(p.Key);
        }
        var operations = new Dictionary<string, OperationBindingEntry>(StringComparer.Ordinal)
        {
            ["Command.Start"] = OperationBindingEntry.CustomTcpCommand("do.start"),
            ["Command.Stop"] = OperationBindingEntry.CustomTcpCommand("do.stop"),
            ["Command.Reset"] = OperationBindingEntry.CustomTcpCommand("do.reset"),
        };
        return new(ConveyorCustomTcpBindingId, "CustomTcp", points, operations);
    }

    /// <summary>GantryRobot.V1 的 OpcUa 绑定（对齐 simulation.sample.json）。</summary>
    public static BindingProfile GantryRobotOpcUaBinding(ushort namespaceIndex)
    {
        var points = new Dictionary<string, PointBindingEntry>(StringComparer.Ordinal)
        {
            ["Status.Ready"] = PointBindingEntry.OpcUa($"ns={namespaceIndex};s=Status.Ready"),
            ["Status.Running"] = PointBindingEntry.OpcUa($"ns={namespaceIndex};s=Status.Running"),
            ["Status.Fault"] = PointBindingEntry.OpcUa($"ns={namespaceIndex};s=Status.Fault"),
            ["Status.AutoMode"] = PointBindingEntry.OpcUa($"ns={namespaceIndex};s=Status.AutoMode"),
            ["Request.Seq"] = PointBindingEntry.OpcUa($"ns={namespaceIndex};s=Request.Seq"),
            ["Response.AcceptedSeq"] = PointBindingEntry.OpcUa($"ns={namespaceIndex};s=Response.AcceptedSeq"),
            ["Response.RejectedSeq"] = PointBindingEntry.OpcUa($"ns={namespaceIndex};s=Response.RejectedSeq"),
            ["Execution.DoneSeq"] = PointBindingEntry.OpcUa($"ns={namespaceIndex};s=Execution.DoneSeq"),
            ["Position.X"] = PointBindingEntry.OpcUa($"ns={namespaceIndex};s=Position.X"),
            ["Position.Y"] = PointBindingEntry.OpcUa($"ns={namespaceIndex};s=Position.Y"),
            ["Position.Z"] = PointBindingEntry.OpcUa($"ns={namespaceIndex};s=Position.Z"),
            ["Position.R"] = PointBindingEntry.OpcUa($"ns={namespaceIndex};s=Position.R"),
        };
        var operations = new Dictionary<string, OperationBindingEntry>(StringComparer.Ordinal)
        {
            ["Command.Reset"] = OperationBindingEntry.OpcUaMethod($"ns={namespaceIndex};s=Command.Reset"),
        };
        return new BindingProfile(RobotOpcUaBindingId, "OpcUa", points, operations);
    }

    public static DeviceLedgerEntry CamCustomTcpEntry(int tcpPort, int revision = 1) => new(
        CamId,
        "读码器 CAM-01",
        "CodeReader",
        CodeReaderProfile.ProfileId,
        "CustomTcp",
        CamCustomTcpConnectionId,
        CamCustomTcpBindingId,
        Enabled: true,
        DeviceCriticality.Normal,
        CamTimingId,
        revision);

    public static DeviceLedgerEntry CamOpcUaEntry(int opcUaPort, int revision = 2) => new(
        CamId,
        "读码器 CAM-01",
        "CodeReader",
        CodeReaderProfile.ProfileId,
        "OpcUa",
        CamOpcUaConnectionId,
        CamOpcUaBindingId,
        Enabled: true,
        DeviceCriticality.Normal,
        CamTimingId,
        revision);

    public static DeviceLedgerEntry ConveyorEntry(int modbusPort, int revision = 1) => new(
        ConveyorId,
        "输送线 CONVEYOR-01",
        "Conveyor",
        ConveyorProfile.ProfileId,
        "ModbusTcp",
        ConveyorModbusConnectionId,
        ConveyorModbusBindingId,
        Enabled: true,
        DeviceCriticality.Normal,
        ConveyorTimingId,
        revision);

    public static DeviceLedgerEntry ConveyorCustomTcpEntry(int tcpPort, int revision = 2) => new(
        ConveyorId,
        "输送线 CONVEYOR-01",
        "Conveyor",
        ConveyorProfile.ProfileId,
        "CustomTcp",
        ConveyorCustomTcpConnectionId,
        ConveyorCustomTcpBindingId,
        Enabled: true,
        DeviceCriticality.Normal,
        ConveyorTimingId,
        revision);

    public static DeviceLedgerEntry RobotEntry(int opcUaPort, int revision = 1) => new(
        RobotId,
        "桁架机器人 ROBOT-01",
        "GantryRobot",
        GantryRobotProfile.ProfileId,
        "OpcUa",
        RobotOpcUaConnectionId,
        RobotOpcUaBindingId,
        Enabled: true,
        DeviceCriticality.Normal,
        RobotTimingId,
        revision);

    public static ConnectionProfileDescriptor CustomTcpConnection(int port) => new(
        "CustomTcp", "127.0.0.1", port,
        new Dictionary<string, string?>(StringComparer.Ordinal) { ["codecId"] = "LineDelimitedJson" });

    public static ConnectionProfileDescriptor OpcUaConnection(int port) => new(
        "OpcUa", "127.0.0.1", port,
        new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            // 证书目录回退到驱动级 PkiRootPath（宿主内每测试实例独立），信任动作见 TrustOpcUaSimulatorCertificate。
            ["endpointUrl"] = $"opc.tcp://127.0.0.1:{port}/",
            ["keepAliveIntervalMs"] = "500",
            ["reconnectPeriodMs"] = "500",
        });

    public static ConnectionProfileDescriptor ModbusConnection(int port, byte unitId = 1) => new(
        "ModbusTcp", "127.0.0.1", port,
        new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["unitId"] = unitId.ToString(System.Globalization.CultureInfo.InvariantCulture),
        });

    public static TimingProfile FastTiming(int requestTimeoutMs = 2_000) => new(
        SamplingIntervalMs: 100,
        PublishingIntervalMs: 100,
        PollIntervalMs: 200,
        RequestTimeoutMs: requestTimeoutMs,
        ReconnectMinMs: 150,
        ReconnectMaxMs: 1_500);

    /// <summary>CodeReader 点位集的 OPC UA 模拟器变量（含 Trigger 副作用断言用 Status.Fault 初值）。</summary>
    public static IReadOnlyList<SimulatedOpcUaVariable> CodeReaderOpcUaVariables() =>
    [
        new SimulatedOpcUaVariable("Status.Ready", Opc.Ua.BuiltInType.Boolean, true, Writable: false),
        new SimulatedOpcUaVariable("Status.Fault", Opc.Ua.BuiltInType.Boolean, true, Writable: false),
        new SimulatedOpcUaVariable("Data.LastCode", Opc.Ua.BuiltInType.String, "DPS-OPCUA-INITIAL", Writable: false),
        new SimulatedOpcUaVariable("Data.LastReadTime", Opc.Ua.BuiltInType.DateTime, DateTime.UtcNow, Writable: false),
    ];

    /// <summary>Conveyor 点位集的 Custom TCP（Echo 剧本）初值：写入后由模拟器内存字典承接（write→read 语义）。</summary>
    public static IReadOnlyDictionary<string, System.Text.Json.JsonElement> ConveyorCustomTcpInitialValues()
    {
        var values = new Dictionary<string, System.Text.Json.JsonElement>(StringComparer.Ordinal)
        {
            ["Status.Running"] = System.Text.Json.JsonSerializer.SerializeToElement(false),
            ["Status.Fault"] = System.Text.Json.JsonSerializer.SerializeToElement(false),
            ["Speed"] = System.Text.Json.JsonSerializer.SerializeToElement(1.25),
        };
        foreach (var p in ConveyorProfile.Descriptor.Points)
        {
            if (values.ContainsKey(p.Key)) continue;
            if (p.Type == typeof(bool))
            {
                values[p.Key] = System.Text.Json.JsonSerializer.SerializeToElement(false);
            }
            else if (p.Type == typeof(double))
            {
                values[p.Key] = System.Text.Json.JsonSerializer.SerializeToElement(0.0);
            }
            else if (p.Type == typeof(int))
            {
                values[p.Key] = System.Text.Json.JsonSerializer.SerializeToElement(0);
            }
            else if (p.Type == typeof(string))
            {
                values[p.Key] = System.Text.Json.JsonSerializer.SerializeToElement(string.Empty);
            }
        }
        return values;
    }

    /// <summary>等待条件成立（超时抛 TimeoutException）。</summary>
    public static async Task WaitForAsync(
        Func<bool> condition,
        TimeSpan? timeout = null,
        string? context = null)
    {
        using var cts = new CancellationTokenSource(timeout ?? TimeSpan.FromSeconds(15));
        while (!condition())
        {
            try
            {
                await Task.Delay(25, cts.Token);
            }
            catch (OperationCanceledException)
            {
                throw new TimeoutException($"等待超时：{context ?? condition.Method.Name}");
            }
        }
    }
}
