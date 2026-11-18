using Domec.DPS.Application.Auditing;
using Domec.DPS.Application.Capabilities;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Devices;
using Domec.DPS.Application.Dicts;
using Domec.DPS.Application.Materials;
using Domec.DPS.Application.Pallets;
using Domec.DPS.Application.Production;
using Domec.DPS.Application.Realtime;
using Domec.DPS.Application.Recipes;
using Domec.DPS.Communication.Runtime.Auditing;
using Domec.DPS.Communication.Runtime.Ledger;
using Domec.DPS.Persistence.SqlSugar.Auditing;
using Domec.DPS.Persistence.SqlSugar.Backup;
using Domec.DPS.Persistence.SqlSugar.Capabilities;
using Domec.DPS.Persistence.SqlSugar.Commands;
using Domec.DPS.Persistence.SqlSugar.Alarms;
using Domec.DPS.Persistence.SqlSugar.Devices;
using Domec.DPS.Persistence.SqlSugar.Dicts;
using Domec.DPS.Persistence.SqlSugar.Materials;
using Domec.DPS.Persistence.SqlSugar.Migrations;
using Domec.DPS.Persistence.SqlSugar.Pallets;
using Domec.DPS.Persistence.SqlSugar.Production;
using Domec.DPS.Persistence.SqlSugar.Recipes;
using Domec.DPS.Persistence.SqlSugar.Repositories;
using Domec.DPS.Persistence.SqlSugar.SystemConfigs;
using Domec.DPS.Domain.Production;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SqlSugar;

namespace Domec.DPS.Persistence.SqlSugar;

public static class DependencyInjection
{
    public static IServiceCollection AddDpsPersistence(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddOptions<DpsDatabaseOptions>()
            .Bind(configuration.GetSection(DpsDatabaseOptions.SectionName))
            .Validate(options => !string.IsNullOrWhiteSpace(options.DatabasePath), "DatabasePath is required.")
            .Validate(options => options.BusyTimeoutSeconds is >= 1 and <= 60,
                "BusyTimeoutSeconds must be between 1 and 60.")
            .ValidateOnStart();

        services.AddSingleton<ISqlSugarClient>(provider =>
        {
            var options = provider.GetRequiredService<Microsoft.Extensions.Options.IOptions<DpsDatabaseOptions>>().Value;
            var path = Path.GetFullPath(options.DatabasePath, AppContext.BaseDirectory);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var connectionString = $"Data Source={path};Cache=Shared;Pooling=True;Foreign Keys=True;Default Timeout={options.BusyTimeoutSeconds}";
            return new SqlSugarScope(new ConnectionConfig
            {
                ConnectionString = connectionString,
                DbType = DbType.Sqlite,
                IsAutoCloseConnection = true,
                InitKeyType = InitKeyType.Attribute,
                MoreSettings = new ConnMoreSettings
                {
                    IsAutoRemoveDataCache = true,
                },
            });
        });

        services.AddSingleton<ICommandStore, SqlSugarCommandStore>();
        services.AddSingleton<IProductionSideEffectStore, SqlSugarProductionSideEffectStore>();
        services.AddSingleton<IAlarmStore, SqlSugarAlarmStore>();
        // 系统参数域：Store 与 Reader 同实例（读取器共享写透失效缓存）。
        services.AddSingleton<SqlSugarSystemConfigStore>();
        services.AddSingleton<ISystemConfigStore>(static provider => provider.GetRequiredService<SqlSugarSystemConfigStore>());
        services.AddSingleton<ISystemConfigReader>(static provider => provider.GetRequiredService<SqlSugarSystemConfigStore>());
        // 数据字典基础设施域：并发快照读写缓存与单事实源持久化。
        services.AddSingleton<IDictStore, SqlSugarDictStore>();
        services.AddSingleton<ICommandAuditReader, SqlSugarCommandAuditReader>();
        services.AddSingleton<IMaterialRepository, SqlSugarMaterialRepository>();
        services.AddSingleton<IPalletRepository, SqlSugarPalletRepository>();
        services.AddSingleton<ICapabilityRepository, SqlSugarCapabilityRepository>();
        services.AddSingleton<ICapabilityImpactReader, SqlSugarCapabilityImpactReader>();
        services.AddSingleton<IRealtimeOutboxStore, SqlSugarRealtimeOutboxStore>();
        services.AddSingleton<IDeviceLedgerRepository, SqlSugarDeviceLedgerRepository>();
        services.AddSingleton<IRecipeRepository, SqlSugarRecipeRepository>();
        services.AddSingleton<IProductionRepository, SqlSugarProductionRepository>();
        services.AddSingleton<IInspectionRepository, SqlSugarInspectionRepository>();
        services.AddSingleton<Domec.DPS.Application.Production.IMesOutboxStore, SqlSugarMesOutboxStore>();
        services.AddSingleton<IRecoveryRepository, SqlSugarRecoveryRepository>();
        services.AddSingleton<IControlLeaseRepository, SqlSugarControlLeaseRepository>();
        services.AddSingleton<IPalletStationCalibrationRepository, SqlSugarPalletStationCalibrationRepository>();
        services.AddSingleton<IDeviceWriteAuditRecorder, SqlSugarDeviceWriteAuditRecorder>();
        services.AddSingleton<IDeviceInteractionLogStore, SqlSugarDeviceInteractionLogStore>();
        services.AddSingleton<IDeviceWriteAuditReader>(static provider =>
            provider.GetRequiredService<IDeviceWriteAuditRecorder>() is SqlSugarDeviceWriteAuditRecorder recorder
                ? recorder
                : throw new InvalidOperationException(
                    "IDeviceWriteAuditRecorder must be implemented by SqlSugarDeviceWriteAuditRecorder."));
        // 设备台账来源与 Profile 解析（覆盖 Communication.Runtime 注册的内存实现）。
        services.AddSingleton<IDeviceLedgerSource, SqlSugarDeviceLedgerSource>();
        services.AddSingleton<ICommunicationProfileSource, SqlSugarCommunicationProfileSource>();
        // 写审计下沉：DeviceRuntime 经此端口把 device_write_audit 落库（与 Recorder 同一实例）。
        services.AddSingleton<IDeviceWriteAuditSink>(static provider =>
            provider.GetRequiredService<IDeviceWriteAuditRecorder>() is SqlSugarDeviceWriteAuditRecorder recorder
                ? recorder
                : throw new InvalidOperationException(
                    "IDeviceWriteAuditRecorder must be implemented by SqlSugarDeviceWriteAuditRecorder."));
        services.AddSingleton<IBusinessDatabaseMigrator, BusinessDatabaseMigrator>();
        services.AddSingleton<BackupManifestGenerator>();
        services.AddSingleton<RestoreValidator>();
        return services;
    }
}
