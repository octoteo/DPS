using System.Text.Json;
using System.Text.Json.Serialization;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Materials;
using Domec.DPS.Domain.Common;
using Domec.DPS.Domain.Materials;

namespace Domec.DPS.Server.Security;

internal sealed class MaterialSaveGateEvidenceProvider(IMaterialRepository repository)
    : ICommandTargetGateEvidenceProvider
{
    private static readonly JsonSerializerOptions JsonOptions = CreateJsonOptions();
    public string CommandType => CommandTypes.MaterialSave;

    public async ValueTask<CommandTargetGateEvidence> EvaluateAsync(
        CommandTargetGateRequest request,
        CancellationToken cancellationToken)
    {
        MaterialSaveIntent? payload;
        try
        {
            payload = JsonSerializer.Deserialize<MaterialSaveIntent>(request.PayloadJson, JsonOptions);
        }
        catch (JsonException exception)
        {
            return Deny("InvalidMaterialPayload", exception.Message, "Correct the Material fields and submit a new CommandId.");
        }
        if (payload is null)
            return Deny("InvalidMaterialPayload", "Material payload is required.", "Provide the complete Material payload.");

        try
        {
            _ = Material.Create(Guid.NewGuid(), payload.Code, payload.Name, payload.Kind, payload.Status,
                payload.LengthMm, payload.WidthMm, payload.HeightMm, payload.UnitOfMeasure,
                payload.Barcode, payload.Gtin, payload.TareWeightKg, payload.EnabledForPalletizing,
                payload.Notes, DateTimeOffset.UnixEpoch);
        }
        catch (DomainRuleException exception)
        {
            return Deny(exception.Code, exception.Message, "Correct the Material fields and submit a new CommandId.");
        }

        var sameCode = await repository.FindByCodeAsync(payload.Code, cancellationToken).ConfigureAwait(false);
        if (sameCode is not null && sameCode.Id != payload.MaterialId)
            return Deny("MaterialCodeConflict", $"MaterialCode '{payload.Code.Trim()}' already exists.",
                "Use a unique MaterialCode or edit the existing Material.");

        if (payload.MaterialId is null)
        {
            if (request.ExpectedVersion is not null)
                return Deny("MaterialCreateVersionNotAllowed", "expectedVersion must be omitted for create.",
                    "Clear expectedVersion and submit a new CommandId.");
            return CommandTargetGateEvidence.NotRequired;
        }

        if (request.ExpectedVersion is null)
            return Deny("ExpectedVersionRequired", "expectedVersion is required for Material update.",
                "Reload the Material projection and submit its current version with a new CommandId.");
        var current = await repository.FindAsync(payload.MaterialId.Value, cancellationToken).ConfigureAwait(false);
        if (current is null)
            return Deny("MaterialNotFound", $"Material '{payload.MaterialId}' was not found.",
                "Refresh the Material list and verify the selected object.");
        if (current.Version != request.ExpectedVersion.Value)
            return Deny("MaterialVersionConflict",
                $"Expected version {request.ExpectedVersion.Value}, but current version is {current.Version}.",
                "Reload the Material, review the newer values, then submit a new CommandId.");
        return CommandTargetGateEvidence.NotRequired;
    }

    private static CommandTargetGateEvidence Deny(string code, string reason, string recoveryHint) =>
        new(true, false, code, reason, recoveryHint);

    private static JsonSerializerOptions CreateJsonOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        options.Converters.Add(new JsonStringEnumConverter());
        return options;
    }
}
