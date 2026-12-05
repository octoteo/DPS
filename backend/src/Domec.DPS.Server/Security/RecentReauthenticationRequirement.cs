using Domec.DPS.Application.Commands;
using Microsoft.AspNetCore.Authorization;

namespace Domec.DPS.Server.Security;

internal sealed class RecentReauthenticationRequirement : IAuthorizationRequirement;

internal sealed class RecentReauthenticationHandler(
    TimeProvider timeProvider,
    ISystemConfigReader? configReader = null)
    : AuthorizationHandler<RecentReauthenticationRequirement>
{
    public const string ReauthenticationEnabledConfigCode = "security.reauthentication.enabled";

    protected override async Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        RecentReauthenticationRequirement requirement)
    {
        if (DpsPolicies.IsSuperAdmin(context.User))
        {
            context.Succeed(requirement);
            return;
        }

        if (!DpsPolicies.HasCompletedFirstPasswordChange(context.User) ||
            !DpsPolicies.IsWorkstationUnlocked(context.User))
        {
            return;
        }

        // 系统参数热控制：当 security.reauthentication.enabled 明确配置为 false 时，全局免除二次重认证
        if (configReader is not null)
        {
            var enabled = await configReader
                .GetValueAsync<bool>(ReauthenticationEnabledConfigCode, CancellationToken.None)
                .ConfigureAwait(false);
            if (enabled == false)
            {
                context.Succeed(requirement);
                return;
            }
        }

        var validUntil = DpsPolicies.ReadReauthentication(context.User);
        if (validUntil is not null && validUntil > timeProvider.GetUtcNow())
        {
            context.Succeed(requirement);
        }
    }
}
