using System.Text;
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
    /// <param name="profile">认证凭据配置。</param>
    /// <param name="endpoint">选定的目标服务端点描述。</param>
    /// <returns>合规的 <see cref="IUserIdentity"/> 实例。</returns>
    IUserIdentity CreateIdentity(OpcUaAuthenticationProfile profile, EndpointDescription endpoint);
}

/// <summary>
/// 默认 OPC UA 用户身份凭据工厂。
/// 支持匿名认证（现场默认）、用户名密码认证（预留插槽）。
/// </summary>
public sealed class DefaultOpcUaUserIdentityFactory : IOpcUaUserIdentityFactory
{
    /// <inheritdoc />
    public IUserIdentity CreateIdentity(OpcUaAuthenticationProfile profile, EndpointDescription endpoint)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(endpoint);

        return profile.AuthType switch
        {
            OpcUaAuthenticationType.Anonymous => new UserIdentity(),
            OpcUaAuthenticationType.UserNamePassword => new UserIdentity(new UserNameIdentityToken
            {
                UserName = profile.UserName ?? string.Empty,
                DecryptedPassword = Encoding.UTF8.GetBytes(profile.Password ?? string.Empty),
            }),
            OpcUaAuthenticationType.Certificate => throw new NotSupportedException(
                "X509 客户端证书认证留待后续现场专项扩展，当前推荐使用现场已验证的 Anonymous 或 UserNamePassword"),
            _ => new UserIdentity(),
        };
    }
}
