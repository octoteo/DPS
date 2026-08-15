using System.Collections.Concurrent;
using Domec.DPS.Application.Realtime;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Domain.Commands;

namespace Domec.DPS.Runtime.Tests;

internal sealed class InMemoryRealtimeOutboxStore : IRealtimeOutboxStore
{
    private readonly ConcurrentDictionary<Guid, PendingRealtimeNotification> _pending = new();
    private int _failureMarks;

    public int FailureMarks => Volatile.Read(ref _failureMarks);

    public int PendingCount => _pending.Count;

    public void Add(ProductionCommand command, RuntimeEventCursor cursor)
    {
        var eventId = Guid.NewGuid();
        var notification = new CommandStateNotification(
            command.Id,
            command.CommandType,
            command.Status,
            command.Version,
            command.UpdatedAt,
            command.CorrelationId,
            command.FailureCode,
            command.FailureDetail,
            cursor.SnapshotVersion,
            cursor.StreamSequence);
        _pending[eventId] = new PendingRealtimeNotification(eventId, notification, 0);
    }

    public ValueTask<int> SupersedeOtherEpochsAsync(
        string currentServerEpoch,
        DateTimeOffset supersededAt,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(0);
    }

    public ValueTask<IReadOnlyList<PendingRealtimeNotification>> GetPendingAsync(
        string serverEpoch,
        int batchSize,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        IReadOnlyList<PendingRealtimeNotification> result = _pending.Values
            .OrderBy(item => item.Notification.StreamSequence)
            .Take(batchSize)
            .ToArray();
        return ValueTask.FromResult(result);
    }

    public ValueTask MarkPublishedAsync(
        Guid eventId,
        DateTimeOffset publishedAt,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _pending.TryRemove(eventId, out _);
        return ValueTask.CompletedTask;
    }

    public ValueTask MarkFailedAsync(
        Guid eventId,
        string failureDetail,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_pending.TryGetValue(eventId, out var existing))
        {
            _pending[eventId] = existing with { Attempts = existing.Attempts + 1 };
            Interlocked.Increment(ref _failureMarks);
        }

        return ValueTask.CompletedTask;
    }
}
