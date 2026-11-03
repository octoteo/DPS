using System.Text;
using Domec.DPS.Communication.Abstractions.Io;
using Opc.Ua;

namespace Domec.DPS.Communication.OpcUa.Security;

/// <summary>
/// OPC UA 用户身份凭据创建工厂。
/// 核心高扩展设计：解耦会话创建与身份凭据组装。业务流程与点位映射保持稳定，
/// 后续现场增加用户名密码或客户端证书时，仅需扩展本工厂及配置项，无需变更连接与状态机。
/// </summary>
public interface IOpcUaUserIdentityFactory
{
    /// <summary>
    /// 根据认证配置与目标端点描述符创建 OPC UA 客户端会话所需的用户凭据。
    /// </summary>
    /// <param name="profile">认证凭据配置（包含秘密引用）。</param>
    /// <param name="endpoint">选定的目标服务端点描述。</param>
    /// <returns>合规的 <see cref="IUserIdentity"/> 实例。</returns>
    IUserIdentity CreateIdentity(OpcUaAuthenticationProfile profile, EndpointDescription endpoint);
}

/// <summary>
/// 默认 OPC UA 用户身份凭据工厂。
/// 支持匿名认证（现场默认正式基线）与用户名密码凭证引用解析（预留插槽）。
/// 严格遵循秘密引用规范，通过 <see cref="IOpcUaSecretResolver"/> 动态解析真实口令，禁止直接传递明文。
/// </summary>
public sealed class DefaultOpcUaUserIdentityFactory : IOpcUaUserIdentityFactory
{
    private readonly IOpcUaSecretResolver _secretResolver;

    /// <summary>
    /// 构造默认用户身份工厂。
    /// </summary>
    /// <param name="secretResolver">秘密引用解析器；若为空则默认使用 <see cref="EnvironmentOpcUaSecretResolver.Instance"/>。</param>
    public DefaultOpcUaUserIdentityFactory(IOpcUaSecretResolver? secretResolver = null)
    {
        _secretResolver = secretResolver ?? EnvironmentOpcUaSecretResolver.Instance;
    }

    /// <inheritdoc />
    public IUserIdentity CreateIdentity(OpcUaAuthenticationProfile profile, EndpointDescription endpoint)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(endpoint);

        return profile.AuthType switch
        {
            OpcUaAuthenticationType.Anonymous => new UserIdentity(),
            OpcUaAuthenticationType.UserNamePassword => CreateUserNameIdentity(profile),
            OpcUaAuthenticationType.Certificate => throw new NotSupportedException(
                "X509 客户端证书认证留待后续现场专项扩展，当前推荐使用现场已验证的 Anonymous 或 UserNamePassword"),
            _ => new UserIdentity(),
        };
    }

    private UserIdentity CreateUserNameIdentity(OpcUaAuthenticationProfile profile)
    {
        if (string.IsNullOrWhiteSpace(profile.PasswordSecretRef))
        {
            throw new DeviceIoException(
                DeviceIoFaultKind.ConfigurationError,
                "UserNamePassword 认证模式必须配置 passwordSecretRef 秘密引用，严禁明文密码");
        }

        var password = _secretResolver.ResolveSecret(profile.PasswordSecretRef);
        if (password is null)
        {
            throw new DeviceIoException(
                DeviceIoFaultKind.ConfigurationError,
                $"无法解析密码秘密引用 '{profile.PasswordSecretRef}'，请确认环境变量或受保护秘密存储中已配置对应凭证");
        }

        return new UserIdentity(new UserNameIdentityToken
        {
            UserName = profile.UserName ?? string.Empty,
            DecryptedPassword = Encoding.UTF8.GetBytes(password),
        });
    }
}
