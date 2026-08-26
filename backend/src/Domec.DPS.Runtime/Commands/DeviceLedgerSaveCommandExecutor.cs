using System.Text.Json;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Devices;
using Domec.DPS.Domain.Commands;
using Domec.DPS.Domain.Common;

namespace Domec.DPS.Runtime.Commands;

/// <summary>
/// Device.LedgerSave 执行器（文档 #7/#44）：草稿保存，ExpectedVersion CAS on revision。
/// 新建（expectedVersion 为 null，Revision=1）或更新（expectedVersion 必须等于当前 revision，
/// 保存产生 Revision+1 的新草稿；已激活设备编辑草稿不影响激活快照，运行定义不变）。
/// </summary>
internal sealed class DeviceLedgerSaveCommandExecutor(
    IDeviceLedgerRepository repository,
    TimeProvider timeProvider) : ISingleWriterCommandExecutor
{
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
            var profiles = DeviceLedgerCommandHelpers.ParseProfiles(payload);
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
        if (string.IsNullOrWhiteSpace(payload.DeviceProfile))
            throw new DomainRuleException("DeviceProfileRequired", "deviceProfile must not be empty.");
        if (string.IsNullOrWhiteSpace(payload.Protocol))
            throw new DomainRuleException("DeviceProtocolRequired", "protocol must not be empty.");
    }

    private static string NormalizeCriticality(string criticality) =>
        string.Equals(criticality, "Critical", StringComparison.Ordinal) ? "Critical" : "Normal";
}
