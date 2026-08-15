using Domec.DPS.Communication.Abstractions.Io;
using Opc.Ua;

namespace Domec.DPS.Communication.OpcUa;

/// <summary>
/// 端点选择（文档 #46：校验 SecurityPolicy / 固定允许 Endpoint）：
/// 1. 只接受 SecurityMode == SignAndEncrypt；
/// 2. 只接受安全强度 ≥ Basic256Sha256 的策略（None/Basic128Rsa15/Basic256 一律拒绝）；
/// 3. 现场显式配置 securityPolicyUri 时进一步收窄到该策略。
/// 无满足基线的候选端点 → ConfigurationError（不静默降级）。
/// </summary>
internal static class OpcUaEndpointSelector
{
    /// <summary>返回满足安全基线的最佳端点；无候选时抛 ConfigurationError。</summary>
    public static EndpointDescription Select(
        EndpointDescriptionCollection endpoints,
        string deviceId,
        string? preferredPolicyUri)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var candidates = endpoints
            .Where(endpoint => endpoint.SecurityMode == MessageSecurityMode.SignAndEncrypt)
            .Where(endpoint => OpcUaConnectionSettings.AllowedSecurityPolicyUris.Contains(
                endpoint.SecurityPolicyUri, StringComparer.Ordinal))
            .Where(endpoint => preferredPolicyUri is null ||
                string.Equals(endpoint.SecurityPolicyUri, preferredPolicyUri, StringComparison.Ordinal))
            .OrderByDescending(PolicyPreference)
            .ThenBy(endpoint => endpoint.SecurityMode, Comparer<MessageSecurityMode>.Default)
            .ToArray();

        if (candidates.Length == 0)
        {
            var offered = endpoints.Count == 0
                ? "（服务器未返回任何端点）"
                : string.Join("; ", endpoints.Select(endpoint =>
                    $"{endpoint.SecurityMode}/{ShortPolicyName(endpoint.SecurityPolicyUri)}"));
            throw new DeviceIoException(
                DeviceIoFaultKind.ConfigurationError,
                $"设备 {deviceId} 的端点 {offered} 不满足安全基线（要求 SignAndEncrypt 且策略 ≥ Basic256Sha256；文档 #46 禁止 None 与自动信任）");
        }

        return candidates[0];
    }

    /// <summary>策略偏好：显式配置 > Basic256Sha256（互操作基线）> Aes256Sha256RsaPss > Aes128Sha256RsaOaep。</summary>
    private static int PolicyPreference(EndpointDescription endpoint)
    {
        if (string.Equals(endpoint.SecurityPolicyUri, SecurityPolicies.Basic256Sha256, StringComparison.Ordinal))
        {
            return 3;
        }

        if (string.Equals(endpoint.SecurityPolicyUri, SecurityPolicies.Aes256_Sha256_RsaPss, StringComparison.Ordinal))
        {
            return 2;
        }

        return 1;
    }

    private static string ShortPolicyName(string policy) => policy.Split('#').LastOrDefault() ?? policy;
}
