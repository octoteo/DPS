using System.Text.Json;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Devices;
using Domec.DPS.Domain.Commands;
using Domec.DPS.Domain.Common;

using Domec.DPS.Application.Dicts;

namespace Domec.DPS.Runtime.Commands;

/// <summary>
/// Device.LedgerSave 执行器（文档 #7/#44 / spec §2.1）：草稿保存，ExpectedVersion CAS on revision。
/// 增加生效连接端点强校验（启用态拦截占位符并校验 OPC UA 终结点一致性）与系统字典有效性校验。
/// </summary>
internal sealed class DeviceLedgerSaveCommandExecutor(
    IDeviceLedgerRepository repository,
    IDictStore dictStore,
    TimeProvider timeProvider) : ISingleWriterCommandExecutor
{
    private static readonly HashSet<string> ValidDeviceTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "Robot", "Conveyor", "Camera", "BarcodeScanner", "Scale", "Plc", "Other"
    };

    private static readonly HashSet<string> ValidProtocols = new(StringComparer.OrdinalIgnoreCase)
    {
        "OpcUa", "Tcp", "CustomTcp", "ModbusTcp"
    };

    public string CommandType => CommandTypes.DeviceLedgerSave;

    public async ValueTask<CommandExecutionResult> ExecuteAsync(
        ProductionCommand command,
        CancellationToken cancellationToken)
    {
        try
        {
            var payload = JsonSerializer.Deserialize<DeviceLedgerSaveIntent>(command.PayloadJson, DeviceLedgerCommandHelpers.JsonOptions)
                ?? throw new DomainRuleException("InvalidDeviceLedgerPayload", "Device ledger payload is required.");
            ValidatePayload(payload);

            var dictType = await dictStore.FindDataByValueAsync("DeviceType", payload.DeviceType, cancellationToken).ConfigureAwait(false);
            if (dictType is not null && !dictType.IsEnabled)
            {
                throw new DomainRuleException("InvalidDeviceType", $"Device type '{payload.DeviceType}' is disabled in dictionary.");
            }

            var profiles = DeviceLedgerCommandHelpers.ParseProfiles(payload);
            DeviceLedgerCommandHelpers.ValidateEffectiveEndpoint(payload.Protocol, profiles.Connection, payload.Enabled);
            DeviceLedgerCommandHelpers.ValidateConnectionSecrets(profiles.Connection);

            var now = timeProvider.GetUtcNow();
            var existing = await repository.FindAsync(payload.DeviceId, cancellationToken).ConfigureAwait(false);

            DeviceLedgerDraft draft;
            if (existing is null)
            {
                if (command.ExpectedVersion is not null)
                    throw new DomainRuleException("DeviceCreateVersionNotAllowed",
                        "expectedVersion must be omitted when creating a device ledger entry.");
                draft = new DeviceLedgerDraft(
                    payload.DeviceId, payload.Name, payload.DeviceType, payload.DeviceProfile, payload.Protocol,
                    profiles.ConnectionJson, profiles.BindingJson, profiles.TimingJson,
                    payload.Enabled, NormalizeCriticality(payload.Criticality),
                    Revision: 1, ActiveRevision: null, ConfigurationSha256: null,
                    now, now);
            }
            else
            {
                if (command.ExpectedVersion is null)
                    throw new DomainRuleException("ExpectedVersionRequired",
                        "expectedVersion is required when updating a device ledger entry.");
                if (existing.Revision != command.ExpectedVersion.Value)
                    throw new DomainRuleException("DeviceVersionConflict",
                        $"Expected version {command.ExpectedVersion.Value}, but current revision is {existing.Revision}.");
                draft = existing with
                {
                    Name = payload.Name,
                    DeviceType = payload.DeviceType,
                    DeviceProfile = payload.DeviceProfile,
                    Protocol = payload.Protocol,
                    ConnectionProfileJson = profiles.ConnectionJson,
                    BindingProfileJson = profiles.BindingJson,
                    TimingProfileJson = profiles.TimingJson,
                    Enabled = payload.Enabled,
                    Criticality = NormalizeCriticality(payload.Criticality),
                    Revision = existing.Revision + 1,
                    UpdatedAtUtc = now,
                };
            }

            await repository.SaveDraftAsync(draft, command.ExpectedVersion, cancellationToken).ConfigureAwait(false);
            return CommandExecutionResult.Completed();
        }
        catch (JsonException exception)
        {
            return CommandExecutionResult.Failed("InvalidDeviceLedgerPayload", exception.Message);
        }
        catch (DomainRuleException exception)
        {
            return CommandExecutionResult.Failed(exception.Code, exception.Message);
        }
    }

    private static void ValidatePayload(DeviceLedgerSaveIntent payload)
    {
        if (string.IsNullOrWhiteSpace(payload.DeviceId))
            throw new DomainRuleException("DeviceIdRequired", "deviceId must not be empty.");
        if (string.IsNullOrWhiteSpace(payload.Name))
            throw new DomainRuleException("DeviceNameRequired", "name must not be empty.");
        if (string.IsNullOrWhiteSpace(payload.DeviceType))
            throw new DomainRuleException("DeviceTypeRequired", "deviceType must not be empty.");
        if (!ValidDeviceTypes.Contains(payload.DeviceType))
            throw new DomainRuleException("InvalidDeviceType", $"deviceType '{payload.DeviceType}' is not a recognized device type dictionary entry.");
        if (string.IsNullOrWhiteSpace(payload.DeviceProfile))
            throw new DomainRuleException("DeviceProfileRequired", "deviceProfile must not be empty.");
        if (string.IsNullOrWhiteSpace(payload.Protocol))
            throw new DomainRuleException("DeviceProtocolRequired", "protocol must not be empty.");
        if (!ValidProtocols.Contains(payload.Protocol))
            throw new DomainRuleException("InvalidDeviceProtocol", $"protocol '{payload.Protocol}' is not a recognized communication protocol dictionary entry.");
    }

    private static string NormalizeCriticality(string criticality) =>
        string.Equals(criticality, "Critical", StringComparison.Ordinal) ? "Critical" : "Normal";
}
