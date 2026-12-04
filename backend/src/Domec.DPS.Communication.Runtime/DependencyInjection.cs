using Domec.DPS.Communication.Abstractions.Io;
using Domec.DPS.Communication.Runtime.Bindings;
using Domec.DPS.Communication.Runtime.Catalog;
using Domec.DPS.Communication.Runtime.Io;
using Domec.DPS.Communication.Runtime.Integration;
using Domec.DPS.Communication.Runtime.Ledger;
using Domec.DPS.Communication.Runtime.Protocols;
using Domec.DPS.Communication.Runtime.Runtime;
using Domec.DPS.Communication.Runtime.State;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Domec.DPS.Communication.Runtime;

/// <summary>
/// Communication.Runtime DI 注册（文档 #42）：
/// Registry / Compiler / Catalog / StateStore / RuntimeHost 一次注册；
/// 具体协议 Driver 由各 Driver 项目的扩展方法通过 <see cref="AddProtocolDriver{TDriver}"/> 追加注册。
/// </summary>
public static class DependencyInjection
{
    /// <summary>注册设备通信运行时核心服务。</summary>
    public static IServiceCollection AddDpsCommunicationRuntime(this IServiceCollection services)
    {
        services.AddOptions<DeviceRuntimeOptions>()
            .Validate(options => !string.IsNullOrWhiteSpace(options.RuntimeGraphContractVersion),
                "RuntimeGraphContractVersion is required.")
            .Validate(options => options.QueueCapacity is >= 1 and <= 65536,
                "QueueCapacity must be between 1 and 65536.")
            .Validate(options => options.ReconnectMinMs >= 1,
                "ReconnectMinMs must be positive.")
            .Validate(options => options.ReconnectMaxMs >= options.ReconnectMinMs,
                "ReconnectMaxMs must be at least ReconnectMinMs.")
            .Validate(options => options.MaxConsecutiveReconnects >= 1,
                "MaxConsecutiveReconnects must be at least 1.")
            .Validate(options => !options.EnableBackgroundFaultRecovery || options.FaultedProbeIntervalMs >= 1000,
                "FaultedProbeIntervalMs must be at least 1000ms when EnableBackgroundFaultRecovery is enabled.")
            .Validate(options => options.SyncTimeoutMs >= 100,
                "SyncTimeoutMs must be at least 100.");

        RegisterCore(services);
        return services;
    }

    /// <summary>
    /// 注册设备通信运行时核心服务，并绑定 <c>Communication</c> 配置节
    /// （QueueCapacity/ReconnectMinMs/ReconnectMaxMs 等现场默认值；生产部署须现场签署，见 appsettings 说明）。
    /// </summary>
    public static IServiceCollection AddDpsCommunicationRuntime(
        this IServiceCollection services,
        Microsoft.Extensions.Configuration.IConfiguration configuration)
    {
        services.AddOptions<DeviceRuntimeOptions>()
            .Bind(configuration.GetSection("Communication"))
            .Validate(options => !string.IsNullOrWhiteSpace(options.RuntimeGraphContractVersion),
                "RuntimeGraphContractVersion is required.")
            .Validate(options => options.QueueCapacity is >= 1 and <= 65536,
                "QueueCapacity must be between 1 and 65536.")
            .Validate(options => options.ReconnectMinMs >= 1,
                "ReconnectMinMs must be positive.")
            .Validate(options => options.ReconnectMaxMs >= options.ReconnectMinMs,
                "ReconnectMaxMs must be at least ReconnectMinMs.")
            .Validate(options => options.MaxConsecutiveReconnects >= 1,
                "MaxConsecutiveReconnects must be at least 1.")
            .Validate(options => !options.EnableBackgroundFaultRecovery || options.FaultedProbeIntervalMs >= 1000,
                "FaultedProbeIntervalMs must be at least 1000ms when EnableBackgroundFaultRecovery is enabled.")
            .Validate(options => options.SyncTimeoutMs >= 100,
                "SyncTimeoutMs must be at least 100.");

        RegisterCore(services);
        return services;
    }

    private static void RegisterCore(IServiceCollection services)
    {
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<ProtocolDriverRegistry>();
        services.AddSingleton<BindingCompiler>();
        services.AddSingleton(DeviceStateStoreFactory);
        services.AddSingleton<DeviceCatalog>(static provider =>
            DeviceCatalog.Empty(
                provider.GetRequiredService<BindingCompiler>(),
                provider.GetRequiredService<ICommunicationProfileSource>()));
        services.AddSingleton<DeviceRuntimeRegistry>();
        services.AddSingleton<Func<DeviceCatalog?>>(provider =>
        {
            var registry = provider.GetRequiredService<DeviceRuntimeRegistry>();
            return () => registry.CurrentCatalog;
        });
        services.AddSingleton(PlcErrorMappingCatalog.Unconfigured);
        services.AddSingleton<IDeviceIo, DeviceIoService>();
        services.TryAddSingleton<IDeviceLedgerSource, InMemoryDeviceLedgerSource>();
        services.TryAddSingleton<ICommunicationProfileSource, InMemoryCommunicationProfileSource>();
        services.TryAddSingleton<Domec.DPS.Communication.Runtime.Auditing.IDeviceWriteAuditSink,
            Domec.DPS.Communication.Runtime.Auditing.NullDeviceWriteAuditSink>();
        // Runtime Host 以单一实例同时充当 HostedService、目录重载与健康快照读取端口（文档 #42/#48）。
        services.AddSingleton<DeviceRuntimeHost>();
        services.AddHostedService(static provider => provider.GetRequiredService<DeviceRuntimeHost>());
        services.AddSingleton<IDeviceCatalogReloader>(static provider =>
            provider.GetRequiredService<DeviceRuntimeHost>());
        services.AddSingleton<IDeviceRuntimeHealthReader>(static provider =>
            provider.GetRequiredService<DeviceRuntimeHost>());
        services.AddSingleton<Domec.DPS.Communication.Runtime.Runtime.IDeviceConnectionOperator>(static provider =>
            provider.GetRequiredService<DeviceRuntimeHost>());
    }

    /// <summary>追加注册一个协议驱动（由各 Driver 项目调用，可多次）。</summary>
    public static IServiceCollection AddProtocolDriver<TDriver>(this IServiceCollection services)
        where TDriver : class, IProtocolDriver
    {
        services.AddSingleton<IProtocolDriver, TDriver>();
        return services;
    }

    private static DeviceStateStore DeviceStateStoreFactory(IServiceProvider provider) =>
        new(
            provider.GetRequiredService<TimeProvider>(),
            provider.GetRequiredService<ILogger<DeviceStateStore>>());
}
