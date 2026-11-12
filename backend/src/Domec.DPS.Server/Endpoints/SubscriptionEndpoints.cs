using Domec.DPS.Application.Devices;
using Domec.DPS.Contracts;
using Domec.DPS.Contracts.Devices;
using Domec.DPS.Server.Services;
using Microsoft.AspNetCore.Mvc;

namespace Domec.DPS.Server.Endpoints;

/// <summary>
/// OPC UA 订阅管理只读查询与诊断端点（PRD v0.4.0 §4.2 / §5.2）。
/// 包含订阅看板、详情、点位明细、参数对比、审计历史与脱敏报告导出。
/// 所有写操作均通过通用命令通道（Observation.Resynchronize / Observation.Rebuild / Device.LedgerDraftDiscard 等）受理。
/// </summary>
internal static class SubscriptionEndpoints
{
    public static IEndpointRouteBuilder MapSubscriptionEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/v1/subscriptions").WithTags("Subscriptions");

        group.MapGet("/", GetSubscriptionsAsync)
            .Produces<SubscriptionPageResponse>()
            .ProducesValidationProblem()
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .RequireAuthorization(Permissions.DeviceRead);

        group.MapGet("/{subscriptionId}", GetSubscriptionDetailAsync)
            .Produces<SubscriptionDetailResponse>()
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .RequireAuthorization(Permissions.DeviceRead);

        group.MapGet("/{subscriptionId}/points", GetSubscriptionPointsAsync)
            .Produces<SubscriptionPointsPageResponse>()
            .ProducesValidationProblem()
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .RequireAuthorization(Permissions.DeviceRead);

        group.MapGet("/{subscriptionId}/parameters", GetSubscriptionParametersAsync)
            .Produces<SubscriptionParametersResponse>()
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .RequireAuthorization(Permissions.DeviceRead);

        group.MapGet("/{subscriptionId}/audits", GetSubscriptionAuditsAsync)
            .Produces<SubscriptionAuditsPageResponse>()
            .ProducesValidationProblem()
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .RequireAuthorization(Permissions.DeviceRead);

        group.MapGet("/{subscriptionId}/diagnostics/export", ExportDiagnosticsAsync)
            .Produces<SubscriptionDiagnosticsExportResponse>()
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .RequireAuthorization(Permissions.DeviceDebug);

        return endpoints;
    }

    private static async Task<IResult> GetSubscriptionsAsync(
        int? page,
        int? pageSize,
        string? search,
        string? keyword,
        string? status,
        string? deviceId,
        ISubscriptionQueryService queryService,
        CancellationToken cancellationToken)
    {
        var requestedPage = page ?? 1;
        var requestedPageSize = pageSize ?? 50;
        var effectiveKeyword = !string.IsNullOrWhiteSpace(search) ? search : keyword;

        var errors = new Dictionary<string, string[]>();
        if (requestedPage < 1) errors["page"] = ["page must be greater than or equal to 1."];
        if (requestedPageSize is < 1 or > 200) errors["pageSize"] = ["pageSize must be between 1 and 200."];
        if (effectiveKeyword?.Length > 128) errors["keyword"] = ["keyword must not exceed 128 characters."];
        if (status?.Length > 64) errors["status"] = ["status must not exceed 64 characters."];
        if (deviceId?.Length > 64) errors["deviceId"] = ["deviceId must not exceed 64 characters."];

        if (errors.Count > 0) return Results.ValidationProblem(errors);

        var query = new SubscriptionOverviewQuery(
            Page: requestedPage,
            PageSize: requestedPageSize,
            Keyword: effectiveKeyword,
            Status: status,
            DeviceId: deviceId);

        var result = await queryService.GetOverviewAsync(query, cancellationToken).ConfigureAwait(false);
        return Results.Ok(result);
    }

    private static async Task<IResult> GetSubscriptionDetailAsync(
        string subscriptionId,
        ISubscriptionQueryService queryService,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(subscriptionId))
        {
            return Results.NotFound(new ProblemDetails
            {
                Title = "Subscription not found",
                Detail = "SubscriptionId must not be empty.",
                Status = StatusCodes.Status404NotFound
            });
        }

        var result = await queryService.GetDetailAsync(subscriptionId, cancellationToken).ConfigureAwait(false);
        if (result is null)
        {
            return Results.NotFound(new ProblemDetails
            {
                Title = "Subscription not found",
                Detail = $"Subscription '{subscriptionId}' was not found.",
                Status = StatusCodes.Status404NotFound
            });
        }

        return Results.Ok(result);
    }

    private static async Task<IResult> GetSubscriptionPointsAsync(
        string subscriptionId,
        int? page,
        int? pageSize,
        string? search,
        string? keyword,
        string? quality,
        bool? abnormalOnly,
        string? deviceId,
        ISubscriptionQueryService queryService,
        CancellationToken cancellationToken)
    {
        var requestedPage = page ?? 1;
        var requestedPageSize = pageSize ?? 50;
        var effectiveKeyword = !string.IsNullOrWhiteSpace(search) ? search : keyword;

        var errors = new Dictionary<string, string[]>();
        if (requestedPage < 1) errors["page"] = ["page must be greater than or equal to 1."];
        if (requestedPageSize is < 1 or > 500) errors["pageSize"] = ["pageSize must be between 1 and 500."];

        if (errors.Count > 0) return Results.ValidationProblem(errors);

        var query = new SubscriptionPointsQuery(
            Page: requestedPage,
            PageSize: requestedPageSize,
            Keyword: effectiveKeyword,
            Quality: quality,
            AbnormalOnly: abnormalOnly ?? false,
            DeviceId: deviceId);

        var result = await queryService.GetPointsAsync(subscriptionId, query, cancellationToken).ConfigureAwait(false);
        return Results.Ok(result);
    }

    private static async Task<IResult> GetSubscriptionParametersAsync(
        string subscriptionId,
        ISubscriptionQueryService queryService,
        CancellationToken cancellationToken)
    {
        var result = await queryService.GetParametersAsync(subscriptionId, cancellationToken).ConfigureAwait(false);
        if (result is null)
        {
            return Results.NotFound(new ProblemDetails
            {
                Title = "Subscription not found",
                Detail = $"Subscription '{subscriptionId}' was not found.",
                Status = StatusCodes.Status404NotFound
            });
        }

        return Results.Ok(result);
    }

    private static async Task<IResult> GetSubscriptionAuditsAsync(
        string subscriptionId,
        int? page,
        int? pageSize,
        ISubscriptionQueryService queryService,
        CancellationToken cancellationToken)
    {
        var requestedPage = page ?? 1;
        var requestedPageSize = pageSize ?? 50;

        var errors = new Dictionary<string, string[]>();
        if (requestedPage < 1) errors["page"] = ["page must be greater than or equal to 1."];
        if (requestedPageSize is < 1 or > 100) errors["pageSize"] = ["pageSize must be between 1 and 100."];

        if (errors.Count > 0) return Results.ValidationProblem(errors);

        var result = await queryService.GetAuditsAsync(subscriptionId, requestedPage, requestedPageSize, cancellationToken).ConfigureAwait(false);
        return Results.Ok(result);
    }

    private static async Task<IResult> ExportDiagnosticsAsync(
        string subscriptionId,
        bool? abnormalOnly,
        ISubscriptionQueryService queryService,
        CancellationToken cancellationToken)
    {
        var result = await queryService.ExportDiagnosticsAsync(subscriptionId, abnormalOnly ?? false, cancellationToken).ConfigureAwait(false);
        if (result is null)
        {
            return Results.NotFound(new ProblemDetails
            {
                Title = "Subscription not found",
                Detail = $"Subscription '{subscriptionId}' was not found.",
                Status = StatusCodes.Status404NotFound
            });
        }

        return Results.Ok(result);
    }
}
