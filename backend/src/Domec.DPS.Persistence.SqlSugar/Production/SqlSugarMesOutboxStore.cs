using Domec.DPS.Application.Production;
using SqlSugar;

namespace Domec.DPS.Persistence.SqlSugar.Production;

/// <summary>
/// 基于 SqlSugar 与 SQLite WAL 模式的 MES 事务性发件箱存储实现。
/// </summary>
internal sealed class SqlSugarMesOutboxStore(ISqlSugarClient database) : IMesOutboxStore
{
    public async Task EnqueueAsync(MesOutboxEvent outboxEvent, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(outboxEvent);
        var entity = MesOutboxEventEntity.FromDomain(outboxEvent);
        await database.Insertable(entity).ExecuteCommandAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<MesOutboxEvent>> FetchPendingAsync(
        int batchSize,
        DateTimeOffset asOf,
        CancellationToken cancellationToken = default)
    {
        var asOfIso = asOf.ToString("O");

        var entities = await database.Queryable<MesOutboxEventEntity>()
            .Where(e => e.Status == MesOutboxStatus.Pending)
            .Where("next_retry_at <= @asOf", new { asOf = asOfIso })
            .OrderBy(e => e.NextRetryAt)
            .Take(batchSize)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return entities.Select(e => e.ToDomain()).ToList();
    }

    public async Task MarkSucceededAsync(
        string id,
        DateTimeOffset processedAt,
        CancellationToken cancellationToken = default)
    {
        var processedAtIso = processedAt.ToString("O");

        await database.Updateable<MesOutboxEventEntity>()
            .SetColumns(e => new MesOutboxEventEntity
            {
                Status = MesOutboxStatus.Succeeded,
                ProcessedAt = processedAtIso
            })
            .Where(e => e.Id == id)
            .ExecuteCommandAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task MarkFailedAsync(
        string id,
        int retryCount,
        DateTimeOffset nextRetryAt,
        string errorMessage,
        bool isDeadLetter,
        CancellationToken cancellationToken = default)
    {
        var status = isDeadLetter ? MesOutboxStatus.DeadLetter : MesOutboxStatus.Pending;
        var nextRetryAtIso = nextRetryAt.ToString("O");

        await database.Updateable<MesOutboxEventEntity>()
            .SetColumns(e => new MesOutboxEventEntity
            {
                Status = status,
                RetryCount = retryCount,
                NextRetryAt = nextRetryAtIso,
                LastError = errorMessage
            })
            .Where(e => e.Id == id)
            .ExecuteCommandAsync(cancellationToken)
            .ConfigureAwait(false);
    }
}
