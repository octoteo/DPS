namespace Domec.DPS.Application.Realtime;

public interface IRealtimeOutboxStore
{
    ValueTask<int> SupersedeOtherEpochsAsync(
        string currentServerEpoch,
        DateTimeOffset supersededAt,
        CancellationToken cancellationToken);

    ValueTask<IReadOnlyList<PendingRealtimeNotification>> GetPendingAsync(
        string serverEpoch,
        int batchSize,
        CancellationToken cancellationToken);

    ValueTask MarkPublishedAsync(
        Guid eventId,
        DateTimeOffset publishedAt,
        CancellationToken cancellationToken);

    ValueTask MarkFailedAsync(
        Guid eventId,
        string failureDetail,
        CancellationToken cancellationToken);
}

public sealed record PendingRealtimeNotification(
    Guid EventId,
    CommandStateNotification Notification,
    int Attempts);
