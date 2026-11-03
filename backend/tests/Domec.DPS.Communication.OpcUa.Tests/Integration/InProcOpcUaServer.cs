using System.Net;
using System.Net.Sockets;
using Opc.Ua;
using Opc.Ua.Configuration;
using Opc.Ua.Server;
using SecurityPolicies = Opc.Ua.SecurityPolicies;

namespace Domec.DPS.Communication.OpcUa.Tests.Integration;

/// <summary>
/// in-proc OPC UA 测试服务器（同一 SDK 的 Server 侧，随机端口）：
/// 提供 Domec.Ready/Counter/Position/Message 变量 + Domec.Reset 方法（入参 UInt32 → 写 Counter）。
/// 默认同时暴露 None 与 Basic256Sha256 端点（验证客户端拒绝 None、选择安全基线）；
/// 服务端同样不自动信任未知证书，用于覆盖"未知证书拒绝"路径（文档 #46/#58.2）。
/// </summary>
public sealed class InProcOpcUaServer : IAsyncLifetime
{
    public const string NamespaceUri = "http://domec.local/DPS/OpcUaTests";
    public const string DeviceObjectIdentifier = "Domec.Device";
    public const string ReadyIdentifier = "Domec.Ready";
    public const string CounterIdentifier = "Domec.Counter";
    public const string PositionIdentifier = "Domec.Position";
    public const string MessageIdentifier = "Domec.Message";
    public const string ResetMethodIdentifier = "Domec.Reset";

    private readonly bool _nonePolicyOnly;
    private StandardServer? _server;

    public InProcOpcUaServer(bool nonePolicyOnly = false)
    {
        _nonePolicyOnly = nonePolicyOnly;
        Port = FindFreePort();
        PkiRoot = Path.Combine(Path.GetTempPath(), $"dps-opcua-server-{Guid.NewGuid():N}");
    }

    public int Port { get; private set; }

    public string PkiRoot { get; }

    public string EndpointUrl => $"opc.tcp://127.0.0.1:{Port}/";

    public int ActiveSessionCount => _server?.CurrentInstance?.SessionManager?.GetSessions().Count ?? 0;

    public TestNodeManager? NodeManager { get; private set; }

    public async Task InitializeAsync() => await StartAsync(CancellationToken.None).ConfigureAwait(false);

    public async Task DisposeAsync()
    {
        await StopAsync().ConfigureAwait(false);
        TryDeleteDirectory(PkiRoot);
    }

    /// <summary>重启服务器：复用同一端口与 PKI（同一证书），模拟设备断电重启。</summary>
    public async Task RestartAsync()
    {
        await StopAsync().ConfigureAwait(false);
        await StartAsync(CancellationToken.None).ConfigureAwait(false);
    }

    /// <summary>把客户端应用证书（own 目录 der）显式放入服务端 trusted 目录——模拟运维手工信任签署。</summary>
    public void TrustClientCertificate(string clientPkiRoot)
    {
        var clientOwnCerts = Path.Combine(clientPkiRoot, "own", "certs");
        if (!Directory.Exists(clientOwnCerts))
        {
            throw new DirectoryNotFoundException($"客户端自有证书目录不存在：{clientOwnCerts}");
        }

        var serverTrusted = Path.Combine(PkiRoot, "trusted", "certs");
        Directory.CreateDirectory(serverTrusted);
        foreach (var certificateFile in Directory.EnumerateFiles(clientOwnCerts, "*.der"))
        {
            File.Copy(certificateFile, Path.Combine(serverTrusted, Path.GetFileName(certificateFile)), true);
        }
    }

    /// <summary>把服务端应用证书显式放入客户端 trusted 目录——模拟运维手工信任签署。</summary>
    public void TrustServerCertificateIn(string clientPkiRoot)
    {
        var configuration = _configuration ?? throw new InvalidOperationException("服务器尚未启动");
        var certificate = configuration.SecurityConfiguration.ApplicationCertificate.Certificate
            ?? throw new InvalidOperationException("服务器应用证书不可用");
        var clientTrusted = Path.Combine(clientPkiRoot, "trusted", "certs");
        Directory.CreateDirectory(clientTrusted);
        File.WriteAllBytes(
            Path.Combine(clientTrusted, $"{certificate.Thumbprint}.der"),
            certificate.RawData);
    }

    /// <summary>服务端地址空间内直接改值（触发 MonitoredItem 通知）。</summary>
    public void SetVariable(string identifier, object value) =>
        (NodeManager ?? throw new InvalidOperationException("服务器尚未启动")).SetVariable(identifier, value);

    private ApplicationConfiguration? _configuration;

    private ApplicationInstance? _instance;
    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        for (var attempt = 1; attempt <= 5; attempt++)
        {
            try
            {
                await StartCoreAsync(cancellationToken).ConfigureAwait(false);
                return;
            }
            catch (Exception ex) when (attempt < 5 && IsSocketBindConflict(ex))
            {
                await StopAsync().ConfigureAwait(false);
                Port = FindFreePort();
                await Task.Delay(100 * attempt, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private static bool IsSocketBindConflict(Exception ex)
    {
        for (var cur = ex; cur != null; cur = cur.InnerException)
        {
            if (cur is SocketException se && (se.SocketErrorCode == SocketError.AddressAlreadyInUse || se.SocketErrorCode == SocketError.AccessDenied))
            {
                return true;
            }
            if (cur.Message.Contains("Socket", StringComparison.OrdinalIgnoreCase) ||
                cur.Message.Contains("bind", StringComparison.OrdinalIgnoreCase) ||
                cur.Message.Contains("address", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }

    private async Task StartCoreAsync(CancellationToken cancellationToken)
    {
        var configuration = new ApplicationConfiguration
        {
            ApplicationName = "Domec.DPS.TestServer",
            ApplicationUri = $"urn:localhost:dps:testserver:{Port}",
            ApplicationType = ApplicationType.Server,
            ServerConfiguration = new ServerConfiguration
            {
                BaseAddresses = { EndpointUrl },
                SecurityPolicies = _nonePolicyOnly
                    ? new ServerSecurityPolicyCollection
                    {
                        new ServerSecurityPolicy
                        {
                            SecurityMode = MessageSecurityMode.None,
                            SecurityPolicyUri = SecurityPolicies.None,
                        },
                    }
                    : new ServerSecurityPolicyCollection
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
                    SubjectName = $"CN=Domec.DPS.TestServer, O=Domec, DC=port{Port}",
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
                // 服务端同样禁止自动信任未知客户端证书（文档 #46）。
                AutoAcceptUntrustedCertificates = false,
                RejectSHA1SignedCertificates = true,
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

        var server = new TestStandardServer(this);
        await instance.StartAsync(server).ConfigureAwait(false);

        _configuration = configuration;
        _server = server;
        _instance = instance;
    }

        public async Task StopAsync()
    {
        if (_instance is not null)
        {
            if (_server?.CurrentInstance?.SessionManager is { } sessionManager)
            {
                foreach (var s in sessionManager.GetSessions())
                {
                    try { s.Close(); } catch { }
                }
            }
            await _instance.StopAsync().ConfigureAwait(false);
            _instance = null;
            _server = null;
            NodeManager = null;
            // 等待监听端口完全释放，保证 Restart 可立即重绑同端口。
            await Task.Delay(200, CancellationToken.None).ConfigureAwait(false);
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

    private sealed class TestStandardServer : StandardServer
    {
        private readonly InProcOpcUaServer _owner;

        public TestStandardServer(InProcOpcUaServer owner) => _owner = owner;

        protected override MasterNodeManager CreateMasterNodeManager(
            IServerInternal server,
            ApplicationConfiguration configuration)
        {
            var nodeManager = new TestNodeManager(server, configuration);
            _owner.NodeManager = nodeManager;
            return new MasterNodeManager(server, configuration, "DomecTest", [nodeManager]);
        }
    }
}

/// <summary>极简 NodeManager：一个 Device 对象 + 4 个可读写变量 + 1 个 Method（文档 #58.2 in-proc 对端）。</summary>
public sealed class TestNodeManager : CustomNodeManager2
{
    private readonly Dictionary<string, BaseDataVariableState> _variables = new(StringComparer.Ordinal);

    public TestNodeManager(IServerInternal server, ApplicationConfiguration configuration)
        : base(server, configuration, InProcOpcUaServer.NamespaceUri)
    {
    }

    public ushort Index => NamespaceIndex;

    public void SetVariable(string identifier, object value)
    {
        lock (Lock)
        {
            if (!_variables.TryGetValue(identifier, out var variable))
            {
                throw new KeyNotFoundException($"测试地址空间不存在变量 {identifier}");
            }

            variable.Value = value;
            variable.StatusCode = StatusCodes.Good;
            variable.Timestamp = DateTime.UtcNow;
            variable.ClearChangeMasks(SystemContext, includeChildren: false);
        }
    }

    public override void CreateAddressSpace(IDictionary<NodeId, IList<IReference>> externalReferences)
    {
        lock (Lock)
        {
            externalReferences[ObjectIds.ObjectsFolder] = new List<IReference>();

            var device = new BaseObjectState(null)
            {
                SymbolicName = "DomecDevice",
                ReferenceTypeId = ReferenceTypeIds.Organizes,
                TypeDefinitionId = ObjectTypeIds.BaseObjectType,
                NodeId = new NodeId(InProcOpcUaServer.DeviceObjectIdentifier, NamespaceIndex),
                BrowseName = new QualifiedName("Device", NamespaceIndex),
                DisplayName = new LocalizedText("Device"),
                EventNotifier = EventNotifiers.None,
            };

            CreateVariable(device, InProcOpcUaServer.ReadyIdentifier, BuiltInType.Boolean, false);
            CreateVariable(device, InProcOpcUaServer.CounterIdentifier, BuiltInType.UInt32, 0u);
            CreateVariable(device, InProcOpcUaServer.PositionIdentifier, BuiltInType.Double, 0d);
            CreateVariable(device, InProcOpcUaServer.MessageIdentifier, BuiltInType.String, string.Empty);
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

    private BaseDataVariableState CreateVariable(
        BaseObjectState parent,
        string identifier,
        BuiltInType dataType,
        object initialValue)
    {
        var variable = new BaseDataVariableState(parent)
        {
            ReferenceTypeId = ReferenceTypes.HasComponent,
            TypeDefinitionId = VariableTypeIds.BaseDataVariableType,
            NodeId = new NodeId(identifier, NamespaceIndex),
            BrowseName = new QualifiedName(identifier, NamespaceIndex),
            DisplayName = new LocalizedText(identifier),
            DataType = new NodeId((uint)dataType),
            ValueRank = ValueRanks.Scalar,
            AccessLevel = AccessLevels.CurrentReadOrWrite,
            UserAccessLevel = AccessLevels.CurrentReadOrWrite,
            Historizing = false,
            StatusCode = StatusCodes.Good,
            Timestamp = DateTime.UtcNow,
            Value = initialValue,
        };
        parent.AddChild(variable);
        _variables[identifier] = variable;
        return variable;
    }

    private void CreateResetMethod(BaseObjectState parent)
    {
        var reset = new MethodState(parent)
        {
            SymbolicName = "Reset",
            ReferenceTypeId = ReferenceTypes.HasComponent,
            NodeId = new NodeId(InProcOpcUaServer.ResetMethodIdentifier, NamespaceIndex),
            BrowseName = new QualifiedName("Reset", NamespaceIndex),
            DisplayName = new LocalizedText("Reset"),
            Executable = true,
            UserExecutable = true,
        };
        reset.InputArguments = new PropertyState<Argument[]>(reset)
        {
            ReferenceTypeId = ReferenceTypes.HasProperty,
            TypeDefinitionId = VariableTypeIds.PropertyType,
            NodeId = new NodeId($"{InProcOpcUaServer.ResetMethodIdentifier}.In", NamespaceIndex),
            BrowseName = new QualifiedName(BrowseNames.InputArguments, NamespaceIndex),
            DisplayName = new LocalizedText(BrowseNames.InputArguments),
            DataType = DataTypeIds.Argument,
            ValueRank = ValueRanks.OneDimension,
            Value =
            [
                new Argument
                {
                    Name = "newCounter",
                    DataType = DataTypeIds.UInt32,
                    ValueRank = ValueRanks.Scalar,
                    Description = new LocalizedText("重置后的计数器值"),
                },
            ],
        };
        reset.OnCallMethod = (context, method, inputs, outputs) =>
        {
            var newCounter = inputs is { Count: > 0 }
                ? Convert.ToUInt32(inputs[0], System.Globalization.CultureInfo.InvariantCulture)
                : 0u;
            SetVariable(InProcOpcUaServer.CounterIdentifier, newCounter);
            return ServiceResult.Good;
        };
        parent.AddChild(reset);
    }
}




