using System.Diagnostics;
using Domec.DPS.Application.Realtime;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Contracts;
using Domec.DPS.Contracts.Observability;
using Domec.DPS.Contracts.Runtime;
using Domec.DPS.Identity.Persistence;
using Domec.DPS.Persistence.SqlSugar.Migrations;

namespace Domec.DPS.Server.Endpoints;

internal static class ObservabilityEndpoints
{
    public static IEndpointRouteBuilder MapObservabilityEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGroup("/api/v1/observability")
            .WithTags("Observability")
            .MapGet("/runtime", GetRuntimeAsync)
            .Produces<ObservabilityResponse>()
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .RequireAuthorization(Permissions.DeviceRead);
        return endpoints;
    }

    private static async Task<IResult> GetRuntimeAsync(
        [Microsoft.AspNetCore.Mvc.FromServices] IRuntimeProjectionReader projectionReader,
        IBusinessDatabaseMigrator businessMigrator,
        IIdentityDatabaseMigrator identityMigrator,
        IRealtimeDeliveryHealthReader realtimeDelivery,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        var projection = await projectionReader.GetSnapshotAsync(cancellationToken).ConfigureAwait(false);
        var business = await businessMigrator.GetStatusAsync(cancellationToken).ConfigureAwait(false);
        var identity = await identityMigrator.GetStatusAsync(cancellationToken).ConfigureAwait(false);
        var delivery = realtimeDelivery.GetStatus();
        var serviceReady = projection.ServiceReady && business.Writable && identity.Writable && delivery.Ready;
        var reasons = projection.OperationalDisabledReasons
            .Concat(business.Writable ? [] : ["DpsDatabaseUnavailable"])
            .Concat(identity.Writable ? [] : ["IdentityDatabaseUnavailable"])
            .Concat(delivery.Ready ? [] : [delivery.DisabledReason ?? "RealtimeDeliveryUnavailable"])
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        using var process = Process.GetCurrentProcess();
        var startedAt = new DateTimeOffset(process.StartTime.ToUniversalTime());
        var uptime = timeProvider.GetUtcNow() - startedAt;
        if (uptime < TimeSpan.Zero)
        {
            uptime = TimeSpan.Zero;
        }
        var mode = Enum.TryParse<OperatingMode>(projection.OperatingMode, out var parsedMode)
            ? parsedMode
            : OperatingMode.Unknown;
        var state = Enum.TryParse<RuntimeState>(projection.RuntimeState, out var parsedState)
            ? parsedState
            : RuntimeState.Unknown;

        return Results.Ok(new ObservabilityResponse(
            projection.ServerEpoch,
            projection.SnapshotVersion,
            projection.LastStreamSequence,
            projection.GeneratedAt,
            mode,
            state,
            serviceReady,
            serviceReady && projection.OperationalReady,
            reasons,
            new ObservabilityDatabaseResponse(
                business.Version,
                business.Writable,
                business.Writable ? null : "DpsDatabaseUnavailable"),
            new ObservabilityDatabaseResponse(
                identity.Version,
                identity.Writable,
                identity.Writable ? null : "IdentityDatabaseUnavailable"),
            new RealtimeDeliveryResponse(
                delivery.Ready,
                delivery.LastSuccessfulCycleAt,
                delivery.LastAttemptAt,
                delivery.ConsecutiveFailures,
                delivery.LastBatchSize,
                delivery.LastBatchSaturated,
                delivery.DisabledReason),
            new ProcessResourceResponse(
                startedAt,
                uptime,
                process.WorkingSet64,
                GC.GetTotalMemory(forceFullCollection: false),
                process.Threads.Count)));
    }
}
