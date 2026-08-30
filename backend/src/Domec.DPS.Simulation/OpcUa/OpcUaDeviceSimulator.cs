using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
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

    private readonly OpcUaDeviceSimulatorOptions _options;
    private readonly ILogger _logger;
    private readonly bool _ownsPkiRoot;
    private readonly CancellationTokenSource _cts = new();
    private ApplicationConfiguration? _configuration;
    private ApplicationInstance? _instance;
    private Task? _scriptTask;
    private int _disposed;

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

    /// <summary>地址空间 NodeManager（变量读写/质量注入入口）。</summary>
    public SimulationNodeManager? NodeManager { get; private set; }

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

    /// <summary>质量注入：后续 SetVariable 与握手剧本均以注入的 StatusCode 通知（Good 清除）。</summary>
    public void InjectQuality(string identifier, OpcUaQualityMode mode) =>
        (NodeManager ?? throw new InvalidOperationException("模拟器尚未启动")).InjectQuality(identifier, mode);

    /// <summary>质量注入（全部变量）。</summary>
    public void InjectQualityForAll(OpcUaQualityMode mode) =>
        (NodeManager ?? throw new InvalidOperationException("模拟器尚未启动")).InjectQualityForAll(mode);

    /// <summary>停止 Server（模拟设备断电，端口停止监听）。</summary>
    public async Task StopAsync()
    {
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

    /// <summary>重启 Server：复用同一端口与 PKI（同一证书），模拟设备断电重启。</summary>
    public async Task RestartAsync()
    {
        await StopAsync().ConfigureAwait(false);
        await StartAsync(CancellationToken.None).ConfigureAwait(false);
    }

    private async Task StartAsync(CancellationToken cancellationToken)
    {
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
        _scriptTask = Task.Run(
            string.Equals(_options.Script, "PlcHandshake", StringComparison.Ordinal)
                ? PlcHandshakeScriptLoopAsync
                : RequestSeqScriptLoopAsync,
            CancellationToken.None);
        SimulationLog.OpcUaStarted(_logger, DeviceId, EndpointUrl, NamespaceUri, NamespaceIndex);
    }

    /// <summary>
    /// Request.Seq 握手剧本（轮询实现）：客户端写 Seq → AcceptedSeq 跟随 + Running=true →
    /// 延迟 ExecutionDelayMs 后 DoneSeq 追平 + Running=false（文档 #5.1 请求/响应/执行序号握手）。
    /// </summary>
    private async Task RequestSeqScriptLoopAsync()
    {
        var lastSequence = 0u;
        while (!_cts.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(TimeSpan.FromMilliseconds(50), _cts.Token).ConfigureAwait(false);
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
                await Task.Delay(TimeSpan.FromMilliseconds(_options.ExecutionDelayMs), _cts.Token).ConfigureAwait(false);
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

        _cts.Cancel();
        if (_scriptTask is not null)
        {
            await _scriptTask.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }

        await StopAsync().ConfigureAwait(false);
        _cts.Dispose();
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
        new("Inspection.QrReqSeq", BuiltInType.Int64, 0L, Writable: true),
        new("Inspection.ScaleReqSeq", BuiltInType.Int64, 0L, Writable: true),
        new("Inspection.ScaleBarcode", BuiltInType.String, string.Empty, Writable: true),
        new("Inspection.DoneSeq", BuiltInType.Int64, 0L, Writable: true),
        new("Inspection.DoneDecision", BuiltInType.String, string.Empty, Writable: true),
        new("Inspection.RoutingReqSeq", BuiltInType.Int64, 0L, Writable: true),
        new("Inspection.RoutingBarcode", BuiltInType.String, string.Empty, Writable: true),
        new("Inspection.RoutingDoneSeq", BuiltInType.Int64, 0L, Writable: true),
        new("Inspection.RoutingDoneRoute", BuiltInType.String, string.Empty, Writable: true),
        new("Inspection.PickReqSeq", BuiltInType.Int64, 0L, Writable: true),
        new("Inspection.PickBarcode", BuiltInType.String, string.Empty, Writable: true),
        new("Inspection.PickArea", BuiltInType.String, string.Empty, Writable: true),
        new("Inspection.PickAcceptedSeq", BuiltInType.Int64, 0L, Writable: true),
        new("Inspection.PickDoneSeq", BuiltInType.Int64, 0L, Writable: true),
        new("Inspection.PickDoneResult", BuiltInType.String, string.Empty, Writable: true),
        new("Inspection.PlaceAcceptedSeq", BuiltInType.Int64, 0L, Writable: true),
        new("Inspection.PlaceDoneSeq", BuiltInType.Int64, 0L, Writable: true),
        new("Inspection.PlaceDoneResult", BuiltInType.String, string.Empty, Writable: true),
        new("Response.QrBarcode", BuiltInType.String, string.Empty, Writable: true),
        new("Response.QrRejectReason", BuiltInType.String, string.Empty, Writable: true),
        new("Response.QrResultSeq", BuiltInType.Int64, 0L, Writable: true),
        new("Response.WeightDecision", BuiltInType.String, string.Empty, Writable: true),
        new("Response.WeightReason", BuiltInType.String, string.Empty, Writable: true),
        new("Response.WeightResultSeq", BuiltInType.Int64, 0L, Writable: true),
        new("Response.RoutingBarcode", BuiltInType.String, string.Empty, Writable: true),
        new("Response.RoutingRejectReason", BuiltInType.String, string.Empty, Writable: true),
        new("Response.RoutingResultSeq", BuiltInType.Int64, 0L, Writable: true),
        new("Response.RoutingRoute", BuiltInType.String, string.Empty, Writable: true),
        new("Response.PickTaskSeq", BuiltInType.Int64, 0L, Writable: true),
        new("Response.PickTaskBarcode", BuiltInType.String, string.Empty, Writable: true),
        new("Response.PickTaskArea", BuiltInType.String, string.Empty, Writable: true),
        new("Response.PlaceTaskSeq", BuiltInType.Int64, 0L, Writable: true),
        new("Response.PlaceTaskStationId", BuiltInType.String, string.Empty, Writable: true),
        new("Response.PlaceTaskRoute", BuiltInType.String, string.Empty, Writable: true),
        new("Response.PlaceTaskPlacement", BuiltInType.Int64, 0L, Writable: true),
    ];

    /// <summary>
    /// 产线来箱状态机（R13）：PLC 侧只推进握手时序，不产生任何业务判定。
    /// 每箱：QrReqSeq++ → 等 QrResultSeq 写回 → ScaleReqSeq++ → 等 WeightResultSeq →
    /// DoneSeq++(=WeightDecision) → RoutingReqSeq++ → 等 RoutingRoute → RoutingDoneSeq++ →
    /// PickReqSeq++ → 等 PickTaskSeq → PickAcceptedSeq++ → PickDoneSeq++(Ok) →
    /// 等 PlaceTaskSeq → PlaceAcceptedSeq++ → PlaceDoneSeq++(Ok) → 下一箱。
    /// </summary>
    private async Task PlcHandshakeScriptLoopAsync()
    {
        var boxTotal = Math.Max(1, _options.BoxCount);
        var ngEvery = Math.Max(0, _options.NgEvery);
        var stepDelay = TimeSpan.FromMilliseconds(Math.Max(50, _options.ExecutionDelayMs));
        var qrSeq = 0L;
        var scaleSeq = 0L;
        var doneSeq = 0L;
        var routingReqSeq = 0L;
        var routingDoneSeq = 0L;
        var pickReqSeq = 0L;
        var pickAcceptedSeq = 0L;
        var pickDoneSeq = 0L;
        var placeAcceptedSeq = 0L;
        var placeDoneSeq = 0L;

        await WaitForReadyAsync().ConfigureAwait(false);

        for (var box = 1; box <= boxTotal && !_cts.IsCancellationRequested; box++)
        {
            var barcode = $"BOX-SIM-{box:D4}";
            var isNg = ngEvery > 0 && box % ngEvery == 0;
            try
            {
                var manager = NodeManager ?? throw new InvalidOperationException("simulator not started");

                manager.SetVariable("Inspection.QrReqSeq", ++qrSeq);

                if (!await WaitAsync(
                        () => ToSeq(manager.GetVariableValue("Response.QrResultSeq")) >= qrSeq &&
                            !string.IsNullOrWhiteSpace(ToText(manager.GetVariableValue("Response.QrBarcode"))),
                        stepDelay, _cts.Token).ConfigureAwait(false))
                {
                    return;
                }
                await Task.Delay(stepDelay, _cts.Token).ConfigureAwait(false);

                manager.SetVariable("Inspection.ScaleReqSeq", ++scaleSeq);
                manager.SetVariable("Inspection.ScaleBarcode", barcode);

                if (!await WaitAsync(
                        () => ToSeq(manager.GetVariableValue("Response.WeightResultSeq")) >= scaleSeq &&
                            !string.IsNullOrWhiteSpace(ToText(manager.GetVariableValue("Response.WeightDecision"))),
                        stepDelay, _cts.Token).ConfigureAwait(false))
                {
                    return;
                }

                var decision = ToText(manager.GetVariableValue("Response.WeightDecision"));
                if (string.IsNullOrWhiteSpace(decision)) decision = "Continue";
                await Task.Delay(stepDelay, _cts.Token).ConfigureAwait(false);
                manager.SetVariable("Inspection.DoneSeq", ++doneSeq);
                manager.SetVariable("Inspection.DoneDecision", isNg ? "Ng" : decision);

                if (isNg)
                {
                    SimulationLog.OpcUaScript(_logger, DeviceId, $"NG box {barcode} injected; skipped");
                    continue;
                }

                await Task.Delay(stepDelay, _cts.Token).ConfigureAwait(false);
                manager.SetVariable("Inspection.RoutingReqSeq", ++routingReqSeq);
                manager.SetVariable("Inspection.RoutingBarcode", barcode);

                if (!await WaitAsync(
                        () => ToSeq(manager.GetVariableValue("Response.RoutingResultSeq")) >= routingReqSeq &&
                            !string.IsNullOrWhiteSpace(ToText(manager.GetVariableValue("Response.RoutingRoute"))),
                        stepDelay, _cts.Token).ConfigureAwait(false))
                {
                    return;
                }
                var route = ToText(manager.GetVariableValue("Response.RoutingRoute"));
                if (string.IsNullOrWhiteSpace(route)) route = "Upper";

                await Task.Delay(stepDelay, _cts.Token).ConfigureAwait(false);
                manager.SetVariable("Inspection.RoutingDoneSeq", ++routingDoneSeq);
                manager.SetVariable("Inspection.RoutingDoneRoute", route);

                await Task.Delay(stepDelay, _cts.Token).ConfigureAwait(false);
                manager.SetVariable("Inspection.PickReqSeq", ++pickReqSeq);
                manager.SetVariable("Inspection.PickBarcode", barcode);
                manager.SetVariable("Inspection.PickArea", route);

                if (!await WaitAsync(
                        () => ToSeq(manager.GetVariableValue("Response.PickTaskSeq")) >= pickReqSeq,
                        stepDelay, _cts.Token).ConfigureAwait(false))
                {
                    return;
                }
                await Task.Delay(stepDelay, _cts.Token).ConfigureAwait(false);
                manager.SetVariable("Inspection.PickAcceptedSeq", ++pickAcceptedSeq);
                await Task.Delay(stepDelay, _cts.Token).ConfigureAwait(false);
                manager.SetVariable("Inspection.PickDoneSeq", ++pickDoneSeq);
                manager.SetVariable("Inspection.PickDoneResult", "Ok");

                if (!await WaitAsync(
                        () => ToSeq(manager.GetVariableValue("Response.PlaceTaskSeq")) >= pickReqSeq,
                        stepDelay, _cts.Token).ConfigureAwait(false))
                {
                    return;
                }
                await Task.Delay(stepDelay, _cts.Token).ConfigureAwait(false);
                manager.SetVariable("Inspection.PlaceAcceptedSeq", ++placeAcceptedSeq);
                await Task.Delay(stepDelay, _cts.Token).ConfigureAwait(false);
                manager.SetVariable("Inspection.PlaceDoneSeq", ++placeDoneSeq);
                manager.SetVariable("Inspection.PlaceDoneResult", "Ok");
                SimulationLog.OpcUaScript(_logger, DeviceId, $"box {barcode} placed ({route})");
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception exception)
            {
                SimulationLog.OpcUaScript(_logger, DeviceId, $"box {barcode} state machine error: {exception.Message}");
                return;
            }
        }
    }

    private static long ToSeq(object? value) =>
        value switch
        {
            long l => l,
            int i => i,
            uint u => u,
            short s => s,
            ushort us => us,
            _ => 0L,
        };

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

    private async Task WaitForReadyAsync()
    {
        while (NodeManager is null && !_cts.IsCancellationRequested)
        {
            await Task.Delay(100, _cts.Token).ConfigureAwait(false);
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

    /// <summary>读取变量当前值。</summary>
    public object? GetVariableValue(string identifier)
    {
        lock (Lock)
        {
            return _variables.TryGetValue(identifier, out var variable) ? variable.Value : null;
        }
    }

    /// <summary>读取变量当前 StatusCode。</summary>
    public StatusCode GetVariableStatusCode(string identifier)
    {
        lock (Lock)
        {
            return _variables.TryGetValue(identifier, out var variable) ? variable.StatusCode : StatusCodes.BadNodeIdUnknown;
        }
    }

    /// <summary>服务端地址空间内改值（触发 MonitoredItem 通知，应用当前质量注入模式）。</summary>
    public void SetVariable(string identifier, object value)
    {
        lock (Lock)
        {
            if (!_variables.TryGetValue(identifier, out var variable))
            {
                throw new KeyNotFoundException($"模拟地址空间不存在变量 {identifier}");
            }

            variable.Value = value;
            variable.StatusCode = ResolveStatusCode(identifier);
            variable.Timestamp = DateTime.UtcNow;
            variable.ClearChangeMasks(SystemContext, includeChildren: false);
        }
    }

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

            foreach (var definition in ResolveVariables())
            {
                CreateVariable(device, definition);
            }

            CreateResetMethod(device);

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

    /// <summary>解析变量声明：预置（GantryRobot.V1）或配置覆盖初值。</summary>
    private IReadOnlyList<SimulatedOpcUaVariable> ResolveVariables()
    {
        var variables = _owner.Options.Variables ?? GantryRobotPreset();
        if (_owner.Options.ValueOverrides is not { Count: > 0 } overrides)
        {
            return variables;
        }

        var merged = new List<SimulatedOpcUaVariable>(variables.Count);
        foreach (var variable in variables)
        {
            if (overrides.TryGetValue(variable.Identifier, out var value))
            {
                merged.Add(variable with { InitialValue = value });
            }
            else
            {
                merged.Add(variable);
            }
        }

        return merged;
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

    private void CreateVariable(BaseObjectState parent, SimulatedOpcUaVariable definition)
    {
        var variable = new BaseDataVariableState(parent)
        {
            ReferenceTypeId = ReferenceTypes.HasComponent,
            TypeDefinitionId = VariableTypeIds.BaseDataVariableType,
            NodeId = new NodeId(definition.Identifier, NamespaceIndex),
            BrowseName = new QualifiedName(definition.Identifier, NamespaceIndex),
            DisplayName = new LocalizedText(definition.Identifier),
            DataType = new NodeId((uint)definition.DataType),
            ValueRank = ValueRanks.Scalar,
            AccessLevel = definition.Writable ? AccessLevels.CurrentReadOrWrite : AccessLevels.CurrentRead,
            UserAccessLevel = definition.Writable ? AccessLevels.CurrentReadOrWrite : AccessLevels.CurrentRead,
            Historizing = false,
            StatusCode = StatusCodes.Good,
            Timestamp = DateTime.UtcNow,
            Value = definition.InitialValue,
        };
        parent.AddChild(variable);
        _variables[definition.Identifier] = variable;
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
