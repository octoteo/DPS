using System.Security.Claims;
using Domec.DPS.Server.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace Domec.DPS.Server.Hubs;

[Authorize]
internal sealed class RuntimeHub(RuntimeHubConnectionRegistry connections) : Hub
{
    public override Task OnConnectedAsync()
    {
        var userId = Context.User?.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(userId))
        {
            Context.Abort();
            return Task.CompletedTask;
        }

        connections.Register(
            Context.ConnectionId,
            userId,
            Context.User?.FindFirstValue(DpsPolicies.SessionIdClaim),
            Context.Abort);
        return base.OnConnectedAsync();
    }

    public override Task OnDisconnectedAsync(Exception? exception)
    {
        connections.Unregister(Context.ConnectionId);
        return base.OnDisconnectedAsync(exception);
    }
}
