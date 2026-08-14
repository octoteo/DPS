using Domec.DPS.Application.Auditing;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Realtime;
using Domec.DPS.Application.Materials;
using Domec.DPS.Application.Capabilities;
using Domec.DPS.Persistence.SqlSugar.Auditing;
using Domec.DPS.Persistence.SqlSugar.Commands;
using Domec.DPS.Persistence.SqlSugar.Migrations;
using Domec.DPS.Persistence.SqlSugar.Materials;
using Domec.DPS.Persistence.SqlSugar.Capabilities;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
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
        services.AddSingleton<ICommandAuditReader, SqlSugarCommandAuditReader>();
        services.AddSingleton<IMaterialRepository, SqlSugarMaterialRepository>();
        services.AddSingleton<ICapabilityRepository, SqlSugarCapabilityRepository>();
        services.AddSingleton<ICapabilityImpactReader, SqlSugarCapabilityImpactReader>();
        services.AddSingleton<IRealtimeOutboxStore, SqlSugarRealtimeOutboxStore>();
        services.AddSingleton<IBusinessDatabaseMigrator, BusinessDatabaseMigrator>();
        return services;
    }
}
