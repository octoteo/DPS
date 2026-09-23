using Microsoft.AspNetCore.Authorization;

namespace Domec.DPS.Server.Security;

internal sealed class RecentReauthenticationRequirement : IAuthorizationRequirement;

internal sealed class RecentReauthenticationHandler(TimeProvider timeProvider)
    : AuthorizationHandler<RecentReauthenticationRequirement>
{
    protected override Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        RecentReauthenticationRequirement requirement)
    {
        if (DpsPolicies.IsSuperAdmin(context.User))
        {
            context.Succeed(requirement);
            return Task.CompletedTask;
        }

        var validUntil = DpsPolicies.ReadReauthentication(context.User);
        if (DpsPolicies.HasCompletedFirstPasswordChange(context.User) &&
            DpsPolicies.IsWorkstationUnlocked(context.User) &&
            validUntil is not null &&
            validUntil > timeProvider.GetUtcNow())
        {
            context.Succeed(requirement);
        }

        return Task.CompletedTask;
    }
}
