using Domec.DPS.Domain.Commands;
using Domec.DPS.Application.Runtime;

namespace Domec.DPS.Application.Commands;

/// <summary>报警状态：Active（未确认）→ Acknowledged（已确认）→ Reset（已复位终态）。</summary>
public static class AlarmStates
{
    public const string Active = "Active";
    public const string Acknowledged = "Acknowledged";
    public const string Reset = "Reset";
}

/// <summary>运行时报警事实记录（确定性 AlarmId，跨重启持久化）。</summary>
public sealed record AlarmRecord(
    string AlarmId,
    string Code,
    string Severity,
    string Message,
    string Source,
    DateTimeOffset RaisedAt,
    DateTimeOffset? AcknowledgedAt,
    string? AcknowledgedBy,
    DateTimeOffset? ResetAt,
    string? ResetBy,
    string State,
    long Version);

/// <summary>历史报警多维查询过滤参数。</summary>
public sealed record AlarmHistoryQuery(
    string? Severity = null,
    string? Source = null,
    string? State = null,
    string? Keyword = null,
    DateTimeOffset? StartTime = null,
    DateTimeOffset? EndTime = null,
    int Limit = 100);

/// <summary>
/// 报警事实存储。Raise 按 AlarmId 幂等（同一 AlarmId 重复 Raise 忽略）；
/// Update 以乐观版本推进（Acknowledged/Reset 各推进一次）。
/// </summary>
public interface IAlarmStore
{
    ValueTask RaiseAsync(AlarmRecord alarm, RuntimeEventCursor cursor, CancellationToken cancellationToken);

    ValueTask<AlarmRecord?> FindAsync(string alarmId, CancellationToken cancellationToken);

    /// <summary>活动报警（状态 Active 或 Acknowledged），按 RaisedAt 倒序。</summary>
    ValueTask<IReadOnlyList<AlarmRecord>> ListActiveAsync(int limit, CancellationToken cancellationToken);

    ValueTask UpdateAsync(AlarmRecord alarm, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken);

    /// <summary>历史报警多维分页查询。</summary>
    ValueTask<IReadOnlyList<AlarmRecord>> QueryHistoryAsync(AlarmHistoryQuery query, CancellationToken cancellationToken) =>
        ValueTask.FromResult<IReadOnlyList<AlarmRecord>>([]);
}
