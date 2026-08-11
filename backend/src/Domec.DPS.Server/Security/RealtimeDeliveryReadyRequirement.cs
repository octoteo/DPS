using Domec.DPS.Application.Realtime;
using Microsoft.AspNetCore.Authorization;

namespace Domec.DPS.Server.Security;

internal sealed class RealtimeDeliveryReadyRequirement : IAuthorizationRequirement;

internal sealed class RealtimeDeliveryReadyHandler(IRealtimeDeliveryHealthReader deliveryHealth)
    : AuthorizationHandler<RealtimeDeliveryReadyRequirement>
{
    protected override Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        RealtimeDeliveryReadyRequirement requirement)
    {
        if (deliveryHealth.GetStatus().Ready)
        {
            context.Succeed(requirement);
        }

        return Task.CompletedTask;
    }
}
