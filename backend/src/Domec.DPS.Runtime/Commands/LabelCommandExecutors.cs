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
using Domec.DPS.Runtime.Mes;

namespace Domec.DPS.Runtime.Commands;

public sealed record LabelCreateIntent(
    string Barcode,
    string? WorkOrderCode = null,
    string? FinishedMaterialCode = null,
    Guid? RecipeVersionId = null,
    decimal? GrossWeightKg = null,
    decimal? NetWeightKg = null,
    decimal? MeasuredWeightKg = null,
    string? Remark = null);

public sealed record LabelRemoveIntent(
    string Barcode,
    string? Reason = null,
    bool PhysicalDelete = false);

public sealed record LabelUpdateIntent(
    string Barcode,
    string? WorkOrderCode = null,
    string? FinishedMaterialCode = null,
    Guid? RecipeVersionId = null,
    decimal? GrossWeightKg = null,
    decimal? NetWeightKg = null,
    decimal? MeasuredWeightKg = null,
    string? Remark = null);

public sealed record LabelBatchImportIntent(
    IReadOnlyList<BarcodeLabelImportEntry> Items,
    string? Source = null);

public sealed record LabelSyncFromMesIntent(
    string WorkOrderCode,
    IReadOnlyList<BarcodeLabelImportEntry> Items);

internal static class LabelMaterialResolver
{
    public static async ValueTask<(string? MaterialName, RecipeProductionSnapshot? Recipe)> ResolveAsync(
        string? finishedMaterialCode,
        Guid? explicitRecipeVersionId,
        IMaterialRepository materialRepository,
        IRecipeRepository recipeRepository,
        CancellationToken cancellationToken)
    {
        RecipeProductionSnapshot? snapshot = null;
        string? materialName = null;

        if (!string.IsNullOrWhiteSpace(finishedMaterialCode))
        {
            var material = await materialRepository.FindByCodeAsync(finishedMaterialCode.Trim(), cancellationToken).ConfigureAwait(false);
            if (material is not null)
            {
                materialName = material.Name;
                var publishedRecipes = await recipeRepository.ReadPublishedByDependencyAsync(material.Id, cancellationToken).ConfigureAwait(false);
                if (publishedRecipes.Count > 0)
                {
                    var selected = AdaptiveRecipeResolver.SelectBestRecipe(
                        publishedRecipes,
                        material.LengthMm,
                        material.WidthMm,
                        material.HeightMm);
                    if (selected is not null)
                    {
                        try
                        {
                            snapshot = RecipeProductionSnapshot.Capture(selected);
                        }
                        catch (DomainRuleException)
                        {
                            // 预解析配方时，若已发布配方尚未完成现场物理设备评估(NotEvaluated)或物理约束未通过，
                            // 安全降级为 null，保证条码标签主数据建档与批量导入正常落库。
                            snapshot = null;
                        }
                    }
                }
            }
        }

        if (snapshot is null && explicitRecipeVersionId.HasValue && explicitRecipeVersionId.Value != Guid.Empty)
        {
            var recipe = await recipeRepository.FindAsync(explicitRecipeVersionId.Value, cancellationToken).ConfigureAwait(false)
                ?? throw new DomainRuleException("RecipeNotFound", $"RecipeVersion '{explicitRecipeVersionId.Value}' was not found.");
            if (recipe.Lifecycle != RecipeLifecycle.Published)
            {
                throw new DomainRuleException("RecipeNotPublished", $"RecipeVersion '{explicitRecipeVersionId.Value}' is not in Published lifecycle.");
            }
            try
            {
                snapshot = RecipeProductionSnapshot.Capture(recipe);
            }
            catch (DomainRuleException)
            {
                snapshot = null;
            }
        }

        return (materialName, snapshot);
    }
}

/// <summary>
/// 手动新增/建档标签 Single Writer 执行器（Label.Create）。
/// </summary>
internal sealed class LabelCreateCommandExecutor(
    IInspectionRepository inspectionRepository,
    IMaterialRepository materialRepository,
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

            var existing = await inspectionRepository.FindBarcodeLabelAsync(barcode, cancellationToken).ConfigureAwait(false);
            if (existing is not null)
            {
                throw new DomainRuleException("LabelAlreadyExists", $"Barcode '{barcode}' already exists (Status: {existing.Status}).");
            }

            var (materialName, snapshot) = await LabelMaterialResolver.ResolveAsync(
                intent.FinishedMaterialCode,
                intent.RecipeVersionId,
                materialRepository,
                recipeRepository,
                cancellationToken).ConfigureAwait(false);

            var now = timeProvider.GetUtcNow();
            var (snapshotVersion, streamSequence) = versionClock.Advance();
            var cursor = new RuntimeEventCursor(versionClock.ServerEpoch, snapshotVersion, streamSequence);

            var label = BarcodeLabel.CreatePreRegistered(
                barcode: barcode,
                source: LabelSource.Manual,
                now: now,
                workOrderCode: intent.WorkOrderCode,
                finishedMaterialCode: intent.FinishedMaterialCode,
                finishedMaterialName: materialName,
                recipe: snapshot,
                grossWeightKg: intent.GrossWeightKg,
                netWeightKg: intent.NetWeightKg,
                measuredWeightKg: intent.MeasuredWeightKg,
                remark: intent.Remark,
                createdBy: command.ActorUserId);

            await inspectionRepository.BatchUpsertBarcodeLabelsAsync([label], [], cursor, cancellationToken).ConfigureAwait(false);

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
/// 标签作废 Single Writer 执行器（Label.Remove）。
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

            var label = await inspectionRepository.FindBarcodeLabelAsync(barcode, cancellationToken).ConfigureAwait(false)
                ?? throw new DomainRuleException("BarcodeLabelNotFound", $"Barcode label '{barcode}' was not found.");

            if (label.IsActiveRoboticManipulation)
            {
                throw new DomainRuleException("IllegalStageForRemoval", $"条码标签「{barcode}」当前正处于机械手作业阶段（{label.LineStage}），禁止删除或作废。");
            }

            var (snapshotVersion, streamSequence) = versionClock.Advance();
            var cursor = new RuntimeEventCursor(versionClock.ServerEpoch, snapshotVersion, streamSequence);

            if (intent.PhysicalDelete)
            {
                await inspectionRepository.DeleteBarcodeLabelPermanentlyAsync(barcode, cursor, cancellationToken).ConfigureAwait(false);
                return CommandExecutionResult.Completed();
            }
            else
            {
                var expectedVersion = label.Version;
                var now = timeProvider.GetUtcNow();

                label.Void(intent.Reason, now);

                await inspectionRepository.UpdateBarcodeLabelSimpleAsync(label, expectedVersion, cursor, cancellationToken).ConfigureAwait(false);

                return CommandExecutionResult.Completed();
            }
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
/// 标签主数据与重量更新 Single Writer 执行器（Label.Update）。
/// </summary>
internal sealed class LabelUpdateCommandExecutor(
    IInspectionRepository inspectionRepository,
    IMaterialRepository materialRepository,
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

            var label = await inspectionRepository.FindBarcodeLabelAsync(barcode, cancellationToken).ConfigureAwait(false)
                ?? throw new DomainRuleException("BarcodeLabelNotFound", $"Barcode label '{barcode}' was not found.");

            var expectedVersion = label.Version;
            var now = timeProvider.GetUtcNow();

            var (materialName, snapshot) = await LabelMaterialResolver.ResolveAsync(
                intent.FinishedMaterialCode,
                intent.RecipeVersionId,
                materialRepository,
                recipeRepository,
                cancellationToken).ConfigureAwait(false);

            label.UpdateDetails(
                intent.WorkOrderCode,
                intent.FinishedMaterialCode,
                materialName,
                snapshot,
                intent.GrossWeightKg,
                intent.NetWeightKg,
                intent.MeasuredWeightKg,
                intent.Remark,
                now);

            var (snapshotVersion, streamSequence) = versionClock.Advance();
            var cursor = new RuntimeEventCursor(versionClock.ServerEpoch, snapshotVersion, streamSequence);

            await inspectionRepository.UpdateBarcodeLabelSimpleAsync(label, expectedVersion, cursor, cancellationToken).ConfigureAwait(false);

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

/// <summary>
/// 标签批量导入（Excel 导入）Single Writer 执行器（Label.BatchImport）。
/// </summary>
internal sealed class LabelBatchImportCommandExecutor(
    IInspectionRepository inspectionRepository,
    IMaterialRepository materialRepository,
    IRecipeRepository recipeRepository,
    IRuntimeVersionClock versionClock,
    TimeProvider timeProvider) : ISingleWriterCommandExecutor
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public string CommandType => CommandTypes.LabelBatchImport;

    public async ValueTask<CommandExecutionResult> ExecuteAsync(
        ProductionCommand command,
        CancellationToken cancellationToken)
    {
        try
        {
            var intent = JsonSerializer.Deserialize<LabelBatchImportIntent>(command.PayloadJson, JsonOptions)
                ?? throw new DomainRuleException("InvalidLabelBatchImportPayload", "Batch import payload is required.");

            if (intent.Items is null || intent.Items.Count == 0)
            {
                throw new DomainRuleException("EmptyImportItems", "At least one barcode label entry is required.");
            }

            var source = Enum.TryParse<LabelSource>(intent.Source, ignoreCase: true, out var parsedSource)
                ? parsedSource
                : LabelSource.ExcelImport;

            return await LabelBulkUpsertHelper.ExecuteAsync(
                intent.Items,
                source,
                mesSyncedAt: null,
                actorUserId: command.ActorUserId,
                inspectionRepository,
                materialRepository,
                recipeRepository,
                versionClock,
                timeProvider,
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is JsonException or DomainRuleException)
        {
            return CommandExecutionResult.Failed(
                ex is DomainRuleException domain ? domain.Code : "InvalidLabelBatchImportPayload",
                ex.Message);
        }
    }
}

/// <summary>
/// 标签从 MES 工单同步落库 Single Writer 执行器（Label.SyncFromMes）。
/// </summary>
internal sealed class LabelSyncFromMesCommandExecutor(
    IInspectionRepository inspectionRepository,
    IMaterialRepository materialRepository,
    IRecipeRepository recipeRepository,
    IRuntimeVersionClock versionClock,
    TimeProvider timeProvider) : ISingleWriterCommandExecutor
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public string CommandType => CommandTypes.LabelSyncFromMes;

    public async ValueTask<CommandExecutionResult> ExecuteAsync(
        ProductionCommand command,
        CancellationToken cancellationToken)
    {
        try
        {
            var intent = JsonSerializer.Deserialize<LabelSyncFromMesIntent>(command.PayloadJson, JsonOptions)
                ?? throw new DomainRuleException("InvalidLabelSyncPayload", "MES sync payload is required.");

            if (string.IsNullOrWhiteSpace(intent.WorkOrderCode))
            {
                throw new DomainRuleException("WorkOrderRequired", "WorkOrderCode is required.");
            }

            if (intent.Items is null || intent.Items.Count == 0)
            {
                return CommandExecutionResult.Completed();
            }

            var now = timeProvider.GetUtcNow();
            var normalizedItems = intent.Items
                .Select(i => string.IsNullOrWhiteSpace(i.WorkOrderCode) ? i with { WorkOrderCode = intent.WorkOrderCode.Trim() } : i)
                .ToArray();

            return await LabelBulkUpsertHelper.ExecuteAsync(
                normalizedItems,
                LabelSource.MesSync,
                mesSyncedAt: now,
                actorUserId: command.ActorUserId,
                inspectionRepository,
                materialRepository,
                recipeRepository,
                versionClock,
                timeProvider,
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is JsonException or DomainRuleException)
        {
            return CommandExecutionResult.Failed(
                ex is DomainRuleException domain ? domain.Code : "InvalidLabelSyncPayload",
                ex.Message);
        }
    }
}

internal static class LabelBulkUpsertHelper
{
    public static async ValueTask<CommandExecutionResult> ExecuteAsync(
        IReadOnlyList<BarcodeLabelImportEntry> entries,
        LabelSource source,
        DateTimeOffset? mesSyncedAt,
        string? actorUserId,
        IInspectionRepository inspectionRepository,
        IMaterialRepository materialRepository,
        IRecipeRepository recipeRepository,
        IRuntimeVersionClock versionClock,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var toInsert = new List<BarcodeLabel>();
        var toUpdate = new List<(BarcodeLabel Label, long ExpectedVersion)>();
        var seenBarcodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var entry in entries)
        {
            var barcode = entry.Barcode?.Trim();
            if (string.IsNullOrWhiteSpace(barcode) || !seenBarcodes.Add(barcode))
            {
                continue;
            }

            var (resolvedName, snapshot) = await LabelMaterialResolver.ResolveAsync(
                entry.FinishedMaterialCode,
                null,
                materialRepository,
                recipeRepository,
                cancellationToken).ConfigureAwait(false);

            var matName = resolvedName ?? entry.FinishedMaterialName;
            var existing = await inspectionRepository.FindBarcodeLabelAsync(barcode, cancellationToken).ConfigureAwait(false);

            if (existing is null)
            {
                toInsert.Add(BarcodeLabel.CreatePreRegistered(
                    barcode: barcode,
                    source: source,
                    now: now,
                    workOrderCode: entry.WorkOrderCode,
                    finishedMaterialCode: entry.FinishedMaterialCode,
                    finishedMaterialName: matName,
                    recipe: snapshot,
                    grossWeightKg: entry.GrossWeightKg,
                    netWeightKg: entry.NetWeightKg,
                    measuredWeightKg: entry.MeasuredWeightKg,
                    producedAt: entry.ProducedAt,
                    remark: entry.Remark,
                    createdBy: actorUserId,
                    mesSyncedAt: mesSyncedAt));
            }
            else if (existing.CanOverwriteByImport)
            {
                var expectedVersion = existing.Version;
                existing.UpdateByImportOrSync(
                    source: source,
                    workOrderCode: entry.WorkOrderCode,
                    finishedMaterialCode: entry.FinishedMaterialCode,
                    finishedMaterialName: matName,
                    recipe: snapshot,
                    grossWeightKg: entry.GrossWeightKg,
                    netWeightKg: entry.NetWeightKg,
                    measuredWeightKg: entry.MeasuredWeightKg,
                    producedAt: entry.ProducedAt,
                    remark: entry.Remark,
                    now: now,
                    mesSyncedAt: mesSyncedAt);
                toUpdate.Add((existing, expectedVersion));
            }
            // 一物一码：处于 InProgress(已绑定)/Completed/Ng/Voided 的标签跳过不覆盖
        }

        if (toInsert.Count > 0 || toUpdate.Count > 0)
        {
            var (snapshotVersion, streamSequence) = versionClock.Advance();
            var cursor = new RuntimeEventCursor(versionClock.ServerEpoch, snapshotVersion, streamSequence);
            await inspectionRepository.BatchUpsertBarcodeLabelsAsync(toInsert, toUpdate, cursor, cancellationToken).ConfigureAwait(false);
        }

        return CommandExecutionResult.Completed();
    }
}
