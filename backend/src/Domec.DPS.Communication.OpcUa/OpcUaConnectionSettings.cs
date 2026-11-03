using System.Globalization;
using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Communication.Abstractions.Io;
using Domec.DPS.Communication.OpcUa.Security;
using Domec.DPS.Communication.Runtime.Protocols;
using Opc.Ua;

namespace Domec.DPS.Communication.OpcUa;

/// <summary>
/// 连接设置：ConnectionProfile（Host/Port/ExtraOptions）+ TimingProfile + DriverOptions → 协议参数一次性解析。
/// 实现端点网络参数、消息安全模式与用户身份凭据（三位一体）的高扩展解耦配置。
/// </summary>
public sealed record OpcUaConnectionSettings(
    string EndpointUrl,
    string CertificateStorePath,
    string CertificateStoreType,
    string? SecurityPolicyUri,
    int RequestTimeoutMs,
    int SessionTimeoutMs,
    int PublishingIntervalMs,
    int SamplingIntervalMs,
    int KeepAliveIntervalMs,
    int ReconnectPeriodMs,
    OpcUaAuthenticationProfile? Authentication = null)
{
    /// <summary>用户身份凭据配置（默认 Anonymous）。</summary>
    public OpcUaAuthenticationProfile Authentication { get; init; } = Authentication ?? OpcUaAuthenticationProfile.Anonymous;

    /// <summary>默认订阅发布间隔（文档 #12：OPC UA Observe 用原生 Subscription）。</summary>
    public const int DefaultPublishingIntervalMs = 500;

    /// <summary>
    /// 安全基线（文档 #46：校验 SecurityPolicy）：
    /// 只接受 SignAndEncrypt 且安全强度 ≥ Basic256Sha256 的策略；None 一律拒绝（除非显式签署偏离许可）。
    /// </summary>
    public static readonly IReadOnlyList<string> AllowedSecurityPolicyUris =
    [
        SecurityPolicies.Basic256Sha256,
        SecurityPolicies.Aes128_Sha256_RsaOaep,
        SecurityPolicies.Aes256_Sha256_RsaPss,
    ];

    /// <summary>
    /// 从连接配置解析设置；非法配置（如显式 None policy 但未获授权、缺失 endpoint 且 Host 为空）抛
    /// <see cref="DeviceIoException"/>（ConfigurationError）。
    /// </summary>
    public static OpcUaConnectionSettings Parse(
        ProtocolConnectionOptions options,
        OpcUaDriverOptions driverOptions)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(driverOptions);

        var extra = options.ConnectionProfile.ExtraOptions;
        var endpointUrl = ResolveEndpointUrl(options, extra);
        var certificateStorePath = ResolveString(extra, "certificateStorePath")
            ?? driverOptions.PkiRootPath;
        if (string.IsNullOrWhiteSpace(certificateStorePath))
        {
            throw new DeviceIoException(
                DeviceIoFaultKind.ConfigurationError,
                $"设备 {options.DeviceId} 未配置 OPC UA 证书目录（ExtraOptions[certificateStorePath] 与 DriverOptions.PkiRootPath 均为空）；TODO_SITE_CONFIRMATION：证书目录须经现场签署");
        }

        var securityPolicyUri = ResolveSecurityPolicy(options.DeviceId, extra);
        var authentication = ResolveAuthenticationProfile(options.DeviceId, extra);

        var requestTimeoutMs = options.Timing.RequestTimeoutMs ?? 15_000;
        if (requestTimeoutMs < 100)
        {
            throw new DeviceIoException(
                DeviceIoFaultKind.ConfigurationError,
                $"设备 {options.DeviceId} 的 RequestTimeoutMs={requestTimeoutMs} 过小（须 ≥ 100）");
        }

        var publishingIntervalMs = options.Timing.PublishingIntervalMs ?? DefaultPublishingIntervalMs;
        if (publishingIntervalMs < 10)
        {
            throw new DeviceIoException(
                DeviceIoFaultKind.ConfigurationError,
                $"设备 {options.DeviceId} 的 PublishingIntervalMs={publishingIntervalMs} 过小（须 ≥ 10）");
        }

        return new OpcUaConnectionSettings(
            endpointUrl,
            certificateStorePath,
            driverOptions.CertificateStoreType,
            securityPolicyUri,
            requestTimeoutMs,
            SessionTimeoutMs: Math.Max(ResolveInt(extra, "sessionTimeoutMs") ?? Math.Max(requestTimeoutMs * 4, 10_000), 1_000),
            PublishingIntervalMs: publishingIntervalMs,
            SamplingIntervalMs: options.Timing.SamplingIntervalMs ?? publishingIntervalMs,
            KeepAliveIntervalMs: Math.Max(ResolveInt(extra, "keepAliveIntervalMs") ?? 2_000, 100),
            ReconnectPeriodMs: Math.Max(ResolveInt(extra, "reconnectPeriodMs") ?? 1_000, 100),
            Authentication: authentication);
    }

    private static string ResolveEndpointUrl(
        ProtocolConnectionOptions options,
        IReadOnlyDictionary<string, string?> extra)
    {
        var configured = ResolveString(extra, "endpointUrl");
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return configured!;
        }

        if (string.IsNullOrWhiteSpace(options.ConnectionProfile.Host))
        {
            throw new DeviceIoException(
                DeviceIoFaultKind.ConfigurationError,
                $"设备 {options.DeviceId} 未配置 OPC UA endpointUrl，且 ConnectionProfile.Host 为空，无法推导端点地址");
        }

        return $"opc.tcp://{options.ConnectionProfile.Host}:{options.ConnectionProfile.Port}/";
    }

    /// <summary>安全策略显式配置校验：None 或不在允许基线内 → ConfigurationError（默认拒绝未知 SecurityPolicy，文档 #46）。</summary>
    private static string? ResolveSecurityPolicy(
        DeviceId deviceId,
        IReadOnlyDictionary<string, string?> extra)
    {
        var configured = ResolveString(extra, "securityPolicyUri");
        if (configured is null)
        {
            return null;
        }

        // 工控现场 LAN 隔离设备显式偏离放行（SEC-RISK-001）：需显式声明 allowNoneSecurityPolicy = true
        var allowNone = string.Equals(ResolveString(extra, "allowNoneSecurityPolicy"), "true", StringComparison.OrdinalIgnoreCase);
        if (string.Equals(configured, SecurityPolicies.None, StringComparison.Ordinal) ||
            string.Equals(configured, "None", StringComparison.OrdinalIgnoreCase))
        {
            if (allowNone)
            {
                return SecurityPolicies.None;
            }

            throw new DeviceIoException(
                DeviceIoFaultKind.ConfigurationError,
                $"设备 {deviceId} 配置的 OPC UA 安全策略 '{configured}' 低于安全基线（未签署现场偏离许可，需在 extraOptions 中显式配置 allowNoneSecurityPolicy: 'true'；文档 #46 禁止无许可的 None）");
        }

        if (!AllowedSecurityPolicyUris.Contains(configured, StringComparer.Ordinal))
        {
            throw new DeviceIoException(
                DeviceIoFaultKind.ConfigurationError,
                $"设备 {deviceId} 配置的 OPC UA 安全策略 '{configured}' 低于安全基线（仅允许 SignAndEncrypt 且 ≥ Basic256Sha256：{string.Join(", ", AllowedSecurityPolicyUris)}；文档 #46 禁止 None）");
        }

        return configured;
    }

    /// <summary>解析认证模式（默认为现场正式支持的 Anonymous）。</summary>
    private static OpcUaAuthenticationProfile ResolveAuthenticationProfile(
        DeviceId deviceId,
        IReadOnlyDictionary<string, string?> extra)
    {
        // 门禁：严禁在台账/连接配置中传入明文 password，违背安全规范（docs/architecture/device-communication.md §304）
        if (extra.ContainsKey("password") || extra.ContainsKey("pwd") || extra.ContainsKey("Password"))
        {
            throw new DeviceIoException(
                DeviceIoFaultKind.ConfigurationError,
                $"设备 {deviceId} 配置违背安全规范：台账中严禁存储明文密码，必须通过 passwordSecretRef 配置受保护的秘密引用（文档 #46 / architecture/device-communication.md）");
        }

        var authRaw = ResolveString(extra, "authentication") ?? ResolveString(extra, "authType") ?? "Anonymous";
        if (string.Equals(authRaw, "Anonymous", StringComparison.OrdinalIgnoreCase))
        {
            return OpcUaAuthenticationProfile.Anonymous;
        }

        if (string.Equals(authRaw, "UserNamePassword", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(authRaw, "UserName", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(authRaw, "Password", StringComparison.OrdinalIgnoreCase))
        {
            var user = ResolveString(extra, "userName") ?? ResolveString(extra, "username");
            var secretRef = ResolveString(extra, "passwordSecretRef") ?? ResolveString(extra, "passwordRef");
            if (string.IsNullOrWhiteSpace(secretRef))
            {
                throw new DeviceIoException(
                    DeviceIoFaultKind.ConfigurationError,
                    $"设备 {deviceId} 启用了用户名密码认证，但未配置 passwordSecretRef 秘密引用");
            }

            return new OpcUaAuthenticationProfile(OpcUaAuthenticationType.UserNamePassword, user, secretRef);
        }

        if (string.Equals(authRaw, "Certificate", StringComparison.OrdinalIgnoreCase))
        {
            var certPath = ResolveString(extra, "userCertificatePath");
            return new OpcUaAuthenticationProfile(OpcUaAuthenticationType.Certificate, UserCertificatePath: certPath);
        }

        throw new DeviceIoException(
            DeviceIoFaultKind.ConfigurationError,
            $"设备 {deviceId} 配置了未知的 OPC UA 认证类型 '{authRaw}'（支持 Anonymous、UserNamePassword、Certificate）");
    }

    private static string? ResolveString(IReadOnlyDictionary<string, string?> extra, string key) =>
        extra.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value) ? value : null;

    private static int? ResolveInt(IReadOnlyDictionary<string, string?> extra, string key) =>
        extra.TryGetValue(key, out var value) && int.TryParse(value, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : null;
}

