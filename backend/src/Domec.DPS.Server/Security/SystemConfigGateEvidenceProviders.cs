using System.Text.Json;
using Domec.DPS.Application.Commands;
using Domec.DPS.Contracts.Production;

namespace Domec.DPS.Server.Security;

/// <summary>
/// SystemConfig.Save 目标态证据：code 格式合法；更新时必须存在且 expectedVersion
/// 命中当前 RowVersion；新建时 code 不得已占用。参数写不触碰设备，设备证据恒为 true。
/// </summary>
internal sealed class SystemConfigSaveGateEvidenceProvider(ISystemConfigStore configStore)
    : ICommandTargetGateEvidenceProvider
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public string CommandType => CommandTypes.SystemConfigSave;

    public async ValueTask<CommandTargetGateEvidence> EvaluateAsync(
        CommandTargetGateRequest request,
        CancellationToken cancellationToken)
    {
        SystemConfigSavePayload? payload;
        try
        {
            payload = JsonSerializer.Deserialize<SystemConfigSavePayload>(request.PayloadJson, JsonOptions);
        }
        catch (JsonException exception)
        {
            return Deny("InvalidSystemConfigPayload", exception.Message);
        }
        if (payload is null ||
            string.IsNullOrWhiteSpace(payload.Code) ||
            string.IsNullOrWhiteSpace(payload.Name))
        {
            return Deny("InvalidSystemConfigPayload", "code and name are required.");
        }

        var existing = await configStore.FindAsync(payload.Code, cancellationToken).ConfigureAwait(false);
        if (existing is null)
        {
            if (request.ExpectedVersion is not null)
            {
                return Deny(
                    "SystemConfigNotFound",
                    $"SystemConfig '{payload.Code}' was not found; omit expectedVersion to create it.");
            }
            return CommandTargetGateEvidence.NotRequired;
        }

        if (request.ExpectedVersion is null)
        {
            return Deny(
                "ExpectedVersionRequired",
                $"expectedVersion is required to update SystemConfig '{payload.Code}'.");
        }
        if (existing.Version != request.ExpectedVersion.Value)
        {
            return Deny(
                "SystemConfigVersionConflict",
                $"Expected SystemConfig version {request.ExpectedVersion.Value}, but current version is {existing.Version}.");
        }

        return CommandTargetGateEvidence.NotRequired;
    }

    private static CommandTargetGateEvidence Deny(string code, string reason) => new(
        GoodFreshDeviceEvidence: true,
        TargetStateEvidence: false,
        Code: code,
        DisabledReason: reason,
        RecoveryHint: "Reload the system config projection and submit a new CommandId.");
}

/// <summary>
/// SystemConfig.Delete 目标态证据：参数必须存在且非内置（内置参数 fail-closed 保护）。
/// </summary>
internal sealed class SystemConfigDeleteGateEvidenceProvider(ISystemConfigStore configStore)
    : ICommandTargetGateEvidenceProvider
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public string CommandType => CommandTypes.SystemConfigDelete;

    public async ValueTask<CommandTargetGateEvidence> EvaluateAsync(
        CommandTargetGateRequest request,
        CancellationToken cancellationToken)
    {
        SystemConfigDeletePayload? payload;
        try
        {
            payload = JsonSerializer.Deserialize<SystemConfigDeletePayload>(request.PayloadJson, JsonOptions);
        }
        catch (JsonException exception)
        {
            return Deny("InvalidSystemConfigPayload", exception.Message);
        }
        if (payload is null || string.IsNullOrWhiteSpace(payload.Code))
        {
            return Deny("InvalidSystemConfigPayload", "code must not be empty.");
        }

        var existing = await configStore.FindAsync(payload.Code, cancellationToken).ConfigureAwait(false);
        if (existing is null)
        {
            return Deny("SystemConfigNotFound", $"SystemConfig '{payload.Code}' was not found.");
        }
        if (existing.IsSystem)
        {
            return Deny(
                "SystemConfigIsProtected",
                $"Built-in SystemConfig '{payload.Code}' cannot be deleted; clear its value instead.");
        }

        return CommandTargetGateEvidence.NotRequired;
    }

    private static CommandTargetGateEvidence Deny(string code, string reason) => new(
        GoodFreshDeviceEvidence: true,
        TargetStateEvidence: false,
        Code: code,
        DisabledReason: reason,
        RecoveryHint: "Reload the system config projection and submit a new CommandId.");
}
