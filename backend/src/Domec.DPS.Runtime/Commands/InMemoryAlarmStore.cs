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
        _alarms.TryAdd(alarm.AlarmId, alarm);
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

    public ValueTask UpdateAsync(AlarmRecord alarm, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken)
    {
        _alarms[alarm.AlarmId] = alarm;
        return ValueTask.CompletedTask;
    }
}
