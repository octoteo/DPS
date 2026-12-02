using System.Text.Json;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Materials;
using Domec.DPS.Domain.Commands;
using Domec.DPS.Domain.Common;
using Domec.DPS.Domain.Materials;

namespace Domec.DPS.Runtime.Commands;

internal sealed class MaterialDeleteCommandExecutor(
    IMaterialRepository repository) : ISingleWriterCommandExecutor
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    public string CommandType => CommandTypes.MaterialDelete;

    public async ValueTask<CommandExecutionResult> ExecuteAsync(
        ProductionCommand command,
        CancellationToken cancellationToken)
    {
        try
        {
            if (command.ExpectedVersion is null)
            {
                throw new DomainRuleException("ExpectedVersionRequired",
                    "expectedVersion is required when deleting a Material.");
            }

            var payload = JsonSerializer.Deserialize<MaterialDeleteIntent>(command.PayloadJson, JsonOptions)
                ?? throw new DomainRuleException("InvalidMaterialPayload", "Material payload is required.");

            if (payload.MaterialId == Guid.Empty)
            {
                throw new DomainRuleException("InvalidMaterialPayload", "materialId is required.");
            }

            var material = await repository.FindAsync(payload.MaterialId, cancellationToken).ConfigureAwait(false)
                ?? throw new DomainRuleException("MaterialNotFound", $"Material '{payload.MaterialId}' was not found.");

            if (material.Status != MaterialStatus.NeedsMapping)
            {
                throw new DomainRuleException("OnlyDraftMaterialCanBeDeleted",
                    "Only materials in NeedsMapping status can be deleted.");
            }

            var recipeCount = await repository.CountRecipeReferencesAsync(payload.MaterialId, cancellationToken).ConfigureAwait(false);
            if (recipeCount > 0)
            {
                throw new DomainRuleException("MaterialReferencedByRecipe",
                    $"Material is referenced by {recipeCount} recipe version(s).");
            }

            var bomCount = await repository.CountBomReferencesAsync(payload.MaterialId, cancellationToken).ConfigureAwait(false);
            if (bomCount > 0)
            {
                throw new DomainRuleException("MaterialReferencedByBom",
                    $"物料「{material.Code}」已被 {bomCount} 条物料清单（BOM）引用，请先从物料清单中移除或删除相关记录后再试。");
            }

            var batchCount = await repository.CountBatchReferencesAsync(payload.MaterialId, cancellationToken).ConfigureAwait(false);
            var palletCycleCount = await repository.CountPalletCycleReferencesAsync(payload.MaterialId, cancellationToken).ConfigureAwait(false);
            if (batchCount > 0 || palletCycleCount > 0)
            {
                throw new DomainRuleException("MaterialReferencedByProduction",
                    $"Material is referenced by production records ({batchCount} batches, {palletCycleCount} pallet cycles).");
            }

            await repository.DeleteAsync(payload.MaterialId, command.ExpectedVersion.Value, cancellationToken).ConfigureAwait(false);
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
}
