using System.Security.Claims;
using Domec.DPS.Application.Commands;
using Domec.DPS.Contracts;
using Domec.DPS.Contracts.Commands;
using Domec.DPS.Domain.Commands;
using Domec.DPS.Server.Security;
using Microsoft.AspNetCore.Authorization;

namespace Domec.DPS.Server.Endpoints;

internal static class CommandEndpoints
{
    private static readonly Dictionary<string, string> CommandPermissions =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["System.Ping"] = Permissions.SystemRead,
        };

    public static IEndpointRouteBuilder MapCommandEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/v1/commands")
            .WithTags("Commands")
            .RequireAuthorization();

        group.MapPost("/{commandType}", SubmitAsync)
            .Produces<CommandAcceptedResponse>(StatusCodes.Status202Accepted)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable)
            .AddEndpointFilter<AntiforgeryEndpointFilter>();
        group.MapGet("/{commandId:guid}", GetAsync)
            .Produces<CommandStatusResponse>()
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .RequireAuthorization(Permissions.ProductionRead);
        return endpoints;
    }

    private static async Task<IResult> SubmitAsync(
        string commandType,
        CommandRequest request,
        HttpContext context,
        IAuthorizationService authorizationService,
        IProductionCoordinator coordinator,
        CancellationToken cancellationToken)
    {
        var deliveryAuthorization = await authorizationService.AuthorizeAsync(
            context.User,
            resource: null,
            DpsPolicies.RealtimeDeliveryReady).ConfigureAwait(false);
        if (!deliveryAuthorization.Succeeded)
        {
            return Results.Problem(
                type: "https://domec.local/problems/RealtimeDeliveryUnavailable",
                title: "Realtime delivery is unavailable",
                statusCode: StatusCodes.Status503ServiceUnavailable,
                detail: "New Commands are blocked until durable realtime delivery is healthy.",
                extensions: new Dictionary<string, object?>
                {
                    ["code"] = "RealtimeDeliveryUnavailable",
                    ["correlationId"] = context.TraceIdentifier,
                    ["disabledReason"] = "RealtimeDeliveryUnavailable",
                    ["recoveryHint"] = "Wait for ServiceReady and a fresh Bootstrap/Snapshot before retrying.",
                });
        }

        if (!CommandPermissions.TryGetValue(commandType, out var permission))
        {
            return Results.Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "Unsupported command type",
                extensions: new Dictionary<string, object?> { ["code"] = "UnsupportedCommandType" });
        }

        var authorization = await authorizationService.AuthorizeAsync(context.User, permission).ConfigureAwait(false);
        if (!authorization.Succeeded)
        {
            return Results.Forbid();
        }

        if (request.CommandId == Guid.Empty)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["commandId"] = ["commandId must not be empty."],
            });
        }

        var actor = context.User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(actor))
        {
            return Results.Unauthorized();
        }

        var receipt = await coordinator.SubmitAsync(new CommandSubmission(
            request.CommandId,
            commandType,
            request.ExpectedVersion,
            request.Reason,
            request.ClientTimestamp,
            request.Payload.GetRawText(),
            actor,
            context.TraceIdentifier), cancellationToken).ConfigureAwait(false);

        var response = new CommandAcceptedResponse(
            receipt.CommandId,
            receipt.CorrelationId,
            MapState(receipt.State),
            receipt.AcceptedAt,
            receipt.Version,
            receipt.Duplicate);
        return Results.Accepted($"/api/v1/commands/{receipt.CommandId:D}", response);
    }

    private static async Task<IResult> GetAsync(
        Guid commandId,
        IProductionCoordinator coordinator,
        CancellationToken cancellationToken)
    {
        var command = await coordinator.FindAsync(commandId, cancellationToken).ConfigureAwait(false);
        return command is null
            ? Results.NotFound()
            : Results.Ok(new CommandStatusResponse(
                command.Id,
                command.CommandType,
                MapState(command.Status),
                command.Version,
                command.CreatedAt,
                command.UpdatedAt,
                command.CorrelationId,
                command.FailureCode,
                command.FailureDetail));
    }

    private static CommandState MapState(ProductionCommandStatus status) =>
        Enum.Parse<CommandState>(status.ToString());
}
