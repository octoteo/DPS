using Domec.DPS.Domain.Commands;
using Domec.DPS.Domain.Recipes;

namespace Domec.DPS.Application.Realtime;

public interface IRealtimeEventPublisher
{
    ValueTask PublishCommandChangedAsync(
        CommandStateNotification notification,
        CancellationToken cancellationToken);

    ValueTask PublishAsync(
        RealtimeNotification notification,
        CancellationToken cancellationToken) => notification switch
        {
            CommandStateNotification command => PublishCommandChangedAsync(command, cancellationToken),
            _ => ValueTask.FromException(
                new InvalidOperationException($"Realtime publisher does not support '{notification.EventType}'.")),
        };
}

public abstract record RealtimeNotification(
    string EventType,
    DateTimeOffset OccurredAt,
    long SnapshotVersion,
    long StreamSequence);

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
    long StreamSequence) : RealtimeNotification(
        "CommandStateChanged",
        OccurredAt,
        SnapshotVersion,
        StreamSequence);

public sealed record RecipeVersionNotification(
    Guid RecipeVersionId,
    Guid RecipeId,
    long Revision,
    long Version,
    RecipeLifecycle Lifecycle,
    ProductionEligibilityStatus ProductionEligibility,
    string? ContentHash,
    DateTimeOffset OccurredAt,
    long SnapshotVersion,
    long StreamSequence) : RealtimeNotification(
        "RecipeVersionChanged",
        OccurredAt,
        SnapshotVersion,
        StreamSequence);
