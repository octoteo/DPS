using System.Text.Json;
using System.Text.Json.Serialization;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Dicts;
using Domec.DPS.Application.Pallets;
using Domec.DPS.Domain.Commands;
using Domec.DPS.Domain.Common;
using Domec.DPS.Domain.Pallets;
using DomainPallet = Domec.DPS.Domain.Pallets.Pallet;

namespace Domec.DPS.Runtime.Commands;

internal sealed class PalletSaveCommandExecutor(
    IPalletRepository repository,
    IDictStore dictStore,
    TimeProvider timeProvider) : ISingleWriterCommandExecutor
{
    private static readonly JsonSerializerOptions JsonOptions = CreateJsonOptions();

    public string CommandType => CommandTypes.PalletSave;

    public async ValueTask<CommandExecutionResult> ExecuteAsync(
        ProductionCommand command,
        CancellationToken cancellationToken)
    {
        try
        {
            var payload = JsonSerializer.Deserialize<PalletSaveIntent>(command.PayloadJson, JsonOptions)
                ?? throw new DomainRuleException("InvalidPalletPayload", "Pallet payload is required.");

            var now = timeProvider.GetUtcNow();
            var normalizedArea = payload.Area?.Trim() ?? string.Empty;
            if (string.IsNullOrEmpty(normalizedArea) || normalizedArea.Length > 32)
            {
                throw new DomainRuleException("InvalidPalletArea", "PalletArea must contain 1..32 characters.");
            }

            var areaRecord = await dictStore.FindDataByValueAsync("PalletArea", normalizedArea, cancellationToken)
                .ConfigureAwait(false);
            if (areaRecord is null)
            {
                throw new DomainRuleException("InvalidPalletArea", $"Pallet area '{normalizedArea}' does not exist in PalletArea dictionary.");
            }

            DomainPallet pallet;
            if (payload.PalletId is null)
            {
                if (command.ExpectedVersion is not null)
                {
                    throw new DomainRuleException(
                        "PalletCreateVersionNotAllowed",
                        "expectedVersion must be omitted when creating a Pallet.");
                }

                if (!areaRecord.IsEnabled)
                {
                    throw new DomainRuleException(
                        "InvalidPalletArea",
                        $"Pallet area '{normalizedArea}' is disabled and cannot be used for creating a pallet.");
                }

                pallet = DomainPallet.Create(
                    Guid.NewGuid(),
                    payload.Code,
                    payload.Name,
                    normalizedArea,
                    payload.Status,
                    payload.LengthMm,
                    payload.WidthMm,
                    payload.HeightMm,
                    payload.MaxLoadKg,
                    payload.MaxStackHeightMm,
                    payload.Notes,
                    now);
            }
            else
            {
                if (command.ExpectedVersion is null)
                {
                    throw new DomainRuleException(
                        "ExpectedVersionRequired",
                        "expectedVersion is required when updating a Pallet.");
                }

                pallet = await repository.FindAsync(payload.PalletId.Value, cancellationToken).ConfigureAwait(false)
                    ?? throw new DomainRuleException("PalletNotFound", $"Pallet '{payload.PalletId}' was not found.");

                var areaChanged = !string.Equals(pallet.Area, normalizedArea, StringComparison.Ordinal);
                if (!areaRecord.IsEnabled && (areaChanged || payload.Status == PalletStatus.Active))
                {
                    throw new DomainRuleException(
                        "InvalidPalletArea",
                        $"Pallet area '{normalizedArea}' is disabled and cannot be used for active or area-changed pallets.");
                }

                pallet.Update(
                    payload.Code,
                    payload.Name,
                    normalizedArea,
                    payload.Status,
                    payload.LengthMm,
                    payload.WidthMm,
                    payload.HeightMm,
                    payload.MaxLoadKg,
                    payload.MaxStackHeightMm,
                    payload.Notes,
                    now);
            }

            await repository.SaveAsync(pallet, command.ExpectedVersion, cancellationToken).ConfigureAwait(false);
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

    private static JsonSerializerOptions CreateJsonOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        options.Converters.Add(new JsonStringEnumConverter());
        return options;
    }
}
