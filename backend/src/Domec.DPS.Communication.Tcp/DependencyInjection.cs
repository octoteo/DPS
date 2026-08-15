using Domec.DPS.Communication.Runtime;
using Domec.DPS.Communication.Tcp.Codecs;
using Microsoft.Extensions.DependencyInjection;

namespace Domec.DPS.Communication.Tcp;

/// <summary>
/// Communication.Tcp DI 注册（文档 #42/#57）：
/// 注册 CodecRegistry（默认含内置 LineDelimitedJson，可经 <paramref name="configureCodecs"/> 追加厂商 Codec）
/// 与 CustomTcpDriver（经 Runtime 的 AddProtocolDriver 追加注册）。
/// </summary>
public static class DependencyInjection
{
    /// <summary>注册 CustomTcp Driver（默认 Codec 集合 = 内置 LineDelimitedJson）。</summary>
    public static IServiceCollection AddDpsCustomTcpDriver(this IServiceCollection services) =>
        services.AddDpsCustomTcpDriver(_ => { });

    /// <summary>注册 CustomTcp Driver，并追加自定义 Codec。
    /// TODO_SITE_CONFIRMATION：Cognex.Dmcc 等厂商 Codec 等待现场选型签署后经此扩展点注册。
    /// </summary>
    public static IServiceCollection AddDpsCustomTcpDriver(
        this IServiceCollection services,
        Action<CodecRegistry> configureCodecs)
    {
        ArgumentNullException.ThrowIfNull(configureCodecs);

        var registry = CodecRegistry.CreateDefault();
        configureCodecs(registry);
        services.AddSingleton(registry);
        services.AddProtocolDriver<CustomTcpDriver>();
        return services;
    }
}
