using Domec.DPS.Application.Capabilities;
using Domec.DPS.Contracts;
using Domec.DPS.Contracts.Capabilities;
using Domec.DPS.Domain.Capabilities;

namespace Domec.DPS.Server.Endpoints;

internal static class CapabilityEndpoints
{
    public static IEndpointRouteBuilder MapCapabilityEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/v1/system/capabilities", GetAsync)
            .WithTags("Capabilities")
            .Produces<CapabilityOverviewResponse>()
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .RequireAuthorization(Permissions.SystemRead);
        return endpoints;
    }

    private static async Task<IResult> GetAsync(
        ICapabilityRepository repository,
        ICapabilityImpactReader impactReader,
        CancellationToken cancellationToken)
    {
        var profiles = await repository.ReadAllAsync(cancellationToken).ConfigureAwait(false);
        var activeMechanical = profiles.FirstOrDefault(x =>
            x.Scope == Domec.DPS.Domain.Capabilities.CapabilityScope.Mechanical &&
            x.Lifecycle == Domec.DPS.Domain.Capabilities.CapabilityLifecycle.Active);
        var activeOperational = profiles.FirstOrDefault(x =>
            x.Scope == Domec.DPS.Domain.Capabilities.CapabilityScope.Operational &&
            x.Lifecycle == Domec.DPS.Domain.Capabilities.CapabilityLifecycle.Active);
        var impactCandidate = profiles.FirstOrDefault(x =>
                x.Scope == Domec.DPS.Domain.Capabilities.CapabilityScope.Operational &&
                x.Lifecycle == Domec.DPS.Domain.Capabilities.CapabilityLifecycle.Draft)
            ?? activeOperational;
        var impact = impactCandidate is null
            ? new CapabilityImpact(0, 0, false, ["ACTIVE_OPERATIONAL_CAPABILITY_NOT_CONFIGURED"])
            : await impactReader.ReadAsync(impactCandidate, cancellationToken).ConfigureAwait(false);
        return Results.Ok(new CapabilityOverviewResponse(
            activeMechanical is null ? null : Map(activeMechanical),
            activeOperational is null ? null : Map(activeOperational),
            profiles.Select(Map).ToArray(),
            new CapabilityImpactResponse(
                impact.AffectedPackagingMaterialCount,
                impact.AffectedPublishedRecipeCount,
                impact.RecipeEligibilityIntegrationAvailable,
                impact.DisabledReasons)));
    }

    private static CapabilityProfileResponse Map(PackagingCapabilityProfile profile) => new(
        profile.Id, profile.Version,
        Enum.Parse<Domec.DPS.Contracts.Capabilities.CapabilityScope>(profile.Scope.ToString()),
        profile.Revision,
        Enum.Parse<Domec.DPS.Contracts.Capabilities.DimensionPolicy>(profile.DimensionPolicy.ToString()),
        new CapabilityRangeResponse(profile.MinLengthMm, profile.MaxLengthMm),
        new CapabilityRangeResponse(profile.MinWidthMm, profile.MaxWidthMm),
        new CapabilityRangeResponse(profile.MinHeightMm, profile.MaxHeightMm),
        Enum.Parse<Domec.DPS.Contracts.Capabilities.CapabilityLifecycle>(profile.Lifecycle.ToString()),
        profile.BasedOnProfileId, profile.BasedOnVersion, profile.Reason, profile.CreatedBy,
        profile.ActivatedBy, profile.CreatedAt, profile.UpdatedAt, profile.ActivatedAt, profile.SupersededAt);
}
