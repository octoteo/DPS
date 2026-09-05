using System.Text.Json;
using Domec.DPS.Application.Commands;
using Domec.DPS.Contracts.Production;

namespace Domec.DPS.Server.Security;

/// <summary>
/// Alarm.Acknowledge 目标态证据：报警必须存在且未被复位。
/// </summary>
internal sealed class AlarmAcknowledgeGateEvidenceProvider(IAlarmStore alarmStore)
    : ICommandTargetGateEvidenceProvider
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public string CommandType => CommandTypes.AlarmAcknowledge;

    public async ValueTask<CommandTargetGateEvidence> EvaluateAsync(
        CommandTargetGateRequest request,
        CancellationToken cancellationToken)
    {
        AlarmAcknowledgePayload? payload;
        try
        {
            payload = JsonSerializer.Deserialize<AlarmAcknowledgePayload>(request.PayloadJson, JsonOptions);
        }
        catch (JsonException exception)
        {
            return Deny("InvalidAlarmPayload", exception.Message);
        }
        if (payload is null || string.IsNullOrWhiteSpace(payload.AlarmId))
        {
            return Deny("InvalidAlarmPayload", "alarmId must identify an alarm.");
        }

        var alarm = await alarmStore.FindAsync(payload.AlarmId, cancellationToken).ConfigureAwait(false);
        if (alarm is null)
        {
            return Deny("AlarmNotFound", $"Alarm '{payload.AlarmId}' was not found.");
        }
        if (alarm.State == AlarmStates.Reset)
        {
            return Deny("AlarmAlreadyReset", $"Alarm '{payload.AlarmId}' is already reset.");
        }

        return CommandTargetGateEvidence.NotRequired;
    }

    private static CommandTargetGateEvidence Deny(string code, string reason) => new(
        GoodFreshDeviceEvidence: true,
        TargetStateEvidence: false,
        Code: code,
        DisabledReason: reason,
        RecoveryHint: "Reload the authoritative alarm projection and submit a new CommandId.");
}

/// <summary>
/// Alarm.Reset 目标态证据：报警必须存在、已确认（Acknowledged），且 expectedVersion
/// 命中当前版本（乐观并发）。复位不触碰设备，GoodFreshDeviceEvidence 恒为 true。
/// </summary>
internal sealed class AlarmResetGateEvidenceProvider(IAlarmStore alarmStore)
    : ICommandTargetGateEvidenceProvider
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public string CommandType => CommandTypes.AlarmReset;

    public async ValueTask<CommandTargetGateEvidence> EvaluateAsync(
        CommandTargetGateRequest request,
        CancellationToken cancellationToken)
    {
        AlarmResetPayload? payload;
        try
        {
            payload = JsonSerializer.Deserialize<AlarmResetPayload>(request.PayloadJson, JsonOptions);
        }
        catch (JsonException exception)
        {
            return Deny("InvalidAlarmPayload", exception.Message);
        }
        if (payload is null || string.IsNullOrWhiteSpace(payload.AlarmId))
        {
            return Deny("InvalidAlarmPayload", "alarmId must identify an alarm.");
        }
        if (request.ExpectedVersion is null)
        {
            return Deny("ExpectedVersionRequired", "expectedVersion is required for alarm reset.");
        }

        var alarm = await alarmStore.FindAsync(payload.AlarmId, cancellationToken).ConfigureAwait(false);
        if (alarm is null)
        {
            return Deny("AlarmNotFound", $"Alarm '{payload.AlarmId}' was not found.");
        }
        if (alarm.State == AlarmStates.Reset)
        {
            return Deny("AlarmAlreadyReset", $"Alarm '{payload.AlarmId}' is already reset.");
        }
        if (alarm.State != AlarmStates.Acknowledged)
        {
            return Deny(
                "AlarmNotAcknowledged",
                $"Alarm '{payload.AlarmId}' must be acknowledged before reset (current state {alarm.State}).");
        }
        if (alarm.Version != request.ExpectedVersion.Value)
        {
            return Deny(
                "AlarmVersionConflict",
                $"Expected alarm version {request.ExpectedVersion.Value}, but current version is {alarm.Version}.");
        }

        return CommandTargetGateEvidence.NotRequired;
    }

    private static CommandTargetGateEvidence Deny(string code, string reason) => new(
        GoodFreshDeviceEvidence: true,
        TargetStateEvidence: false,
        Code: code,
        DisabledReason: reason,
        RecoveryHint: "Reload the authoritative alarm projection and submit a new CommandId.");
}
