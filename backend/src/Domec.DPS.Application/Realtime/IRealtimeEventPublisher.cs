using Domec.DPS.Domain.Commands;

namespace Domec.DPS.Application.Realtime;

public interface IRealtimeEventPublisher
{
    ValueTask PublishCommandChangedAsync(
        CommandStateNotification notification,
        CancellationToken cancellationToken);
}

public sealed record CommandStateNotification(
    Guid CommandId,
    string CommandType,
    ProductionCommandStatus State,
    long Version,
    DateTimeOffset OccurredAt,
    string CorrelationId,
    string? FailureCode,
    string? FailureDetail,
    long SnapshotVersion,
    long StreamSequence);
