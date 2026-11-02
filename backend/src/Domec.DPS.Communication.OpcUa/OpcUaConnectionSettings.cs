using System.Globalization;
using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Communication.Abstractions.Io;
using Domec.DPS.Communication.Runtime.Protocols;
using Opc.Ua;

namespace Domec.DPS.Communication.OpcUa;

/// <summary>
/// 连接设置：ConnectionProfile（Host/Port/ExtraOptions）+ TimingProfile + DriverOptions → 协议参数一次性解析。
/// TODO_SITE_CONFIRMATION（文档 #40/#46）：ExtraOptions 键名（endpointUrl/certificateStorePath/securityPolicyUri/
/// keepAliveIntervalMs/reconnectPeriodMs）为开发期约定，最终键名与默认值待现场签署确认。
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
    int ReconnectPeriodMs)
{
    /// <summary>默认订阅发布间隔（文档 #12：OPC UA Observe 用原生 Subscription）。</summary>
    public const int DefaultPublishingIntervalMs = 500;

    /// <summary>
    /// 安全基线（文档 #46：校验 SecurityPolicy）：
    /// 只接受 SignAndEncrypt 且安全强度 ≥ Basic256Sha256 的策略；None 一律拒绝。
    /// </summary>
    public static readonly IReadOnlyList<string> AllowedSecurityPolicyUris =
    [
        SecurityPolicies.Basic256Sha256,
        SecurityPolicies.Aes128_Sha256_RsaOaep,
        SecurityPolicies.Aes256_Sha256_RsaPss,
    ];

    /// <summary>
    /// 从连接配置解析设置；非法配置（如显式 None policy、缺失 endpoint 且 Host 为空）抛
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
            SessionTimeoutMs: Math.Max(requestTimeoutMs * 4, 60_000),
            PublishingIntervalMs: publishingIntervalMs,
            SamplingIntervalMs: options.Timing.SamplingIntervalMs ?? publishingIntervalMs,
            KeepAliveIntervalMs: Math.Max(ResolveInt(extra, "keepAliveIntervalMs") ?? 2_000, 100),
            ReconnectPeriodMs: Math.Max(ResolveInt(extra, "reconnectPeriodMs") ?? 1_000, 100));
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

    private static string? ResolveString(IReadOnlyDictionary<string, string?> extra, string key) =>
        extra.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value) ? value : null;

    private static int? ResolveInt(IReadOnlyDictionary<string, string?> extra, string key) =>
        extra.TryGetValue(key, out var value) && int.TryParse(value, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : null;
}
