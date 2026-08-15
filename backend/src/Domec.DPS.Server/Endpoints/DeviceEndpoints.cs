using Domec.DPS.Application.Devices;
using Domec.DPS.Contracts;
using Domec.DPS.Contracts.Devices;

namespace Domec.DPS.Server.Endpoints;

/// <summary>
/// 设备台账只读查询端点（文档 #7）：分页返回台账条目（含草稿/激活状态投影）。
/// 写操作统一走 Command Contract（Device.LedgerSave / Device.LedgerActivate），不在本端点实现。
/// </summary>
internal static class DeviceEndpoints
{
    public static IEndpointRouteBuilder MapDeviceEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/v1/devices", GetPageAsync)
            .WithTags("Devices")
            .Produces<DeviceLedgerPageResponse>()
            .ProducesValidationProblem()
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .RequireAuthorization(Permissions.DeviceRead);
        return endpoints;
    }

    private static async Task<IResult> GetPageAsync(
        int? page,
        int? pageSize,
        string? deviceType,
        string? protocol,
        IDeviceLedgerRepository repository,
        CancellationToken cancellationToken)
    {
        var requestedPage = page ?? 1;
        var requestedPageSize = pageSize ?? 50;
        var errors = new Dictionary<string, string[]>();
        if (requestedPage < 1) errors["page"] = ["page must be greater than or equal to 1."];
        if (requestedPageSize is < 1 or > 200) errors["pageSize"] = ["pageSize must be between 1 and 200."];
        if (deviceType?.Length > 128) errors["deviceType"] = ["deviceType must not exceed 128 characters."];
        if (protocol?.Length > 64) errors["protocol"] = ["protocol must not exceed 64 characters."];
        if (errors.Count > 0) return Results.ValidationProblem(errors);

        var result = await repository.ReadPageAsync(
            new DeviceLedgerQuery(requestedPage, requestedPageSize, deviceType, protocol),
            cancellationToken).ConfigureAwait(false);
        return Results.Ok(new DeviceLedgerPageResponse(
            result.Items.Select(Map).ToArray(),
            result.Page,
            result.PageSize,
            result.Total));
    }

    private static DeviceLedgerItem Map(DeviceLedgerDraft draft) => new(
        draft.DeviceId,
        draft.Name,
        draft.DeviceType,
        draft.DeviceProfile,
        draft.Protocol,
        draft.ConnectionProfileJson,
        draft.BindingProfileJson,
        draft.TimingProfileJson ?? string.Empty,
        draft.Enabled,
        string.Equals(draft.Criticality, "Critical", StringComparison.Ordinal)
            ? DeviceLedgerCriticality.Critical
            : DeviceLedgerCriticality.Normal,
        draft.Revision,
        draft.ActiveRevision,
        draft.ConfigurationSha256,
        draft.CreatedAtUtc,
        draft.UpdatedAtUtc);
}
