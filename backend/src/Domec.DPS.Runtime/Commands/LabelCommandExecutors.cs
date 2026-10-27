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

public sealed record LabelCreateIntent(
    string Barcode,
    Guid? RecipeVersionId = null,
    decimal? GrossWeightKg = null,
    decimal? NetWeightKg = null,
    decimal? MeasuredWeightKg = null);

public sealed record LabelRemoveIntent(
    string Barcode,
    string? Reason = null);

public sealed record LabelUpdateIntent(
    string Barcode,
    Guid? RecipeVersionId = null,
    decimal? GrossWeightKg = null,
    decimal? NetWeightKg = null,
    decimal? MeasuredWeightKg = null);

/// <summary>
/// 手动新增/建档标签 Single Writer 执行器（Label.Create）。
/// 用于输送线漏扫补录、手动进线或试机场景。
/// </summary>
internal sealed class LabelCreateCommandExecutor(
    IInspectionRepository inspectionRepository,
    IRecipeRepository recipeRepository,
    IRuntimeVersionClock versionClock,
    TimeProvider timeProvider) : ISingleWriterCommandExecutor
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public string CommandType => CommandTypes.LabelCreate;

    public async ValueTask<CommandExecutionResult> ExecuteAsync(
        ProductionCommand command,
        CancellationToken cancellationToken)
    {
        try
        {
            var intent = JsonSerializer.Deserialize<LabelCreateIntent>(command.PayloadJson, JsonOptions)
                ?? throw new DomainRuleException("InvalidLabelCreatePayload", "Label create payload is required.");

            var barcode = intent.Barcode?.Trim();
            if (string.IsNullOrWhiteSpace(barcode))
            {
                throw new DomainRuleException("BarcodeRequired", "Barcode is required.");
            }

            var existing = await inspectionRepository.FindBoxFlowAsync(barcode, cancellationToken).ConfigureAwait(false);
            if (existing is not null && existing.Stage != BoxFlowStage.Placed && existing.Stage != BoxFlowStage.RejectedNg)
            {
                throw new DomainRuleException("LabelAlreadyInFlight", $"BoxFlow with barcode '{barcode}' is already in flight (Stage: {existing.Stage}).");
            }

            RecipeProductionSnapshot? snapshot = null;
            if (intent.RecipeVersionId.HasValue && intent.RecipeVersionId.Value != Guid.Empty)
            {
                var recipe = await recipeRepository.FindAsync(intent.RecipeVersionId.Value, cancellationToken).ConfigureAwait(false)
                    ?? throw new DomainRuleException("RecipeNotFound", $"RecipeVersion '{intent.RecipeVersionId.Value}' was not found.");

                if (recipe.Lifecycle != RecipeLifecycle.Published)
                {
                    throw new DomainRuleException("RecipeNotPublished", $"RecipeVersion '{intent.RecipeVersionId.Value}' is not in Published lifecycle.");
                }

                snapshot = RecipeProductionSnapshot.Capture(recipe);
            }

            var now = timeProvider.GetUtcNow();
            var (snapshotVersion, streamSequence) = versionClock.Advance();
            var cursor = new RuntimeEventCursor(versionClock.ServerEpoch, snapshotVersion, streamSequence);

            var flow = BoxFlow.Create(
                barcode,
                null,
                snapshot,
                0,
                now,
                intent.GrossWeightKg,
                intent.NetWeightKg,
                materialBindingStatus: snapshot is null ? "Pending" : "Bound",
                measuredWeightKg: intent.MeasuredWeightKg);

            await inspectionRepository.CommitBoxFlowIdentityAsync(flow, cursor, cancellationToken).ConfigureAwait(false);

            return CommandExecutionResult.Completed();
        }
        catch (Exception ex) when (ex is JsonException or DomainRuleException)
        {
            return CommandExecutionResult.Failed(
                ex is DomainRuleException domain ? domain.Code : "InvalidLabelCreatePayload",
                ex.Message);
        }
    }
}

/// <summary>
/// 标签在途作废/移出 Single Writer 执行器（Label.Remove）。
/// 支持破损离线、人工抱离纸箱的在途结案与安全移出，严禁在机械手抓取/放置活跃作业中移除。
/// </summary>
internal sealed class LabelRemoveCommandExecutor(
    IInspectionRepository inspectionRepository,
    IRuntimeVersionClock versionClock,
    TimeProvider timeProvider) : ISingleWriterCommandExecutor
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public string CommandType => CommandTypes.LabelRemove;

    public async ValueTask<CommandExecutionResult> ExecuteAsync(
        ProductionCommand command,
        CancellationToken cancellationToken)
    {
        try
        {
            var intent = JsonSerializer.Deserialize<LabelRemoveIntent>(command.PayloadJson, JsonOptions)
                ?? throw new DomainRuleException("InvalidLabelRemovePayload", "Label remove payload is required.");

            var barcode = intent.Barcode?.Trim();
            if (string.IsNullOrWhiteSpace(barcode))
            {
                throw new DomainRuleException("BarcodeRequired", "Barcode is required.");
            }

            var flow = await inspectionRepository.FindBoxFlowAsync(barcode, cancellationToken).ConfigureAwait(false)
                ?? throw new DomainRuleException("BoxFlowNotFound", $"BoxFlow with barcode '{barcode}' was not found.");

            var expectedVersion = flow.Version;
            var now = timeProvider.GetUtcNow();

            flow.Remove(intent.Reason, now);

            var (snapshotVersion, streamSequence) = versionClock.Advance();
            var cursor = new RuntimeEventCursor(versionClock.ServerEpoch, snapshotVersion, streamSequence);

            await inspectionRepository.UpdateBoxFlowSimpleAsync(flow, expectedVersion, cursor, cancellationToken).ConfigureAwait(false);

            return CommandExecutionResult.Completed();
        }
        catch (Exception ex) when (ex is JsonException or DomainRuleException)
        {
            return CommandExecutionResult.Failed(
                ex is DomainRuleException domain ? domain.Code : "InvalidLabelRemovePayload",
                ex.Message);
        }
    }
}

/// <summary>
/// 标签换绑与重量修正 Single Writer 执行器（Label.Update）。
/// 支持换绑/补齐配方，以及修正二维码自带标称毛重/净重。
/// </summary>
internal sealed class LabelUpdateCommandExecutor(
    IInspectionRepository inspectionRepository,
    IRecipeRepository recipeRepository,
    IRuntimeVersionClock versionClock,
    TimeProvider timeProvider) : ISingleWriterCommandExecutor
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public string CommandType => CommandTypes.LabelUpdate;

    public async ValueTask<CommandExecutionResult> ExecuteAsync(
        ProductionCommand command,
        CancellationToken cancellationToken)
    {
        try
        {
            var intent = JsonSerializer.Deserialize<LabelUpdateIntent>(command.PayloadJson, JsonOptions)
                ?? throw new DomainRuleException("InvalidLabelUpdatePayload", "Label update payload is required.");

            var barcode = intent.Barcode?.Trim();
            if (string.IsNullOrWhiteSpace(barcode))
            {
                throw new DomainRuleException("BarcodeRequired", "Barcode is required.");
            }

            var flow = await inspectionRepository.FindBoxFlowAsync(barcode, cancellationToken).ConfigureAwait(false)
                ?? throw new DomainRuleException("BoxFlowNotFound", $"BoxFlow with barcode '{barcode}' was not found.");

            var expectedVersion = flow.Version;
            var now = timeProvider.GetUtcNow();

            if (intent.RecipeVersionId.HasValue && intent.RecipeVersionId.Value != Guid.Empty)
            {
                var recipe = await recipeRepository.FindAsync(intent.RecipeVersionId.Value, cancellationToken).ConfigureAwait(false)
                    ?? throw new DomainRuleException("RecipeNotFound", $"RecipeVersion '{intent.RecipeVersionId.Value}' was not found.");

                if (recipe.Lifecycle != RecipeLifecycle.Published)
                {
                    throw new DomainRuleException("RecipeNotPublished", $"RecipeVersion '{intent.RecipeVersionId.Value}' is not in Published lifecycle.");
                }

                var snapshot = RecipeProductionSnapshot.Capture(recipe);
                flow.BindRecipe(snapshot, now);
            }

            if (intent.GrossWeightKg.HasValue || intent.NetWeightKg.HasValue || intent.MeasuredWeightKg.HasValue)
            {
                flow.UpdateWeights(
                    intent.GrossWeightKg ?? flow.GrossWeightKg,
                    intent.NetWeightKg ?? flow.NetWeightKg,
                    intent.MeasuredWeightKg ?? flow.WeightKg,
                    now);
            }

            var (snapshotVersion, streamSequence) = versionClock.Advance();
            var cursor = new RuntimeEventCursor(versionClock.ServerEpoch, snapshotVersion, streamSequence);

            await inspectionRepository.UpdateBoxFlowSimpleAsync(flow, expectedVersion, cursor, cancellationToken).ConfigureAwait(false);

            return CommandExecutionResult.Completed();
        }
        catch (Exception ex) when (ex is JsonException or DomainRuleException)
        {
            return CommandExecutionResult.Failed(
                ex is DomainRuleException domain ? domain.Code : "InvalidLabelUpdatePayload",
                ex.Message);
        }
    }
}
