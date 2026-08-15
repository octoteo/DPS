using System.Text.Json;
using Domec.DPS.Application.Devices;
using Domec.DPS.Application.Commands;
using Domec.DPS.Communication.Runtime.Catalog;
using Domec.DPS.Domain.Common;

namespace Domec.DPS.Server.Security;

/// <summary>
/// Device.LedgerSave 目标证据（Target State Interlock 预检）：
/// payload 合法、设备存在性/版本语义满足（新建/更新的 ExpectedVersion 规则）才放行。
/// </summary>
internal sealed class DeviceLedgerSaveGateEvidenceProvider(
    IDeviceLedgerRepository repository) : ICommandTargetGateEvidenceProvider
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public string CommandType => CommandTypes.DeviceLedgerSave;

    public async ValueTask<CommandTargetGateEvidence> EvaluateAsync(
        CommandTargetGateRequest request,
        CancellationToken cancellationToken)
    {
        DeviceLedgerSaveIntent? payload;
        try
        {
            payload = JsonSerializer.Deserialize<DeviceLedgerSaveIntent>(request.PayloadJson, JsonOptions);
        }
        catch (JsonException exception)
        {
            return Deny("InvalidDeviceLedgerPayload", exception.Message);
        }

        if (payload is null || string.IsNullOrWhiteSpace(payload.DeviceId))
            return Deny("DeviceIdRequired", "deviceId must not be empty.");
        var existing = await repository.FindAsync(payload.DeviceId, cancellationToken).ConfigureAwait(false);
        if (existing is null)
        {
            if (request.ExpectedVersion is not null)
                return Deny("DeviceCreateVersionNotAllowed",
                    "expectedVersion must be omitted when creating a device ledger entry.");
            return CommandTargetGateEvidence.NotRequired;
        }

        if (request.ExpectedVersion is null)
            return Deny("ExpectedVersionRequired",
                "expectedVersion is required when updating a device ledger entry.");
        if (existing.Revision != request.ExpectedVersion.Value)
            return Deny("DeviceVersionConflict",
                $"Expected version {request.ExpectedVersion.Value}, but current revision is {existing.Revision}.");
        return CommandTargetGateEvidence.NotRequired;
    }

    private static CommandTargetGateEvidence Deny(string code, string reason) =>
        new(true, false, code, reason,
            "Reload the device ledger projection and resubmit with its current revision and a new CommandId.");
}

/// <summary>
/// Device.LedgerActivate 目标证据：设备存在、ExpectedVersion 匹配、BindingProfile 可解析且
/// BindingCompiler 干跑编译通过（文档 #44 激活前校验；Executor 写入前再次验证）。
/// </summary>
internal sealed class DeviceLedgerActivateGateEvidenceProvider(
    IDeviceLedgerRepository repository,
    DeviceCatalog catalog) : ICommandTargetGateEvidenceProvider
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public string CommandType => CommandTypes.DeviceLedgerActivate;

    public async ValueTask<CommandTargetGateEvidence> EvaluateAsync(
        CommandTargetGateRequest request,
        CancellationToken cancellationToken)
    {
        DeviceLedgerActivateIntent? payload;
        try
        {
            payload = JsonSerializer.Deserialize<DeviceLedgerActivateIntent>(request.PayloadJson, JsonOptions);
        }
        catch (JsonException exception)
        {
            return Deny("InvalidDeviceLedgerPayload", exception.Message);
        }

        if (payload is null || string.IsNullOrWhiteSpace(payload.DeviceId))
            return Deny("DeviceIdRequired", "deviceId must not be empty.");
        if (request.ExpectedVersion is null)
            return Deny("ExpectedVersionRequired",
                "expectedVersion is required for device ledger activation.");
        var draft = await repository.FindAsync(payload.DeviceId, cancellationToken).ConfigureAwait(false);
        if (draft is null)
            return Deny("DeviceNotFound", $"Device ledger entry '{payload.DeviceId}' was not found.");
        if (draft.Revision != request.ExpectedVersion.Value)
            return Deny("DeviceVersionConflict",
                $"Expected version {request.ExpectedVersion.Value}, but current revision is {draft.Revision}.");

        Domec.DPS.Communication.Abstractions.Bindings.BindingProfile? binding;
        try
        {
            binding = JsonSerializer.Deserialize<Domec.DPS.Communication.Abstractions.Bindings.BindingProfile>(
                draft.BindingProfileJson, JsonOptions);
        }
        catch (JsonException exception)
        {
            return Deny("InvalidDeviceProfilePayload", exception.Message);
        }

        if (binding is null || string.IsNullOrWhiteSpace(binding.ProfileId))
            return Deny("InvalidBindingProfile", "bindingProfile must contain a profileId.");

        var nextRevision = draft.Revision + 1;
        var entry = new Domec.DPS.Communication.Abstractions.Bindings.DeviceLedgerEntry(
            new Domec.DPS.Communication.Abstractions.Devices.DeviceId(draft.DeviceId),
            draft.Name,
            draft.DeviceType,
            draft.DeviceProfile,
            draft.Protocol,
            $"{draft.DeviceId}/connection@{nextRevision}",
            binding.ProfileId,
            draft.Enabled,
            string.Equals(draft.Criticality, "Critical", StringComparison.Ordinal)
                ? Domec.DPS.Communication.Abstractions.Bindings.DeviceCriticality.Critical
                : Domec.DPS.Communication.Abstractions.Bindings.DeviceCriticality.Normal,
            string.Empty,
            nextRevision);
        var errors = catalog.ValidateEntry(entry, binding);
        if (errors.Count > 0)
            return Deny("DeviceBindingCompilationFailed",
                $"Device '{draft.DeviceId}' binding compilation failed: {string.Join("; ", errors)}");

        return CommandTargetGateEvidence.NotRequired;
    }

    private static CommandTargetGateEvidence Deny(string code, string reason) =>
        new(true, false, code, reason,
            "Fix the device binding configuration, reload the ledger projection, " +
            "then resubmit with the current revision and a new CommandId.");
}
