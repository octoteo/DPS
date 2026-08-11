using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;

namespace Domec.DPS.Server.Health;

internal static class HealthEndpoints
{
    public static IEndpointRouteBuilder MapDpsHealthEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapHealthChecks("/health/live", new HealthCheckOptions
        {
            Predicate = registration => registration.Tags.Contains("live"),
        });
        endpoints.MapHealthChecks("/health/service-ready", new HealthCheckOptions
        {
            Predicate = registration => registration.Tags.Contains("ready"),
        });
        endpoints.MapHealthChecks("/health/operational", new HealthCheckOptions
        {
            Predicate = registration => registration.Tags.Contains("operational"),
        });
        endpoints.MapGet("/health/version", (IOptions<ReleaseOptions> release) => Results.Ok(release.Value));
        return endpoints;
    }
}
