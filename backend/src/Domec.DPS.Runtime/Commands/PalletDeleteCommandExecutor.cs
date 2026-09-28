using System.Text.Json;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Pallets;
using Domec.DPS.Domain.Commands;
using Domec.DPS.Domain.Common;
using Domec.DPS.Domain.Pallets;

namespace Domec.DPS.Runtime.Commands;

internal sealed class PalletDeleteCommandExecutor(
    IPalletRepository repository) : ISingleWriterCommandExecutor
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public string CommandType => CommandTypes.PalletDelete;

    public async ValueTask<CommandExecutionResult> ExecuteAsync(
        ProductionCommand command,
        CancellationToken cancellationToken)
    {
        try
        {
            if (command.ExpectedVersion is null)
            {
                throw new DomainRuleException(
                    "ExpectedVersionRequired",
                    "expectedVersion is required when deleting a Pallet.");
            }

            var payload = JsonSerializer.Deserialize<PalletDeleteIntent>(command.PayloadJson, JsonOptions)
                ?? throw new DomainRuleException("InvalidPalletPayload", "Pallet payload is required.");

            if (payload.PalletId == Guid.Empty)
            {
                throw new DomainRuleException("InvalidPalletPayload", "palletId is required.");
            }

            var pallet = await repository.FindAsync(payload.PalletId, cancellationToken).ConfigureAwait(false)
                ?? throw new DomainRuleException("PalletNotFound", $"Pallet '{payload.PalletId}' was not found.");

            if (pallet.Status != PalletStatus.Inactive)
            {
                throw new DomainRuleException(
                    "ActivePalletCannotBeDeleted",
                    "Active pallet cannot be deleted; deactivate it first.");
            }

            var refCount = await repository.CountRuntimeReferencesAsync(pallet.Code, cancellationToken).ConfigureAwait(false);
            if (refCount > 0)
            {
                throw new DomainRuleException(
                    "PalletReferencedByProduction",
                    $"Pallet '{pallet.Code}' is referenced by {refCount} production runtime record(s).");
            }

            await repository.DeleteAsync(payload.PalletId, command.ExpectedVersion.Value, cancellationToken).ConfigureAwait(false);
            return CommandExecutionResult.Completed();
        }
        catch (JsonException exception)
        {
            return CommandExecutionResult.Failed("InvalidPalletPayload", exception.Message);
        }
        catch (DomainRuleException exception)
        {
            return CommandExecutionResult.Failed(exception.Code, exception.Message);
        }
    }
}
