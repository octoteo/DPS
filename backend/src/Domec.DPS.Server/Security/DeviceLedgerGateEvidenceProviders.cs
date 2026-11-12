using System.Text.Json;
using Domec.DPS.Application.Devices;
using Domec.DPS.Application.Commands;
using Domec.DPS.Communication.Runtime.Catalog;
using Domec.DPS.Domain.Common;

namespace Domec.DPS.Server.Security;

/// <summary>
/// Device.LedgerSave 目标证据（Target State Interlock 预检）：
/// payload 合法、设备存在性/版本语义满足、启用态真实地址与终结点一致性检查。
/// </summary>
internal sealed class DeviceLedgerSaveGateEvidenceProvider(
    IDeviceLedgerRepository repository) : ICommandTargetGateEvidenceProvider
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private static readonly HashSet<string> PlaintextSecretKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "password", "pwd", "secret", "token", "accesstoken", "refreshtoken", "privatekey"
    };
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
        Domec.DPS.Communication.Abstractions.Bindings.ConnectionProfileDescriptor? connProfile = null;
        try
        {
            connProfile = payload.ConnectionProfile.Deserialize<Domec.DPS.Communication.Abstractions.Bindings.ConnectionProfileDescriptor>(JsonOptions);
        }
        catch (JsonException ex)
        {
            return Deny("InvalidConnectionProfile", ex.Message);
        }

        if (connProfile?.ExtraOptions is not null)
        {
            foreach (var key in connProfile.ExtraOptions.Keys)
            {
                if (PlaintextSecretKeys.Contains(key))
                {
                    return Deny("DevicePlaintextSecretNotAllowed", $"设备台账连接配置中严禁存储明文敏感凭据（检测到敏感键 '{key}'），必须通过 passwordSecretRef 配置受保护的秘密引用。");
                }
            }
        }

        if (payload.Enabled)
        {
            try
            {
                var conn = payload.ConnectionProfile.Deserialize<Domec.DPS.Communication.Abstractions.Bindings.ConnectionProfileDescriptor>(JsonOptions);
                if (conn is not null)
                {
                    if (string.IsNullOrWhiteSpace(conn.Host))
                        return Deny("InvalidConnectionProfile", "Connection profile must contain a host.");
                    if (conn.Host.Contains("TODO_SITE_CONFIRMATION", StringComparison.OrdinalIgnoreCase))
                        return Deny("DeviceEndpointNotConfigured", $"Device host '{conn.Host}' contains placeholder 'TODO_SITE_CONFIRMATION'. Real address is required for enabled devices.");
                    if (string.Equals(payload.Protocol, "OpcUa", StringComparison.OrdinalIgnoreCase) &&
                        conn.ExtraOptions is not null &&
                        conn.ExtraOptions.TryGetValue("endpointUrl", out var endpointUrlObj) &&
                        endpointUrlObj is not null)
                    {
                        var endpointUrl = endpointUrlObj.ToString();
                        if (!string.IsNullOrWhiteSpace(endpointUrl))
                        {
                            if (!Uri.TryCreate(endpointUrl, UriKind.Absolute, out var uri) ||
                                !string.Equals(uri.Scheme, "opc.tcp", StringComparison.OrdinalIgnoreCase))
                            {
                                return Deny("InvalidConnectionProfile", $"OPC UA endpointUrl '{endpointUrl}' is not a valid opc.tcp:// URI.");
                            }

                            if (payload.Enabled && endpointUrl.Contains("TODO_SITE_CONFIRMATION", StringComparison.OrdinalIgnoreCase))
                            {
                                return Deny("DeviceEndpointNotConfigured", $"OPC UA endpointUrl '{endpointUrl}' contains placeholder 'TODO_SITE_CONFIRMATION'. Real address is required for enabled devices.");
                            }

                            var uriPort = uri.Port == -1 ? 4840 : uri.Port;
                            if (!string.Equals(uri.Host, conn.Host, StringComparison.OrdinalIgnoreCase) || uriPort != conn.Port)
                            {
                                return Deny("ConnectionEndpointMismatch", $"OPC UA endpointUrl ({uri.Host}:{uriPort}) does not match Host/Port ({conn.Host}:{conn.Port}).");
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                return Deny("InvalidDeviceProfilePayload", ex.Message);
            }
        }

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
/// Device.LedgerActivate 目标证据：设备存在、ExpectedVersion 匹配、阶段空闲、现场确认门禁、
/// 真实端点校验、BindingProfile 可解析且 BindingCompiler 干跑编译通过。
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

        if (!string.Equals(draft.ActivationPhase, "None", StringComparison.OrdinalIgnoreCase))
            return Deny("DeviceActivationInProgress",
                $"Device '{draft.DeviceId}' is currently in activation phase '{draft.ActivationPhase}'.");

        if (string.Equals(draft.Protocol, "ModbusTcp", StringComparison.OrdinalIgnoreCase))
            return Deny("SitePointTableNotConfirmed",
                "Modbus TCP devices cannot be activated in production without confirmed point table evidence (BLOCKED_TBC).");

        try
        {
            var conn = JsonSerializer.Deserialize<Domec.DPS.Communication.Abstractions.Bindings.ConnectionProfileDescriptor>(draft.ConnectionProfileJson, JsonOptions);
            if (conn is not null)
            {
                if (string.IsNullOrWhiteSpace(conn.Host))
                    return Deny("InvalidConnectionProfile", "Connection profile must contain a host.");
                if (conn.Host.Contains("TODO_SITE_CONFIRMATION", StringComparison.OrdinalIgnoreCase))
                    return Deny("DeviceEndpointNotConfigured", $"Device host '{conn.Host}' contains placeholder 'TODO_SITE_CONFIRMATION'. Real address is required for activation.");
                if (string.Equals(draft.Protocol, "OpcUa", StringComparison.OrdinalIgnoreCase) &&
                    conn.ExtraOptions is not null &&
                    conn.ExtraOptions.TryGetValue("endpointUrl", out var endpointUrlObj) &&
                    endpointUrlObj is not null)
                {
                    var endpointUrl = endpointUrlObj.ToString();
                    if (!string.IsNullOrWhiteSpace(endpointUrl))
                    {
                        if (!Uri.TryCreate(endpointUrl, UriKind.Absolute, out var uri) ||
                            !string.Equals(uri.Scheme, "opc.tcp", StringComparison.OrdinalIgnoreCase))
                        {
                            return Deny("InvalidConnectionProfile", $"OPC UA endpointUrl '{endpointUrl}' is not a valid opc.tcp:// URI.");
                        }

                        if (endpointUrl.Contains("TODO_SITE_CONFIRMATION", StringComparison.OrdinalIgnoreCase))
                        {
                            return Deny("DeviceEndpointNotConfigured", $"OPC UA endpointUrl '{endpointUrl}' contains placeholder 'TODO_SITE_CONFIRMATION'. Real address is required for activation.");
                        }

                        var uriPort = uri.Port == -1 ? 4840 : uri.Port;
                        if (!string.Equals(uri.Host, conn.Host, StringComparison.OrdinalIgnoreCase) || uriPort != conn.Port)
                        {
                            return Deny("ConnectionEndpointMismatch", $"OPC UA endpointUrl ({uri.Host}:{uriPort}) does not match Host/Port ({conn.Host}:{conn.Port}).");
                        }
                    }
                }
            }
        }
        catch (JsonException ex)
        {
            return Deny("InvalidDeviceProfilePayload", ex.Message);
        }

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

/// <summary>
/// Device.LedgerDraftDiscard 目标证据：payload 合法、设备存在。
/// </summary>
internal sealed class DeviceLedgerDraftDiscardGateEvidenceProvider(
    IDeviceLedgerRepository repository) : ICommandTargetGateEvidenceProvider
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public string CommandType => CommandTypes.DeviceLedgerDraftDiscard;

    public async ValueTask<CommandTargetGateEvidence> EvaluateAsync(
        CommandTargetGateRequest request,
        CancellationToken cancellationToken)
    {
        DeviceLedgerDraftDiscardIntent? payload;
        try
        {
            payload = JsonSerializer.Deserialize<DeviceLedgerDraftDiscardIntent>(request.PayloadJson, JsonOptions);
        }
        catch (JsonException exception)
        {
            return new CommandTargetGateEvidence(true, false, "InvalidDeviceLedgerPayload", exception.Message, "Check payload format.");
        }

        if (payload is null || string.IsNullOrWhiteSpace(payload.DeviceId))
            return new CommandTargetGateEvidence(true, false, "DeviceIdRequired", "deviceId must not be empty.", "Provide deviceId.");

        var existing = await repository.FindAsync(payload.DeviceId, cancellationToken).ConfigureAwait(false);
        if (existing is null)
            return new CommandTargetGateEvidence(true, false, "DeviceNotFound", $"Device '{payload.DeviceId}' does not exist in ledger.", "Reload ledger.");

        return CommandTargetGateEvidence.NotRequired;
    }
}

/// <summary>
/// Observation.Rebuild 目标证据：payload 合法、subscriptionId 非空。
/// </summary>
internal sealed class ObservationRebuildGateEvidenceProvider : ICommandTargetGateEvidenceProvider
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public string CommandType => CommandTypes.ObservationRebuild;

    public ValueTask<CommandTargetGateEvidence> EvaluateAsync(
        CommandTargetGateRequest request,
        CancellationToken cancellationToken)
    {
        ObservationCommandIntent? payload;
        try
        {
            payload = JsonSerializer.Deserialize<ObservationCommandIntent>(request.PayloadJson, JsonOptions);
        }
        catch (JsonException exception)
        {
            return ValueTask.FromResult(new CommandTargetGateEvidence(true, false, "InvalidObservationPayload", exception.Message, "Check payload format."));
        }

        if (payload is null || string.IsNullOrWhiteSpace(payload.SubscriptionId))
            return ValueTask.FromResult(new CommandTargetGateEvidence(true, false, "SubscriptionIdRequired", "subscriptionId must not be empty.", "Provide subscriptionId."));

        return ValueTask.FromResult(CommandTargetGateEvidence.NotRequired);
    }
}

internal sealed record DeviceLedgerDraftDiscardIntent(string DeviceId);
internal sealed record ObservationCommandIntent(string SubscriptionId, string? Reason = null);
