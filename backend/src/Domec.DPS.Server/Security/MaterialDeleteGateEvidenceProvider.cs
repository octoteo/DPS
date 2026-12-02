using System.Text.Json;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Materials;
using Domec.DPS.Domain.Materials;

namespace Domec.DPS.Server.Security;

internal sealed class MaterialDeleteGateEvidenceProvider(
    IMaterialRepository repository)
    : ICommandTargetGateEvidenceProvider
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    public string CommandType => CommandTypes.MaterialDelete;

    public async ValueTask<CommandTargetGateEvidence> EvaluateAsync(
        CommandTargetGateRequest request,
        CancellationToken cancellationToken)
    {
        MaterialDeleteIntent? payload;
        try
        {
            payload = JsonSerializer.Deserialize<MaterialDeleteIntent>(request.PayloadJson, JsonOptions);
        }
        catch (JsonException exception)
        {
            return Deny("InvalidMaterialPayload", exception.Message, "Provide a valid materialId.");
        }

        if (payload is null || payload.MaterialId == Guid.Empty)
        {
            return Deny("InvalidMaterialPayload", "materialId is required.", "Provide a valid materialId.");
        }

        if (request.ExpectedVersion is null)
        {
            return Deny("ExpectedVersionRequired", "expectedVersion is required for Material delete.",
                "Reload the Material projection and submit its current version with a new CommandId.");
        }

        var current = await repository.FindAsync(payload.MaterialId, cancellationToken).ConfigureAwait(false);
        if (current is null)
        {
            return Deny("MaterialNotFound", $"Material '{payload.MaterialId}' was not found.",
                "Refresh the Material list and verify the selected object.");
        }

        if (current.Version != request.ExpectedVersion.Value)
        {
            return Deny("MaterialVersionConflict",
                $"Expected version {request.ExpectedVersion.Value}, but current version is {current.Version}.",
                "Reload the Material, review the newer values, then submit a new CommandId.");
        }

        if (current.Status != MaterialStatus.NeedsMapping)
        {
            return Deny("OnlyDraftMaterialCanBeDeleted",
                "Only materials in NeedsMapping status can be deleted.",
                "Deactivate the material instead if it is no longer in use.");
        }

        var recipeCount = await repository.CountRecipeReferencesAsync(payload.MaterialId, cancellationToken).ConfigureAwait(false);
        if (recipeCount > 0)
        {
            return Deny("MaterialReferencedByRecipe",
                $"Material is referenced by {recipeCount} recipe version(s).",
                "Remove or update referencing recipe versions before deleting.");
        }

        var bomCount = await repository.CountBomReferencesAsync(payload.MaterialId, cancellationToken).ConfigureAwait(false);
        if (bomCount > 0)
        {
            return Deny("MaterialReferencedByBom",
                $"物料「{current.Code}」已被 {bomCount} 条物料清单（BOM）引用。",
                "请先在物料清单（BOM）中移除或删除引用该物料的记录后再删除。");
        }

        var batchCount = await repository.CountBatchReferencesAsync(payload.MaterialId, cancellationToken).ConfigureAwait(false);
        var palletCycleCount = await repository.CountPalletCycleReferencesAsync(payload.MaterialId, cancellationToken).ConfigureAwait(false);
        if (batchCount > 0 || palletCycleCount > 0)
        {
            return Deny("MaterialReferencedByProduction",
                $"Material is referenced by production records ({batchCount} batches, {palletCycleCount} pallet cycles).",
                "Material with production history cannot be deleted.");
        }

        return CommandTargetGateEvidence.NotRequired;
    }

    private static CommandTargetGateEvidence Deny(string code, string reason, string recoveryHint) =>
        new(true, false, code, reason, recoveryHint);
}
