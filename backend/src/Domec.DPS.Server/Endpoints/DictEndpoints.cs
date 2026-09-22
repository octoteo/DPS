using Domec.DPS.Application.Dicts;
using Domec.DPS.Contracts;
using Domec.DPS.Contracts.System;
using Domec.DPS.Domain.Common;

namespace Domec.DPS.Server.Endpoints;

/// <summary>
/// 数据字典域查询投影：字典类型分页列表与指定类型明细快照。
/// 写操作经 DictType.Save/Delete 与 DictData.Save/Delete Command Contract 执行。
/// </summary>
internal static class DictEndpoints
{
    public static IEndpointRouteBuilder MapDictEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/v1/system/dict-types", GetDictTypesAsync)
            .WithTags("System")
            .Produces<DictTypesResponse>()
            .ProducesValidationProblem()
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .RequireAuthorization(Permissions.SystemRead);

        endpoints.MapGet("/api/v1/system/dicts/{typeCode}/snapshot", GetDictSnapshotAsync)
            .WithTags("System")
            .Produces<DictSnapshotResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesValidationProblem()
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .RequireAuthorization(Permissions.SystemRead);

        return endpoints;
    }

    private static async Task<IResult> GetDictTypesAsync(
        int? page,
        int? pageSize,
        string? keyword,
        IDictStore dictStore,
        CancellationToken cancellationToken)
    {
        var requestedPage = page ?? 1;
        var requestedPageSize = pageSize ?? 50;
        var errors = new Dictionary<string, string[]>();

        if (requestedPage < 1) errors["page"] = ["page must be greater than or equal to 1."];
        if (requestedPageSize is < 1 or > 200) errors["pageSize"] = ["pageSize must be between 1 and 200."];
        if (keyword?.Length > 64) errors["keyword"] = ["keyword must not exceed 64 characters."];
        if (errors.Count > 0) return Results.ValidationProblem(errors);

        var result = await dictStore.GetTypesAsync(
            requestedPage,
            requestedPageSize,
            string.IsNullOrWhiteSpace(keyword) ? null : keyword.Trim(),
            cancellationToken).ConfigureAwait(false);

        var items = result.Items.Select(item => new DictTypeResponse(
            item.Code,
            item.Name,
            item.IsSystem,
            item.IsClosed,
            item.OrderNo,
            item.Remark,
            item.TypeInstanceId,
            item.Version,
            item.UpdatedBy,
            item.UpdatedAt)).ToList();

        return Results.Ok(new DictTypesResponse(items, result.Page, result.PageSize, result.TotalCount));
    }

    private static async Task<IResult> GetDictSnapshotAsync(
        string typeCode,
        IDictStore dictStore,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(typeCode) || typeCode.Length > 64)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["typeCode"] = ["typeCode must be non-empty and not exceed 64 characters."]
            });
        }

        try
        {
            var snapshot = await dictStore.GetSnapshotAsync(typeCode.Trim(), cancellationToken).ConfigureAwait(false);
            var items = snapshot.Items.Select(item => new DictDataResponse(
                item.Id,
                item.TypeCode,
                item.TypeInstanceId,
                item.Label,
                item.Value,
                item.IsEnabled,
                item.IsSystem,
                item.IsCore,
                item.OrderNo,
                item.Remark,
                item.Version,
                item.UpdatedBy,
                item.UpdatedAt)).ToList();

            return Results.Ok(new DictSnapshotResponse(
                snapshot.TypeCode,
                snapshot.TypeInstanceId,
                snapshot.WatermarkVersion,
                items));
        }
        catch (DomainRuleException exception) when (string.Equals(exception.Code, "DictTypeNotFound", StringComparison.Ordinal))
        {
            return Results.NotFound(new { code = exception.Code, message = exception.Message });
        }
    }
}
