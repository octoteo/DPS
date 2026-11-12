using System.Text.Json;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Devices;
using Domec.DPS.Domain.Commands;
using Domec.DPS.Domain.Common;

namespace Domec.DPS.Runtime.Commands;

/// <summary>
/// Device.LedgerDraftDiscard 执行器：放弃未生效草稿并原子恢复为当前已激活的运行配置。
/// </summary>
internal sealed class DeviceLedgerDraftDiscardCommandExecutor(
    IDeviceLedgerRepository repository) : ISingleWriterCommandExecutor
{
    public string CommandType => CommandTypes.DeviceLedgerDraftDiscard;

    public async ValueTask<CommandExecutionResult> ExecuteAsync(
        ProductionCommand command,
        CancellationToken cancellationToken)
    {
        try
        {
            var payload = JsonSerializer.Deserialize<DeviceLedgerDraftDiscardIntent>(command.PayloadJson, DeviceLedgerCommandHelpers.JsonOptions)
                ?? throw new DomainRuleException("InvalidDeviceLedgerPayload", "Device ledger discard payload is required.");

            if (string.IsNullOrWhiteSpace(payload.DeviceId))
            {
                throw new DomainRuleException("DeviceIdRequired", "DeviceId is required.");
            }

            var existing = await repository.FindAsync(payload.DeviceId, cancellationToken).ConfigureAwait(false);
            if (existing is null)
            {
                throw new DomainRuleException("DeviceNotFound", $"Device '{payload.DeviceId}' does not exist in ledger.");
            }

            await repository.DiscardDraftAsync(payload.DeviceId, cancellationToken).ConfigureAwait(false);

            return CommandExecutionResult.Completed();
        }
        catch (DomainRuleException exception)
        {
            return CommandExecutionResult.Failed(exception.Code, exception.Message);
        }
        catch (Exception exception)
        {
            return CommandExecutionResult.Failed("DiscardDraftFailed", exception.Message);
        }
    }
}

internal sealed record DeviceLedgerDraftDiscardIntent(string DeviceId);
