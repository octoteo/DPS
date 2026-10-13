using System.Text.Json;
using System.Text.Json.Serialization;
using Domec.DPS.Application.Capabilities;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Materials;
using Domec.DPS.Domain.Capabilities;
using Domec.DPS.Domain.Commands;
using Domec.DPS.Domain.Common;
using Domec.DPS.Runtime.Recipes;
using DomainMaterial = Domec.DPS.Domain.Materials.Material;

namespace Domec.DPS.Runtime.Commands;

internal sealed class MaterialSaveCommandExecutor(
    IMaterialRepository repository,
    ICapabilityRepository capabilityRepository,
    RecipeDependencyInvalidationPlanner recipeInvalidationPlanner,
    TimeProvider timeProvider) : ISingleWriterCommandExecutor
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
            var (specSpecified, specValue) = ParseSpec(command.PayloadJson);
            var now = timeProvider.GetUtcNow();
            var capabilityValidated = await ValidateCapabilityAsync(payload, cancellationToken).ConfigureAwait(false);
            DomainMaterial material;
            if (payload.MaterialId is null)
            {
                if (command.ExpectedVersion is not null)
                    throw new DomainRuleException("MaterialCreateVersionNotAllowed",
                        "expectedVersion must be omitted when creating a Material.");
                material = DomainMaterial.Create(Guid.NewGuid(), payload.Code, payload.Name,
                    payload.Kind, payload.Status, payload.LengthMm, payload.WidthMm, payload.HeightMm,
                    payload.UnitOfMeasure, payload.Barcode, payload.Gtin, payload.TareWeightKg,
                    payload.EnabledForPalletizing, payload.Notes, now, spec: specValue, capabilityValidated: capabilityValidated,
                    labelFace: payload.LabelFace);
            }
            else
            {
                if (command.ExpectedVersion is null)
                    throw new DomainRuleException("ExpectedVersionRequired",
                        "expectedVersion is required when updating a Material.");
                material = await repository.FindAsync(payload.MaterialId.Value, cancellationToken).ConfigureAwait(false)
                    ?? throw new DomainRuleException("MaterialNotFound", $"Material '{payload.MaterialId}' was not found.");
                var finalSpec = specSpecified ? specValue : material.Spec;
                material.Update(payload.Code, payload.Name, payload.Kind, payload.Status,
                    payload.LengthMm, payload.WidthMm, payload.HeightMm, payload.UnitOfMeasure,
                    payload.Barcode, payload.Gtin, payload.TareWeightKg, payload.EnabledForPalletizing,
                    payload.Notes, now, spec: finalSpec, capabilityValidated: capabilityValidated,
                    labelFace: payload.LabelFace ?? material.LabelFace);
            }
            IReadOnlyList<Domec.DPS.Application.Recipes.RecipeRevalidationWrite> recipeInvalidations =
                payload.MaterialId is null
                    ? []
                    : await recipeInvalidationPlanner.PrepareAsync(payload.MaterialId, now, cancellationToken)
                        .ConfigureAwait(false);
            await repository.SaveAndInvalidateRecipesAsync(
                material,
                command.ExpectedVersion,
                recipeInvalidations,
                cancellationToken).ConfigureAwait(false);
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

    private static (bool Specified, string? Value) ParseSpec(string payloadJson)
    {
        using var doc = JsonDocument.Parse(payloadJson);
        if (doc.RootElement.TryGetProperty("spec", out var prop) ||
            doc.RootElement.TryGetProperty("Spec", out prop))
        {
            if (prop.ValueKind == JsonValueKind.Null) return (true, null);
            if (prop.ValueKind == JsonValueKind.String)
            {
                var val = prop.GetString()?.Trim();
                return (true, string.IsNullOrEmpty(val) ? null : val);
            }
            throw new DomainRuleException("InvalidSpec", "spec must be a string or null.");
        }
        return (false, null);
    }

    private async ValueTask<bool> ValidateCapabilityAsync(
        MaterialSaveIntent payload,
        CancellationToken cancellationToken)
    {
        if (payload.Status != Domec.DPS.Domain.Materials.MaterialStatus.Active || !payload.EnabledForPalletizing) return false;
        if (payload.Kind != Domec.DPS.Domain.Materials.MaterialKind.Packaging ||
            payload.LengthMm is null || payload.WidthMm is null || payload.HeightMm is null)
            throw new DomainRuleException("PackagingMaterialRequiredForPalletizing",
                "Only Packaging Material with complete dimensions can be enabled for palletizing.");
        var operational = await capabilityRepository.FindActiveAsync(CapabilityScope.Operational, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new DomainRuleException("ActiveOperationalCapabilityRequired",
                "An Active Operational Capability is required before enabling palletizing.");
        var result = operational.Validate(new PackagingDimensions(
            payload.LengthMm.Value, payload.WidthMm.Value, payload.HeightMm.Value));
        if (!result.Eligible)
            throw new DomainRuleException(result.Code!, result.Explanation);
        return true;
    }

    private static JsonSerializerOptions CreateJsonOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        options.Converters.Add(new JsonStringEnumConverter());
        return options;
    }
}
