using System.Security.Claims;
using Domec.DPS.Application.Realtime;
using Domec.DPS.Contracts;
using Domec.DPS.Identity.Sessions;
using Domec.DPS.Server.Security;

namespace Domec.DPS.Server.Hubs;

internal sealed partial class DpsSessionConnectionReaper(
    RuntimeHubConnectionRegistry connections,
    IServiceScopeFactory scopeFactory,
    IRealtimeDeliveryHealthReader deliveryHealth,
    TimeProvider timeProvider,
    ILogger<DpsSessionConnectionReaper> logger) : BackgroundService
{
    private static readonly TimeSpan RevalidationInterval = TimeSpan.FromSeconds(15);

    internal async Task<int> RevalidateOnceAsync(CancellationToken cancellationToken = default)
    {
        var aborted = 0;
        if (!deliveryHealth.GetStatus().Ready)
        {
            foreach (var connection in connections.Snapshot())
            {
                aborted += connections.AbortConnection(connection.ConnectionId) ? 1 : 0;
            }

            return aborted;
        }

        foreach (var group in connections.Snapshot().GroupBy(
            connection => new { connection.UserId, connection.SessionId }))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (group.Key.SessionId is null || !Guid.TryParse(group.Key.UserId, out _))
            {
                aborted += group.Count(connection => connections.AbortConnection(connection.ConnectionId));
                continue;
            }

            await using var scope = scopeFactory.CreateAsyncScope();
            var validator = scope.ServiceProvider.GetRequiredService<IDpsSessionPrincipalValidator>();
            var presentedPrincipal = new ClaimsPrincipal(new ClaimsIdentity(
                [
                    new Claim(ClaimTypes.NameIdentifier, group.Key.UserId),
                    new Claim(DpsSessionClaims.SessionId, group.Key.SessionId),
                ],
                authenticationType: "DPS.SessionRevalidation"));
            var validation = await validator.ValidateAsync(
                presentedPrincipal,
                timeProvider.GetUtcNow(),
                cancellationToken).ConfigureAwait(false);
            var principal = validation.Principal;
            var authorized = validation.IsValid &&
                principal is not null &&
                principal.HasClaim(Permissions.ClaimType, Permissions.ProductionRead) &&
                DpsPolicies.HasCompletedFirstPasswordChange(principal) &&
                DpsPolicies.IsWorkstationUnlocked(principal);
            if (!authorized)
            {
                aborted += connections.AbortSession(group.Key.UserId, group.Key.SessionId);
            }
        }

        return aborted;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(RevalidationInterval, timeProvider, stoppingToken).ConfigureAwait(false);
                var aborted = await RevalidateOnceAsync(stoppingToken).ConfigureAwait(false);
                if (aborted > 0)
                {
                    LogConnectionsAborted(logger, aborted);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                LogRevalidationFailed(logger, exception);
            }
        }
    }

    [LoggerMessage(2401, LogLevel.Warning, "Aborted {count} Runtime Hub connection(s) after Session revalidation.")]
    private static partial void LogConnectionsAborted(ILogger logger, int count);

    [LoggerMessage(2402, LogLevel.Error, "Runtime Hub Session revalidation failed; the next cycle will retry.")]
    private static partial void LogRevalidationFailed(ILogger logger, Exception exception);
}
