using System.Text.Json;
using Domec.DPS.Application.Commands;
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
    Guid RecipeVersionId);

/// <summary>
/// 标签物料异步补齐绑定 Single Writer 执行器（Label.BindMaterial）。
/// 允许操作员对在途处于 Pending 状态的纸箱标签补全关联配方与物料事实。
/// </summary>
internal sealed class LabelBindMaterialCommandExecutor(
    IInspectionRepository inspectionRepository,
    IRecipeRepository recipeRepository,
    IRuntimeVersionClock versionClock,
    TimeProvider timeProvider) : ISingleWriterCommandExecutor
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

            var flow = await inspectionRepository.FindBoxFlowAsync(barcode, cancellationToken).ConfigureAwait(false)
                ?? throw new DomainRuleException("BoxFlowNotFound", $"BoxFlow with barcode '{barcode}' was not found.");

            var recipe = await recipeRepository.FindAsync(intent.RecipeVersionId, cancellationToken).ConfigureAwait(false)
                ?? throw new DomainRuleException("RecipeNotFound", $"RecipeVersion '{intent.RecipeVersionId}' was not found.");

            if (recipe.Lifecycle != RecipeLifecycle.Published)
            {
                throw new DomainRuleException("RecipeNotPublished", $"RecipeVersion '{intent.RecipeVersionId}' is not in Published lifecycle.");
            }

            var snapshot = RecipeProductionSnapshot.Capture(recipe);
            var expectedVersion = flow.Version;
            var now = timeProvider.GetUtcNow();

            flow.BindRecipe(snapshot, now);

            var (snapshotVersion, streamSequence) = versionClock.Advance();
            var cursor = new RuntimeEventCursor(versionClock.ServerEpoch, snapshotVersion, streamSequence);

            await inspectionRepository.UpdateBoxFlowSimpleAsync(flow, expectedVersion, cursor, cancellationToken).ConfigureAwait(false);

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
