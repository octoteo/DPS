using System.Collections.Concurrent;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Domain.Commands;

/// <summary>
/// 内存报警存储回退：AddDpsPersistence 未注册（无 SqlSugar 宿主，如部分测试宿主）
/// 时保持报警命令可运行；仅持久化在进程内，重启丢失。
/// </summary>
internal sealed class InMemoryAlarmStore : IAlarmStore
{
    private readonly ConcurrentDictionary<string, AlarmRecord> _alarms = new(StringComparer.Ordinal);

    public ValueTask RaiseAsync(AlarmRecord alarm, RuntimeEventCursor cursor, CancellationToken cancellationToken)
    {
        _alarms.AddOrUpdate(
            alarm.AlarmId,
            alarm,
            (_, existing) =>
            {
                if (existing.State != AlarmStates.Reset)
                {
                    return existing;
                }
                return existing with
                {
                    Severity = alarm.Severity,
                    Message = alarm.Message,
                    Source = alarm.Source,
                    RaisedAt = alarm.RaisedAt,
                    AcknowledgedAt = null,
                    AcknowledgedBy = null,
                    ResetAt = null,
                    ResetBy = null,
                    State = AlarmStates.Active,
                    Version = existing.Version + 1,
                };
            });
        return ValueTask.CompletedTask;
    }

    public ValueTask<AlarmRecord?> FindAsync(string alarmId, CancellationToken cancellationToken) =>
        ValueTask.FromResult(_alarms.TryGetValue(alarmId, out var alarm) ? alarm : null);

    public ValueTask<IReadOnlyList<AlarmRecord>> ListActiveAsync(int limit, CancellationToken cancellationToken) =>
        ValueTask.FromResult<IReadOnlyList<AlarmRecord>>(
            _alarms.Values
                .Where(alarm => alarm.State is AlarmStates.Active or AlarmStates.Acknowledged)
                .OrderByDescending(alarm => alarm.RaisedAt)
                .Take(limit)
                .ToArray());

    public ValueTask<IReadOnlyList<AlarmRecord>> QueryHistoryAsync(AlarmHistoryQuery query, CancellationToken cancellationToken)
    {
        var items = _alarms.Values.AsEnumerable();
        if (!string.IsNullOrWhiteSpace(query.Severity))
        {
            items = items.Where(alarm => alarm.Severity == query.Severity);
        }
        if (!string.IsNullOrWhiteSpace(query.Source))
        {
            items = items.Where(alarm => alarm.Source == query.Source);
        }
        if (!string.IsNullOrWhiteSpace(query.State))
        {
            items = items.Where(alarm => alarm.State == query.State);
        }
        if (!string.IsNullOrWhiteSpace(query.Keyword))
        {
            var kw = query.Keyword.Trim();
            items = items.Where(alarm => alarm.AlarmId.Contains(kw, StringComparison.OrdinalIgnoreCase) ||
                                         alarm.Code.Contains(kw, StringComparison.OrdinalIgnoreCase) ||
                                         alarm.Message.Contains(kw, StringComparison.OrdinalIgnoreCase));
        }
        if (query.StartTime.HasValue)
        {
            items = items.Where(alarm => alarm.RaisedAt >= query.StartTime.Value);
        }
        if (query.EndTime.HasValue)
        {
            items = items.Where(alarm => alarm.RaisedAt <= query.EndTime.Value);
        }

        var limit = query.Limit <= 0 ? 100 : Math.Min(query.Limit, 500);
        return ValueTask.FromResult<IReadOnlyList<AlarmRecord>>(
            items.OrderByDescending(alarm => alarm.RaisedAt)
                .Take(limit)
                .ToArray());
    }

    public ValueTask UpdateAsync(AlarmRecord alarm, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken)
    {
        _alarms[alarm.AlarmId] = alarm;
        return ValueTask.CompletedTask;
    }
}
