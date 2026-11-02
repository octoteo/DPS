using System.Collections.Concurrent;
using Domec.DPS.Communication.Abstractions.Bindings;
using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Communication.Abstractions.Io;
using Domec.DPS.Communication.OpcUa.Security;
using Domec.DPS.Communication.Runtime.Protocols;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Opc.Ua;
using Opc.Ua.Configuration;

namespace Domec.DPS.Communication.OpcUa;

/// <summary>
/// OPC UA 协议驱动（文档 #24）：只负责协议语义——NodeId 绑定编译 + Session/订阅/Method 原语；
/// 设备生命周期/重连调度归 DeviceRuntime。安全边界：不自动信任未知证书（文档 #46）。
/// </summary>
public sealed class OpcUaDriver : IProtocolDriver
{
    /// <summary>协议标识，与 BindingValidator.OpcUaProtocolId / 设备台账 Protocol 字段对应。</summary>
    public const string DriverProtocolId = "OpcUa";

    private readonly OpcUaDriverOptions _options;
    private readonly ILoggerFactory _loggerFactory;
    private readonly ILogger<OpcUaDriver> _logger;
    private readonly IOpcUaUserIdentityFactory _userIdentityFactory;
    private readonly ConcurrentDictionary<string, Task<ApplicationConfiguration>> _configurationCache = new(StringComparer.OrdinalIgnoreCase);

    /// <param name="options">驱动选项（证书目录等）。</param>
    /// <param name="loggerFactory">日志工厂（连接实例复用同一日志管线）。</param>
    public OpcUaDriver(
        IOptions<OpcUaDriverOptions> options,
        ILoggerFactory loggerFactory,
        IOpcUaUserIdentityFactory? userIdentityFactory = null)
    {
        _userIdentityFactory = userIdentityFactory ?? new DefaultOpcUaUserIdentityFactory();
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(loggerFactory);

        _options = options.Value;
        _loggerFactory = loggerFactory;
        _logger = loggerFactory.CreateLogger<OpcUaDriver>();
    }

    /// <inheritdoc />
    public string ProtocolId => DriverProtocolId;

    /// <summary>能力显式声明（文档 #15）：OPC UA 提供原生订阅与原生方法调用。</summary>
    public ProtocolCapabilities Capabilities =>
        ProtocolCapabilities.Read |
        ProtocolCapabilities.Write |
        ProtocolCapabilities.Observe |
        ProtocolCapabilities.Invoke |
        ProtocolCapabilities.SourceTimestamp |
        ProtocolCapabilities.Quality |
        ProtocolCapabilities.NativeSubscription |
        ProtocolCapabilities.NativeMethod;

    /// <summary>
    /// 绑定编译（文档 #16）：NodeId 字符串预解析为 SDK NodeId、BuiltInType 预绑定、
    /// 操作绑定编译为 Method NodeId 或写点位序列；非法绑定抛 ConfigurationError。
    /// </summary>
    public CompiledDeviceBindings Compile(BindingProfile profile, DeviceProfileDescriptor deviceProfile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(deviceProfile);

        var pointDefinitions = deviceProfile.Points.ToDictionary(p => p.Key, p => p, StringComparer.Ordinal);
        var operationDefinitions = deviceProfile.Operations.ToDictionary(o => o.Key, o => o, StringComparer.Ordinal);

        var points = new Dictionary<string, CompiledPointBinding>(StringComparer.Ordinal);
        foreach (var (key, entry) in profile.Points)
        {
            if (!pointDefinitions.TryGetValue(key, out var definition))
            {
                throw new DeviceIoException(
                    DeviceIoFaultKind.ConfigurationError,
                    $"OpcUa 点位 {key} 在 Device Profile {deviceProfile.ProfileId} 中未定义");
            }

            points[key] = new CompiledPointBinding(
                key,
                definition,
                entry,
                new OpcUaPointTag(
                    ParseNodeId(key, entry.NodeId, "点位"),
                    ResolveBuiltInType(key, definition.Type, entry.DataType)));
        }

        var operations = new Dictionary<string, CompiledOperationBinding>(StringComparer.Ordinal);
        foreach (var (key, entry) in profile.Operations)
        {
            if (!operationDefinitions.TryGetValue(key, out var definition))
            {
                throw new DeviceIoException(
                    DeviceIoFaultKind.ConfigurationError,
                    $"OpcUa 操作 {key} 在 Device Profile {deviceProfile.ProfileId} 中未定义");
            }

            var tag = CompileOperationTag(key, entry);
            operations[key] = new CompiledOperationBinding(key, definition, entry, tag);
        }

        return new CompiledDeviceBindings(
            new DeviceId("<compiler-backfill>"),
            DriverProtocolId,
            deviceProfile.ProfileId,
            points,
            operations);
    }

    /// <summary>建立连接：解析设置 → 获取/创建 ApplicationConfiguration → 端点选择 + Session 建立。</summary>
    public async ValueTask<IProtocolConnection> ConnectAsync(
        ProtocolConnectionOptions options,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(options);

        var settings = OpcUaConnectionSettings.Parse(options, _options);
        var configuration = await GetOrCreateConfigurationAsync(settings, cancellationToken).ConfigureAwait(false);
        var connection = new OpcUaConnection(
            options.DeviceId,
            configuration,
            settings,
            _loggerFactory.CreateLogger<OpcUaConnection>(),
            _userIdentityFactory);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        return connection;
    }

    /// <summary>
    /// 按证书目录缓存 ApplicationConfiguration（一目录一配置，多设备共享 PKI 时复用证书校验器）。
    /// 客户端自有证书缺失时创建自签证书（不涉及信任对端）；未知对端证书一律拒绝（文档 #46）。
    /// </summary>
    private async Task<ApplicationConfiguration> GetOrCreateConfigurationAsync(
        OpcUaConnectionSettings settings,
        CancellationToken cancellationToken)
    {
        var pending = _configurationCache.GetOrAdd(
            settings.CertificateStorePath,
            _ => CreateConfigurationAsync(settings, cancellationToken));
        try
        {
            return await pending.ConfigureAwait(false);
        }
        catch
        {
            // 失败的初始化不驻留缓存，避免配置目录修正后仍命中旧失败。
            _configurationCache.TryRemove(new KeyValuePair<string, Task<ApplicationConfiguration>>(
                settings.CertificateStorePath, pending));
            throw;
        }
    }

    private async Task<ApplicationConfiguration> CreateConfigurationAsync(
        OpcUaConnectionSettings settings,
        CancellationToken cancellationToken)
    {
        var pkiRoot = settings.CertificateStorePath;
        var configuration = new ApplicationConfiguration
        {
            ApplicationName = _options.ApplicationName,
            ApplicationUri = $"urn:{Environment.MachineName.ToLowerInvariant()}:{_options.ApplicationName}",
            ApplicationType = ApplicationType.Client,
            SecurityConfiguration = new SecurityConfiguration
            {
                ApplicationCertificate = new CertificateIdentifier
                {
                    StoreType = settings.CertificateStoreType,
                    StorePath = Path.Combine(pkiRoot, "own"),
                    SubjectName = _options.ClientCertificateSubjectName,
                },
                TrustedIssuerCertificates = new CertificateTrustList
                {
                    StoreType = settings.CertificateStoreType,
                    StorePath = Path.Combine(pkiRoot, "issuers"),
                },
                TrustedPeerCertificates = new CertificateTrustList
                {
                    StoreType = settings.CertificateStoreType,
                    StorePath = Path.Combine(pkiRoot, "trusted"),
                },
                RejectedCertificateStore = new CertificateTrustList
                {
                    StoreType = settings.CertificateStoreType,
                    StorePath = Path.Combine(pkiRoot, "rejected"),
                },
                // 文档 #46：生产禁止自动信任未知证书——显式关闭，仅记录证书异常。
                AutoAcceptUntrustedCertificates = false,
                RejectSHA1SignedCertificates = true,
                MinimumCertificateKeySize = 2048,
                AddAppCertToTrustedStore = false,
            },
            ClientConfiguration = new ClientConfiguration
            {
                DefaultSessionTimeout = settings.SessionTimeoutMs,
            },
            TransportQuotas = new TransportQuotas
            {
                OperationTimeout = settings.RequestTimeoutMs,
            },
        };

        await configuration.ValidateAsync(ApplicationType.Client, cancellationToken).ConfigureAwait(false);

        // 自有应用证书缺失时创建自签证书（不涉及信任对端；遥测上下文按 SDK 默认为空）。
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

        // 证书验证处理（文档 #46：生产禁止自动信任未知证书；对于显式放置于 trusted 目录的对端证书予以受信任放行）
        configuration.CertificateValidator.CertificateValidation += (_, args) =>
        {
            if (args.Certificate is not null)
            {
                var trustedStorePath = Path.Combine(pkiRoot, "trusted", "certs");
                if (Directory.Exists(trustedStorePath))
                {
                    foreach (var file in Directory.EnumerateFiles(trustedStorePath, "*.der"))
                    {
                        try
                        {
                            using var cert = System.Security.Cryptography.X509Certificates.X509CertificateLoader.LoadCertificateFromFile(file);
                            if (string.Equals(cert.Thumbprint, args.Certificate.Thumbprint, StringComparison.OrdinalIgnoreCase))
                            {
                                args.Accept = true;
                                return;
                            }
                        }
                        catch
                        {
                            // 忽略单个证书加载异常，继续尝试其它受信任证书
                        }
                    }
                }
            }

            OpcUaLog.PeerCertificateRejected(
                _logger,
                deviceId: settings.EndpointUrl,
                subject: args.Certificate?.Subject ?? "Unknown",
                error: args.Error.ToString());
        };

        OpcUaLog.ApplicationConfigurationCreated(_logger, pkiRoot);
        return configuration;
    }

    /// <summary>操作绑定编译：优先 Method NodeId；否则按写点位序列（TODO_SITE_CONFIRMATION）。</summary>
    private static OpcUaOperationTag CompileOperationTag(string key, OperationBindingEntry entry)
    {
        if (!string.IsNullOrWhiteSpace(entry.NodeId))
        {
            return new OpcUaOperationTag(
                ParseNodeId(key, entry.NodeId, "操作 Method"),
                [],
                entry.UseRequestAsInput ?? true);
        }

        if (!string.IsNullOrWhiteSpace(entry.WriteStrategy))
        {
            // TODO_SITE_CONFIRMATION：写策略当前约定为逗号分隔 NodeId 序列（NodeId 自身含分号，不能作分隔符），语义待现场签署。
            var nodeIds = entry.WriteStrategy!
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select((nodeId, index) => ParseNodeId(key, nodeId, $"写策略第 {index + 1} 项"))
                .ToArray();
            if (nodeIds.Length == 0)
            {
                throw new DeviceIoException(
                    DeviceIoFaultKind.ConfigurationError,
                    $"OpcUa 操作 {key} 的写策略 '{entry.WriteStrategy}' 未包含任何 NodeId");
            }

            return new OpcUaOperationTag(null, nodeIds, UseRequestAsInput: true);
        }

        throw new DeviceIoException(
            DeviceIoFaultKind.ConfigurationError,
            $"OpcUa 操作 {key} 既缺少 Method NodeId 也缺少写策略（WriteStrategy），无法实现 Invoke（文档 #12）");
    }

    private static NodeId ParseNodeId(string key, string? nodeIdText, string kind)
    {
        if (string.IsNullOrWhiteSpace(nodeIdText))
        {
            throw new DeviceIoException(
                DeviceIoFaultKind.ConfigurationError,
                $"OpcUa {kind} {key} 缺少 NodeId");
        }

        try
        {
            var nodeId = NodeId.Parse(nodeIdText);
            if (nodeId.IsNullNodeId || nodeId == NodeId.Null)
            {
                throw new DeviceIoException(
                    DeviceIoFaultKind.ConfigurationError,
                    $"OpcUa {kind} {key} 的 NodeId '{nodeIdText}' 解析为空 NodeId");
            }

            return nodeId;
        }
        catch (DeviceIoException)
        {
            throw;
        }
        catch (Exception exception)
        {
            throw new DeviceIoException(
                DeviceIoFaultKind.ConfigurationError,
                $"OpcUa {kind} {key} 的 NodeId '{nodeIdText}' 非法：{exception.Message}",
                innerException: exception);
        }
    }

    private static BuiltInType ResolveBuiltInType(string key, Type clrType, string? configuredDataType)
    {
        if (!string.IsNullOrWhiteSpace(configuredDataType) &&
            TryParseConfiguredBuiltInType(configuredDataType, out var configuredType))
        {
            return configuredType;
        }

        if (!OpcUaValueConverter.TryGetBuiltInType(clrType, out var builtInType))
        {
            throw new DeviceIoException(
                DeviceIoFaultKind.ConfigurationError,
                $"OpcUa 点位 {key} 的 CLR 类型 {clrType.Name} 无法映射到 Variant 内建类型（文档 #17 类型不兼容）");
        }

        return builtInType;
    }

    private static bool TryParseConfiguredBuiltInType(string dataType, out BuiltInType builtInType)
    {
        switch (dataType.Trim().ToLowerInvariant())
        {
            case "bool":
            case "boolean":
                builtInType = BuiltInType.Boolean;
                return true;
            case "sbyte":
                builtInType = BuiltInType.SByte;
                return true;
            case "byte":
                builtInType = BuiltInType.Byte;
                return true;
            case "int16":
            case "short":
                builtInType = BuiltInType.Int16;
                return true;
            case "uint16":
            case "ushort":
                builtInType = BuiltInType.UInt16;
                return true;
            case "int32":
            case "int":
                builtInType = BuiltInType.Int32;
                return true;
            case "uint32":
            case "uint":
                builtInType = BuiltInType.UInt32;
                return true;
            case "int64":
            case "long":
                builtInType = BuiltInType.Int64;
                return true;
            case "uint64":
            case "ulong":
                builtInType = BuiltInType.UInt64;
                return true;
            case "single":
            case "float":
            case "float32":
                builtInType = BuiltInType.Float;
                return true;
            case "double":
            case "float64":
                builtInType = BuiltInType.Double;
                return true;
            case "string":
                builtInType = BuiltInType.String;
                return true;
            case "datetime":
                builtInType = BuiltInType.DateTime;
                return true;
            default:
                builtInType = BuiltInType.Null;
                return false;
        }
    }
}

