namespace Domec.DPS.Communication.OpcUa.Security;

/// <summary>
/// OPC UA 秘密引用解析器接口。
/// 遵循 Canonical 架构规范（docs/architecture/device-communication.md §304）：
/// 设备台账与通信 Profile 严禁持久化明文凭据，仅保存秘密引用（Secret Reference）。
/// 本接口负责根据秘密引用解析出真实的通信凭据（如密码、私钥口令等）。
/// </summary>
public interface IOpcUaSecretResolver
{
    /// <summary>
    /// 解析秘密引用。
    /// </summary>
    /// <param name="secretRef">秘密引用标识符（如 "ENV:PLC_PASSWORD" 或环境变量名）。</param>
    /// <returns>解析出的真实明文秘密；若未找到或引用无效则返回 null。</returns>
    string? ResolveSecret(string secretRef);
}

/// <summary>
/// 默认基于环境变量的秘密引用解析器。
/// 适用于工控一体机与容器化环境部署时通过环境变量注入安全凭据。
/// </summary>
public sealed class EnvironmentOpcUaSecretResolver : IOpcUaSecretResolver
{
    /// <summary>全局默认单例实例。</summary>
    public static readonly EnvironmentOpcUaSecretResolver Instance = new();

    /// <inheritdoc />
    public string? ResolveSecret(string secretRef)
    {
        if (string.IsNullOrWhiteSpace(secretRef))
        {
            return null;
        }

        // 支持 "ENV:VARIABLE_NAME" 显式前缀或直接环境变量名
        var variableName = secretRef.StartsWith("ENV:", StringComparison.OrdinalIgnoreCase)
            ? secretRef[4..]
            : secretRef;

        return Environment.GetEnvironmentVariable(variableName);
    }
}
