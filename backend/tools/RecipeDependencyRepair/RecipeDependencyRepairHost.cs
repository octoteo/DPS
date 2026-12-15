using Domec.DPS.Persistence.SqlSugar;
using Domec.DPS.Runtime;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Domec.DPS.Tools.RecipeDependencyRepair;

/// <summary>
/// 与生产 Server 使用同一套持久化、Runtime 版本时钟、真实 RecipeCompilationService 与配方领域模型。
/// 仅用于离线维护窗口（Server 停止时）执行，避免绕过生产 Single Writer。
/// </summary>
public static class RecipeDependencyRepairHost
{
    public static ServiceProvider CreateProvider(
        string databasePath,
        IReadOnlyDictionary<string, string?>? configurationOverrides = null)
    {
        var values = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        if (configurationOverrides is not null)
        {
            foreach (var pair in configurationOverrides)
            {
                values[pair.Key] = pair.Value;
            }
        }
        values["Persistence:Dps:DatabasePath"] = Path.GetFullPath(databasePath);
        values["Persistence:Dps:BusyTimeoutSeconds"] = "5";

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(values)
            .Build();

        var services = new ServiceCollection();
        services.AddLogging(builder => builder.SetMinimumLevel(LogLevel.Warning));
        services.AddDpsPersistence(configuration);
        services.AddDpsRuntime(configuration);
        services.AddDpsRecipeRuntime(configuration);
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<RecipeDependencyRepairer>();
        return services.BuildServiceProvider();
    }
}
