using Domec.DPS.Application.Auditing;
using Domec.DPS.Contracts;
using Domec.DPS.Contracts.Audit;
using Domec.DPS.Contracts.Commands;

namespace Domec.DPS.Server.Endpoints;

internal static class AuditEndpoints
{
    public static IEndpointRouteBuilder MapAuditEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGroup("/api/v1/audit")
            .WithTags("Audit")
            .MapGet("/commands", GetCommandsAsync)
            .Produces<CommandAuditPageResponse>()
            .ProducesValidationProblem()
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .RequireAuthorization(Permissions.AuditRead);
        return endpoints;
    }

    private static async Task<IResult> GetCommandsAsync(
        int? page,
        int? pageSize,
        ICommandAuditReader reader,
        CancellationToken cancellationToken)
    {
        var requestedPage = page ?? 1;
        var requestedPageSize = pageSize ?? 50;
        var errors = new Dictionary<string, string[]>();
        if (requestedPage < 1)
        {
            errors["page"] = ["page must be greater than or equal to 1."];
        }

        if (requestedPageSize is < 1 or > 200)
        {
            errors["pageSize"] = ["pageSize must be between 1 and 200."];
        }

        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var result = await reader.ReadPageAsync(requestedPage, requestedPageSize, cancellationToken)
            .ConfigureAwait(false);
        return Results.Ok(new CommandAuditPageResponse(
            result.Items.Select(item => new CommandAuditItemResponse(
                item.CommandId,
                item.CommandType,
                Enum.Parse<CommandState>(item.State.ToString()),
                item.ActorUserId,
                item.Reason,
                item.ExpectedVersion,
                item.Version,
                item.CreatedAt,
                item.UpdatedAt,
                item.CorrelationId,
                item.FailureCode)).ToArray(),
            result.Page,
            result.PageSize,
            result.Total));
    }

}
