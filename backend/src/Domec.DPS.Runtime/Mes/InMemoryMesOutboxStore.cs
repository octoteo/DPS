using System.Collections.Concurrent;
using Domec.DPS.Application.Production;

namespace Domec.DPS.Runtime.Mes;

/// <summary>
/// 内存发件箱存储回退（供测试或无持久化环境使用）。
/// </summary>
public sealed class InMemoryMesOutboxStore : IMesOutboxStore
{
    private readonly ConcurrentDictionary<string, MesOutboxEvent> _store = new(StringComparer.Ordinal);

    public Task EnqueueAsync(MesOutboxEvent outboxEvent, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(outboxEvent);
        _store[outboxEvent.Id] = outboxEvent;
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<MesOutboxEvent>> FetchPendingAsync(
        int batchSize,
        DateTimeOffset asOf,
        CancellationToken cancellationToken = default)
    {
        var pending = _store.Values
            .Where(e => e.Status == MesOutboxStatus.Pending && e.NextRetryAt <= asOf)
            .OrderBy(e => e.NextRetryAt)
            .Take(batchSize)
            .ToList();

        return Task.FromResult<IReadOnlyList<MesOutboxEvent>>(pending);
    }

    public Task MarkSucceededAsync(
        string id,
        DateTimeOffset processedAt,
        CancellationToken cancellationToken = default)
    {
        if (_store.TryGetValue(id, out var existing))
        {
            _store[id] = existing with
            {
                Status = MesOutboxStatus.Succeeded,
                ProcessedAt = processedAt
            };
        }
        return Task.CompletedTask;
    }

    public Task MarkFailedAsync(
        string id,
        int retryCount,
        DateTimeOffset nextRetryAt,
        string errorMessage,
        bool isDeadLetter,
        CancellationToken cancellationToken = default)
    {
        if (_store.TryGetValue(id, out var existing))
        {
            _store[id] = existing with
            {
                Status = isDeadLetter ? MesOutboxStatus.DeadLetter : MesOutboxStatus.Pending,
                RetryCount = retryCount,
                NextRetryAt = nextRetryAt,
                LastError = errorMessage
            };
        }
        return Task.CompletedTask;
    }
}
