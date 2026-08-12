using System.Text.Json;
using System.Text.Json.Serialization;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Materials;
using Domec.DPS.Domain.Commands;
using Domec.DPS.Domain.Common;
using DomainMaterial = Domec.DPS.Domain.Materials.Material;

namespace Domec.DPS.Runtime.Commands;

internal sealed class MaterialSaveCommandExecutor(
    IMaterialRepository repository,
    TimeProvider timeProvider) : ICommandExecutor
{
    private static readonly JsonSerializerOptions JsonOptions = CreateJsonOptions();
    public string CommandType => CommandTypes.MaterialSave;

    public async ValueTask<CommandExecutionResult> ExecuteAsync(
        ProductionCommand command,
        CancellationToken cancellationToken)
    {
        try
        {
            var payload = JsonSerializer.Deserialize<MaterialSaveIntent>(command.PayloadJson, JsonOptions)
                ?? throw new DomainRuleException("InvalidMaterialPayload", "Material payload is required.");
            var now = timeProvider.GetUtcNow();
            DomainMaterial material;
            if (payload.MaterialId is null)
            {
                if (command.ExpectedVersion is not null)
                    throw new DomainRuleException("MaterialCreateVersionNotAllowed",
                        "expectedVersion must be omitted when creating a Material.");
                material = DomainMaterial.Create(Guid.NewGuid(), payload.Code, payload.Name,
                    payload.Kind, payload.Status, payload.LengthMm, payload.WidthMm, payload.HeightMm,
                    payload.UnitOfMeasure, payload.Barcode, payload.Gtin, payload.TareWeightKg,
                    payload.EnabledForPalletizing, payload.Notes, now);
            }
            else
            {
                if (command.ExpectedVersion is null)
                    throw new DomainRuleException("ExpectedVersionRequired",
                        "expectedVersion is required when updating a Material.");
                material = await repository.FindAsync(payload.MaterialId.Value, cancellationToken).ConfigureAwait(false)
                    ?? throw new DomainRuleException("MaterialNotFound", $"Material '{payload.MaterialId}' was not found.");
                material.Update(payload.Code, payload.Name, payload.Kind, payload.Status,
                    payload.LengthMm, payload.WidthMm, payload.HeightMm, payload.UnitOfMeasure,
                    payload.Barcode, payload.Gtin, payload.TareWeightKg, payload.EnabledForPalletizing,
                    payload.Notes, now);
            }
            await repository.SaveAsync(material, command.ExpectedVersion, cancellationToken).ConfigureAwait(false);
            return CommandExecutionResult.Completed();
        }
        catch (JsonException exception)
        {
            return CommandExecutionResult.Failed("InvalidMaterialPayload", exception.Message);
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
