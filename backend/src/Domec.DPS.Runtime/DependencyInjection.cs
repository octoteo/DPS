using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Pallets;
using Domec.DPS.Application.Production;
using Domec.DPS.Application.Realtime;
using Domec.DPS.Application.Recipes;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Communication.Abstractions.Io;
using Domec.DPS.Communication.Runtime.Catalog;
using Domec.DPS.Runtime.Commands;
using Domec.DPS.Runtime.Devices;
using Domec.DPS.Runtime.Devices.Camera;
using Domec.DPS.Runtime.Devices.InteractionLogs;
using Domec.DPS.Runtime.Devices.StationHandlers;
using Domec.DPS.Runtime.Inspection;
using Domec.DPS.Runtime.Production;
using Domec.DPS.Runtime.Projection;
using Domec.DPS.Runtime.Realtime;
using Domec.DPS.Runtime.Recipes;
using Domec.DPS.Runtime.Watchdog;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Domec.DPS.Runtime;

public static class DependencyInjection
{
    public static IServiceCollection AddDpsRuntime(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddOptions<RuntimeOptions>()
            .Bind(configuration.GetSection(RuntimeOptions.SectionName))
            .Validate(options => options.ProductionQueueCapacity is >= 16 and <= 4096,
                "ProductionQueueCapacity must be between 16 and 4096.")
            .Validate(options => options.ExecutionQueueCapacity is >= 4 and <= 1024,
                "ExecutionQueueCapacity must be between 4 and 1024.")
            .Validate(options => options.OutboxBatchSize is >= 1 and <= 1024,
                "OutboxBatchSize must be between 1 and 1024.")
            .Validate(options => options.OutboxPollIntervalMilliseconds is >= 10 and <= 5000,
                "OutboxPollIntervalMilliseconds must be between 10 and 5000.")
            .Validate(
                options => options.OutboxHealthStaleAfterMilliseconds is >= 1000 and <= 60000 &&
                    options.OutboxHealthStaleAfterMilliseconds >= options.OutboxPollIntervalMilliseconds * 2,
                "OutboxHealthStaleAfterMilliseconds must be 1000..60000 and at least twice the poll interval.")
            .ValidateOnStart();

        services.AddOptions<InspectionRuntimeOptions>()
            .Bind(configuration.GetSection(InspectionRuntimeOptions.SectionName));
        services.AddOptions<InspectionWeightPolicyOptions>()
            .Bind(configuration.GetSection("Inspection:WeightPolicy"));
        services.AddOptions<InspectionRoutingPolicyOptions>()
            .Bind(configuration.GetSection("Inspection:RoutingPolicy"));
        services.AddOptions<ControlLeaseOptions>()
            .Bind(configuration.GetSection(ControlLeaseOptions.SectionName));
        services.AddOptions<RuntimeProjectionOptions>()
            .Bind(configuration.GetSection(RuntimeProjectionOptions.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<RuntimeProjectionOptions>, RuntimeProjectionOptionsValidator>();

        services.AddSingleton<IRuntimeVersionClock, RuntimeVersionClock>();
        services.AddSingleton<RuntimeConsistencyGate>();
        services.AddSingleton<CommandExecutionQueue>();
        services.AddSingleton<ICommandExecutor, SystemPingCommandExecutor>();
        // 内存回退实现先注册；AddDpsPersistence 后注册真实 SqlSugar 实现覆盖。
        services.TryAddSingleton<IAlarmStore, InMemoryAlarmStore>();
        services.AddSingleton<ICommandExecutorCatalog, CommandExecutorCatalog>();
        services.AddOptions<InspectionHardwareOptions>()
            .BindConfiguration(InspectionHardwareOptions.SectionName);

        // 注册受管相机长连接保活会话与专属驱动
        services.AddSingleton<ICameraDriver, HikvisionModbusCameraDriver>();

        // 注册工位复合操作策略处理器 (开闭原则 OCP)
        services.AddSingleton<IStationOperationHandler, Station3011WriteScanResultHandler>();
        services.AddSingleton<IStationOperationHandler, Station3012WriteScaleResultHandler>();
        services.AddSingleton<IStationOperationHandler, Station3022WriteRoutingResultHandler>();
        services.AddSingleton<IStationOperationHandler, Station3011ClearHandshakeHandler>();
        services.AddSingleton<IStationOperationHandler, Station3012ClearHandshakeHandler>();
        // 抓取位（3028 / 3032）握手：数据接收确认、取料完成回写、握手复位与人工确认重采
        services.AddSingleton<IStationOperationHandler, StationArrivalDataAckHandler>();
        services.AddSingleton<IStationOperationHandler, StationPickDoneWritebackHandler>();
        services.AddSingleton<IStationOperationHandler, StationPickChannelAdmissionHandler>();
        services.AddSingleton<IStationOperationHandler, StationArrivalHandshakeResetHandler>();
        services.AddSingleton<IStationOperationHandler, StationPickArrivalRecollectHandler>();

        // 注册设备通信与交互日志 (无锁内存通道 + 环形热区 + 后台批量刷盘与双重滚动淘汰)
        services.AddSingleton<IDeviceInteractionLogger, DeviceInteractionLogger>();
        services.AddSingleton<TraceRegistry>();
        services.AddHostedService<DeviceInteractionLogFlushWorker>();
        services.AddHostedService<DeviceInteractionLogRetentionWorker>();

        services.TryAddSingleton<IProductionSideEffectStore, UnavailableProductionSideEffectStore>();
        // 真实派发器仅在宿主注册了统一设备 I/O 时启用，否则回退占位实现（不尝试任何 I/O）；
        // TryAdd 保证调用方预注册的派发器（如测试替身）不被覆盖。
        services.TryAddSingleton<IDeviceSideEffectDispatcher>(provider =>
            provider.GetService<IDeviceIo>() is { } deviceIo
                ? new DeviceIoSideEffectDispatcher(
                    deviceIo,
                    provider.GetService<ICameraDriver>(),
                    provider.GetServices<IStationOperationHandler>(),
                    provider.GetService<IDeviceInteractionLogger>(),
                    provider.GetService<DeviceCatalog>(),
                    provider.GetService<Func<DeviceCatalog?>>())
                : new UnavailableDeviceSideEffectDispatcher());
        services.TryAddSingleton<IDeviceWriteChannel>(provider =>
            new DeviceWriteChannel(provider.GetService<IDeviceIo>(), provider.GetService<Microsoft.Extensions.Logging.ILogger<DeviceWriteChannel>>()));
        services.AddSingleton<IPeripheralObservabilityService, Domec.DPS.Runtime.Inspection.PeripheralObservabilityService>();
        services.AddSingleton<InspectionOrchestrationWorker>();
        services.AddSingleton<PalletizerOrchestrationWorker>();
        services.AddSingleton<ISideEffectResultObserver>(provider => provider.GetRequiredService<InspectionOrchestrationWorker>());
        services.AddSingleton<IWeightJudgmentPolicyProvider, ConfiguredWeightJudgmentPolicyProvider>();
        services.AddSingleton<IRoutingPolicyProvider, ConfiguredRoutingPolicyProvider>();

        services.AddSingleton<ProductionCoordinator>();
        services.AddSingleton<IProductionCoordinator>(provider => provider.GetRequiredService<ProductionCoordinator>());
        services.AddHostedService(provider => provider.GetRequiredService<ProductionCoordinator>());
        services.AddHostedService<CommandRecoveryService>();
        services.AddHostedService<CommandExecutionWorker>();
        services.AddHostedService<DeviceSideEffectDispatchWorker>();
        services.AddHostedService(provider => provider.GetRequiredService<InspectionOrchestrationWorker>());
        services.AddHostedService(provider => provider.GetRequiredService<PalletizerOrchestrationWorker>());
        services.AddSingleton<PalletStationMatrixSynchronizer>();
        services.AddSingleton<IPalletStationMatrixSynchronizer>(provider => provider.GetRequiredService<PalletStationMatrixSynchronizer>());
        services.AddHostedService(provider => provider.GetRequiredService<PalletStationMatrixSynchronizer>());
        services.AddSingleton<IPalletPresenceObservationStore, PalletPresenceObservationStore>();
        services.AddSingleton<PalletPresenceObserver>();
        services.AddHostedService(provider => provider.GetRequiredService<PalletPresenceObserver>());
        // 通用设备心跳脉冲看门狗服务 (Universal Watchdog Pulse Service)
        // 1. 码垛设备 (ROBOT-01)：固定脉冲置位模式（每秒写入常数 1，由 PLC 消费并清零）
        services.AddSingleton<IPulseTarget>(provider =>
        {
            var options = provider.GetService<IOptions<InspectionRuntimeOptions>>();
            var deviceId = options?.Value?.RobotDeviceId ?? "ROBOT-01";
            return new PulseTarget<short>(
                deviceId,
                PalletizerRobotProfile.Host.Heartbeat,
                new ConstantPulseGenerator<short>(1),
                TimeSpan.FromSeconds(1));
        });

        // 2. 主输送线设备 (CONVEYOR-01)：布尔交替翻转模式（每秒 true/false 方波脉冲）
        services.AddSingleton<IPulseTarget>(provider =>
        {
            var options = provider.GetService<IOptions<InspectionRuntimeOptions>>();
            var deviceId = options?.Value?.ConveyorDeviceId ?? "CONVEYOR-01";
            return new PulseTarget<bool>(
                deviceId,
                ConveyorProfile.Watchdog.RemoteHeartbeat,
                new BooleanToggleGenerator(),
                TimeSpan.FromSeconds(1));
        });

        services.AddSingleton<UniversalWatchdogService>();
        services.AddSingleton<IWatchdogPulseManager>(provider => provider.GetRequiredService<UniversalWatchdogService>());
        services.AddHostedService(provider => provider.GetRequiredService<UniversalWatchdogService>());

        // 码垛看门狗兼容门面（委托给 UniversalWatchdogService，保持既有单测与诊断接口零回归）
        services.AddSingleton<PalletizerWatchdogService>();
        services.AddHostedService(provider => provider.GetRequiredService<PalletizerWatchdogService>());
        services.AddSingleton<PalletizerAlarmParserService>();
        services.AddSingleton<IPalletizerAlarmParserService>(provider => provider.GetRequiredService<PalletizerAlarmParserService>());
        services.AddHostedService(provider => provider.GetRequiredService<PalletizerAlarmParserService>());
        services.AddSingleton<PlcDialogCoordinator>();
        services.AddSingleton<IPlcDialogCoordinator>(provider => provider.GetRequiredService<PlcDialogCoordinator>());
        services.AddHostedService(provider => provider.GetRequiredService<PlcDialogCoordinator>());
        services.AddSingleton<ForkliftOfflineSafetyService>();
        services.AddHostedService<StartupReconcileWorker>();
        services.AddSingleton<RealtimeDeliveryHealthState>();
        services.AddSingleton<IRealtimeDeliveryHealthReader>(
            provider => provider.GetRequiredService<RealtimeDeliveryHealthState>());
        services.AddHostedService<RealtimeOutboxDispatcher>();

        services.AddSingleton<IRuntimeOperatingModeCoordinator, RuntimeOperatingModeCoordinator>();
        services.AddSingleton<IRuntimeProjectionReader, RuntimeProjectionReader>();
        // 测试宿主可能用替身替换 IRuntimeProjectionReader（不实现快照接口），
        // 此时经 facade 委派（替身本身不加闸，无死锁风险）。
        services.AddSingleton<IRuntimeProjectionSnapshot>(provider =>
        {
            var reader = provider.GetService<IRuntimeProjectionReader>();
            return reader switch
            {
                IRuntimeProjectionSnapshot snapshot => snapshot,
                IRuntimeProjectionReader registered => new DelegatingRuntimeProjectionSnapshot(registered),
                _ => new DelegatingRuntimeProjectionSnapshot(new UnavailableRuntimeProjectionReader()),
            };
        });
        return services;
    }

    public static IServiceCollection AddDpsMaterialRuntime(this IServiceCollection services)
    {
        services.AddSingleton<ICommandExecutor, MaterialSaveCommandExecutor>();
        services.AddSingleton<ICommandExecutor, MaterialDeleteCommandExecutor>();
        services.AddSingleton<ICommandExecutor, BomCreateHeaderCommandExecutor>();
        services.AddSingleton<ICommandExecutor, BomUpdateHeaderCommandExecutor>();
        services.AddSingleton<ICommandExecutor, BomDeleteHeaderCommandExecutor>();
        services.AddSingleton<ICommandExecutor, BomBatchDeleteHeadersCommandExecutor>();
        services.AddSingleton<ICommandExecutor, BomAddItemCommandExecutor>();
        services.AddSingleton<ICommandExecutor, BomUpdateItemCommandExecutor>();
        services.AddSingleton<ICommandExecutor, BomRemoveItemCommandExecutor>();
        services.AddSingleton<ICommandExecutor, BomBatchRemoveItemsCommandExecutor>();
        services.AddSingleton<ICommandExecutor, BomBatchImportCommandExecutor>();
        services.AddSingleton<ICommandExecutor, PalletSaveCommandExecutor>();
        services.AddSingleton<ICommandExecutor, PalletDeleteCommandExecutor>();
        return services;
    }

    public static IServiceCollection AddDpsCapabilityRuntime(this IServiceCollection services)
    {
        services.AddSingleton<ICommandExecutor, CapabilitySaveDraftCommandExecutor>();
        services.AddSingleton<ICommandExecutor, CapabilityActivateCommandExecutor>();
        return services;
    }

    public static IServiceCollection AddDpsDeviceRuntime(this IServiceCollection services)
    {
        services.AddSingleton<ICommandExecutor, DeviceLedgerSaveCommandExecutor>();
        services.AddSingleton<ICommandExecutor, DeviceLedgerActivateCommandExecutor>();
        services.AddSingleton<ICommandExecutor, DeviceLedgerDraftDiscardCommandExecutor>();
        services.AddSingleton<ICommandExecutor, ObservationResynchronizeCommandExecutor>();
        services.AddSingleton<ICommandExecutor, ObservationRebuildCommandExecutor>();
        services.AddHostedService<DeviceActivationRecoveryService>();
        return services;
    }

    public static IServiceCollection AddDpsRecipeRuntime(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddOptions<RecipeSiteConstraintsOptions>()
            .Bind(configuration.GetSection(RecipeSiteConstraintsOptions.SectionName));
        services.AddSingleton<IRecipeConstraintSource>(provider =>
        {
            // 核心工艺约束（夹爪/标签/力矩/箱间距）仍来自配置节。
            // 托盘规格改由托盘主数据提供（方案 C：启用托盘规格必须全一致）。
            var options = provider.GetRequiredService<IOptions<RecipeSiteConstraintsOptions>>().Value;
            return PalletBackedRecipeConstraintSource.IsCoreConstraintsConfigured(options)
                ? new PalletBackedRecipeConstraintSource(
                    provider.GetRequiredService<IPalletRepository>(),
                    Options.Create(options),
                    provider.GetRequiredService<ILogger<PalletBackedRecipeConstraintSource>>())
                : new UnconfiguredRecipeConstraintSource();
        });
        services.AddSingleton<IRecipeCompilationService, RecipeCompilationService>();
        services.AddSingleton<RecipeDependencyInvalidationPlanner>();
        services.AddSingleton<ICommandExecutor, RecipeSaveDraftCommandExecutor>();
        services.AddSingleton<ICommandExecutor, RecipeCreateRevisionCommandExecutor>();
        services.AddSingleton<ICommandExecutor, RecipePublishCommandExecutor>();
        return services;
    }

    public static IServiceCollection AddDpsProductionRuntime(this IServiceCollection services)
    {



        services.AddSingleton<Domain.Production.IPalletStationAllocator, Domain.Production.PalletStationAllocator>();
        foreach (var commandType in new[] { CommandTypes.StationRegister, CommandTypes.StationUpdateConfig, CommandTypes.StationSetPalletPresence })
        {
            services.AddSingleton<ICommandExecutor>(provider => ActivatorUtilities.CreateInstance<StationCommandExecutor>(provider, commandType));
        }
        services.AddSingleton<ICommandExecutor, PalletStartCycleCommandExecutor>();
        services.AddSingleton<ICommandExecutor, PalletRequestClearCommandExecutor>();
        services.AddSingleton<ICommandExecutor, PalletConfirmClearedCommandExecutor>();
        services.AddSingleton<ICommandExecutor, PalletUpdateOrderCommandExecutor>();
        services.AddSingleton<ICommandExecutor, PalletDeleteOrderCommandExecutor>();
        services.AddSingleton<ICommandExecutor, PalletBatchDeleteOrdersCommandExecutor>();
        services.AddSingleton<ICommandExecutor, InspectionProcessSignalCommandExecutor>();
        services.AddSingleton<ICommandExecutor, RecollectPickArrivalCommandExecutor>();
        services.AddSingleton<ICommandExecutor, RecoveryResolveTaskCommandExecutor>();
        services.AddSingleton<ICommandExecutor, ControlLeaseAcquireCommandExecutor>();
        services.AddSingleton<ICommandExecutor, ControlLeaseHeartbeatCommandExecutor>();
        services.AddSingleton<ICommandExecutor, ControlLeaseReleaseCommandExecutor>();
        services.AddSingleton<ICommandExecutor, ControlLeaseForceTakeoverCommandExecutor>();
        services.AddSingleton<ICommandExecutor, RemoteControlSetEnabledCommandExecutor>();
        services.AddSingleton<ICommandExecutor, CalibrationSaveCommandExecutor>();
        services.AddSingleton<ICommandExecutor, DeviceStartJogCommandExecutor>();
        services.AddSingleton<ICommandExecutor, DeviceStopJogCommandExecutor>();
        services.AddSingleton<ICommandExecutor, DeviceSetSuctionCommandExecutor>();
        services.AddSingleton<ICommandExecutor, DeviceManualPositionCommandExecutor>();
        services.AddSingleton<ICommandExecutor, DeviceHomeCommandExecutor>();
        services.AddSingleton<ICommandExecutor, DeviceParkCommandExecutor>();
        services.AddSingleton<ICommandExecutor, DeviceCalibrateCommandExecutor>();
        services.AddSingleton<ICommandExecutor, DeviceAcknowledgePlcDialogCommandExecutor>();
        services.AddSingleton<ICommandExecutor, DeviceSetAxisEnableCommandExecutor>();
        services.AddSingleton<ICommandExecutor, DeviceResetFlowCommandExecutor>();
        services.AddSingleton<ICommandExecutor, DeviceWritePointCommandExecutor>();
        services.AddSingleton<ICommandExecutor, LabelBindMaterialCommandExecutor>();
        services.AddSingleton<ICommandExecutor, LabelCreateCommandExecutor>();
        services.AddSingleton<ICommandExecutor, LabelRemoveCommandExecutor>();
        services.AddSingleton<ICommandExecutor, LabelBatchRemoveCommandExecutor>();
        services.AddSingleton<ICommandExecutor, LabelUpdateCommandExecutor>();
        services.AddSingleton<ICommandExecutor, LabelBatchImportCommandExecutor>();
        services.AddSingleton<ICommandExecutor, LabelSyncFromMesCommandExecutor>();
        services.TryAddSingleton<Domec.DPS.Runtime.Mes.IMesEnrichmentQueue, Domec.DPS.Runtime.Mes.MesEnrichmentQueue>();
        services.AddHostedService<Domec.DPS.Runtime.Mes.MesEnrichmentWorker>();
        services.TryAddSingleton<Domec.DPS.Communication.Abstractions.Mes.IMesIntegrationClient, Domec.DPS.Runtime.Mes.MesIntegrationClient>();
        services.TryAddSingleton<Domec.DPS.Application.Production.IMesOutboxStore, Domec.DPS.Runtime.Mes.InMemoryMesOutboxStore>();
        services.AddHostedService<Domec.DPS.Runtime.Mes.MesOutboxWorker>();
        return services;
    }

    /// <summary>
    /// 将容器中已注册的 IDeviceIo 动态包装为具备耗时度量与时序遥测能力的 TelemetryDeviceIoDecorator。
    /// 自动覆盖西门子双机械手 (ROBOT-01/02)、输送线分流 (CONVEYOR-01)、扫码称重与 20 个托盘工位。
    /// </summary>
    public static IServiceCollection AddDeviceIoTelemetryDecorator(this IServiceCollection services)
    {
        var descriptor = services.FirstOrDefault(d => d.ServiceType == typeof(IDeviceIo));
        if (descriptor != null)
        {
            services.Remove(descriptor);

            if (descriptor.ImplementationType != null)
            {
                services.AddSingleton(descriptor.ImplementationType);
                services.AddSingleton<IDeviceIo>(sp =>
                {
                    var inner = (IDeviceIo)sp.GetRequiredService(descriptor.ImplementationType);
                    var logger = sp.GetRequiredService<IDeviceInteractionLogger>();
                    var traceRegistry = sp.GetService<TraceRegistry>();
                    return new TelemetryDeviceIoDecorator(inner, logger, traceRegistry);
                });
            }
            else if (descriptor.ImplementationFactory != null)
            {
                services.AddSingleton<IDeviceIo>(sp =>
                {
                    var inner = (IDeviceIo)descriptor.ImplementationFactory(sp);
                    var logger = sp.GetRequiredService<IDeviceInteractionLogger>();
                    var traceRegistry = sp.GetService<TraceRegistry>();
                    return new TelemetryDeviceIoDecorator(inner, logger, traceRegistry);
                });
            }
            else if (descriptor.ImplementationInstance != null)
            {
                var inner = (IDeviceIo)descriptor.ImplementationInstance;
                services.AddSingleton<IDeviceIo>(sp =>
                {
                    var logger = sp.GetRequiredService<IDeviceInteractionLogger>();
                    var traceRegistry = sp.GetService<TraceRegistry>();
                    return new TelemetryDeviceIoDecorator(inner, logger, traceRegistry);
                });
            }
        }
        return services;
    }
}
