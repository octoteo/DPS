using System.Text.Json;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Devices;
using Domec.DPS.Communication.Runtime.Catalog;
using Domec.DPS.Communication.Runtime.Ledger;
using Domec.DPS.Domain.Commands;
using Domec.DPS.Domain.Common;
using Microsoft.Extensions.Logging;

namespace Domec.DPS.Runtime.Commands;

/// <summary>
/// Device.LedgerActivate 执行器（文档 #43/#44/#45）：
/// ExpectedVersion CAS on revision → BindingCompiler 干跑编译验证 →
/// 激活 Revision N+1（ActiveRevision 同步 + ConfigurationSha256 + 不可变快照资产）→
/// 触发 IDeviceCatalogReloader 重建 Device Catalog（滚动替换运行时）。
/// </summary>
internal sealed class DeviceLedgerActivateCommandExecutor(
    IDeviceLedgerRepository repository,
    DeviceCatalog catalog,
    IDeviceCatalogReloader catalogReloader,
    ILogger<DeviceLedgerActivateCommandExecutor> logger) : ISingleWriterCommandExecutor
{
    public string CommandType => CommandTypes.DeviceLedgerActivate;

    public async ValueTask<CommandExecutionResult> ExecuteAsync(
        ProductionCommand command,
        CancellationToken cancellationToken)
    {
        try
        {
            var payload = JsonSerializer.Deserialize<DeviceLedgerActivateIntent>(command.PayloadJson, DeviceLedgerCommandHelpers.JsonOptions)
                ?? throw new DomainRuleException("InvalidDeviceLedgerPayload", "Device ledger activation payload is required.");
            if (string.IsNullOrWhiteSpace(payload.DeviceId))
                throw new DomainRuleException("DeviceIdRequired", "deviceId must not be empty.");
            if (command.ExpectedVersion is null)
                throw new DomainRuleException("ExpectedVersionRequired",
                    "expectedVersion is required for device ledger activation.");

            var draft = await repository.FindAsync(payload.DeviceId, cancellationToken).ConfigureAwait(false)
                ?? throw new DomainRuleException("DeviceNotFound",
                    $"Device ledger entry '{payload.DeviceId}' was not found.");
            if (draft.Revision != command.ExpectedVersion.Value)
                throw new DomainRuleException("DeviceVersionConflict",
                    $"Expected version {command.ExpectedVersion.Value}, but current revision is {draft.Revision}.");

            // 编译验证（文档 #44：验证通过才激活）。
            var bindingProfile = ParseBindingProfile(draft);
            var validationEntry = DeviceLedgerCommandHelpers.BuildValidationEntry(draft, bindingProfile);
            DeviceLedgerCommandHelpers.ValidateCompilation(catalog, validationEntry, bindingProfile);

            var configurationSha256 = DeviceLedgerCommandHelpers.ComputeConfigurationSha256(
                draft.DeviceProfile, draft.Protocol,
                draft.BindingProfileJson, draft.ConnectionProfileJson, draft.TimingProfileJson);
            var activationRevision = command.ExpectedVersion.Value + 1;
            var assets = DeviceLedgerCommandHelpers.BuildActivationAssets(
                draft, activationRevision, configurationSha256,
                draft.BindingProfileJson, draft.ConnectionProfileJson, draft.TimingProfileJson);

            await repository.ActivateAsync(
                draft.DeviceId, command.ExpectedVersion.Value, configurationSha256, assets, cancellationToken)
                .ConfigureAwait(false);

            // 激活成功后触发目录重建（文档 #43：配置变更形成 Revision N+1 再激活）。
            try
            {
                await catalogReloader.ReloadAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                RuntimeLog.DeviceCatalogReloadFailed(logger, draft.DeviceId, exception);
                return CommandExecutionResult.Failed(
                    "DeviceCatalogReloadFailed",
                    $"Device '{draft.DeviceId}' was activated as revision {activationRevision}, " +
                    $"but the runtime catalog reload failed: {exception.Message}");
            }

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

    private static Domec.DPS.Communication.Abstractions.Bindings.BindingProfile ParseBindingProfile(DeviceLedgerDraft draft)
    {
        try
        {
            return JsonSerializer.Deserialize<Domec.DPS.Communication.Abstractions.Bindings.BindingProfile>(
                    draft.BindingProfileJson, DeviceLedgerCommandHelpers.JsonOptions)
                ?? throw new DomainRuleException("InvalidBindingProfile", "bindingProfile must contain a profileId.");
        }
        catch (JsonException exception)
        {
            throw new DomainRuleException("InvalidDeviceProfilePayload", exception.Message);
        }
    }
}
