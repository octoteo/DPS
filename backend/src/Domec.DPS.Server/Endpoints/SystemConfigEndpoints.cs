using Domec.DPS.Application.Commands;
using Domec.DPS.Contracts;
using Domec.DPS.Contracts.Production;
using Domec.DPS.Persistence.SqlSugar;
using Domec.DPS.Server.Security;
using Microsoft.Extensions.Options;

namespace Domec.DPS.Server.Endpoints;

/// <summary>
/// 系统参数域查询投影：在线可改参数（分页）与部署参数（appsettings 生效值只读）。
/// 写操作经 SystemConfig.Save / SystemConfig.Delete Command Contract 执行。
/// </summary>
internal static class SystemConfigEndpoints
{
    public static IEndpointRouteBuilder MapSystemConfigEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/v1/system/configs", GetConfigsAsync)
            .WithTags("System")
            .Produces<SystemConfigsResponse>()
            .ProducesValidationProblem()
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .RequireAuthorization(Permissions.SystemRead);
        endpoints.MapGet("/api/v1/system/deployment-settings", GetDeploymentSettingsAsync)
            .WithTags("System")
            .Produces<DeploymentSettingsResponse>()
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .RequireAuthorization(Permissions.SystemRead);
        return endpoints;
    }

    private static async Task<IResult> GetConfigsAsync(
        int? page,
        int? pageSize,
        string? group,
        string? search,
        ISystemConfigStore configStore,
        CancellationToken cancellationToken)
    {
        var requestedPage = page ?? 1;
        var requestedPageSize = pageSize ?? 50;
        var errors = new Dictionary<string, string[]>();
        if (requestedPage < 1) errors["page"] = ["page must be greater than or equal to 1."];
        if (requestedPageSize is < 1 or > 200) errors["pageSize"] = ["pageSize must be between 1 and 200."];
        if (group?.Length > 64) errors["group"] = ["group must not exceed 64 characters."];
        if (search?.Length > 128) errors["search"] = ["search must not exceed 128 characters."];
        if (errors.Count > 0) return Results.ValidationProblem(errors);

        var result = await configStore.ReadPageAsync(
            requestedPage,
            requestedPageSize,
            string.IsNullOrWhiteSpace(group) ? null : group.Trim(),
            string.IsNullOrWhiteSpace(search) ? null : search.Trim(),
            cancellationToken).ConfigureAwait(false);
        return Results.Ok(new SystemConfigsResponse(
            result.Items.Select(Map).ToArray(),
            result.Page,
            result.PageSize,
            result.Total));
    }

    private static Task<IResult> GetDeploymentSettingsAsync(
        HttpContext httpContext,
        IOptions<SecurityTransportOptions> securityOptions,
        IOptions<ReleaseOptions> releaseOptions,
        IOptions<DpsDatabaseOptions> databaseOptions)
    {
        var configuration = httpContext.RequestServices.GetRequiredService<IConfiguration>();
        var constraints = new List<DeploymentSettingConstraint>();
        foreach (var item in configuration.GetSection("Recipes:SiteConstraints").GetChildren())
        {
            // 数组型约束（如 AllowedLabelFaces）展开为逗号拼接；叶子键直接取值。
            var value = item.Value;
            if (value is null)
            {
                var joined = string.Join(
                    ",",
                    item.GetChildren().Select(child => child.Value).Where(childValue => childValue is not null));
                value = joined;
            }
            if (!string.IsNullOrEmpty(value))
            {
                constraints.Add(new DeploymentSettingConstraint(item.Key, value));
            }
        }

        return Task.FromResult(Results.Ok(new DeploymentSettingsResponse(
            securityOptions.Value.TransportMode.ToString(),
            securityOptions.Value.SessionLifetimeMinutes,
            configuration.GetValue("Runtime:ProductionQueueCapacity", 256),
            configuration.GetValue("Runtime:ExecutionQueueCapacity", 64),
            configuration.GetValue("Runtime:OutboxBatchSize", 128),
            configuration.GetValue("Runtime:OutboxPollIntervalMilliseconds", 50),
            configuration.GetValue("Communication:DefaultRequestTimeoutMs", 5000),
            configuration.GetValue("Communication:ReconnectMinMs", 1000),
            configuration.GetValue("Communication:ReconnectMaxMs", 30000),
            databaseOptions.Value.BusyTimeoutSeconds,
            releaseOptions.Value.ServerReleaseId,
            releaseOptions.Value.HmiReleaseId,
            releaseOptions.Value.ApiContractVersion,
            releaseOptions.Value.RealtimeContractVersion,
            constraints)));
    }

    private static SystemConfigResponse Map(SystemConfigRecord record) => new(
        record.Code,
        record.Name,
        record.Value,
        record.GroupCode,
        record.IsSystem,
        record.OrderNo,
        record.Remark,
        record.Version,
        record.UpdatedBy,
        record.UpdatedAt);
}
