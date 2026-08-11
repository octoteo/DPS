using Domec.DPS.Application.Realtime;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Identity.Persistence;
using Domec.DPS.Persistence.SqlSugar.Migrations;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Domec.DPS.Server.Health;

internal sealed class BusinessDatabaseHealthCheck(IBusinessDatabaseMigrator migrator) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        var status = await migrator.GetStatusAsync(cancellationToken).ConfigureAwait(false);
        return status.Writable
            ? HealthCheckResult.Healthy($"Schema {status.Version}")
            : HealthCheckResult.Unhealthy(status.DisabledReason);
    }
}

internal sealed class IdentityDatabaseHealthCheck(IIdentityDatabaseMigrator migrator) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        var status = await migrator.GetStatusAsync(cancellationToken).ConfigureAwait(false);
        return status.Writable
            ? HealthCheckResult.Healthy($"Schema {status.Version}")
            : HealthCheckResult.Unhealthy(status.DisabledReason);
    }
}

internal sealed class RealtimeDeliveryHealthCheck(IRealtimeDeliveryHealthReader deliveryHealth) : IHealthCheck
{
    public Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var status = deliveryHealth.GetStatus();
        return Task.FromResult(status.Ready
            ? HealthCheckResult.Healthy(
                $"Last successful cycle {status.LastSuccessfulCycleAt:O}; batch={status.LastBatchSize}")
            : HealthCheckResult.Unhealthy(status.DisabledReason));
    }
}

internal sealed class OperationalHealthCheck(IRuntimeProjectionReader projectionReader) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        var projection = await projectionReader.GetSnapshotAsync(cancellationToken).ConfigureAwait(false);
        return projection.OperationalReady
            ? HealthCheckResult.Healthy()
            : HealthCheckResult.Degraded(string.Join("; ", projection.OperationalDisabledReasons));
    }
}
