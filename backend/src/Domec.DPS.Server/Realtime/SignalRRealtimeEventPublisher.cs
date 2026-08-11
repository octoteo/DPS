using Domec.DPS.Application.Realtime;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Contracts.Commands;
using Domec.DPS.Contracts.Runtime;
using Domec.DPS.Server.Hubs;
using Microsoft.AspNetCore.SignalR;

namespace Domec.DPS.Server.Realtime;

internal sealed class SignalRRealtimeEventPublisher(
    IHubContext<RuntimeHub> hubContext,
    IRuntimeVersionClock versionClock) : IRealtimeEventPublisher
{
    public async ValueTask PublishCommandChangedAsync(
        CommandStateNotification notification,
        CancellationToken cancellationToken)
    {
        var change = new CommandStateChanged(
            notification.CommandId,
            notification.CommandType,
            Enum.Parse<CommandState>(notification.State.ToString()),
            notification.Version,
            notification.CorrelationId,
            notification.FailureCode,
            notification.FailureDetail);
        var envelope = new RealtimeEnvelope<CommandStateChanged>(
            versionClock.ServerEpoch,
            notification.SnapshotVersion,
            notification.StreamSequence,
            notification.OccurredAt,
            "CommandStateChanged",
            change);

        await hubContext.Clients.All.SendAsync(
            "RuntimeEvent",
            envelope,
            cancellationToken).ConfigureAwait(false);
    }
}
