using System.Security.Claims;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Realtime;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Contracts;
using Domec.DPS.Contracts.Commands;
using Domec.DPS.Domain.Commands;
using Domec.DPS.Identity.Persistence;
using Domec.DPS.Persistence.SqlSugar.Migrations;
using Domec.DPS.Server.Security;
using Microsoft.AspNetCore.Authorization;

namespace Domec.DPS.Server.Endpoints;

internal static class CommandEndpoints
{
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
            .ProducesProblem(StatusCodes.Status404NotFound);
        return endpoints;
    }

    private static async Task<IResult> SubmitAsync(
        string commandType,
        CommandRequest request,
        HttpContext context,
        IAuthorizationService authorizationService,
        ICommandGatePolicyCatalog policyCatalog,
        ICommandTargetGateEvidenceCatalog targetGateEvidenceCatalog,
        IProductionCoordinator coordinator,
        IBusinessDatabaseMigrator businessMigrator,
        IIdentityDatabaseMigrator identityMigrator,
        IRealtimeDeliveryHealthReader realtimeDeliveryHealth,
        [Microsoft.AspNetCore.Mvc.FromServices] IRuntimeProjectionReader? projectionReader = null,
        CancellationToken cancellationToken = default)
    {
        if (!policyCatalog.TryGet(commandType, out var policy))
        {
            return Results.Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "Unsupported command type",
                extensions: ProblemExtensions(
                    context,
                    "UnsupportedCommandType",
                    $"Command type '{commandType}' is not registered in the active Server policy catalog.",
                    "Install a compatible HMI/Server release or use an implemented operation."));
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

        var isSuperAdmin = DpsPolicies.IsSuperAdmin(context.User);

        var permission = isSuperAdmin || (await authorizationService.AuthorizeAsync(
            context.User,
            policy.RequiredPermission).ConfigureAwait(false)).Succeeded;
        var recentReauthentication = isSuperAdmin || !policy.RequiresRecentReauthentication ||
            (await authorizationService.AuthorizeAsync(
                context.User,
                resource: null,
                DpsPolicies.RecentReauthentication).ConfigureAwait(false)).Succeeded;

        var effectiveReason = isSuperAdmin && string.IsNullOrWhiteSpace(request.Reason)
            ? "[SuperAdmin-Bypass]"
            : request.Reason;

        var authorizationGate = CommandGateEvaluator.EvaluateAuthorizationAndIntent(
            policy,
            permission,
            recentReauthentication,
            effectiveReason);
        if (!authorizationGate.Allowed)
        {
            return GateProblem(context, authorizationGate);
        }

        var projection = projectionReader is not null
            ? await projectionReader.GetSnapshotAsync(cancellationToken).ConfigureAwait(false)
            : new RuntimeProjection(
                "unavailable",
                0,
                0,
                DateTimeOffset.UtcNow,
                "Unknown",
                "Maintenance",
                ServiceReady: false,
                OperationalReady: false,
                ["Runtime projection reader is not registered."],
                0,
                false,
                []);
        var business = await businessMigrator.GetStatusAsync(cancellationToken).ConfigureAwait(false);
        var identity = await identityMigrator.GetStatusAsync(cancellationToken).ConfigureAwait(false);
        var realtimeDelivery = realtimeDeliveryHealth.GetStatus();
        var serviceDisabledReason = ResolveServiceDisabledReason(
            projection.ServiceReady,
            business.Writable,
            identity.Writable,
            realtimeDelivery.Ready);
        var serviceReady = serviceDisabledReason is null;
        var readinessGate = CommandGateEvaluator.EvaluateRuntimeReadiness(
            policy,
            projection.OperatingMode,
            projection.RuntimeState,
            serviceReady,
            serviceDisabledReason,
            serviceReady && projection.OperationalReady,
            projection.OperationalDisabledReasons);
        if (!readinessGate.Allowed)
        {
            return GateProblem(context, readinessGate);
        }

        var existingCommand = await coordinator.FindAsync(request.CommandId, cancellationToken).ConfigureAwait(false);
        if (existingCommand is not null)
        {
            return await SubmitToCoordinatorAsync(
                commandType, request, effectiveReason, actor, context, coordinator, cancellationToken).ConfigureAwait(false);
        }

        var targetEvidence = await targetGateEvidenceCatalog.EvaluateAsync(
            policy,
            new CommandTargetGateRequest(
                commandType,
                request.Payload.GetRawText(),
                actor,
                request.ExpectedVersion),
            cancellationToken).ConfigureAwait(false);
        if (!string.IsNullOrWhiteSpace(targetEvidence.Code))
        {
            return GateProblem(context, CommandGateDecision.Deny(
                targetEvidence.Code,
                targetEvidence.DisabledReason ?? targetEvidence.Code,
                targetEvidence.RecoveryHint ?? "Reload the authoritative Server projection before retrying."));
        }
        var targetGate = CommandGateEvaluator.EvaluateTargetEvidenceAndVersion(
            policy,
            request.ExpectedVersion,
            targetEvidence.GoodFreshDeviceEvidence,
            targetEvidence.TargetStateEvidence);
        if (!targetGate.Allowed)
        {
            return GateProblem(context, targetGate);
        }

        return await SubmitToCoordinatorAsync(
            commandType, request, effectiveReason, actor, context, coordinator, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<IResult> SubmitToCoordinatorAsync(
        string commandType,
        CommandRequest request,
        string? effectiveReason,
        string actor,
        HttpContext context,
        IProductionCoordinator coordinator,
        CancellationToken cancellationToken)
    {
        var receipt = await coordinator.SubmitAsync(new CommandSubmission(
            request.CommandId,
            commandType,
            request.ExpectedVersion,
            effectiveReason,
            request.ClientTimestamp,
            request.Payload.GetRawText(),
            actor,
            context.TraceIdentifier,
            context.User.FindFirstValue(DpsPolicies.SessionIdClaim)), cancellationToken).ConfigureAwait(false);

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
        HttpContext context,
        IAuthorizationService authorizationService,
        ICommandGatePolicyCatalog policyCatalog,
        IProductionCoordinator coordinator,
        CancellationToken cancellationToken)
    {
        var isSuperAdmin = DpsPolicies.IsSuperAdmin(context.User);
        if (!isSuperAdmin)
        {
            var passwordChanged = await authorizationService.AuthorizeAsync(
                context.User,
                DpsPolicies.PasswordChanged).ConfigureAwait(false);
            var workstationUnlocked = await authorizationService.AuthorizeAsync(
                context.User,
                DpsPolicies.WorkstationUnlocked).ConfigureAwait(false);
            if (!passwordChanged.Succeeded || !workstationUnlocked.Succeeded)
            {
                return GateProblem(context, CommandGateDecision.Deny(
                    "CommandStatusAccessDenied",
                    "The current session cannot reconcile Commands while password-change or workstation-lock gates are active.",
                    "Complete the first password change or unlock the workstation before querying Command state."));
            }
        }

        var command = await coordinator.FindAsync(commandId, cancellationToken).ConfigureAwait(false);
        if (command is null)
        {
            return Results.NotFound();
        }

        var actor = context.User.FindFirstValue(ClaimTypes.NameIdentifier);
        var ownsCommand = string.Equals(actor, command.ActorUserId, StringComparison.Ordinal);
        var hasCommandPermission = policyCatalog.TryGet(command.CommandType, out var policy) &&
            (await authorizationService.AuthorizeAsync(
                context.User,
                policy.RequiredPermission).ConfigureAwait(false)).Succeeded;
        if (!ownsCommand && !hasCommandPermission)
        {
            return GateProblem(context, CommandGateDecision.Deny(
                "CommandStatusAccessDenied",
                "The current session cannot reconcile this Command.",
                "Unlock the workstation and use the submitting account or an account with the Command permission."));
        }

        return Results.Ok(new CommandStatusResponse(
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

    private static string? ResolveServiceDisabledReason(
        bool runtimeServiceReady,
        bool businessDatabaseWritable,
        bool identityDatabaseWritable,
        bool realtimeDeliveryReady)
    {
        if (!businessDatabaseWritable)
        {
            return "DpsDatabaseUnavailable";
        }

        if (!identityDatabaseWritable)
        {
            return "IdentityDatabaseUnavailable";
        }

        if (!realtimeDeliveryReady)
        {
            return "RealtimeDeliveryUnavailable";
        }

        return runtimeServiceReady ? null : "RuntimeServiceNotReady";
    }

    private static IResult GateProblem(HttpContext context, CommandGateDecision decision)
    {
        var statusCode = decision.Code switch
        {
            "PermissionDenied" or "RecentReauthenticationRequired" or "CommandStatusAccessDenied" =>
                StatusCodes.Status403Forbidden,
            "CommandReasonRequired" or "ExpectedVersionRequired" => StatusCodes.Status400BadRequest,
            "DpsDatabaseUnavailable" or "IdentityDatabaseUnavailable" or
                "RealtimeDeliveryUnavailable" or "RuntimeServiceNotReady" or "ServiceNotReady" =>
                StatusCodes.Status503ServiceUnavailable,
            _ => StatusCodes.Status409Conflict,
        };
        return Results.Problem(
            type: $"https://domec.local/problems/{decision.Code}",
            title: "Command gate rejected the request",
            statusCode: statusCode,
            detail: decision.DisabledReason,
            extensions: ProblemExtensions(
                context,
                decision.Code ?? "CommandGateRejected",
                decision.DisabledReason,
                decision.RecoveryHint));
    }

    private static Dictionary<string, object?> ProblemExtensions(
        HttpContext context,
        string code,
        string? disabledReason,
        string? recoveryHint) => new()
        {
            ["code"] = code,
            ["correlationId"] = context.TraceIdentifier,
            ["disabledReason"] = disabledReason,
            ["recoveryHint"] = recoveryHint,
        };

    private static CommandState MapState(ProductionCommandStatus status) =>
        Enum.Parse<CommandState>(status.ToString());
}
