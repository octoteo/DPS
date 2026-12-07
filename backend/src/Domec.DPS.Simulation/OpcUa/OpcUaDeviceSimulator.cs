using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Domec.DPS.Communication.Abstractions.Devices;
using Opc.Ua;
using Opc.Ua.Configuration;
using Opc.Ua.Server;
using SecurityPolicies = Opc.Ua.SecurityPolicies;

namespace Domec.DPS.Simulation.OpcUa;

/// <summary>质量注入模式（StatusCode 仿真）。</summary>
public enum OpcUaQualityMode
{
    Good,
    Uncertain,
    Bad,
}

/// <summary>可配置变量节点声明（NodeId 字符串标识符 + 类型 + 初值）。</summary>
public sealed record SimulatedOpcUaVariable(
    string Identifier,
    BuiltInType DataType,
    object? InitialValue,
    bool Writable);

/// <summary>OPC UA Server 模拟器选项。</summary>
public sealed class OpcUaDeviceSimulatorOptions
{
    /// <summary>设备 Id（日志与控制台命令寻址用）。</summary>
    public string DeviceId { get; init; } = "OPCUA-SIM";

    public string Host { get; init; } = "127.0.0.1";

    /// <summary>监听端口；0 = 随机端口。</summary>
    public int Port { get; init; }

    /// <summary>PKI 根目录；null = 临时目录（进程退出由调用方清理）。</summary>
    public string? PkiRoot { get; init; }

    /// <summary>变量节点列表；null = GantryRobot.V1 预置（文档 #5.1/#55）。</summary>
    public IReadOnlyList<SimulatedOpcUaVariable>? Variables { get; init; }

    /// <summary>Request.Seq → DoneSeq 执行剧本延迟毫秒。</summary>
    public int ExecutionDelayMs { get; init; } = 500;

    /// <summary>额外变量初值（覆盖预置同名变量的初值，类型按预置转换）。</summary>
    public IReadOnlyDictionary<string, object?>? ValueOverrides { get; init; }

    /// <summary>握手剧本名：空 = GantryRobot Request.Seq 剧本；"PlcHandshake" = 产线来箱状态机。</summary>
    public string? Script { get; init; }

    /// <summary>PlcHandshake 剧本跑箱数量。</summary>
    public int BoxCount { get; init; } = 3;

    /// <summary>每 N 箱注入一次 NG（0 = 不注入）。</summary>
    public int NgEvery { get; init; }

    /// <summary>PlcHandshake 剧本启动延迟毫秒（等待客户端订阅就绪，0 = 不等待）。</summary>
    public int ScriptStartDelayMs { get; init; }
}

/// <summary>
/// OPC UA Server 模拟器（Task 12.4，自 InProcOpcUaServer 提升为生产级模拟类）：
/// 可配置变量/Method 节点（GantryRobot.V1 预置：Status.*/Request.Seq/Response.*/Execution.DoneSeq/Position.* + Command.Reset）；
/// Request.Seq 写入触发握手剧本（AcceptedSeq 跟随 → Running → 延迟后 DoneSeq 追平，文档 #5.1）；
/// 运行时控制——set 变量值（触发 Subscription 通知）、质量注入（Uncertain/Bad）、Server 停止/重启（模拟断连）。
/// 证书：自签 + 自动信任客户端证书——开发工具宽松策略，仅限 Development/CI，不用于生产、不进 Production build（AGENTS.md 规则 10）。
/// </summary>
public sealed class OpcUaDeviceSimulator : IAsyncDisposable
{
    /// <summary>握手剧本写入的请求序号变量。</summary>
    public const string RequestSeqIdentifier = "Request.Seq";

    /// <summary>设备对象节点标识符。</summary>
    public const string DeviceObjectIdentifier = "Device";

    /// <summary>复位方法节点标识符。</summary>
    public const string ResetMethodIdentifier = "Command.Reset";

    /// <summary>系统保留节点标识符集合（Object/Method），严禁声明为变量或覆盖其 NodeId。</summary>
    public static readonly HashSet<string> ReservedNodeIdentifiers = new(StringComparer.OrdinalIgnoreCase)
    {
        DeviceObjectIdentifier,
        ResetMethodIdentifier,
        "Command.WriteQrResult",
        "Command.WriteWeightResult",
        "Command.WriteRoutingResult",
        "Command.WritePickTask",
        "Command.WritePlaceTask",
    };

    /// <summary>判断指定标识符是否为系统保留的 Object 或 Method 节点。</summary>
    public static bool IsReservedNodeId(string? identifier) =>
        !string.IsNullOrWhiteSpace(identifier) && ReservedNodeIdentifiers.Contains(identifier.Trim());

    private readonly OpcUaDeviceSimulatorOptions _options;
    private readonly ILogger _logger;
    private readonly bool _ownsPkiRoot;
    private readonly SemaphoreSlim _controlGate = new(1, 1);
    private CancellationTokenSource? _scriptCts;
    private ApplicationConfiguration? _configuration;
    private ApplicationInstance? _instance;
    private Task? _scriptTask;
    private int _disposed;
    private volatile int _injectedDelayMs;

    private OpcUaDeviceSimulator(OpcUaDeviceSimulatorOptions options, ILogger logger)
    {
        _options = options;
        _logger = logger;
        Port = options.Port != 0 ? options.Port : FindFreePort();
        PkiRoot = options.PkiRoot ?? Path.Combine(Path.GetTempPath(), $"dps-simulation-opcua-{Guid.NewGuid():N}");
        _ownsPkiRoot = options.PkiRoot is null;
    }

    /// <summary>实际监听端口。</summary>
    public int Port { get; }

    /// <summary>PKI 根目录。</summary>
    public string PkiRoot { get; }

    /// <summary>OPC UA 端点地址。</summary>
    public string EndpointUrl => $"opc.tcp://{_options.Host}:{Port}/";

    /// <summary>命名空间 Uri（NodeId 形如 ns={Index};s=Status.Ready）。</summary>
    public string NamespaceUri => $"http://domec.local/DPS/Simulation/{_options.DeviceId}";

    /// <summary>设备 Id。</summary>
    public string DeviceId => _options.DeviceId;

    /// <summary>Server 实例是否处于运行监听状态。</summary>
    public bool IsRunning => _instance is not null;

    /// <summary>地址空间 NodeManager（变量读写/质量注入入口）。</summary>
    public SimulationNodeManager? NodeManager { get; private set; }

    /// <summary>SDK 服务端内部接口（会话计数探测用）。</summary>
    internal volatile IServerInternal? ServerInternal;

    /// <summary>启动 OPC UA Server（自签证书 + 自动信任客户端）。</summary>
    public static async Task<OpcUaDeviceSimulator> StartAsync(
        OpcUaDeviceSimulatorOptions options,
        ILogger? logger = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        var simulator = new OpcUaDeviceSimulator(options, logger ?? NullLogger.Instance);
        await simulator.StartAsync(cancellationToken).ConfigureAwait(false);
        return simulator;
    }

    /// <summary>读取变量当前值（测试与控制台 status 用）。</summary>
    public object? GetVariableValue(string identifier) =>
        (NodeManager ?? throw new InvalidOperationException("模拟器尚未启动")).GetVariableValue(identifier);

    /// <summary>读取变量当前 StatusCode（质量注入断言用）。</summary>
    public StatusCode GetVariableStatusCode(string identifier) =>
        (NodeManager ?? throw new InvalidOperationException("模拟器尚未启动")).GetVariableStatusCode(identifier);

    /// <summary>服务端地址空间内改值并触发 Subscription 通知。</summary>
    public void SetVariable(string identifier, object value) =>
        (NodeManager ?? throw new InvalidOperationException("模拟器尚未启动")).SetVariable(identifier, value);

    /// <summary>确保变量存在：从明确的点位声明或带类型的创建请求挂载到地址空间。无法确定类型时保留未配置状态。</summary>
    public void EnsureVariable(string identifier, object? defaultValue = null, BuiltInType dataType = BuiltInType.Variant) =>
        (NodeManager ?? throw new InvalidOperationException("模拟器尚未启动")).EnsureVariable(identifier, defaultValue, dataType);

    /// <summary>质量注入：后续 SetVariable 与握手剧本均以注入的 StatusCode 通知（Good 清除）。</summary>
    public void InjectQuality(string identifier, OpcUaQualityMode mode)
    {
        _controlGate.Wait();
        try
        {
            (NodeManager ?? throw new InvalidOperationException("模拟器尚未启动")).InjectQuality(identifier, mode);
        }
        finally
        {
            _controlGate.Release();
        }
    }

    private static readonly HashSet<BuiltInType> SupportedNewVariableTypes =
    [
        BuiltInType.Boolean,
        BuiltInType.SByte,
        BuiltInType.Byte,
        BuiltInType.Int16,
        BuiltInType.UInt16,
        BuiltInType.Int32,
        BuiltInType.UInt32,
        BuiltInType.Int64,
        BuiltInType.UInt64,
        BuiltInType.Float,
        BuiltInType.Double,
        BuiltInType.String,
        BuiltInType.DateTime,
    ];

    private void InjectQualityForAllCore(OpcUaQualityMode mode)
    {
        (NodeManager ?? throw new InvalidOperationException("模拟器尚未启动")).InjectQualityForAll(mode);
    }

    /// <summary>质量注入（全部变量）。</summary>
    public void InjectQualityForAll(OpcUaQualityMode mode)
    {
        _controlGate.Wait();
        try
        {
            InjectQualityForAllCore(mode);
        }
        finally
        {
            _controlGate.Release();
        }
    }

    /// <summary>恢复设备正常工况：在控制门内原子清除延迟、恢复 Good 质量；若当前处于停止状态则重新启动拉起。</summary>
    public async Task ResumeAsync()
    {
        await _controlGate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            ClearDelay();
            if (_instance is null)
            {
                await StartCoreAsync(CancellationToken.None).ConfigureAwait(false);
            }
            else
            {
                InjectQualityForAllCore(OpcUaQualityMode.Good);
            }
        }
        finally
        {
            _controlGate.Release();
        }
    }

    /// <summary>
    /// 控制台/HTTP 在线设值（原子于重启）：在控制门内完成点位存在性检查、类型换算与写入。
    /// 已声明点位按节点类型强校验；新点位必须携带可解析且受支持的数据类型，否则拒绝。
    /// </summary>
    public async Task<(bool Success, string Message)> TrySetVariableAsync(string path, string rawValue, string? explicitDataType)
    {
        await _controlGate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            if (!IsRunning || NodeManager is null)
            {
                return (false, $"设备 {DeviceId} 当前处于停机状态，无法设值。");
            }

            if (IsReservedNodeId(path))
            {
                return (false, $"点位 {path} 为系统保留节点（Object/Method），禁止设值或创建为变量");
            }

            var manager = NodeManager;

            if (manager.ContainsVariable(path))
            {
                // 已声明点位：走节点类型强校验（FormatException 传播为调用方可识别的失败）。
                manager.SetVariable(path, rawValue);
                return (true, string.Empty);
            }

            if (string.IsNullOrWhiteSpace(explicitDataType) ||
                !Enum.TryParse(explicitDataType, ignoreCase: true, out BuiltInType declaredType) ||
                !Enum.IsDefined(declaredType) ||
                !SupportedNewVariableTypes.Contains(declaredType))
            {
                return (false, $"新点位 {path} 须指定明确有效的数据类型（如 Int32/Double/Boolean/String 等），不支持: {explicitDataType}");
            }

            try
            {
                var converted = SimulationNodeManager.ConvertAndValidate(rawValue, declaredType, path);
                manager.EnsureVariable(path, converted, declaredType);
                return (true, string.Empty);
            }
            catch (Exception ex) when (ex is FormatException or OverflowException or NotSupportedException)
            {
                return (false, $"点位 {path} 赋值 '{rawValue}' 无法按类型 {declaredType} 解析：{ex.Message}");
            }
        }
        finally
        {
            _controlGate.Release();
        }
    }

    /// <summary>注入执行延迟毫秒：增加握手与剧本步骤等待的实际时长。</summary>
    public void InjectDelay(TimeSpan delay)
    {
        _injectedDelayMs = Math.Max(0, (int)delay.TotalMilliseconds);
        SimulationLog.OpcUaScript(_logger, DeviceId, $"注入延迟 {_injectedDelayMs}ms");
    }

    /// <summary>清除注入的延迟。</summary>
    public void ClearDelay()
    {
        _injectedDelayMs = 0;
    }

    /// <summary>停止 Server（模拟设备断电，端口停止监听）。结束并等待旧剧本退出。</summary>
    public async Task StopAsync()
    {
        await _controlGate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            await StopCoreAsync().ConfigureAwait(false);
        }
        finally
        {
            _controlGate.Release();
        }
    }

    private async Task StopCoreAsync()
    {
        if (_scriptCts is not null)
        {
            _scriptCts.Cancel();
            if (_scriptTask is not null)
            {
                await _scriptTask.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                _scriptTask = null;
            }
            _scriptCts.Dispose();
            _scriptCts = null;
        }

        if (_instance is not null)
        {
            await _instance.StopAsync().ConfigureAwait(false);
            _instance = null;
            NodeManager = null;
            // 等待监听端口完全释放，保证 Restart 可立即重绑同端口。
            await Task.Delay(200, CancellationToken.None).ConfigureAwait(false);
            SimulationLog.OpcUaStopped(_logger, DeviceId, EndpointUrl);
        }
    }

    /// <summary>重启 Server：原子串行复用同一端口与 PKI，模拟设备断电重启。</summary>
    public async Task RestartAsync()
    {
        await _controlGate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            ClearDelay();
            await StopCoreAsync().ConfigureAwait(false);
            await StartCoreAsync(CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            _controlGate.Release();
        }
    }

    private async Task StartAsync(CancellationToken cancellationToken)
    {
        await _controlGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await StartCoreAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _controlGate.Release();
        }
    }

    private async Task StartCoreAsync(CancellationToken cancellationToken)
    {
        if (_instance is not null)
        {
            return;
        }
        var configuration = new ApplicationConfiguration
        {
            ApplicationName = "Domec.DPS.Simulation",
            ApplicationUri = $"urn:localhost:dps:simulation:{_options.DeviceId.ToLowerInvariant()}",
            ApplicationType = ApplicationType.Server,
            ServerConfiguration = new ServerConfiguration
            {
                BaseAddresses = { EndpointUrl },
                SecurityPolicies = new ServerSecurityPolicyCollection
                {
                    new ServerSecurityPolicy
                    {
                        SecurityMode = MessageSecurityMode.None,
                        SecurityPolicyUri = SecurityPolicies.None,
                    },
                    new ServerSecurityPolicy
                    {
                        SecurityMode = MessageSecurityMode.SignAndEncrypt,
                        SecurityPolicyUri = SecurityPolicies.Basic256Sha256,
                    },
                },
                UserTokenPolicies = new UserTokenPolicyCollection
                {
                    new UserTokenPolicy(UserTokenType.Anonymous),
                },
                MaxSessionCount = 20,
                MaxSubscriptionCount = 100,
                MaxRequestThreadCount = 10,
                MinRequestThreadCount = 2,
                MaxQueuedRequestCount = 200,
            },
            SecurityConfiguration = new SecurityConfiguration
            {
                ApplicationCertificate = new CertificateIdentifier
                {
                    StoreType = CertificateStoreType.Directory,
                    StorePath = Path.Combine(PkiRoot, "own"),
                    SubjectName = $"CN=Domec.DPS.Simulation, O=Domec, DC=device-{_options.DeviceId}",
                },
                TrustedIssuerCertificates = new CertificateTrustList
                {
                    StoreType = CertificateStoreType.Directory,
                    StorePath = Path.Combine(PkiRoot, "issuers"),
                },
                TrustedPeerCertificates = new CertificateTrustList
                {
                    StoreType = CertificateStoreType.Directory,
                    StorePath = Path.Combine(PkiRoot, "trusted"),
                },
                RejectedCertificateStore = new CertificateTrustList
                {
                    StoreType = CertificateStoreType.Directory,
                    StorePath = Path.Combine(PkiRoot, "rejected"),
                },
                // 开发模拟器宽松策略：自动信任未知客户端证书、放宽 SHA1。
                // 仅限 Development/CI 工具用途，不用于生产、不进 Production build（AGENTS.md 规则 10）。
                // KeySize 决定自签证书生成位数：保持 2048 与客户端安全基线一致（MinimumCertificateKeySize=2048），
                // 低于该基线的证书会被客户端按文档 #46 拒绝（BadCertificatePolicyCheckFailed）。
                AutoAcceptUntrustedCertificates = true,
                RejectSHA1SignedCertificates = false,
                MinimumCertificateKeySize = 2048,
                AddAppCertToTrustedStore = false,
            },
            TransportQuotas = new TransportQuotas { OperationTimeout = 15_000 },
        };

        await configuration.ValidateAsync(ApplicationType.Server, cancellationToken).ConfigureAwait(false);
        var instance = new ApplicationInstance(configuration, telemetry: null!);
        await instance.CheckApplicationInstanceCertificatesAsync(
            silent: true, lifeTimeInMonths: null, cancellationToken).ConfigureAwait(false);
        if (configuration.SecurityConfiguration.ApplicationCertificate.Certificate is { } certificate)
        {
            var certificateUris = X509Utils.GetApplicationUrisFromCertificate(certificate);
            if (certificateUris is { Count: > 0 })
            {
                configuration.ApplicationUri = certificateUris[0];
            }
        }

        var server = new SimulationStandardServer(this);
        await instance.StartAsync(server).ConfigureAwait(false);

        _configuration = configuration;
        _instance = instance;
        _scriptCts = new CancellationTokenSource();
        var scriptToken = _scriptCts.Token;
        _scriptTask = Task.Run(
            () => RunScriptLoopAsync(scriptToken),
            CancellationToken.None);
        SimulationLog.OpcUaStarted(_logger, DeviceId, EndpointUrl, NamespaceUri, NamespaceIndex);
    }

    private TimeSpan GetStepDelay() =>
        TimeSpan.FromMilliseconds(Math.Max(100, _options.ExecutionDelayMs) + _injectedDelayMs);

    private Task RunScriptLoopAsync(CancellationToken cancellationToken)
    {
        if (string.Equals(_options.Script, "PlcHandshake", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(_options.Script, PlcHandshakeProfile.ProfileId, StringComparison.OrdinalIgnoreCase))
        {
            return PlcHandshakeScriptLoopAsync(cancellationToken);
        }

        if (string.Equals(_options.Script, "PalletizerRobot", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(_options.Script, PalletizerRobotProfile.ProfileId, StringComparison.OrdinalIgnoreCase))
        {
            return PalletizerRobotScriptLoopAsync(cancellationToken);
        }

        if (NodeManager?.GetVariableValue(RequestSeqIdentifier) is not null)
        {
            return RequestSeqScriptLoopAsync(cancellationToken);
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// 码垛机器人（PalletizerRobot.V1）双区（A/B区）命令号电平握手剧本：
    /// 依据《码垛机信号交互V1.2》：
    /// 1. 监听 PC发送命令请求 (true) 且 PC发送命令号 (5取料 / 15放料)；
    /// 2. 镜像回读三组空间坐标与业务参数，置位 PLC回复命令请求 (true)，回复命令号；
    /// 3. 模拟动作延迟 (ExecutionDelayMs)，同步更新四轴实时坐标，写入 PLC回复任务状态 (10取料完成 / 20放料完成)；
    /// 4. 监听 PC发送命令请求 复位 (false)；
    /// 5. 复位 PLC回复命令请求 (false)，清零回复命令号与任务状态。
    /// </summary>
    private async Task PalletizerRobotScriptLoopAsync(CancellationToken cancellationToken)
    {
        var zoneALoop = RunPalletizerZoneLoopAsync("A区", cancellationToken);
        var zoneBLoop = RunPalletizerZoneLoopAsync("B区", cancellationToken);
        var dialogLoop = RunPalletizerDialogMonitorLoopAsync(cancellationToken);
        await Task.WhenAll(zoneALoop, zoneBLoop, dialogLoop).ConfigureAwait(false);
    }

    private async Task RunPalletizerDialogMonitorLoopAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(50, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            var manager = NodeManager;
            if (manager is null)
            {
                continue;
            }

            // Check A区 Confirm/Cancel
            var aConfirm = manager.GetVariableValue("PLC状态变量.A区报警弹窗是按钮") as bool? ?? false;
            var aCancel = manager.GetVariableValue("PLC状态变量.A区报警弹窗否按钮") as bool? ?? false;
            if (aConfirm)
            {
                manager.SetVariable("PLC状态变量.A区报警弹窗", false);
                manager.SetVariable("PLC状态变量.A区停机报警", new bool[101]);
                manager.SetVariable("PLC状态变量.A区报警弹窗是按钮", false);
                SimulationLog.OpcUaScript(_logger, DeviceId, "A区 收到弹窗确认按钮脉冲，已清除弹窗与停机报警");
            }
            else if (aCancel)
            {
                manager.SetVariable("PLC状态变量.A区报警弹窗", false);
                manager.SetVariable("PLC状态变量.A区报警弹窗否按钮", false);
                SimulationLog.OpcUaScript(_logger, DeviceId, "A区 收到弹窗取消按钮脉冲，已关闭弹窗维持停机保护");
            }

            // Check B区 Confirm/Cancel
            var bConfirm = manager.GetVariableValue("PLC状态变量.B区报警弹窗是按钮") as bool? ?? false;
            var bCancel = manager.GetVariableValue("PLC状态变量.B区报警弹窗否按钮") as bool? ?? false;
            if (bConfirm)
            {
                manager.SetVariable("PLC状态变量.B区报警弹窗", false);
                manager.SetVariable("PLC状态变量.B区停机报警", new bool[101]);
                manager.SetVariable("PLC状态变量.B区报警弹窗是按钮", false);
                SimulationLog.OpcUaScript(_logger, DeviceId, "B区 收到弹窗确认按钮脉冲，已清除弹窗与停机报警");
            }
            else if (bCancel)
            {
                manager.SetVariable("PLC状态变量.B区报警弹窗", false);
                manager.SetVariable("PLC状态变量.B区报警弹窗否按钮", false);
                SimulationLog.OpcUaScript(_logger, DeviceId, "B区 收到弹窗取消按钮脉冲，已关闭弹窗维持停机保护");
            }
        }
    }

    private async Task RunPalletizerZoneLoopAsync(string zone, CancellationToken cancellationToken)
    {
        var reqNode = $"{zone}命令发送.PC发送命令请求";
        var cmdNode = $"{zone}命令发送.PC发送命令号";
        var repReqNode = $"{zone}命令回复.PLC回复命令请求";
        var repCmdNode = $"{zone}命令回复.PLC回复命令号";
        var repStatusNode = $"{zone}命令回复.PLC回复任务状态";
        var repErrNode = $"{zone}命令回复.PLC反馈错误";

        var mirrorMapping = new (string Src, string Dst)[]
        {
            ($"{zone}命令发送.发送X轴取料位坐标", $"{zone}命令回复.接收X轴取料位坐标"),
            ($"{zone}命令发送.发送Y轴取料位坐标", $"{zone}命令回复.接收Y轴取料位坐标"),
            ($"{zone}命令发送.发送Z轴取料位坐标", $"{zone}命令回复.接收Z轴取料位坐标"),
            ($"{zone}命令发送.发送R轴取料位坐标", $"{zone}命令回复.接收R轴取料位坐标"),
            ($"{zone}命令发送.发送X轴预放位坐标", $"{zone}命令回复.接收X轴预放位坐标"),
            ($"{zone}命令发送.发送Y轴预放位坐标", $"{zone}命令回复.接收Y轴预放位坐标"),
            ($"{zone}命令发送.发送Z轴预放位坐标", $"{zone}命令回复.接收Z轴预放位坐标"),
            ($"{zone}命令发送.发送R轴预放位坐标", $"{zone}命令回复.接收R轴预放位坐标"),
            ($"{zone}命令发送.发送X轴目标位坐标", $"{zone}命令回复.接收X轴目标位坐标"),
            ($"{zone}命令发送.发送Y轴目标位坐标", $"{zone}命令回复.接收Y轴目标位坐标"),
            ($"{zone}命令发送.发送Z轴目标位坐标", $"{zone}命令回复.接收Z轴目标位坐标"),
            ($"{zone}命令发送.发送R轴目标位坐标", $"{zone}命令回复.接收R轴目标位坐标"),
            ($"{zone}命令发送.发送箱号", $"{zone}命令回复.接收箱号"),
            ($"{zone}命令发送.发送垛编号", $"{zone}命令回复.接收垛编号"),
            ($"{zone}命令发送.发送目标层数", $"{zone}命令回复.接收目标层数"),
            ($"{zone}命令发送.发送目标箱数", $"{zone}命令回复.接收目标箱数"),
            ($"{zone}命令发送.发送目标总层数", $"{zone}命令回复.接收目标总层数"),
            ($"{zone}命令发送.发送目标总箱数", $"{zone}命令回复.接收目标总箱数"),
            ($"{zone}命令发送.发送吸盘数量", $"{zone}命令回复.接收吸盘数量"),
        };

        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(50, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            var manager = NodeManager;
            if (manager is null)
            {
                continue;
            }

            // 1. 监听 PC发送命令请求 == true
            var isReq = manager.GetVariableValue(reqNode) as bool? ?? false;
            if (!isReq)
            {
                continue;
            }

            var cmdVal = manager.GetVariableValue(cmdNode);
            var cmd = cmdVal switch
            {
                short s => s,
                int i => (short)i,
                _ => (short)0
            };

            // 命令号 5 取料，15 放料
            if (cmd != 5 && cmd != 15)
            {
                continue;
            }

            // 2. 镜像回读参数
            foreach (var (src, dst) in mirrorMapping)
            {
                var val = manager.GetVariableValue(src);
                if (val is not null)
                {
                    manager.SetVariable(dst, val);
                }
            }

            // 置位 PLC回复命令请求 = true, 回复命令号 = cmd, 错误代码 = 0
            manager.SetVariable(repCmdNode, cmd);
            manager.SetVariable(repErrNode, (short)0);
            manager.SetVariable(repReqNode, true);
            SimulationLog.OpcUaScript(_logger, DeviceId, $"{zone} 收到握手命令 {cmd}，参数已镜像回写，回复请求置位");

            // 3. 模拟机械手动作延迟
            try
            {
                var delay = GetStepDelay();
                await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            // 更新四轴实时坐标模拟运动到位（5取料取取料位，15放料取目标位）
            var coordXNode = cmd == 5 ? $"{zone}命令发送.发送X轴取料位坐标" : $"{zone}命令发送.发送X轴目标位坐标";
            var coordYNode = cmd == 5 ? $"{zone}命令发送.发送Y轴取料位坐标" : $"{zone}命令发送.发送Y轴目标位坐标";
            var coordZNode = cmd == 5 ? $"{zone}命令发送.发送Z轴取料位坐标" : $"{zone}命令发送.发送Z轴目标位坐标";
            var coordRNode = cmd == 5 ? $"{zone}命令发送.发送R轴取料位坐标" : $"{zone}命令发送.发送R轴目标位坐标";

            if (manager.GetVariableValue(coordXNode) is double ax) manager.SetVariable("PLC状态变量.X轴当前坐标", ax);
            if (manager.GetVariableValue(coordYNode) is double ay) manager.SetVariable("PLC状态变量.Y轴当前坐标", ay);
            if (manager.GetVariableValue(coordZNode) is double az) manager.SetVariable("PLC状态变量.Z轴当前坐标", az);
            if (manager.GetVariableValue(coordRNode) is double ar) manager.SetVariable("PLC状态变量.R轴当前坐标", ar);

            // 4. 更新任务状态（10: 取料完成, 20: 放料完成）
            short doneStatus = cmd == 5 ? (short)10 : (short)20;
            manager.SetVariable(repStatusNode, doneStatus);
            SimulationLog.OpcUaScript(_logger, DeviceId, $"{zone} 命令 {cmd} 执行完成，任务状态更新为 {doneStatus}");

            // 5. 等待上位机复位请求信号：PC发送命令请求 == false
            while (!cancellationToken.IsCancellationRequested)
            {
                try
                {
                    await Task.Delay(50, cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return;
                }

                var currentReq = manager.GetVariableValue(reqNode) as bool? ?? false;
                if (!currentReq)
                {
                    break;
                }
            }

            // 6. PLC 复位回复握手信号与状态
            manager.SetVariable(repReqNode, false);
            manager.SetVariable(repCmdNode, (short)0);
            manager.SetVariable(repStatusNode, (short)0);
            SimulationLog.OpcUaScript(_logger, DeviceId, $"{zone} 上位机请求复位，PLC 握手信号与状态已清零");
        }
    }

    /// <summary>
    /// Request.Seq 握手剧本（轮询实现）：客户端写 Seq → AcceptedSeq 跟随 + Running=true →
    /// 延迟 ExecutionDelayMs 后 DoneSeq 追平 + Running=false（文档 #5.1 请求/响应/执行序号握手）。
    /// </summary>
    private async Task RequestSeqScriptLoopAsync(CancellationToken cancellationToken)
    {
        var lastSequence = 0u;
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(TimeSpan.FromMilliseconds(50), cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            var manager = NodeManager;
            if (manager?.GetVariableValue(RequestSeqIdentifier) is not uint sequence || sequence == lastSequence || sequence == 0)
            {
                continue;
            }

            lastSequence = sequence;
            manager.SetVariable("Response.AcceptedSeq", sequence);
            manager.SetVariable("Status.Running", true);
            try
            {
                var delayMs = _options.ExecutionDelayMs + _injectedDelayMs;
                await Task.Delay(TimeSpan.FromMilliseconds(delayMs), cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            manager.SetVariable("Execution.DoneSeq", sequence);
            manager.SetVariable("Status.Running", false);
        }
    }

    /// <summary>NodeManager 命名空间索引（NodeId 前缀 ns=&lt;Index&gt;）。</summary>
    public ushort NamespaceIndex => NodeManager?.Index ?? throw new InvalidOperationException("模拟器尚未启动");

    internal OpcUaDeviceSimulatorOptions Options => _options;

    private sealed class SimulationStandardServer : StandardServer
    {
        private readonly OpcUaDeviceSimulator _owner;

        public SimulationStandardServer(OpcUaDeviceSimulator owner) => _owner = owner;

        protected override MasterNodeManager CreateMasterNodeManager(
            IServerInternal server,
            ApplicationConfiguration configuration)
        {
            var nodeManager = new SimulationNodeManager(server, configuration, _owner);
            _owner.NodeManager = nodeManager;
            _owner.ServerInternal = server;
            return new MasterNodeManager(server, configuration, "DomecSimulation", [nodeManager]);
        }
    }

    private static int FindFreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            return ((IPEndPoint)listener.LocalEndpoint).Port;
        }
        finally
        {
            listener.Stop();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        await _controlGate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            await StopCoreAsync().ConfigureAwait(false);
        }
        finally
        {
            _controlGate.Release();
        }

        _controlGate.Dispose();
        _configuration = null;
        if (_ownsPkiRoot && Directory.Exists(PkiRoot))
        {
            TryDeleteDirectory(PkiRoot);
        }

        SimulationLog.OpcUaDisposed(_logger, DeviceId);
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            Directory.Delete(path, recursive: true);
        }
        catch (IOException)
        {
            // 临时 PKI 目录删除失败不影响宿主退出。
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
    /// <summary>PLC-01 握手契约全部点位/响应变量（R13 本地模拟产线；工程模拟值）。</summary>
    internal static IReadOnlyList<SimulatedOpcUaVariable> PlcHandshakeVariables() =>
    [
        new("Inspection.QrRequest", BuiltInType.Boolean, false, Writable: true),
        new("Inspection.ScaleRequest", BuiltInType.Boolean, false, Writable: true),
        new("Inspection.ScaleBarcode", BuiltInType.String, string.Empty, Writable: true),
        new("Inspection.Done", BuiltInType.Boolean, false, Writable: true),
        new("Inspection.DoneDecision", BuiltInType.String, string.Empty, Writable: true),
        new("Inspection.RoutingRequest", BuiltInType.Boolean, false, Writable: true),
        new("Inspection.RoutingBarcode", BuiltInType.String, string.Empty, Writable: true),
        new("Inspection.RoutingDone", BuiltInType.Boolean, false, Writable: true),
        new("Inspection.RoutingDoneRoute", BuiltInType.String, string.Empty, Writable: true),
        new("Inspection.PickRequest", BuiltInType.Boolean, false, Writable: true),
        new("Inspection.PickBarcode", BuiltInType.String, string.Empty, Writable: true),
        new("Inspection.PickArea", BuiltInType.String, string.Empty, Writable: true),
        new("Inspection.PickAccepted", BuiltInType.Boolean, false, Writable: true),
        new("Inspection.PickDone", BuiltInType.Boolean, false, Writable: true),
        new("Inspection.PickDoneResult", BuiltInType.String, string.Empty, Writable: true),
        new("Inspection.PlaceAccepted", BuiltInType.Boolean, false, Writable: true),
        new("Inspection.PlaceDone", BuiltInType.Boolean, false, Writable: true),
        new("Inspection.PlaceDoneResult", BuiltInType.String, string.Empty, Writable: true),
        new("Response.QrBarcode", BuiltInType.String, string.Empty, Writable: true),
        new("Response.QrRejectReason", BuiltInType.String, string.Empty, Writable: true),
        new("Response.QrDone", BuiltInType.Boolean, false, Writable: true),
        new("Response.QrFailed", BuiltInType.Boolean, false, Writable: true),
        new("Response.WeightDecision", BuiltInType.String, string.Empty, Writable: true),
        new("Response.WeightReason", BuiltInType.String, string.Empty, Writable: true),
        new("Response.WeightDone", BuiltInType.Boolean, false, Writable: true),
        new("Response.RoutingBarcode", BuiltInType.String, string.Empty, Writable: true),
        new("Response.RoutingRejectReason", BuiltInType.String, string.Empty, Writable: true),
        new("Response.RoutingDone", BuiltInType.Boolean, false, Writable: true),
        new("Response.RoutingRoute", BuiltInType.String, string.Empty, Writable: true),
        new("Response.PickTaskReady", BuiltInType.Boolean, false, Writable: true),
        new("Response.PickTaskBarcode", BuiltInType.String, string.Empty, Writable: true),
        new("Response.PickTaskArea", BuiltInType.String, string.Empty, Writable: true),
        new("Response.PlaceTaskReady", BuiltInType.Boolean, false, Writable: true),
        new("Response.PlaceTaskStationId", BuiltInType.String, string.Empty, Writable: true),
        new("Response.PlaceTaskRoute", BuiltInType.String, string.Empty, Writable: true),
        new("Response.PlaceTaskPlacement", BuiltInType.String, string.Empty, Writable: true),
    ];

    /// <summary>
    /// 产线来箱状态机（R13，布尔边沿 + 条码驱动，无 Seq）：
    /// 条码采用与读码器一致的 DPS{序号} 约定；路由判定权在 DPS。
    /// </summary>
    private async Task PlcHandshakeScriptLoopAsync(CancellationToken cancellationToken)
    {
        var boxTotal = Math.Max(1, _options.BoxCount);
        var ngEvery = Math.Max(0, _options.NgEvery);

        await WaitForReadyAsync(cancellationToken).ConfigureAwait(false);
        if (_options.ScriptStartDelayMs > 0)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(_options.ScriptStartDelayMs), cancellationToken).ConfigureAwait(false);
        }
        await WaitForClientSessionAsync(cancellationToken).ConfigureAwait(false);

        for (var box = 1; box <= boxTotal && !cancellationToken.IsCancellationRequested; box++)
        {
            var barcode = $"DPS{box:D6}";
            var isNg = ngEvery > 0 && box % ngEvery == 0;
            try
            {
                var manager = NodeManager ?? throw new InvalidOperationException("simulator not started");

                // S1 读码到位 → 服务器触发 CAM-01 并回写 QrDone / QrFailed。
                manager.SetVariable("Response.QrDone", false);
                manager.SetVariable("Response.QrFailed", false);
                manager.SetVariable("Inspection.QrRequest", true);
                await WaitFlagTrueAsync(manager, ["Response.QrDone", "Response.QrFailed"], cancellationToken).ConfigureAwait(false);
                manager.SetVariable("Inspection.QrRequest", false);

                // 称重到位 → 服务器回写 WeightDone。
                manager.SetVariable("Response.WeightDone", false);
                manager.SetVariable("Inspection.ScaleBarcode", barcode);
                manager.SetVariable("Inspection.ScaleRequest", true);
                await WaitFlagTrueAsync(manager, ["Response.WeightDone"], cancellationToken).ConfigureAwait(false);
                manager.SetVariable("Inspection.ScaleRequest", false);

                // 完成判决证据。
                manager.SetVariable("Inspection.DoneDecision", isNg ? "Ng" : "Continue");
                manager.SetVariable("Inspection.Done", true);
                await Task.Delay(GetStepDelay(), cancellationToken).ConfigureAwait(false);
                manager.SetVariable("Inspection.Done", false);
                if (isNg)
                {
                    SimulationLog.OpcUaScript(_logger, DeviceId, "NG box injected; skipped");
                    continue;
                }

                await Task.Delay(GetStepDelay(), cancellationToken).ConfigureAwait(false);

                // S2 路由请求 → 服务器回写 RoutingDone + Route。
                manager.SetVariable("Response.RoutingDone", false);
                manager.SetVariable("Inspection.RoutingBarcode", barcode);
                manager.SetVariable("Inspection.RoutingRequest", true);
                await WaitFlagTrueAsync(manager, ["Response.RoutingDone"], cancellationToken).ConfigureAwait(false);
                manager.SetVariable("Inspection.RoutingRequest", false);
                var committedRoute = ToText(manager.GetVariableValue("Response.RoutingRoute"));
                manager.SetVariable("Inspection.RoutingDoneRoute", committedRoute);
                manager.SetVariable("Inspection.RoutingDone", true);
                await Task.Delay(GetStepDelay(), cancellationToken).ConfigureAwait(false);
                manager.SetVariable("Inspection.RoutingDone", false);

                await Task.Delay(GetStepDelay(), cancellationToken).ConfigureAwait(false);

                // 桁架取箱 → PickTaskReady → PickAccepted → PickDone。
                manager.SetVariable("Response.PickTaskReady", false);
                manager.SetVariable("Inspection.PickBarcode", barcode);
                manager.SetVariable("Inspection.PickArea", committedRoute);
                manager.SetVariable("Inspection.PickRequest", true);
                await WaitFlagTrueAsync(manager, ["Response.PickTaskReady"], cancellationToken).ConfigureAwait(false);
                manager.SetVariable("Inspection.PickRequest", false);
                manager.SetVariable("Inspection.PickAccepted", true);
                await Task.Delay(GetStepDelay(), cancellationToken).ConfigureAwait(false);
                manager.SetVariable("Inspection.PickAccepted", false);
                manager.SetVariable("Inspection.PickDoneResult", "Ok");
                manager.SetVariable("Inspection.PickDone", true);
                await Task.Delay(GetStepDelay(), cancellationToken).ConfigureAwait(false);
                manager.SetVariable("Inspection.PickDone", false);

                await Task.Delay(GetStepDelay(), cancellationToken).ConfigureAwait(false);
                manager.SetVariable("Inspection.PlaceAccepted", true);
                await Task.Delay(GetStepDelay(), cancellationToken).ConfigureAwait(false);
                manager.SetVariable("Inspection.PlaceAccepted", false);
                manager.SetVariable("Inspection.PlaceDoneResult", "Ok");
                manager.SetVariable("Inspection.PlaceDone", true);
                await Task.Delay(GetStepDelay(), cancellationToken).ConfigureAwait(false);
                manager.SetVariable("Inspection.PlaceDone", false);
                SimulationLog.OpcUaScript(_logger, DeviceId, $"box {barcode} placed ({committedRoute})");
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception exception)
            {
                SimulationLog.OpcUaScript(_logger, DeviceId, $"box {barcode} error: {exception.Message}");
                return;
            }
        }
    }

    private async Task WaitFlagTrueAsync(
        SimulationNodeManager manager,
        string[] variables,
        CancellationToken cancellationToken)
    {
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (DateTime.UtcNow < deadline && !cancellationToken.IsCancellationRequested)
        {
            if (variables.Any(variable => manager.GetVariableValue(variable) is true))
            {
                return;
            }
            var stepDelay = GetStepDelay();
            var pollInterval = stepDelay < TimeSpan.FromMilliseconds(50) ? stepDelay : TimeSpan.FromMilliseconds(50);
            await Task.Delay(pollInterval, cancellationToken).ConfigureAwait(false);
        }
        SimulationLog.OpcUaScript(_logger, DeviceId, $"write-back {string.Join("/", variables)} 未置位，超时放行");
    }

    private static string ToText(object? value) => value as string ?? string.Empty;

    private static async Task<bool> WaitAsync(Func<bool> condition, TimeSpan poll, CancellationToken token)
    {
        var deadline = DateTime.UtcNow.AddSeconds(120);
        while (DateTime.UtcNow < deadline)
        {
            if (condition()) return true;
            await Task.Delay(50, token).ConfigureAwait(false);
        }

        return false;
    }

    private async Task WaitForReadyAsync(CancellationToken cancellationToken)
    {
        while (NodeManager is null && !cancellationToken.IsCancellationRequested)
        {
            await Task.Delay(100, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// PlcHandshake 剧本专用：等待第一个客户端会话建立后再起跑（避免剧本
    /// 在客户端订阅建立前起跑导致序号变化全部丢失），会话建立后再宽限 2 秒。
    /// </summary>
    private async Task WaitForClientSessionAsync(CancellationToken cancellationToken)
    {
        SimulationLog.OpcUaScript(_logger, DeviceId, "等待客户端会话（无超时，Ctrl+C 退出）");
        while (!cancellationToken.IsCancellationRequested)
        {
            int? sessionCount = null;
            try
            {
                sessionCount = ServerInternal?.SessionManager?.GetSessions()?.Count;
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                SimulationLog.OpcUaScript(_logger, DeviceId, $"会话探测异常：{exception.Message}");
            }
            if (sessionCount is > 0)
            {
                await Task.Delay(2000, cancellationToken).ConfigureAwait(false);
                SimulationLog.OpcUaScript(_logger, DeviceId, "检测到客户端会话，剧本起跑");
                return;
            }
            await Task.Delay(250, cancellationToken).ConfigureAwait(false);
        }
    }


}

/// <summary>
/// 模拟器 NodeManager：设备对象 + 可配置变量 + Command.Reset Method + Request.Seq 握手剧本。
/// </summary>
public sealed class SimulationNodeManager : CustomNodeManager2
{
    private const string DeviceObjectIdentifier = "Device";
    private const string ResetMethodIdentifier = "Command.Reset";

    private readonly Dictionary<string, BaseDataVariableState> _variables = new(StringComparer.Ordinal);
    private readonly Dictionary<string, BaseDataVariableState> _lookup = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, OpcUaQualityMode> _qualityModes = new(StringComparer.Ordinal);
    private readonly OpcUaDeviceSimulator _owner;

    public SimulationNodeManager(
        IServerInternal server,
        ApplicationConfiguration configuration,
        OpcUaDeviceSimulator owner)
        : base(server, configuration, owner.NamespaceUri)
    {
        _owner = owner;
    }

    public ushort Index => NamespaceIndex;

    private BaseObjectState? _deviceObject;

    /// <summary>读取变量当前值。</summary>
    public object? GetVariableValue(string identifier)
    {
        lock (Lock)
        {
            return TryGetVariableInternal(identifier, out var variable) ? variable.Value : null;
        }
    }

    /// <summary>读取变量当前 StatusCode。</summary>
    public StatusCode GetVariableStatusCode(string identifier)
    {
        lock (Lock)
        {
            return TryGetVariableInternal(identifier, out var variable) ? variable.StatusCode : StatusCodes.BadNodeIdUnknown;
        }
    }

    /// <summary>服务端地址空间内改值（触发 MonitoredItem 通知，应用当前质量注入模式；若类型不兼容则拒绝并保留原值）。</summary>
    public void SetVariable(string identifier, object value)
    {
        lock (Lock)
        {
            if (OpcUaDeviceSimulator.IsReservedNodeId(identifier))
            {
                throw new InvalidOperationException($"节点 {identifier} 为系统保留节点（Object/Method），无法作为变量写入。");
            }

            if (!TryGetVariableInternal(identifier, out var variable))
            {
                throw new InvalidOperationException($"点位 {identifier} 未声明，拒绝自动推断创建；请通过配置声明或携带明确 dataType 创建");
            }

            var targetType = ResolveNodeBuiltInType(variable);
            var converted = ConvertAndValidate(value, targetType, identifier);

            variable.Value = converted;
            variable.StatusCode = ResolveStatusCode(variable.NodeId.Identifier?.ToString() ?? identifier);
            variable.Timestamp = DateTime.UtcNow;
            variable.ClearChangeMasks(SystemContext, includeChildren: false);
        }
    }

    /// <summary>点位是否已在地址空间声明（在线设值路由用）。</summary>
    public bool ContainsVariable(string identifier)
    {
        lock (Lock)
        {
            return TryGetVariableInternal(identifier, out _);
        }
    }

    private bool TryGetVariableInternal(string identifier, [NotNullWhen(true)] out BaseDataVariableState? variable)
    {
        if (string.IsNullOrEmpty(identifier))
        {
            variable = null;
            return false;
        }

        if (_variables.TryGetValue(identifier, out variable))
        {
            return true;
        }

        if (_lookup.TryGetValue(identifier, out variable))
        {
            return true;
        }

        // 剥离可能携带的 ns=\d+;s= 前缀后重试
        var stripped = StripOpcUaNamespacePrefix(identifier);
        if (!string.Equals(stripped, identifier, StringComparison.Ordinal))
        {
            if (_variables.TryGetValue(stripped, out var vs1))
            {
                variable = vs1;
                return true;
            }
            if (_lookup.TryGetValue(stripped, out var vs2))
            {
                variable = vs2;
                return true;
            }
        }

        // 剥离双引号重试（西门子 S7-1500 符号双引号）
        if (identifier.Contains('"'))
        {
            var unquoted = string.Join(string.Empty, identifier.Split('"'));
            if (_variables.TryGetValue(unquoted, out var vu1))
            {
                variable = vu1;
                return true;
            }
            if (_lookup.TryGetValue(unquoted, out var vu2))
            {
                variable = vu2;
                return true;
            }
        }

        variable = null;
        return false;
    }

    private void IndexVariableAliases(string identifier, BaseDataVariableState variable)
    {
        _lookup[identifier] = variable;

        // 1. 去除西门子 S7-1500 符号双引号：例如 "\"任务交互\".\"A区命令发送\".\"PC发送命令请求\"" -> "任务交互.A区命令发送.PC发送命令请求"
        var cleanQuotes = string.Join(string.Empty, identifier.Split('"'));
        _lookup[cleanQuotes] = variable;

        // 2. 西门子 "任务交互" DB 块剥离短名：
        // 使得内部剧本和测试用例中的 "A区命令发送.PC发送命令请求" 能够精准匹配到现场西门子节点
        const string taskPrefix = @"""任务交互"".";
        if (identifier.StartsWith(taskPrefix, StringComparison.OrdinalIgnoreCase))
        {
            var sub = identifier.Substring(taskPrefix.Length);
            _lookup[sub] = variable;
            _lookup[string.Join(string.Empty, sub.Split('"'))] = variable;
        }
        else if (cleanQuotes.StartsWith("任务交互.", StringComparison.OrdinalIgnoreCase))
        {
            var sub = cleanQuotes.Substring("任务交互.".Length);
            _lookup[sub] = variable;
        }

        // 3. 西门子 "PLC状态变量" DB 块别名
        const string plcPrefix = @"""PLC状态变量"".";
        if (identifier.StartsWith(plcPrefix, StringComparison.OrdinalIgnoreCase))
        {
            var sub = identifier.Substring(plcPrefix.Length);
            var cleanSub = string.Join(string.Empty, sub.Split('"'));
            _lookup["PLC状态变量." + cleanSub] = variable;
            _lookup[cleanSub] = variable;

            // 若包含中间分组结构体，如 "读取B区变量.X轴当前坐标" -> 增加别名 "PLC状态变量.X轴当前坐标"
            if (cleanSub.StartsWith("读取B区变量.", StringComparison.OrdinalIgnoreCase))
            {
                var leaf = cleanSub.Substring("读取B区变量.".Length);
                _lookup["PLC状态变量." + leaf] = variable;
                _lookup[leaf] = variable;
            }
            else if (cleanSub.StartsWith("读取A区变量.", StringComparison.OrdinalIgnoreCase))
            {
                var leaf = cleanSub.Substring("读取A区变量.".Length);
                _lookup["PLC状态变量." + leaf] = variable;
                _lookup[leaf] = variable;
            }
        }
        else if (cleanQuotes.StartsWith("PLC状态变量.", StringComparison.OrdinalIgnoreCase))
        {
            var cleanSub = cleanQuotes.Substring("PLC状态变量.".Length);
            if (cleanSub.StartsWith("读取B区变量.", StringComparison.OrdinalIgnoreCase))
            {
                var leaf = cleanSub.Substring("读取B区变量.".Length);
                _lookup["PLC状态变量." + leaf] = variable;
                _lookup[leaf] = variable;
            }
            else if (cleanSub.StartsWith("读取A区变量.", StringComparison.OrdinalIgnoreCase))
            {
                var leaf = cleanSub.Substring("读取A区变量.".Length);
                _lookup["PLC状态变量." + leaf] = variable;
                _lookup[leaf] = variable;
            }
        }
    }

    private static BuiltInType ResolveNodeBuiltInType(BaseDataVariableState variable)
    {
        if (variable.DataType != null && variable.DataType.IdType == IdType.Numeric)
        {
            var rawId = Convert.ToInt32(variable.DataType.Identifier, CultureInfo.InvariantCulture);
            if (Enum.IsDefined(typeof(BuiltInType), rawId))
            {
                return (BuiltInType)rawId;
            }
        }
        return BuiltInType.Variant;
    }

    /// <summary>
    /// 根据目标 OPC UA 内建类型安全转换与校验。
    /// 若类型不兼容或越界（如 Int64 赋布尔），抛出 FormatException，确保非法赋值被彻底拒绝且不破坏原节点值。
    /// </summary>
    internal static object ConvertAndValidate(object value, BuiltInType targetType, string identifier)
    {
        if (targetType == BuiltInType.Variant)
        {
            return value;
        }

        try
        {
            switch (targetType)
            {
                case BuiltInType.Boolean:
                    return value switch
                    {
                        bool b => b,
                        string s when bool.TryParse(s, out var b) => b,
                        _ => throw new FormatException($"值 '{value}' 无法转换为 Boolean"),
                    };
                case BuiltInType.Byte:
                    return value switch
                    {
                        byte b => b,
                        sbyte or short or ushort or int or uint or long or ulong => Convert.ToByte(value, CultureInfo.InvariantCulture),
                        string s => byte.Parse(s, CultureInfo.InvariantCulture),
                        _ => throw new FormatException($"值 '{value}' 无法转换为 Byte"),
                    };
                case BuiltInType.SByte:
                    return value switch
                    {
                        sbyte sb => sb,
                        byte or short or ushort or int or uint or long or ulong => Convert.ToSByte(value, CultureInfo.InvariantCulture),
                        string s => sbyte.Parse(s, CultureInfo.InvariantCulture),
                        _ => throw new FormatException($"值 '{value}' 无法转换为 SByte"),
                    };
                case BuiltInType.Int16:
                    return value switch
                    {
                        short s => s,
                        byte or sbyte or ushort or int or uint or long or ulong => Convert.ToInt16(value, CultureInfo.InvariantCulture),
                        string s => short.Parse(s, CultureInfo.InvariantCulture),
                        _ => throw new FormatException($"值 '{value}' 无法转换为 Int16"),
                    };
                case BuiltInType.UInt16:
                    return value switch
                    {
                        ushort us => us,
                        byte or sbyte or short or int or uint or long or ulong => Convert.ToUInt16(value, CultureInfo.InvariantCulture),
                        string s => ushort.Parse(s, CultureInfo.InvariantCulture),
                        _ => throw new FormatException($"值 '{value}' 无法转换为 UInt16"),
                    };
                case BuiltInType.Int32:
                    return value switch
                    {
                        int i => i,
                        byte or sbyte or short or ushort or uint or long or ulong => Convert.ToInt32(value, CultureInfo.InvariantCulture),
                        string s => int.Parse(s, CultureInfo.InvariantCulture),
                        _ => throw new FormatException($"值 '{value}' 无法转换为 Int32"),
                    };
                case BuiltInType.UInt32:
                    return value switch
                    {
                        uint u => u,
                        byte or sbyte or short or ushort or int or long or ulong => Convert.ToUInt32(value, CultureInfo.InvariantCulture),
                        string s => uint.Parse(s, CultureInfo.InvariantCulture),
                        _ => throw new FormatException($"值 '{value}' 无法转换为 UInt32"),
                    };
                case BuiltInType.Int64:
                    return value switch
                    {
                        long l => l,
                        byte or sbyte or short or ushort or int or uint or ulong => Convert.ToInt64(value, CultureInfo.InvariantCulture),
                        string s => long.Parse(s, CultureInfo.InvariantCulture),
                        _ => throw new FormatException($"值 '{value}' 无法转换为 Int64"),
                    };
                case BuiltInType.UInt64:
                    return value switch
                    {
                        ulong ul => ul,
                        byte or sbyte or short or ushort or int or uint or long => Convert.ToUInt64(value, CultureInfo.InvariantCulture),
                        string s => ulong.Parse(s, CultureInfo.InvariantCulture),
                        _ => throw new FormatException($"值 '{value}' 无法转换为 UInt64"),
                    };
                case BuiltInType.Float:
                    return value switch
                    {
                        float f => f,
                        byte or sbyte or short or ushort or int or uint or long or ulong or double => Convert.ToSingle(value, CultureInfo.InvariantCulture),
                        string s => float.Parse(s, CultureInfo.InvariantCulture),
                        _ => throw new FormatException($"值 '{value}' 无法转换为 Float"),
                    };
                case BuiltInType.Double:
                    return value switch
                    {
                        double d => d,
                        byte or sbyte or short or ushort or int or uint or long or ulong or float => Convert.ToDouble(value, CultureInfo.InvariantCulture),
                        string s => double.Parse(s, CultureInfo.InvariantCulture),
                        _ => throw new FormatException($"值 '{value}' 无法转换为 Double"),
                    };
                case BuiltInType.String:
                    return value as string ?? value.ToString() ?? string.Empty;
                case BuiltInType.DateTime:
                    return value switch
                    {
                        DateTime dt => dt,
                        DateTimeOffset dto => dto.UtcDateTime,
                        string s => DateTime.Parse(s, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal),
                        _ => throw new FormatException($"值 '{value}' 无法转换为 DateTime"),
                    };
                default:
                    throw new NotSupportedException($"不支持的数据类型 {targetType}");
            }
        }
        catch (Exception ex) when (ex is not FormatException)
        {
            throw new FormatException($"点位 {identifier} 声明类型为 {targetType}，但赋值 '{value}' 不合法：{ex.Message}", ex);
        }
    }

    /// <summary>
    /// 确保变量存在：从明确的点位声明或带类型的创建请求挂载到地址空间。无法确定类型时保留未配置状态。
    /// </summary>
    public BaseDataVariableState EnsureVariable(
        string identifier,
        object? defaultValue = null,
        BuiltInType dataType = BuiltInType.Variant)
    {
        lock (Lock)
        {
            if (_variables.TryGetValue(identifier, out var existing))
            {
                return existing;
            }

            if (OpcUaDeviceSimulator.IsReservedNodeId(identifier))
            {
                throw new InvalidOperationException($"节点 {identifier} 为系统保留节点（Object/Method），无法作为变量挂载。");
            }

            var nodeId = new NodeId(identifier, NamespaceIndex);
            if (PredefinedNodes.TryGetValue(nodeId, out var predefinedNode) && predefinedNode is not BaseDataVariableState)
            {
                // 该节点已作为 MethodState 或其他非 Variable 节点存在，严禁覆盖！
                throw new InvalidOperationException($"节点 {identifier} 已作为 {predefinedNode.GetType().Name} 存在，无法作为变量挂载。");
            }

            if (_deviceObject is null)
            {
                throw new InvalidOperationException("地址空间尚未创建");
            }

            if (defaultValue is null && dataType == BuiltInType.Variant)
            {
                throw new InvalidOperationException($"点位 {identifier} 未指定明确类型，无法确定时保留未配置状态。");
            }

            var actualType = dataType != BuiltInType.Variant ? dataType : ResolveBuiltInType(defaultValue);
            var definition = new SimulatedOpcUaVariable(identifier, actualType, defaultValue, Writable: true);
            CreateVariable(_deviceObject, definition);
            if (_variables.TryGetValue(identifier, out var created))
            {
                AddPredefinedNode(SystemContext, created);
                return created;
            }

            throw new InvalidOperationException($"动态挂载点位 {identifier} 失败");
        }
    }

    protected override NodeHandle? GetManagerHandle(
        ServerSystemContext context,
        NodeId nodeId,
        IDictionary<NodeId, NodeState> cache)
    {
        return base.GetManagerHandle(context, nodeId, cache);
    }

    private static BuiltInType ResolveBuiltInType(object? value) =>
        value switch
        {
            bool => BuiltInType.Boolean,
            byte => BuiltInType.Byte,
            sbyte => BuiltInType.SByte,
            short => BuiltInType.Int16,
            ushort => BuiltInType.UInt16,
            int => BuiltInType.Int32,
            uint => BuiltInType.UInt32,
            long => BuiltInType.Int64,
            ulong => BuiltInType.UInt64,
            float => BuiltInType.Float,
            double => BuiltInType.Double,
            string => BuiltInType.String,
            DateTime => BuiltInType.DateTime,
            _ => BuiltInType.Double,
        };

    /// <summary>质量注入（单变量）：立即以注入的 StatusCode 触发一次通知；Good 清除。</summary>
    public void InjectQuality(string identifier, OpcUaQualityMode mode)
    {
        lock (Lock)
        {
            if (!_variables.TryGetValue(identifier, out var variable))
            {
                throw new KeyNotFoundException($"模拟地址空间不存在变量 {identifier}");
            }

            if (mode == OpcUaQualityMode.Good)
            {
                _qualityModes.Remove(identifier);
            }
            else
            {
                _qualityModes[identifier] = mode;
            }

            variable.StatusCode = ResolveStatusCode(identifier);
            variable.Timestamp = DateTime.UtcNow;
            variable.ClearChangeMasks(SystemContext, includeChildren: false);
        }
    }

    /// <summary>质量注入（全部变量）。</summary>
    public void InjectQualityForAll(OpcUaQualityMode mode)
    {
        lock (Lock)
        {
            foreach (var identifier in _variables.Keys.ToArray())
            {
                InjectQuality(identifier, mode);
            }
        }
    }

    public override void CreateAddressSpace(IDictionary<NodeId, IList<IReference>> externalReferences)
    {
        lock (Lock)
        {
            externalReferences[ObjectIds.ObjectsFolder] = new List<IReference>();

            var device = new BaseObjectState(null)
            {
                SymbolicName = "Device",
                ReferenceTypeId = ReferenceTypeIds.Organizes,
                TypeDefinitionId = ObjectTypeIds.BaseObjectType,
                NodeId = new NodeId(DeviceObjectIdentifier, NamespaceIndex),
                BrowseName = new QualifiedName(_owner.DeviceId, NamespaceIndex),
                DisplayName = new LocalizedText(_owner.DeviceId),
                EventNotifier = EventNotifiers.None,
            };
            _deviceObject = device;

            foreach (var definition in ResolveVariables())
            {
                CreateVariable(device, definition);
            }

            CreateResetMethod(device);

            // 注册 Profile 中声明的操作 Method（如 Conveyor.V1 的 Command.Start / Command.Stop / Command.Reset 等）
            if (DeviceProfileRegistry.TryResolve(_owner.Options.Script ?? string.Empty, out var opDescriptor) ||
                (_owner.Options.Script != null && !_owner.Options.Script.EndsWith(".V1", StringComparison.OrdinalIgnoreCase) &&
                 DeviceProfileRegistry.TryResolve(_owner.Options.Script + ".V1", out opDescriptor)))
            {
                foreach (var op in opDescriptor.Operations)
                {
                    if (string.Equals(op.Key, "Command.Reset", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(op.Key, "Reset", StringComparison.OrdinalIgnoreCase))
                    {
                        CreateOperationMethod(device, op.Key, () =>
                        {
                            if (_variables.TryGetValue("Status.Fault", out _)) SetVariable("Status.Fault", false);
                            if (_variables.TryGetValue("Status.Running", out _)) SetVariable("Status.Running", false);
                            return ServiceResult.Good;
                        });
                        continue;
                    }

                    if (string.Equals(op.Key, "Command.Start", StringComparison.OrdinalIgnoreCase))
                    {
                        CreateOperationMethod(device, op.Key, () =>
                        {
                            if (_variables.TryGetValue("Status.Running", out _)) SetVariable("Status.Running", true);
                            if (_variables.TryGetValue("Speed", out _)) SetVariable("Speed", 1.5);
                            return ServiceResult.Good;
                        });
                        continue;
                    }

                    if (string.Equals(op.Key, "Command.Stop", StringComparison.OrdinalIgnoreCase))
                    {
                        CreateOperationMethod(device, op.Key, () =>
                        {
                            if (_variables.TryGetValue("Status.Running", out _)) SetVariable("Status.Running", false);
                            if (_variables.TryGetValue("Speed", out _)) SetVariable("Speed", 0.0);
                            return ServiceResult.Good;
                        });
                        continue;
                    }

                    CreateOperationMethod(device, op.Key, () => ServiceResult.Good);
                }
            }

            // PLC-01 握手写回方法（R13）：DPS 的 5 个写回操作经 Method 触发，
            // 模拟 PLC 置位对应完成/就绪布尔标志。
            if (_variables.ContainsKey("Inspection.QrRequest"))
            {
                foreach (var (methodId, responseVariable) in new[]
                {
                    ("Command.WriteQrResult", "Response.QrDone"),
                    ("Command.WriteWeightResult", "Response.WeightDone"),
                    ("Command.WriteRoutingResult", "Response.RoutingDone"),
                    ("Command.WritePickTask", "Response.PickTaskReady"),
                    ("Command.WritePlaceTask", "Response.PlaceTaskReady"),
                })
                {
                    CreateOperationMethod(device, methodId, () =>
                    {
                        SetVariable(responseVariable, true);
                        return ServiceResult.Good;
                    });
                }
            }

            // ObjectsFolder --Organizes--> Device（外部引用，供 Browse/寻址可达）。
            externalReferences[ObjectIds.ObjectsFolder].Add(new ReferenceNode
            {
                ReferenceTypeId = ReferenceTypeIds.Organizes,
                IsInverse = false,
                TargetId = device.NodeId,
            });

            AddRootNotifier(device);
            AddPredefinedNode(SystemContext, device);
        }
    }

    /// <summary>解析变量声明：预置（GantryRobot.V1 / PalletizerRobot.V1 / Conveyor.V1 / PlcHandshake.V1 等）或配置覆盖初值。</summary>
    private List<SimulatedOpcUaVariable> ResolveVariables()
    {
        var variables = _owner.Options.Variables ?? ResolvePresetVariables(_owner.Options.Script);
        if (_owner.Options.ValueOverrides is not { Count: > 0 } overrides)
        {
            return variables.Where(v => !OpcUaDeviceSimulator.IsReservedNodeId(v.Identifier)).ToList();
        }

        var merged = new List<SimulatedOpcUaVariable>(variables.Count + overrides.Count);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var variable in variables)
        {
            if (OpcUaDeviceSimulator.IsReservedNodeId(variable.Identifier))
            {
                continue;
            }

            if (overrides.TryGetValue(variable.Identifier, out var value) && value is not null)
            {
                var converted = ConvertAndValidate(value, variable.DataType, variable.Identifier);
                merged.Add(variable with { InitialValue = converted });
            }
            else
            {
                merged.Add(variable);
            }
            seen.Add(variable.Identifier);
        }

        foreach (var (identifier, value) in overrides)
        {
            if (OpcUaDeviceSimulator.IsReservedNodeId(identifier))
            {
                // 系统保留节点（Object/Method）禁止作为变量挂载或覆盖
                continue;
            }

            if (!seen.Contains(identifier) && value is not null)
            {
                var builtInType = ResolveBuiltInType(value);
                merged.Add(new SimulatedOpcUaVariable(identifier, builtInType, value, Writable: true));
            }
        }

        return merged;
    }

    /// <summary>
    /// 根据预设名称解析内置变量列表：
    /// 1. 显式匹配专有握手 Profile (PlcHandshake / PalletizerRobot / GantryRobot)；
    /// 2. 通用 Profile 自动解析：对接 DeviceProfileRegistry (如 Conveyor.V1) 自动从描述符生成点位；
    /// 3. 若均未命中，安全回退到 GantryRobotPreset。
    /// </summary>
    internal static IReadOnlyList<SimulatedOpcUaVariable> ResolvePresetVariables(string? preset)
    {
        if (string.IsNullOrWhiteSpace(preset))
        {
            return GantryRobotPreset();
        }

        if (string.Equals(preset, "PlcHandshake", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(preset, PlcHandshakeProfile.ProfileId, StringComparison.OrdinalIgnoreCase))
        {
            return OpcUaDeviceSimulator.PlcHandshakeVariables();
        }

        if (string.Equals(preset, "PalletizerRobot", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(preset, PalletizerRobotProfile.ProfileId, StringComparison.OrdinalIgnoreCase))
        {
            return PalletizerRobotPreset();
        }

        if (string.Equals(preset, "GantryRobot", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(preset, GantryRobotProfile.ProfileId, StringComparison.OrdinalIgnoreCase))
        {
            return GantryRobotPreset();
        }

        // 尝试从全局 DeviceProfileRegistry 统一解析任意注册的 Profile (支持无版本或带 .V1 版本)
        if (DeviceProfileRegistry.TryResolve(preset, out var descriptor) ||
            (!preset.EndsWith(".V1", StringComparison.OrdinalIgnoreCase) &&
             DeviceProfileRegistry.TryResolve(preset + ".V1", out descriptor)))
        {
            return ResolveFromDescriptor(descriptor);
        }

        return GantryRobotPreset();
    }

    private static List<SimulatedOpcUaVariable> ResolveFromDescriptor(DeviceProfileDescriptor descriptor)
    {
        var list = new List<SimulatedOpcUaVariable>(descriptor.Points.Count);
        foreach (var point in descriptor.Points)
        {
            var writable = point.Access is DeviceAccess.WriteOnly or DeviceAccess.ReadWrite;
            var (builtInType, initialValue) = ResolveBuiltInTypeAndDefault(point.Type);
            list.Add(new SimulatedOpcUaVariable(point.Key, builtInType, initialValue, writable));
        }

        return list;
    }

    /// <summary>GantryRobot.V1 预置变量（点位对齐 GantryRobotProfile，文档 #5.1/#55）。</summary>
    internal static IReadOnlyList<SimulatedOpcUaVariable> GantryRobotPreset() =>
    [
        new SimulatedOpcUaVariable("Status.Ready", BuiltInType.Boolean, true, Writable: false),
        new SimulatedOpcUaVariable("Status.Running", BuiltInType.Boolean, false, Writable: false),
        new SimulatedOpcUaVariable("Status.Fault", BuiltInType.Boolean, false, Writable: false),
        new SimulatedOpcUaVariable("Status.AutoMode", BuiltInType.Boolean, true, Writable: false),
        new SimulatedOpcUaVariable(OpcUaDeviceSimulator.RequestSeqIdentifier, BuiltInType.UInt32, 0u, Writable: true),
        new SimulatedOpcUaVariable("Response.AcceptedSeq", BuiltInType.UInt32, 0u, Writable: false),
        new SimulatedOpcUaVariable("Response.RejectedSeq", BuiltInType.UInt32, 0u, Writable: false),
        new SimulatedOpcUaVariable("Execution.DoneSeq", BuiltInType.UInt32, 0u, Writable: false),
        new SimulatedOpcUaVariable("Position.X", BuiltInType.Double, 0d, Writable: false),
        new SimulatedOpcUaVariable("Position.Y", BuiltInType.Double, 0d, Writable: false),
        new SimulatedOpcUaVariable("Position.Z", BuiltInType.Double, 0d, Writable: false),
        new SimulatedOpcUaVariable("Position.R", BuiltInType.Double, 0d, Writable: false),
    ];

    /// <summary>PalletizerRobot.V1 预置变量（点位对齐 PalletizerRobotProfile，基于《码垛机信号交互V1.2》）。</summary>

    internal static string StripOpcUaNamespacePrefix(string rawNodeId)
    {
        if (string.IsNullOrWhiteSpace(rawNodeId))
        {
            return string.Empty;
        }

        if (rawNodeId.StartsWith("ns=", StringComparison.OrdinalIgnoreCase))
        {
            var idx = rawNodeId.IndexOf(";s=", StringComparison.OrdinalIgnoreCase);
            if (idx >= 0 && idx + 3 < rawNodeId.Length)
            {
                return rawNodeId.Substring(idx + 3);
            }
        }

        return rawNodeId;
    }
    internal static IReadOnlyList<SimulatedOpcUaVariable> PalletizerRobotPreset()
    {
        var list = new List<SimulatedOpcUaVariable>();
        foreach (var point in PalletizerRobotProfile.Descriptor.Points)
        {
            if (!PalletizerRobotProfile.DefaultOpcUaNodeIds.TryGetValue(point.Key, out var rawNodeId))
            {
                continue;
            }

            var identifier = StripOpcUaNamespacePrefix(rawNodeId);

            var writable = point.Access is DeviceAccess.WriteOnly or DeviceAccess.ReadWrite;
            var (builtInType, initialValue) = ResolveBuiltInTypeAndDefault(point.Type);
            list.Add(new SimulatedOpcUaVariable(identifier, builtInType, initialValue, writable));
        }

        return list;
    }

    private static (BuiltInType Type, object DefaultValue) ResolveBuiltInTypeAndDefault(Type type)
    {
        if (type == typeof(bool)) return (BuiltInType.Boolean, false);
        if (type == typeof(short)) return (BuiltInType.Int16, (short)0);
        if (type == typeof(int)) return (BuiltInType.Int32, 0);
        if (type == typeof(float)) return (BuiltInType.Float, 0.0f);
        if (type == typeof(double)) return (BuiltInType.Double, 0.0);
        if (type == typeof(string)) return (BuiltInType.String, string.Empty);
        if (type == typeof(bool[])) return (BuiltInType.Boolean, new bool[101]);
        if (type == typeof(int[])) return (BuiltInType.Int32, new int[21]);
        if (type == typeof(string[])) return (BuiltInType.String, new string[21]);
        return (BuiltInType.String, string.Empty);
    }

    private void CreateVariable(BaseObjectState parent, SimulatedOpcUaVariable definition)
    {
        var isArray = definition.InitialValue is Array;
        var variable = new BaseDataVariableState(parent)
        {
            ReferenceTypeId = ReferenceTypes.HasComponent,
            TypeDefinitionId = VariableTypeIds.BaseDataVariableType,
            NodeId = new NodeId(definition.Identifier, NamespaceIndex),
            BrowseName = new QualifiedName(definition.Identifier, NamespaceIndex),
            DisplayName = new LocalizedText(definition.Identifier),
            DataType = new NodeId((uint)definition.DataType),
            ValueRank = isArray ? ValueRanks.OneDimension : ValueRanks.Scalar,
            AccessLevel = definition.Writable ? AccessLevels.CurrentReadOrWrite : AccessLevels.CurrentRead,
            UserAccessLevel = definition.Writable ? AccessLevels.CurrentReadOrWrite : AccessLevels.CurrentRead,
            Historizing = false,
            StatusCode = StatusCodes.Good,
            Timestamp = DateTime.UtcNow,
            Value = definition.InitialValue,
        };
        parent.AddChild(variable);
        _variables[definition.Identifier] = variable;
        IndexVariableAliases(definition.Identifier, variable);
    }

    private void CreateResetMethod(BaseObjectState parent)
    {
        var reset = new MethodState(parent)
        {
            SymbolicName = "Reset",
            ReferenceTypeId = ReferenceTypes.HasComponent,
            NodeId = new NodeId(ResetMethodIdentifier, NamespaceIndex),
            BrowseName = new QualifiedName(ResetMethodIdentifier, NamespaceIndex),
            DisplayName = new LocalizedText(ResetMethodIdentifier),
            Executable = true,
            UserExecutable = true,
        };
        reset.OnCallMethod = (context, method, inputs, outputs) =>
        {
            // Command.Reset：清除故障并复位执行状态（GantryRobotProfile.Command.Reset）。
            if (_variables.TryGetValue("Status.Fault", out var fault))
            {
                SetVariable("Status.Fault", false);
            }

            if (_variables.TryGetValue("Response.RejectedSeq", out var rejected))
            {
                SetVariable("Response.RejectedSeq", 0u);
            }

            if (_variables.TryGetValue("Status.Running", out var running))
            {
                SetVariable("Status.Running", false);
            }

            return ServiceResult.Good;
        };
        parent.AddChild(reset);
    }

    /// <summary>镜像握手：把请求变量当前值写入响应变量（模拟 PLC 应答时序）。</summary>
    private void CreateMirrorMethod(BaseObjectState parent, string identifier, string requestVariable, string responseVariable)
    {
        var method = new MethodState(parent)
        {
            SymbolicName = identifier,
            ReferenceTypeId = ReferenceTypes.HasComponent,
            NodeId = new NodeId(identifier, NamespaceIndex),
            BrowseName = new QualifiedName(identifier, NamespaceIndex),
            DisplayName = new LocalizedText(identifier),
            Executable = true,
            UserExecutable = true,
        };
        method.OnCallMethod = (context, method, inputs, outputs) =>
        {
            if (_variables.TryGetValue(requestVariable, out var request) && request.Value is not null)
            {
                SetVariable(responseVariable, request.Value);
            }

            return ServiceResult.Good;
        };
        parent.AddChild(method);
    }

    private void CreateOperationMethod(BaseObjectState parent, string identifier, Func<ServiceResult> onCall)
    {
        var method = new MethodState(parent)
        {
            SymbolicName = identifier,
            ReferenceTypeId = ReferenceTypes.HasComponent,
            NodeId = new NodeId(identifier, NamespaceIndex),
            BrowseName = new QualifiedName(identifier, NamespaceIndex),
            DisplayName = new LocalizedText(identifier),
            Executable = true,
            UserExecutable = true,
        };
        method.OnCallMethod = (context, method, inputs, outputs) => onCall();
        parent.AddChild(method);
    }

    private StatusCode ResolveStatusCode(string identifier) =>
        _qualityModes.TryGetValue(identifier, out var mode)
            ? mode switch
            {
                OpcUaQualityMode.Uncertain => StatusCodes.UncertainLastUsableValue,
                OpcUaQualityMode.Bad => StatusCodes.BadDeviceFailure,
                _ => StatusCodes.Good,
            }
            : StatusCodes.Good;
}
