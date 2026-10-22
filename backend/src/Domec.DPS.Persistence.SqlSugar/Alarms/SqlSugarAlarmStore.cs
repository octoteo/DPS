using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Domain.Commands;
using Domec.DPS.Domain.Production;
using SqlSugar;

namespace Domec.DPS.Persistence.SqlSugar.Alarms;

[SugarTable("alarms")]
internal sealed class AlarmEntity
{
    [SugarColumn(ColumnName = "alarm_id", IsPrimaryKey = true)]
    public string AlarmId { get; set; } = string.Empty;

    [SugarColumn(ColumnName = "code")]
    public string Code { get; set; } = string.Empty;

    [SugarColumn(ColumnName = "severity")]
    public string Severity { get; set; } = string.Empty;

    [SugarColumn(ColumnName = "message")]
    public string Message { get; set; } = string.Empty;

    [SugarColumn(ColumnName = "source")]
    public string Source { get; set; } = string.Empty;

    [SugarColumn(ColumnName = "raised_at")]
    public string RaisedAt { get; set; } = string.Empty;

    [SugarColumn(ColumnName = "acknowledged_at", IsNullable = true)]
    public string? AcknowledgedAt { get; set; }

    [SugarColumn(ColumnName = "acknowledged_by", IsNullable = true)]
    public string? AcknowledgedBy { get; set; }

    [SugarColumn(ColumnName = "reset_at", IsNullable = true)]
    public string? ResetAt { get; set; }

    [SugarColumn(ColumnName = "reset_by", IsNullable = true)]
    public string? ResetBy { get; set; }

    [SugarColumn(ColumnName = "state")]
    public string State { get; set; } = string.Empty;

    [SugarColumn(ColumnName = "version")]
    public long Version { get; set; }
}

internal sealed class SqlSugarAlarmStore(ISqlSugarClient client) : IAlarmStore
{
    public async ValueTask RaiseAsync(AlarmRecord alarm, RuntimeEventCursor cursor, CancellationToken cancellationToken)
    {
        // 幂等与二次触发判断：
        // 1. 若报警尚在活动中（Active 或 Acknowledged），重复 Raise 幂等忽略；
        // 2. 若报警此前已处于 Reset 终态，则同一硬件点位再次发生故障时，必须重新激活（Reactivate）！
        var existing = await FindAsync(alarm.AlarmId, cancellationToken).ConfigureAwait(false);
        if (existing is not null)
        {
            if (existing.State != AlarmStates.Reset)
            {
                return;
            }

            await client.Ado.ExecuteCommandAsync(
                @"UPDATE alarms 
                  SET severity = @severity, 
                      message = @message, 
                      source = @source, 
                      raised_at = @raisedAt, 
                      acknowledged_at = NULL, 
                      acknowledged_by = NULL, 
                      reset_at = NULL, 
                      reset_by = NULL, 
                      state = @state, 
                      version = @newVersion 
                  WHERE alarm_id = @alarmId AND version = @expectedVersion",
                new List<SugarParameter>
                {
                    new("@severity", alarm.Severity),
                    new("@message", alarm.Message),
                    new("@source", alarm.Source),
                    new("@raisedAt", alarm.RaisedAt.ToString("O")),
                    new("@state", AlarmStates.Active),
                    new("@newVersion", existing.Version + 1),
                    new("@alarmId", alarm.AlarmId),
                    new("@expectedVersion", existing.Version),
                },
                cancellationToken).ConfigureAwait(false);
            return;
        }

        await client.Insertable(new AlarmEntity
        {
            AlarmId = alarm.AlarmId,
            Code = alarm.Code,
            Severity = alarm.Severity,
            Message = alarm.Message,
            Source = alarm.Source,
            RaisedAt = alarm.RaisedAt.ToString("O"),
            State = alarm.State,
            Version = 1,
        })
        .ExecuteCommandAsync(cancellationToken).ConfigureAwait(false);
    }

    public async ValueTask<AlarmRecord?> FindAsync(string alarmId, CancellationToken cancellationToken)
    {
        var entity = await client.Queryable<AlarmEntity>()
            .FirstAsync(item => item.AlarmId == alarmId, cancellationToken)
            .ConfigureAwait(false);
        return entity is null ? null : ToRecord(entity);
    }

    public async ValueTask<IReadOnlyList<AlarmRecord>> ListActiveAsync(int limit, CancellationToken cancellationToken)
    {
        var entities = await client.Queryable<AlarmEntity>()
            .Where(item => item.State == AlarmStates.Active || item.State == AlarmStates.Acknowledged)
            .OrderByDescending(item => item.RaisedAt)
            .OrderBy(item => item.AlarmId)
            .Take(limit)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return entities.Select(ToRecord).ToArray();
    }

    public async ValueTask<IReadOnlyList<AlarmRecord>> QueryHistoryAsync(AlarmHistoryQuery query, CancellationToken cancellationToken)
    {
        var q = client.Queryable<AlarmEntity>();

        if (!string.IsNullOrWhiteSpace(query.Severity))
        {
            q = q.Where(item => item.Severity == query.Severity);
        }
        if (!string.IsNullOrWhiteSpace(query.Source))
        {
            q = q.Where(item => item.Source == query.Source);
        }
        if (!string.IsNullOrWhiteSpace(query.State))
        {
            q = q.Where(item => item.State == query.State);
        }
        if (!string.IsNullOrWhiteSpace(query.Keyword))
        {
            var kw = query.Keyword.Trim();
            q = q.Where(item => item.AlarmId.Contains(kw) || item.Code.Contains(kw) || item.Message.Contains(kw));
        }
        if (query.StartTime.HasValue)
        {
            var startIso = query.StartTime.Value.ToString("O");
            q = q.Where(item => string.Compare(item.RaisedAt, startIso, StringComparison.Ordinal) >= 0);
        }
        if (query.EndTime.HasValue)
        {
            var endIso = query.EndTime.Value.ToString("O");
            q = q.Where(item => string.Compare(item.RaisedAt, endIso, StringComparison.Ordinal) <= 0);
        }

        var limit = query.Limit <= 0 ? 100 : Math.Min(query.Limit, 500);
        var entities = await q
            .OrderByDescending(item => item.RaisedAt)
            .OrderBy(item => item.AlarmId)
            .Take(limit)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return entities.Select(ToRecord).ToArray();
    }

    public async ValueTask UpdateAsync(AlarmRecord alarm, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken)
    {
        // 乐观并发：WHERE version = expectedVersion；竞争失败由调用方按冲突处理。
        var acknowledgedAt = alarm.AcknowledgedAt?.ToString("O");
        var acknowledgedBy = alarm.AcknowledgedBy;
        var resetAt = alarm.ResetAt?.ToString("O");
        var resetBy = alarm.ResetBy;
        var updated = await client.Updateable<AlarmEntity>()
            .SetColumns(item => new AlarmEntity
            {
                AcknowledgedAt = acknowledgedAt,
                AcknowledgedBy = acknowledgedBy,
                ResetAt = resetAt,
                ResetBy = resetBy,
                State = alarm.State,
                Version = alarm.Version,
            })
            .Where(item => item.AlarmId == alarm.AlarmId && item.Version == expectedVersion)
            .ExecuteCommandAsync(cancellationToken)
            .ConfigureAwait(false);
        if (updated != 1)
        {
            throw new InvalidOperationException($"Alarm '{alarm.AlarmId}' update did not affect any row.");
        }
    }

    private static AlarmRecord ToRecord(AlarmEntity entity) => new(
        entity.AlarmId,
        entity.Code,
        entity.Severity,
        entity.Message,
        entity.Source,
        DateTimeOffset.Parse(entity.RaisedAt, null, System.Globalization.DateTimeStyles.RoundtripKind),
        ParseNullable(entity.AcknowledgedAt),
        entity.AcknowledgedBy,
        ParseNullable(entity.ResetAt),
        entity.ResetBy,
        entity.State,
        entity.Version);

    private static DateTimeOffset? ParseNullable(string? value) =>
        value is null ? null : DateTimeOffset.Parse(value, null, System.Globalization.DateTimeStyles.RoundtripKind);
}
