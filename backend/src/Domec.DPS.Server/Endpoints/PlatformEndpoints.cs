using System.Security.Claims;
using Domec.DPS.Application.Realtime;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Contracts;
using Domec.DPS.Contracts.Auth;
using Domec.DPS.Contracts.Bootstrap;
using Domec.DPS.Contracts.Runtime;
using Domec.DPS.Application.Commands;
using Domec.DPS.Identity.Model;
using Domec.DPS.Identity.Persistence;
using Domec.DPS.Persistence.SqlSugar.Migrations;
using Domec.DPS.Server.Security;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace Domec.DPS.Server.Endpoints;

internal static partial class PlatformEndpoints
{
    private const string DpsDatabaseUnavailable = "DpsDatabaseUnavailable";
    private const string IdentityDatabaseUnavailable = "IdentityDatabaseUnavailable";
    private const string RealtimeDeliveryUnavailable = "RealtimeDeliveryUnavailable";

    public static IEndpointRouteBuilder MapPlatformEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/v1").WithTags("Platform");
        group.MapGet("/bootstrap", GetBootstrapAsync)
            .Produces<BootstrapResponse>()
            .ProducesProblem(StatusCodes.Status500InternalServerError)
            .AllowAnonymous();
        group.MapGet("/runtime/snapshot", GetSnapshotAsync)
            .Produces<RuntimeSnapshotResponse>()
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .RequireAuthorization(Permissions.ProductionRead);
        group.MapGet("/alarms/history", GetAlarmHistoryAsync)
            .Produces<AlarmProjectionResponse[]>()
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .RequireAuthorization(Permissions.ProductionRead);
        return endpoints;
    }

    private static async Task<IResult> GetBootstrapAsync(
        HttpContext httpContext,
        IOptions<ReleaseOptions> releaseOptions,
        [Microsoft.AspNetCore.Mvc.FromServices] IRuntimeProjectionReader projectionReader,
        IBusinessDatabaseMigrator businessMigrator,
        IIdentityDatabaseMigrator identityMigrator,
        IRealtimeDeliveryHealthReader realtimeDeliveryHealth,
        UserManager<DpsUser> userManager,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        var projection = await projectionReader.GetSnapshotAsync(cancellationToken).ConfigureAwait(false);
        var business = await businessMigrator.GetStatusAsync(cancellationToken).ConfigureAwait(false);
        var identity = await identityMigrator.GetStatusAsync(cancellationToken).ConfigureAwait(false);
        var realtimeDelivery = realtimeDeliveryHealth.GetStatus();
        var currentUser = httpContext.User.Identity?.IsAuthenticated == true
            ? await CreateCurrentUserAsync(httpContext, userManager).ConfigureAwait(false)
            : null;
        var serviceReady = business.Writable &&
            identity.Writable &&
            realtimeDelivery.Ready &&
            projection.ServiceReady;
        var reasons = projection.OperationalDisabledReasons
            .Concat(business.Writable ? [] : [DpsDatabaseUnavailable])
            .Concat(identity.Writable ? [] : [IdentityDatabaseUnavailable])
            .Concat(realtimeDelivery.Ready
                ? []
                : [realtimeDelivery.DisabledReason ?? RealtimeDeliveryUnavailable])
            .ToArray();
        LogUnavailableDatabase(
            loggerFactory.CreateLogger(typeof(PlatformEndpoints).FullName!),
            "production database",
            business.Writable,
            business.DisabledReason);
        LogUnavailableDatabase(
            loggerFactory.CreateLogger(typeof(PlatformEndpoints).FullName!),
            "identity.db",
            identity.Writable,
            identity.DisabledReason);
        var release = releaseOptions.Value;

        return Results.Ok(new BootstrapResponse(
            release.ApiContractVersion,
            release.RealtimeContractVersion,
            release.ServerReleaseId,
            release.HmiReleaseId,
            new SchemaVersionsResponse(business.Version, identity.Version),
            projection.ServerEpoch,
            projection.RuntimeState,
            serviceReady,
            serviceReady && projection.OperationalReady,
            reasons,
            currentUser,
            projection.GeneratedAt));
    }

    private static async Task<IResult> GetSnapshotAsync(
        [Microsoft.AspNetCore.Mvc.FromServices] IRuntimeProjectionReader projectionReader,
        IBusinessDatabaseMigrator businessMigrator,
        IIdentityDatabaseMigrator identityMigrator,
        IRealtimeDeliveryHealthReader realtimeDeliveryHealth,
        IAlarmStore alarmStore,
        [Microsoft.AspNetCore.Mvc.FromServices] Domec.DPS.Communication.Runtime.Ledger.IDeviceRuntimeHealthReader? healthReader,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        var projection = await projectionReader.GetSnapshotAsync(cancellationToken).ConfigureAwait(false);
        var business = await businessMigrator.GetStatusAsync(cancellationToken).ConfigureAwait(false);
        var identity = await identityMigrator.GetStatusAsync(cancellationToken).ConfigureAwait(false);
        var realtimeDelivery = realtimeDeliveryHealth.GetStatus();
        var serviceReady = projection.ServiceReady &&
            business.Writable &&
            identity.Writable &&
            realtimeDelivery.Ready;
        var disabledReasons = projection.OperationalDisabledReasons
            .Concat(business.Writable ? [] : [DpsDatabaseUnavailable])
            .Concat(identity.Writable ? [] : [IdentityDatabaseUnavailable])
            .Concat(realtimeDelivery.Ready
                ? []
                : [realtimeDelivery.DisabledReason ?? RealtimeDeliveryUnavailable])
            .ToArray();
        var mode = Enum.TryParse<OperatingMode>(projection.OperatingMode, out var parsed)
            ? parsed
            : OperatingMode.Unknown;
        var runtimeState = Enum.TryParse<RuntimeState>(projection.RuntimeState, out var parsedRuntimeState)
            ? parsedRuntimeState
            : RuntimeState.Unknown;

        var deviceHealthList = healthReader?.CaptureSnapshot().Devices
            .Select(d => DeviceHealthAndFreshnessEvaluator.Evaluate(d, timeProvider))
            .ToArray() ?? [];

        return Results.Ok(new RuntimeSnapshotResponse(
            projection.ServerEpoch,
            projection.SnapshotVersion,
            projection.LastStreamSequence,
            projection.GeneratedAt,
            mode,
            runtimeState,
            serviceReady,
            serviceReady && projection.OperationalReady,
            disabledReasons,
            deviceHealthList,
            projection.ActiveCommandCount,
            projection.ActiveCommandsTruncated,
            projection.ActiveCommands.Select(command => new CommandProjectionResponse(
                command.CommandId.ToString("D"),
                command.CommandType,
                command.State.ToString(),
                command.Version,
                command.UpdatedAt,
                command.CorrelationId,
                command.FailureCode,
                command.FailureDetail)).ToArray(),
            (await alarmStore.ListActiveAsync(50, cancellationToken).ConfigureAwait(false))
                .Select(alarm => new AlarmProjectionResponse(
                    alarm.AlarmId,
                    alarm.Severity,
                    alarm.Code,
                    alarm.Message,
                    alarm.Source,
                    alarm.RaisedAt,
                    Acknowledged: alarm.State == AlarmStates.Acknowledged,
                    alarm.Version))
                .ToArray()));
    }

    private static async Task<IResult> GetAlarmHistoryAsync(
        IAlarmStore alarmStore,
        HttpRequest request,
        CancellationToken cancellationToken)
    {
        var severity = request.Query["severity"].ToString();
        var source = request.Query["source"].ToString();
        var state = request.Query["state"].ToString();
        var keyword = request.Query["keyword"].ToString();
        DateTimeOffset? startTime = DateTimeOffset.TryParse(request.Query["startTime"], out var st) ? st : null;
        DateTimeOffset? endTime = DateTimeOffset.TryParse(request.Query["endTime"], out var et) ? et : null;
        int limit = int.TryParse(request.Query["limit"], out var lim) ? lim : 100;

        var records = await alarmStore.QueryHistoryAsync(
            new AlarmHistoryQuery(
                string.IsNullOrWhiteSpace(severity) ? null : severity,
                string.IsNullOrWhiteSpace(source) ? null : source,
                string.IsNullOrWhiteSpace(state) ? null : state,
                string.IsNullOrWhiteSpace(keyword) ? null : keyword,
                startTime,
                endTime,
                limit),
            cancellationToken).ConfigureAwait(false);

        return TypedResults.Ok(records.Select(alarm => new AlarmProjectionResponse(
            alarm.AlarmId,
            alarm.Severity,
            alarm.Code,
            alarm.Message,
            alarm.Source,
            alarm.RaisedAt,
            alarm.State == AlarmStates.Acknowledged,
            alarm.Version)).ToArray());
    }

    private static async Task<CurrentUserResponse?> CreateCurrentUserAsync(
        HttpContext context,
        UserManager<DpsUser> userManager)
    {
        var user = await userManager.GetUserAsync(context.User).ConfigureAwait(false);
        if (user is null)
        {
            return null;
        }

        var authentication = await context.AuthenticateAsync(IdentityConstants.ApplicationScheme).ConfigureAwait(false);
        var roles = context.User.FindAll(ClaimTypes.Role).Select(claim => claim.Value).Distinct().Order().ToArray();
        var permissions = context.User.FindAll(Permissions.ClaimType).Select(claim => claim.Value).Distinct().Order().ToArray();
        return new CurrentUserResponse(
            user.Id.ToString("D"),
            user.UserName!,
            user.DisplayName,
            roles,
            permissions,
            user.RequiresPasswordChange,
            !DpsPolicies.IsWorkstationUnlocked(context.User),
            authentication.Properties?.ExpiresUtc,
            AuthEndpoints.ReadReauthentication(context.User));
    }

    private static void LogUnavailableDatabase(
        ILogger logger,
        string databaseName,
        bool writable,
        string? diagnosticDetail)
    {
        if (!writable)
        {
            DatabaseUnavailable(
                logger,
                databaseName,
                diagnosticDetail ?? "No diagnostic detail was provided by the database health source.");
        }
    }

    [LoggerMessage(
        2202,
        LogLevel.Warning,
        "Database {databaseName} is unavailable. DiagnosticDetail={diagnosticDetail}")]
    private static partial void DatabaseUnavailable(
        ILogger logger,
        string databaseName,
        string diagnosticDetail);
}
