using System.Text.Json;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Contracts.Production;
using Domec.DPS.Domain.Common;
using Domec.DPS.Domain.Commands;
using Domec.DPS.Domain.Production;

namespace Domec.DPS.Server;

/// <summary>确认报警：Active → Acknowledged（幂等）；Reset 后不可再确认。</summary>
internal sealed class AlarmAcknowledgeCommandExecutor(
    IAlarmStore alarmStore,
    IRuntimeVersionClock versionClock,
    TimeProvider timeProvider) : ISingleWriterCommandExecutor
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public string CommandType => CommandTypes.AlarmAcknowledge;

    public async ValueTask<CommandExecutionResult> ExecuteAsync(
        ProductionCommand command,
        CancellationToken cancellationToken)
    {
        try
        {
            var payload = JsonSerializer.Deserialize<AlarmAcknowledgePayload>(command.PayloadJson, JsonOptions)
                ?? throw new DomainRuleException("InvalidAlarmPayload", "Alarm acknowledge payload is required.");
            if (string.IsNullOrWhiteSpace(payload.AlarmId))
            {
                throw new DomainRuleException("InvalidAlarmPayload", "alarmId must identify an alarm.");
            }

            var alarm = await alarmStore.FindAsync(payload.AlarmId, cancellationToken).ConfigureAwait(false)
                ?? throw new DomainRuleException("AlarmNotFound", $"Alarm '{payload.AlarmId}' was not found.");
            if (alarm.State == AlarmStates.Reset)
            {
                return CommandExecutionResult.Completed();
            }

            if (alarm.State == AlarmStates.Acknowledged)
            {
                return CommandExecutionResult.Completed();
            }

            var now = timeProvider.GetUtcNow();
            var acknowledged = alarm with
            {
                State = AlarmStates.Acknowledged,
                AcknowledgedAt = now,
                AcknowledgedBy = command.ActorUserId,
                Version = alarm.Version + 1,
            };
            await alarmStore.UpdateAsync(acknowledged, alarm.Version, Cursor(), cancellationToken).ConfigureAwait(false);
            return CommandExecutionResult.Completed();
        }
        catch (JsonException exception)
        {
            return CommandExecutionResult.Failed("InvalidAlarmPayload", exception.Message);
        }
        catch (DomainRuleException exception)
        {
            return CommandExecutionResult.Failed(exception.Code, exception.Message);
        }
    }

    private RuntimeEventCursor Cursor()
    {
        var (snapshotVersion, streamSequence) = versionClock.Advance();
        return new RuntimeEventCursor(versionClock.ServerEpoch, snapshotVersion, streamSequence);
    }
}

/// <summary>
/// 复位报警：仅允许对已确认（Acknowledged）的报警执行；Active → 拒绝
/// （AlarmNotAcknowledged，报警未确认不得复位），Reset → 幂等 Completed。
/// expectedVersion 必须命中报警当前版本（乐观并发）。
/// </summary>
internal sealed class AlarmResetCommandExecutor(
    IAlarmStore alarmStore,
    IRuntimeVersionClock versionClock,
    TimeProvider timeProvider) : ISingleWriterCommandExecutor
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public string CommandType => CommandTypes.AlarmReset;

    public async ValueTask<CommandExecutionResult> ExecuteAsync(
        ProductionCommand command,
        CancellationToken cancellationToken)
    {
        try
        {
            var payload = JsonSerializer.Deserialize<AlarmResetPayload>(command.PayloadJson, JsonOptions)
                ?? throw new DomainRuleException("InvalidAlarmPayload", "Alarm reset payload is required.");
            if (string.IsNullOrWhiteSpace(payload.AlarmId))
            {
                throw new DomainRuleException("InvalidAlarmPayload", "alarmId must identify an alarm.");
            }
            if (command.ExpectedVersion is null)
            {
                throw new DomainRuleException("ExpectedVersionRequired", "expectedVersion is required for alarm reset.");
            }

            var alarm = await alarmStore.FindAsync(payload.AlarmId, cancellationToken).ConfigureAwait(false)
                ?? throw new DomainRuleException("AlarmNotFound", $"Alarm '{payload.AlarmId}' was not found.");
            if (alarm.State == AlarmStates.Reset)
            {
                return CommandExecutionResult.Completed();
            }
            if (alarm.State != AlarmStates.Acknowledged)
            {
                throw new DomainRuleException(
                    "AlarmNotAcknowledged",
                    $"Alarm '{payload.AlarmId}' must be acknowledged before reset (current state {alarm.State}).");
            }
            if (alarm.Version != command.ExpectedVersion.Value)
            {
                throw new DomainRuleException(
                    "AlarmVersionConflict",
                    $"Expected alarm version {command.ExpectedVersion.Value}, but current version is {alarm.Version}.");
            }

            var now = timeProvider.GetUtcNow();
            var reset = alarm with
            {
                State = AlarmStates.Reset,
                ResetAt = now,
                ResetBy = command.ActorUserId,
                Version = alarm.Version + 1,
            };
            await alarmStore.UpdateAsync(reset, alarm.Version, Cursor(), cancellationToken).ConfigureAwait(false);
            return CommandExecutionResult.Completed();
        }
        catch (JsonException exception)
        {
            return CommandExecutionResult.Failed("InvalidAlarmPayload", exception.Message);
        }
        catch (DomainRuleException exception)
        {
            return CommandExecutionResult.Failed(exception.Code, exception.Message);
        }
    }

    private RuntimeEventCursor Cursor()
    {
        var (snapshotVersion, streamSequence) = versionClock.Advance();
        return new RuntimeEventCursor(versionClock.ServerEpoch, snapshotVersion, streamSequence);
    }
}
