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

public sealed record LabelBatchRemoveIntent(
    IReadOnlyList<string> Barcodes,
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
        CancellationToken cancellationToken,
        IMaterialBomRepository? bomRepository = null)
    {
        RecipeProductionSnapshot? snapshot = null;
        string? materialName = null;

        if (!string.IsNullOrWhiteSpace(finishedMaterialCode))
        {
            var normalizedCode = finishedMaterialCode.Trim();
            var material = await materialRepository.FindByCodeAsync(normalizedCode, cancellationToken).ConfigureAwait(false);
            if (material is not null)
            {
                materialName = material.Name;

                IReadOnlyList<RecipeVersion> publishedRecipes = [];
                decimal? targetL = material.LengthMm;
                decimal? targetW = material.WidthMm;
                decimal? targetH = material.HeightMm;

                // 优先通过“成品 -> 有效 BOM -> 包装纸箱 -> 纸箱单配方”确定性匹配
                if (bomRepository is not null)
                {
                    var bom = await bomRepository.FindActiveByFinishedMaterialCodeAsync(normalizedCode, cancellationToken).ConfigureAwait(false);
                    if (bom is not null)
                    {
                        publishedRecipes = await recipeRepository.ReadPublishedByPackagingMaterialAsync(bom.PackagingMaterialId, cancellationToken).ConfigureAwait(false);
                        targetL = bom.PackagingLengthMm;
                        targetW = bom.PackagingWidthMm;
                        targetH = bom.PackagingHeightMm;
                    }
                }

                // 未配置 BOM 时兼容回退历史直绑配方（无配方则返回 null，不阻断建档，S2 安全导向 Manual 旁路）
                if (publishedRecipes.Count == 0)
                {
                    publishedRecipes = await recipeRepository.ReadPublishedByDependencyAsync(material.Id, cancellationToken).ConfigureAwait(false);
                }

                if (publishedRecipes.Count > 0)
                {
                    var selected = AdaptiveRecipeResolver.SelectBestRecipe(
                        publishedRecipes,
                        targetL,
                        targetW,
                        targetH);
                    if (selected is not null)
                    {
                        try
                        {
                            snapshot = RecipeProductionSnapshot.Capture(selected);
                        }
                        catch (DomainRuleException)
                        {
                            // 预解析配方时，若已发布配方尚未完成现场物理设备评估或物理约束未通过，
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
                ?? throw new DomainRuleException("RecipeNotFound", $"未找到配方版本「{explicitRecipeVersionId.Value}」。");
            if (recipe.Lifecycle != RecipeLifecycle.Published)
            {
                throw new DomainRuleException("RecipeNotPublished", $"配方版本「{explicitRecipeVersionId.Value}」尚未发布，禁止用于生产关联。");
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
    TimeProvider timeProvider,
    IMaterialBomRepository? bomRepository = null) : ISingleWriterCommandExecutor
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
                ?? throw new DomainRuleException("InvalidLabelCreatePayload", "新增条码标签请求载荷无效，请检查参数后重试。");

            var barcode = intent.Barcode?.Trim();
            if (string.IsNullOrWhiteSpace(barcode))
            {
                throw new DomainRuleException("BarcodeRequired", "条码号不能为空，请扫描或输入条码号。");
            }

            var existing = await inspectionRepository.FindBarcodeLabelAsync(barcode, cancellationToken).ConfigureAwait(false);
            if (existing is not null)
            {
                throw new DomainRuleException("LabelAlreadyExists", $"条码「{barcode}」已存在（当前状态：{existing.Status}），遵循一物一码规则禁止重复建档。");
            }

            var (materialName, snapshot) = await LabelMaterialResolver.ResolveAsync(
                intent.FinishedMaterialCode,
                intent.RecipeVersionId,
                materialRepository,
                recipeRepository,
                cancellationToken,
                bomRepository).ConfigureAwait(false);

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
                ?? throw new DomainRuleException("InvalidLabelRemovePayload", "删除条码标签请求载荷无效，请检查参数后重试。");

            var barcode = intent.Barcode?.Trim();
            if (string.IsNullOrWhiteSpace(barcode))
            {
                throw new DomainRuleException("BarcodeRequired", "条码号不能为空，无法定位待删除的条码标签。");
            }

            var label = await inspectionRepository.FindBarcodeLabelAsync(barcode, cancellationToken).ConfigureAwait(false)
                ?? throw new DomainRuleException("BarcodeLabelNotFound", $"未找到条码标签「{barcode}」，可能已被物理清除或尚未建档。");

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
/// 标签批量删除/作废 Single Writer 执行器（Label.BatchRemove）。
/// </summary>
internal sealed class LabelBatchRemoveCommandExecutor(
    IInspectionRepository inspectionRepository,
    IRuntimeVersionClock versionClock,
    TimeProvider timeProvider) : ISingleWriterCommandExecutor
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public string CommandType => CommandTypes.LabelBatchRemove;

    public async ValueTask<CommandExecutionResult> ExecuteAsync(
        ProductionCommand command,
        CancellationToken cancellationToken)
    {
        try
        {
            var intent = JsonSerializer.Deserialize<LabelBatchRemoveIntent>(command.PayloadJson, JsonOptions)
                ?? throw new DomainRuleException("InvalidLabelBatchRemovePayload", "批量删除条码标签请求载荷无效，请检查参数后重试。");

            var barcodes = (intent.Barcodes ?? [])
                .Select(b => b?.Trim())
                .Where(b => !string.IsNullOrWhiteSpace(b))
                .Select(b => b!)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();

            if (barcodes.Length == 0)
            {
                throw new DomainRuleException("EmptyRemoveBarcodes", "请至少选择一条有效的条码标签记录。");
            }

            var now = timeProvider.GetUtcNow();
            var toSoftVoid = new List<(BarcodeLabel Label, long ExpectedVersion)>();
            var toPhysicalDelete = new List<string>();

            foreach (var barcode in barcodes)
            {
                var label = await inspectionRepository.FindBarcodeLabelAsync(barcode, cancellationToken).ConfigureAwait(false)
                    ?? throw new DomainRuleException("BarcodeLabelNotFound", $"未找到条码标签「{barcode}」，可能已被物理清除或尚未建档，请刷新列表后重试。");

                if (label.IsActiveRoboticManipulation)
                {
                    throw new DomainRuleException(
                        "IllegalStageForRemoval",
                        $"条码标签「{barcode}」当前正处于机械手作业阶段（{label.LineStage}），整批删除已安全拦截。");
                }

                if (intent.PhysicalDelete)
                {
                    toPhysicalDelete.Add(label.Id);
                }
                else if (label.Status != LabelStatus.Voided)
                {
                    var expectedVersion = label.Version;
                    label.Void(intent.Reason, now);
                    toSoftVoid.Add((label, expectedVersion));
                }
            }

            if (!intent.PhysicalDelete && toSoftVoid.Count == 0)
            {
                throw new DomainRuleException(
                    "LabelAlreadyTerminal",
                    "所选条码均已处于「已作废」状态；如需彻底释放条码占用，请切换为物理删除模式。");
            }

            var (snapshotVersion, streamSequence) = versionClock.Advance();
            var cursor = new RuntimeEventCursor(versionClock.ServerEpoch, snapshotVersion, streamSequence);

            await inspectionRepository.BatchRemoveBarcodeLabelsAsync(
                toSoftVoid,
                toPhysicalDelete,
                cursor,
                cancellationToken).ConfigureAwait(false);

            return CommandExecutionResult.Completed();
        }
        catch (Exception ex) when (ex is JsonException or DomainRuleException)
        {
            return CommandExecutionResult.Failed(
                ex is DomainRuleException domain ? domain.Code : "InvalidLabelBatchRemovePayload",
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
    TimeProvider timeProvider,
    IMaterialBomRepository? bomRepository = null) : ISingleWriterCommandExecutor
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
                ?? throw new DomainRuleException("InvalidLabelUpdatePayload", "更新条码标签请求载荷无效，请检查参数后重试。");

            var barcode = intent.Barcode?.Trim();
            if (string.IsNullOrWhiteSpace(barcode))
            {
                throw new DomainRuleException("BarcodeRequired", "条码号不能为空，请指定要更新的条码标签。");
            }

            var label = await inspectionRepository.FindBarcodeLabelAsync(barcode, cancellationToken).ConfigureAwait(false)
                ?? throw new DomainRuleException("BarcodeLabelNotFound", $"未找到条码标签「{barcode}」，请刷新列表后重试。");

            var expectedVersion = label.Version;
            var now = timeProvider.GetUtcNow();

            var (materialName, snapshot) = await LabelMaterialResolver.ResolveAsync(
                intent.FinishedMaterialCode,
                intent.RecipeVersionId,
                materialRepository,
                recipeRepository,
                cancellationToken,
                bomRepository).ConfigureAwait(false);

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
    TimeProvider timeProvider,
    IMaterialBomRepository? bomRepository = null) : ISingleWriterCommandExecutor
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
                ?? throw new DomainRuleException("InvalidLabelBatchImportPayload", "批量导入条码标签请求载荷无效，请检查文件格式后重试。");

            if (intent.Items is null || intent.Items.Count == 0)
            {
                throw new DomainRuleException("EmptyImportItems", "批量导入清单为空，请至少包含一条有效的条码标签记录。");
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
                cancellationToken,
                bomRepository).ConfigureAwait(false);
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
    TimeProvider timeProvider,
    IMaterialBomRepository? bomRepository = null) : ISingleWriterCommandExecutor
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
                ?? throw new DomainRuleException("InvalidLabelSyncPayload", "从 MES 同步条码请求载荷无效，请检查参数后重试。");

            if (string.IsNullOrWhiteSpace(intent.WorkOrderCode))
            {
                throw new DomainRuleException("WorkOrderRequired", "生产单号不能为空，请输入生产单号后再从 MES 查询同步。");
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
                cancellationToken,
                bomRepository).ConfigureAwait(false);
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
        CancellationToken cancellationToken,
        IMaterialBomRepository? bomRepository = null)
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
                cancellationToken,
                bomRepository).ConfigureAwait(false);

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
