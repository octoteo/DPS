using System.Text.Json;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Devices;
using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Communication.Runtime.Catalog;
using Domec.DPS.Communication.Runtime.Ledger;
using Domec.DPS.Domain.Commands;
using Domec.DPS.Domain.Common;
using Microsoft.Extensions.Logging;

namespace Domec.DPS.Runtime.Commands;

/// <summary>
/// Device.LedgerActivate 执行器（spec §2.2 / §2.3 四阶段确定性激活协议）：
/// 阶段一（准备候选）：校验地址/门禁/编译，数据库暂存候选（Prepared），Host 沙箱探测；探测失败干净放弃；
/// 阶段二（挂起门禁）：建立业务切换门禁，暂停新业务操作；
/// 阶段三（持久化决策）：单事务更新 active_revision 与指纹（CommitDecided）；
/// 阶段四（发布确认）：Host 执行受控 ColdSwitch 替换运行图，确认一致后提交完成（None）并解除门禁。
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
        CandidateActivationIdentity? identity = null;
        var suspended = false;
        var decisionCommitted = false;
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

            if (!string.Equals(draft.ActivationPhase, "None", StringComparison.OrdinalIgnoreCase))
                throw new DomainRuleException("DeviceActivationInProgress",
                    $"Device '{draft.DeviceId}' is currently in activation phase '{draft.ActivationPhase}'.");

            // 1. 协议现场确认阻断门禁（生产环境 Modbus 物理设备阻断）
            DeviceLedgerCommandHelpers.ValidateProductionModbusActivation(draft.Protocol);

            // 2. 生效地址强校验（必须为真实物理地址，且 OPC UA 终结点强一致）
            var connection = ParseConnectionProfile(draft);
            DeviceLedgerCommandHelpers.ValidateEffectiveEndpoint(draft.Protocol, connection, requireSiteConfirmed: true);

            // 3. 编译验证（文档 #44：验证通过才激活）
            var bindingProfile = ParseBindingProfile(draft);
            var validationEntry = DeviceLedgerCommandHelpers.BuildValidationEntry(draft, bindingProfile);
            DeviceLedgerCommandHelpers.ValidateCompilation(catalog, validationEntry, bindingProfile);

            var configurationSha256 = DeviceLedgerCommandHelpers.ComputeConfigurationSha256(
                draft.DeviceProfile, draft.Protocol,
                draft.BindingProfileJson, draft.ConnectionProfileJson, draft.TimingProfileJson);
            var activationRevision = (int)command.ExpectedVersion.Value + 1;
            var activationId = Guid.NewGuid().ToString("N");
            identity = new CandidateActivationIdentity(draft.DeviceId, activationId, activationRevision, configurationSha256);

            var assets = DeviceLedgerCommandHelpers.BuildActivationAssets(
                draft, activationRevision, configurationSha256,
                draft.BindingProfileJson, draft.ConnectionProfileJson, draft.TimingProfileJson);

            // 阶段一：暂存候选与沙箱探测
            await repository.StageCandidateAsync(identity, command.ExpectedVersion.Value, assets, cancellationToken).ConfigureAwait(false);
            var prepResult = await catalogReloader.PrepareCandidateAsync(identity, cancellationToken).ConfigureAwait(false);
            if (!prepResult.Succeeded)
            {
                await repository.AbortPreparedAsync(draft.DeviceId, identity.ActivationId, cancellationToken).ConfigureAwait(false);
                var unreadyInfo = prepResult.FailedDevices.Count > 0
                    ? $" (未就绪设备: {string.Join(", ", prepResult.FailedDevices)})"
                    : string.Empty;
                return CommandExecutionResult.Failed(
                    prepResult.FailureReason ?? "CandidateProbeFailed",
                    $"设备 '{draft.DeviceId}' 候选运行时准备失败: {prepResult.FailureReason}{unreadyInfo}");
            }

            // 阶段二：建立切换门禁
            await catalogReloader.SuspendOperationsAsync(draft.DeviceId, cancellationToken).ConfigureAwait(false);
            suspended = true;

            // 阶段三：持久化决策
            try
            {
                await repository.CommitDecisionAsync(identity, cancellationToken).ConfigureAwait(false);
                decisionCommitted = true;
            }
            catch (Exception)
            {
                await catalogReloader.AbortCandidateAsync(identity, CancellationToken.None).ConfigureAwait(false);
                await repository.AbortPreparedAsync(draft.DeviceId, identity.ActivationId, CancellationToken.None).ConfigureAwait(false);
                await catalogReloader.ResumeOperationsAsync(draft.DeviceId, CancellationToken.None).ConfigureAwait(false);
                suspended = false;
                throw;
            }

            // 阶段四：发布运行图与完成确认（持久化决策已确立，必须使用独立生命周期完成发布与确认，不得被外部取消中断）
            var publishResult = await catalogReloader.ApplyAndPublishAsync(identity, CancellationToken.None).ConfigureAwait(false);
            if (!publishResult.Succeeded)
            {
                RuntimeLog.DeviceCatalogReloadFailed(logger, draft.DeviceId, new InvalidOperationException(publishResult.FailureReason));
                return CommandExecutionResult.Failed(
                    publishResult.FailureReason ?? "DeviceCatalogReloadFailed",
                    $"Device '{draft.DeviceId}' decision committed as revision {activationRevision}, but publishing graph failed: {publishResult.FailureReason}");
            }

            await repository.ConfirmCommitAsync(identity, CancellationToken.None).ConfigureAwait(false);
            await catalogReloader.ResumeOperationsAsync(draft.DeviceId, CancellationToken.None).ConfigureAwait(false);
            suspended = false;

            return CommandExecutionResult.Completed();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // 仅在决策未提交前取消时，才允许回滚并恢复业务；一旦决策已提交，业务由后台接管继续推进，严禁解除挂起
            if (suspended && !decisionCommitted && identity is not null)
            {
                await catalogReloader.AbortCandidateAsync(identity, CancellationToken.None).ConfigureAwait(false);
                await repository.AbortPreparedAsync(identity.DeviceId, identity.ActivationId, CancellationToken.None).ConfigureAwait(false);
                await catalogReloader.ResumeOperationsAsync(identity.DeviceId, CancellationToken.None).ConfigureAwait(false);
            }
            throw;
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

    private static Domec.DPS.Communication.Abstractions.Bindings.ConnectionProfileDescriptor ParseConnectionProfile(DeviceLedgerDraft draft)
    {
        try
        {
            return JsonSerializer.Deserialize<Domec.DPS.Communication.Abstractions.Bindings.ConnectionProfileDescriptor>(
                    draft.ConnectionProfileJson, DeviceLedgerCommandHelpers.JsonOptions)
                ?? throw new DomainRuleException("InvalidConnectionProfile", "connectionProfile must be valid JSON object.");
        }
        catch (JsonException exception)
        {
            throw new DomainRuleException("InvalidDeviceProfilePayload", exception.Message);
        }
    }
}
