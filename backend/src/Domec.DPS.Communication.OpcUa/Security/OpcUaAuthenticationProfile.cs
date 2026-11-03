namespace Domec.DPS.Communication.OpcUa.Security;

/// <summary>
/// OPC UA 客户端用户认证类型。
/// 用于将连接认证机制与网络端点、消息安全策略解耦建模（高扩展架构设计）。
/// 现场默认基线为 Anonymous（匿名）；保留 UserNamePassword 与 Certificate 的扩展插槽。
/// </summary>
public enum OpcUaAuthenticationType
{
    /// <summary>匿名认证（当前工控现场默认正式支持基线）。</summary>
    Anonymous = 0,

    /// <summary>用户名密码认证（预留扩展位）。</summary>
    UserNamePassword = 1,

    /// <summary>X509 客户端证书认证（预留扩展位）。</summary>
    Certificate = 2,
}

/// <summary>
/// OPC UA 认证描述快照。
/// 保存从设备台账 ExtraOptions 或安全配置中解析出的身份凭据引用。
/// 遵循 Canonical 规范：台账中严禁存储明文密码，仅保存秘密引用（PasswordSecretRef）。
/// </summary>
/// <param name="AuthType">认证类型（默认为 Anonymous）。</param>
/// <param name="UserName">用户名（UserNamePassword 模式下有效）。</param>
/// <param name="PasswordSecretRef">密码秘密引用（UserNamePassword 模式下有效，例如环境变量名或 KeyStore 键）。</param>
/// <param name="UserCertificatePath">客户端用户证书路径（Certificate 模式下有效）。</param>
public sealed record OpcUaAuthenticationProfile(
    OpcUaAuthenticationType AuthType = OpcUaAuthenticationType.Anonymous,
    string? UserName = null,
    string? PasswordSecretRef = null,
    string? UserCertificatePath = null)
{
    /// <summary>默认匿名认证配置。</summary>
    public static readonly OpcUaAuthenticationProfile Anonymous = new(OpcUaAuthenticationType.Anonymous);
}
