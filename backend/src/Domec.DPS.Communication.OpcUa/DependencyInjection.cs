using Domec.DPS.Communication.OpcUa.Security;
using Domec.DPS.Communication.Runtime;
using Domec.DPS.Communication.Runtime.Protocols;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Domec.DPS.Communication.OpcUa;

/// <summary>
/// OpcUaDriver DI 注册（文档 #42）：Driver 单例 + 证书目录选项 + 用户身份凭据工厂。
/// 用法：services.AddDpsCommunicationRuntime().AddDpsOpcUaDriver()。
/// </summary>
public static class DependencyInjection
{
    /// <summary>注册 OPC UA 协议驱动（单例）与 <see cref="OpcUaDriverOptions"/> 选项。</summary>
    public static IServiceCollection AddDpsOpcUaDriver(this IServiceCollection services)
    {
        services.AddOptions<OpcUaDriverOptions>()
            .Validate(options => !string.IsNullOrWhiteSpace(options.ApplicationName),
                "OpcUaDriverOptions.ApplicationName must not be empty.")
            .Validate(options => !string.IsNullOrWhiteSpace(options.PkiRootPath),
                "OpcUaDriverOptions.PkiRootPath must not be empty; TODO_SITE_CONFIRMATION：生产证书目录须经现场签署配置.")
            .Validate(options => !string.IsNullOrWhiteSpace(options.ClientCertificateSubjectName),
                "OpcUaDriverOptions.ClientCertificateSubjectName must not be empty.");

        services.TryAddSingleton<IOpcUaUserIdentityFactory, DefaultOpcUaUserIdentityFactory>();
        services.AddSingleton<IProtocolDriver, OpcUaDriver>();
        return services;
    }

    /// <summary>注册 OPC UA 协议驱动并显式配置选项（证书目录等）。</summary>
    public static IServiceCollection AddDpsOpcUaDriver(
        this IServiceCollection services,
        Action<OpcUaDriverOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);

        return services.AddDpsOpcUaDriver()
            .Configure(configure);
    }
}
