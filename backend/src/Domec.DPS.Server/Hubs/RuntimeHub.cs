using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace Domec.DPS.Server.Hubs;

[Authorize]
public sealed class RuntimeHub : Hub;
