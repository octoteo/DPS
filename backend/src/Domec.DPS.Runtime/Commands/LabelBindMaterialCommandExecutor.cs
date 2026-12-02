using System.Text.Json;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Materials;
using Domec.DPS.Application.Production;
using Domec.DPS.Application.Recipes;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Domain.Commands;
using Domec.DPS.Domain.Common;
using Domec.DPS.Domain.Production;
using Domec.DPS.Domain.Recipes;

namespace Domec.DPS.Runtime.Commands;

public sealed record LabelBindMaterialIntent(
    string Barcode,
    string? FinishedMaterialCode = null,
    Guid? RecipeVersionId = null);

/// <summary>
/// 标签物料补齐绑定 Single Writer 执行器（Label.BindMaterial）。
/// </summary>
internal sealed class LabelBindMaterialCommandExecutor(
    IInspectionRepository inspectionRepository,
    IMaterialRepository materialRepository,
    IRecipeRepository recipeRepository,
    IRuntimeVersionClock versionClock,
    TimeProvider timeProvider,
    IMaterialBomRepository? bomRepository = null) : ISingleWriterCommandExecutor
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public string CommandType => CommandTypes.LabelBindMaterial;

    public async ValueTask<CommandExecutionResult> ExecuteAsync(
        ProductionCommand command,
        CancellationToken cancellationToken)
    {
        try
        {
            var intent = JsonSerializer.Deserialize<LabelBindMaterialIntent>(command.PayloadJson, JsonOptions)
                ?? throw new DomainRuleException("InvalidLabelBindPayload", "Label bind material payload is required.");

            var barcode = intent.Barcode?.Trim();
            if (string.IsNullOrWhiteSpace(barcode))
            {
                throw new DomainRuleException("BarcodeRequired", "Barcode is required.");
            }

            var label = await inspectionRepository.FindBarcodeLabelAsync(barcode, cancellationToken).ConfigureAwait(false)
                ?? throw new DomainRuleException("BarcodeLabelNotFound", $"Barcode label '{barcode}' was not found.");

            var expectedVersion = label.Version;
            var now = timeProvider.GetUtcNow();

            if (!string.IsNullOrWhiteSpace(intent.FinishedMaterialCode))
            {
                var (matName, recipeSnapshot) = await LabelMaterialResolver.ResolveAsync(
                    intent.FinishedMaterialCode.Trim(),
                    intent.RecipeVersionId,
                    materialRepository,
                    recipeRepository,
                    cancellationToken,
                    bomRepository).ConfigureAwait(false);
                label.BindMaterial(intent.FinishedMaterialCode.Trim(), matName, recipeSnapshot, now);
            }
            else if (intent.RecipeVersionId.HasValue && intent.RecipeVersionId.Value != Guid.Empty)
            {
                var recipe = await recipeRepository.FindAsync(intent.RecipeVersionId.Value, cancellationToken).ConfigureAwait(false)
                    ?? throw new DomainRuleException("RecipeNotFound", $"RecipeVersion '{intent.RecipeVersionId.Value}' was not found.");
                if (recipe.Lifecycle != RecipeLifecycle.Published)
                {
                    throw new DomainRuleException("RecipeNotPublished", $"RecipeVersion '{intent.RecipeVersionId.Value}' is not in Published lifecycle.");
                }
                label.BindRecipe(RecipeProductionSnapshot.Capture(recipe), now);
            }
            else
            {
                throw new DomainRuleException("MaterialCodeRequired", "FinishedMaterialCode is required.");
            }

            var (snapshotVersion, streamSequence) = versionClock.Advance();
            var cursor = new RuntimeEventCursor(versionClock.ServerEpoch, snapshotVersion, streamSequence);

            await inspectionRepository.UpdateBarcodeLabelSimpleAsync(label, expectedVersion, cursor, cancellationToken).ConfigureAwait(false);
            return CommandExecutionResult.Completed();
        }
        catch (Exception ex) when (ex is JsonException or DomainRuleException)
        {
            return CommandExecutionResult.Failed(
                ex is DomainRuleException domain ? domain.Code : "InvalidLabelBindPayload",
                ex.Message);
        }
    }
}
