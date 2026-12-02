using System.Text.Json;
using System.Text.Json.Serialization;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Materials;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Domain.Commands;
using Domec.DPS.Domain.Common;
using Domec.DPS.Domain.Materials;

namespace Domec.DPS.Runtime.Commands;

public sealed record BomCreateHeaderIntent(
    Guid PackagingMaterialId,
    string? BomCode = null,
    int PackQuantity = 1,
    decimal? NominalGrossWeightKg = null,
    decimal? NominalNetWeightKg = null,
    bool IsEnabled = true,
    string? Notes = null);

public sealed record BomUpdateHeaderIntent(
    Guid BomId,
    string? BomCode = null,
    int PackQuantity = 1,
    decimal? NominalGrossWeightKg = null,
    decimal? NominalNetWeightKg = null,
    bool IsEnabled = true,
    string? Notes = null);

public sealed record BomDeleteHeaderIntent(
    Guid BomId,
    bool PhysicalDelete = false,
    string? Reason = null);

public sealed record BomBatchDeleteHeaderEntry(
    Guid BomId,
    long ExpectedVersion);

public sealed record BomBatchDeleteHeadersIntent(
    IReadOnlyList<BomBatchDeleteHeaderEntry> Headers,
    bool PhysicalDelete = false,
    string? Reason = null);

public sealed record BomAddItemIntent(
    Guid BomId,
    Guid FinishedMaterialId,
    bool IsEnabled = true,
    string? Notes = null,
    bool ReassignFromConflict = false);

public sealed record BomUpdateItemIntent(
    Guid ItemId,
    bool IsEnabled = true,
    string? Notes = null,
    bool ReassignFromConflict = false);

public sealed record BomRemoveItemIntent(
    Guid ItemId,
    bool PhysicalDelete = false,
    string? Reason = null);

public sealed record BomBatchRemoveItemEntry(
    Guid ItemId,
    long ExpectedVersion);

public sealed record BomBatchRemoveItemsIntent(
    Guid BomId,
    IReadOnlyList<BomBatchRemoveItemEntry> Items,
    bool PhysicalDelete = false,
    string? Reason = null);

public sealed record BomBatchImportIntent(
    IReadOnlyList<BomImportItemEntry> Items,
    BomImportConflictStrategy ConflictStrategy = BomImportConflictStrategy.Fail);

internal abstract class BomCommandExecutorBase(
    IMaterialBomRepository bomRepository,
    IMaterialRepository materialRepository,
    IRuntimeVersionClock versionClock,
    TimeProvider timeProvider)
{
    protected static readonly JsonSerializerOptions JsonOptions = CreateJsonOptions();

    protected IMaterialBomRepository BomRepository { get; } = bomRepository;
    protected IMaterialRepository MaterialRepository { get; } = materialRepository;
    protected TimeProvider TimeProvider { get; } = timeProvider;

    protected RuntimeEventCursor NextCursor()
    {
        var (snapshotVersion, streamSequence) = versionClock.Advance();
        return new RuntimeEventCursor(versionClock.ServerEpoch, snapshotVersion, streamSequence);
    }

    protected static CommandExecutionResult Failed(Exception ex, string fallbackCode) => ex switch
    {
        JsonException => CommandExecutionResult.Failed(fallbackCode, "请求载荷 JSON 格式无效，请检查参数后重试。"),
        DomainRuleException domain => CommandExecutionResult.Failed(domain.Code, domain.Message),
        _ => throw ex,
    };

    private static JsonSerializerOptions CreateJsonOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        options.Converters.Add(new JsonStringEnumConverter());
        return options;
    }
}

internal sealed class BomCreateHeaderCommandExecutor(
    IMaterialBomRepository bomRepository,
    IMaterialRepository materialRepository,
    IRuntimeVersionClock versionClock,
    TimeProvider timeProvider)
    : BomCommandExecutorBase(bomRepository, materialRepository, versionClock, timeProvider), ISingleWriterCommandExecutor
{
    public string CommandType => CommandTypes.BomCreateHeader;

    public async ValueTask<CommandExecutionResult> ExecuteAsync(ProductionCommand command, CancellationToken cancellationToken)
    {
        try
        {
            if (command.ExpectedVersion is not null)
            {
                throw new DomainRuleException("BomCreateVersionNotAllowed", "新建 BOM 头部时不得传入期望版本号。");
            }
            var intent = JsonSerializer.Deserialize<BomCreateHeaderIntent>(command.PayloadJson, JsonOptions)
                ?? throw new DomainRuleException("InvalidBomPayload", "新建 BOM 头部请求载荷不能为空。");
            if (intent.PackagingMaterialId == Guid.Empty)
            {
                throw new DomainRuleException("PackagingMaterialRequired", "请选择要建立物料清单的包装纸箱物料。");
            }

            var pkg = await MaterialRepository.FindAsync(intent.PackagingMaterialId, cancellationToken).ConfigureAwait(false)
                ?? throw new DomainRuleException("PackagingMaterialNotFound", "未找到指定的包装纸箱物料，请刷新物料主档后重试。");

            var header = MaterialBomHeader.Create(
                Guid.NewGuid(),
                intent.BomCode,
                pkg,
                intent.PackQuantity,
                intent.NominalGrossWeightKg,
                intent.NominalNetWeightKg,
                intent.IsEnabled,
                intent.Notes,
                command.ActorUserId,
                TimeProvider.GetUtcNow());

            var existing = await BomRepository.FindHeaderByCodeAsync(header.BomCode, cancellationToken).ConfigureAwait(false);
            if (existing is not null)
            {
                throw new DomainRuleException(
                    "BomCodeConflict",
                    $"BOM 编码「{header.BomCode}」已存在，请为当前装箱方案指定唯一的 BOM 编码（如 {header.BomCode}-{intent.PackQuantity}）。");
            }

            await BomRepository.SaveHeaderAsync(header, null, "HeaderCreated", NextCursor(), cancellationToken).ConfigureAwait(false);
            return CommandExecutionResult.Completed();
        }
        catch (Exception ex) when (ex is JsonException or DomainRuleException)
        {
            return Failed(ex, "InvalidBomPayload");
        }
    }
}

internal sealed class BomUpdateHeaderCommandExecutor(
    IMaterialBomRepository bomRepository,
    IMaterialRepository materialRepository,
    IRuntimeVersionClock versionClock,
    TimeProvider timeProvider)
    : BomCommandExecutorBase(bomRepository, materialRepository, versionClock, timeProvider), ISingleWriterCommandExecutor
{
    public string CommandType => CommandTypes.BomUpdateHeader;

    public async ValueTask<CommandExecutionResult> ExecuteAsync(ProductionCommand command, CancellationToken cancellationToken)
    {
        try
        {
            var expectedVersion = command.ExpectedVersion
                ?? throw new DomainRuleException("ExpectedVersionRequired", "更新 BOM 头部必须提供当前版本号。");
            var intent = JsonSerializer.Deserialize<BomUpdateHeaderIntent>(command.PayloadJson, JsonOptions)
                ?? throw new DomainRuleException("InvalidBomPayload", "更新 BOM 头部请求载荷不能为空。");

            var header = await BomRepository.FindHeaderAsync(intent.BomId, cancellationToken).ConfigureAwait(false)
                ?? throw new DomainRuleException("BomHeaderNotFound", "未找到指定的物料清单头部，可能已被删除，请刷新列表。");

            var pkg = await MaterialRepository.FindAsync(header.PackagingMaterialId, cancellationToken).ConfigureAwait(false)
                ?? throw new DomainRuleException("PackagingMaterialNotFound", $"未找到包装纸箱「{header.PackagingMaterialCode}」。");

            header.Update(
                intent.BomCode,
                intent.PackQuantity,
                intent.NominalGrossWeightKg,
                intent.NominalNetWeightKg,
                intent.IsEnabled,
                intent.Notes,
                pkg.Status,
                TimeProvider.GetUtcNow());
            await BomRepository.SaveHeaderAsync(header, expectedVersion, "HeaderUpdated", NextCursor(), cancellationToken).ConfigureAwait(false);
            return CommandExecutionResult.Completed();
        }
        catch (Exception ex) when (ex is JsonException or DomainRuleException)
        {
            return Failed(ex, "InvalidBomPayload");
        }
    }
}

internal sealed class BomDeleteHeaderCommandExecutor(
    IMaterialBomRepository bomRepository,
    IMaterialRepository materialRepository,
    IRuntimeVersionClock versionClock,
    TimeProvider timeProvider)
    : BomCommandExecutorBase(bomRepository, materialRepository, versionClock, timeProvider), ISingleWriterCommandExecutor
{
    public string CommandType => CommandTypes.BomDeleteHeader;

    public async ValueTask<CommandExecutionResult> ExecuteAsync(ProductionCommand command, CancellationToken cancellationToken)
    {
        try
        {
            var expectedVersion = command.ExpectedVersion
                ?? throw new DomainRuleException("ExpectedVersionRequired", "删除或停用 BOM 头部必须提供当前版本号。");
            var intent = JsonSerializer.Deserialize<BomDeleteHeaderIntent>(command.PayloadJson, JsonOptions)
                ?? throw new DomainRuleException("InvalidBomPayload", "删除 BOM 头部请求载荷不能为空。");

            var header = await BomRepository.FindHeaderAsync(intent.BomId, cancellationToken).ConfigureAwait(false)
                ?? throw new DomainRuleException("BomHeaderNotFound", "未找到指定的物料清单头部，可能已被物理删除。");

            if (intent.PhysicalDelete)
            {
                var enabledCount = await BomRepository.CountEnabledItemsAsync(header.Id, cancellationToken).ConfigureAwait(false);
                if (enabledCount > 0)
                {
                    throw new DomainRuleException(
                        "BomHeaderHasEnabledItems",
                        $"物料清单「{header.BomCode}」下仍有 {enabledCount} 条启用中的成品明细，禁止直接物理删除。请先停用或删除明细行，或改用软停用模式。");
                }
            }
            else
            {
                if (!header.IsEnabled)
                {
                    throw new DomainRuleException(
                        "BomHeaderAlreadyDisabled",
                        $"物料清单「{header.BomCode}」已处于停用状态；如需彻底移除记录，请切换为彻底物理删除。");
                }
                header.Disable(TimeProvider.GetUtcNow());
            }

            await BomRepository.DeleteHeaderAsync(header, expectedVersion, intent.PhysicalDelete, NextCursor(), cancellationToken).ConfigureAwait(false);
            return CommandExecutionResult.Completed();
        }
        catch (Exception ex) when (ex is JsonException or DomainRuleException)
        {
            return Failed(ex, "InvalidBomPayload");
        }
    }
}

internal sealed class BomBatchDeleteHeadersCommandExecutor(
    IMaterialBomRepository bomRepository,
    IMaterialRepository materialRepository,
    IRuntimeVersionClock versionClock,
    TimeProvider timeProvider)
    : BomCommandExecutorBase(bomRepository, materialRepository, versionClock, timeProvider), ISingleWriterCommandExecutor
{
    public string CommandType => CommandTypes.BomBatchDeleteHeaders;

    public async ValueTask<CommandExecutionResult> ExecuteAsync(ProductionCommand command, CancellationToken cancellationToken)
    {
        try
        {
            var intent = JsonSerializer.Deserialize<BomBatchDeleteHeadersIntent>(command.PayloadJson, JsonOptions)
                ?? throw new DomainRuleException("InvalidBomPayload", "批量删除 BOM 头部请求载荷不能为空。");

            var entries = (intent.Headers ?? [])
                .Where(h => h.BomId != Guid.Empty)
                .GroupBy(h => h.BomId)
                .Select(g => g.First())
                .ToArray();

            if (entries.Length == 0)
            {
                throw new DomainRuleException("EmptyBomSelection", "请至少选择一条有效的纸箱物料清单记录。");
            }

            var now = TimeProvider.GetUtcNow();
            var toDisable = new List<(MaterialBomHeader Header, long ExpectedVersion)>();
            var toPhysicalDelete = new List<(MaterialBomHeader Header, long ExpectedVersion)>();

            foreach (var entry in entries)
            {
                var header = await BomRepository.FindHeaderAsync(entry.BomId, cancellationToken).ConfigureAwait(false)
                    ?? throw new DomainRuleException("BomHeaderNotFound", "所选部分物料清单已不存在，请刷新列表后重试。");

                if (intent.PhysicalDelete)
                {
                    var enabledCount = await BomRepository.CountEnabledItemsAsync(header.Id, cancellationToken).ConfigureAwait(false);
                    if (enabledCount > 0)
                    {
                        throw new DomainRuleException(
                            "BomHeaderHasEnabledItems",
                            $"物料清单「{header.BomCode}」下仍有 {enabledCount} 条启用中的成品明细，整批物理删除已安全拦截。请先停用或清空明细。");
                    }
                    toPhysicalDelete.Add((header, entry.ExpectedVersion));
                }
                else if (header.IsEnabled)
                {
                    header.Disable(now);
                    toDisable.Add((header, entry.ExpectedVersion));
                }
            }

            if (!intent.PhysicalDelete && toDisable.Count == 0)
            {
                throw new DomainRuleException(
                    "BomHeadersAlreadyDisabled",
                    "所选物料清单均已处于「已停用」状态；如需彻底移除记录，请切换为彻底物理删除。");
            }

            await BomRepository.BatchDeleteHeadersAsync(toDisable, toPhysicalDelete, NextCursor(), cancellationToken).ConfigureAwait(false);
            return CommandExecutionResult.Completed();
        }
        catch (Exception ex) when (ex is JsonException or DomainRuleException)
        {
            return Failed(ex, "InvalidBomPayload");
        }
    }
}

internal sealed class BomAddItemCommandExecutor(
    IMaterialBomRepository bomRepository,
    IMaterialRepository materialRepository,
    IRuntimeVersionClock versionClock,
    TimeProvider timeProvider)
    : BomCommandExecutorBase(bomRepository, materialRepository, versionClock, timeProvider), ISingleWriterCommandExecutor
{
    public string CommandType => CommandTypes.BomAddItem;

    public async ValueTask<CommandExecutionResult> ExecuteAsync(ProductionCommand command, CancellationToken cancellationToken)
    {
        try
        {
            var intent = JsonSerializer.Deserialize<BomAddItemIntent>(command.PayloadJson, JsonOptions)
                ?? throw new DomainRuleException("InvalidBomPayload", "添加 BOM 成品明细请求载荷不能为空。");

            var header = await BomRepository.FindHeaderAsync(intent.BomId, cancellationToken).ConfigureAwait(false)
                ?? throw new DomainRuleException("BomHeaderNotFound", "未找到目标纸箱 BOM 头部，请刷新页面后重试。");
            var pkg = await MaterialRepository.FindAsync(header.PackagingMaterialId, cancellationToken).ConfigureAwait(false)
                ?? throw new DomainRuleException("PackagingMaterialNotFound", $"未找到包装纸箱「{header.PackagingMaterialCode}」。");
            var fg = await MaterialRepository.FindAsync(intent.FinishedMaterialId, cancellationToken).ConfigureAwait(false)
                ?? throw new DomainRuleException("FinishedMaterialNotFound", "未找到指定的成品物料，请刷新物料主档后重试。");

            var now = TimeProvider.GetUtcNow();
            var item = header.AddItem(
                Guid.NewGuid(),
                fg,
                pkg.Status,
                intent.IsEnabled,
                intent.Notes,
                now);

            MaterialBomItem? conflictToDisable = null;
            long? conflictExpectedVersion = null;
            if (item.IsEnabled)
            {
                var conflict = await BomRepository.FindActiveConflictAsync(fg.Id, header.Id, cancellationToken).ConfigureAwait(false);
                if (conflict is not null)
                {
                    if (!intent.ReassignFromConflict)
                    {
                        throw new DomainRuleException(
                            "FinishedMaterialAlreadyBoundToActiveBom",
                            $"成品物料「{fg.Code}」已在包装纸箱「{conflict.ConflictingPackagingMaterialCode}」（BOM「{conflict.ConflictingBomCode}」）中启用关联。同一成品同一时刻仅允许归属一个启用纸箱，请先停用原关联或勾选迁移覆盖。");
                    }
                    conflictToDisable = await BomRepository.FindItemAsync(conflict.ConflictingItemId, cancellationToken).ConfigureAwait(false);
                    if (conflictToDisable is not null)
                    {
                        conflictExpectedVersion = conflictToDisable.Version;
                        conflictToDisable.Disable(now);
                    }
                }
            }

            await BomRepository.SaveItemAsync(
                item,
                null,
                header,
                conflictToDisable,
                conflictExpectedVersion,
                "ItemsChanged",
                NextCursor(),
                cancellationToken).ConfigureAwait(false);
            return CommandExecutionResult.Completed();
        }
        catch (Exception ex) when (ex is JsonException or DomainRuleException)
        {
            return Failed(ex, "InvalidBomPayload");
        }
    }
}

internal sealed class BomUpdateItemCommandExecutor(
    IMaterialBomRepository bomRepository,
    IMaterialRepository materialRepository,
    IRuntimeVersionClock versionClock,
    TimeProvider timeProvider)
    : BomCommandExecutorBase(bomRepository, materialRepository, versionClock, timeProvider), ISingleWriterCommandExecutor
{
    public string CommandType => CommandTypes.BomUpdateItem;

    public async ValueTask<CommandExecutionResult> ExecuteAsync(ProductionCommand command, CancellationToken cancellationToken)
    {
        try
        {
            var expectedVersion = command.ExpectedVersion
                ?? throw new DomainRuleException("ExpectedVersionRequired", "更新 BOM 明细必须提供当前版本号。");
            var intent = JsonSerializer.Deserialize<BomUpdateItemIntent>(command.PayloadJson, JsonOptions)
                ?? throw new DomainRuleException("InvalidBomPayload", "更新 BOM 明细请求载荷不能为空。");

            var item = await BomRepository.FindItemAsync(intent.ItemId, cancellationToken).ConfigureAwait(false)
                ?? throw new DomainRuleException("BomItemNotFound", "未找到指定的 BOM 成品明细，可能已被删除，请刷新列表。");
            var header = await BomRepository.FindHeaderAsync(item.BomId, cancellationToken).ConfigureAwait(false)
                ?? throw new DomainRuleException("BomHeaderNotFound", "未找到明细所属的 BOM 头部。");
            var pkg = await MaterialRepository.FindAsync(header.PackagingMaterialId, cancellationToken).ConfigureAwait(false)
                ?? throw new DomainRuleException("PackagingMaterialNotFound", $"未找到包装纸箱「{header.PackagingMaterialCode}」。");
            var fg = await MaterialRepository.FindAsync(item.FinishedMaterialId, cancellationToken).ConfigureAwait(false)
                ?? throw new DomainRuleException("FinishedMaterialNotFound", $"未找到成品物料「{item.FinishedMaterialCode}」。");

            var now = TimeProvider.GetUtcNow();
            item.Update(
                intent.IsEnabled,
                intent.Notes,
                pkg.Status,
                fg.Status,
                now);

            MaterialBomItem? conflictToDisable = null;
            long? conflictExpectedVersion = null;
            if (item.IsEnabled)
            {
                var conflict = await BomRepository.FindActiveConflictAsync(fg.Id, header.Id, cancellationToken).ConfigureAwait(false);
                if (conflict is not null)
                {
                    if (!intent.ReassignFromConflict)
                    {
                        throw new DomainRuleException(
                            "FinishedMaterialAlreadyBoundToActiveBom",
                            $"成品物料「{fg.Code}」已在包装纸箱「{conflict.ConflictingPackagingMaterialCode}」（BOM「{conflict.ConflictingBomCode}」）中启用关联，请先停用原关联或勾选迁移覆盖。");
                    }
                    conflictToDisable = await BomRepository.FindItemAsync(conflict.ConflictingItemId, cancellationToken).ConfigureAwait(false);
                    if (conflictToDisable is not null)
                    {
                        conflictExpectedVersion = conflictToDisable.Version;
                        conflictToDisable.Disable(now);
                    }
                }
            }

            await BomRepository.SaveItemAsync(
                item,
                expectedVersion,
                header,
                conflictToDisable,
                conflictExpectedVersion,
                "ItemsChanged",
                NextCursor(),
                cancellationToken).ConfigureAwait(false);
            return CommandExecutionResult.Completed();
        }
        catch (Exception ex) when (ex is JsonException or DomainRuleException)
        {
            return Failed(ex, "InvalidBomPayload");
        }
    }
}

internal sealed class BomRemoveItemCommandExecutor(
    IMaterialBomRepository bomRepository,
    IMaterialRepository materialRepository,
    IRuntimeVersionClock versionClock,
    TimeProvider timeProvider)
    : BomCommandExecutorBase(bomRepository, materialRepository, versionClock, timeProvider), ISingleWriterCommandExecutor
{
    public string CommandType => CommandTypes.BomRemoveItem;

    public async ValueTask<CommandExecutionResult> ExecuteAsync(ProductionCommand command, CancellationToken cancellationToken)
    {
        try
        {
            var expectedVersion = command.ExpectedVersion
                ?? throw new DomainRuleException("ExpectedVersionRequired", "删除或停用 BOM 明细必须提供当前版本号。");
            var intent = JsonSerializer.Deserialize<BomRemoveItemIntent>(command.PayloadJson, JsonOptions)
                ?? throw new DomainRuleException("InvalidBomPayload", "删除 BOM 明细请求载荷不能为空。");

            var item = await BomRepository.FindItemAsync(intent.ItemId, cancellationToken).ConfigureAwait(false)
                ?? throw new DomainRuleException("BomItemNotFound", "未找到指定的 BOM 成品明细，可能已被移除。");
            var header = await BomRepository.FindHeaderAsync(item.BomId, cancellationToken).ConfigureAwait(false)
                ?? throw new DomainRuleException("BomHeaderNotFound", "未找到明细所属的 BOM 头部。");

            if (!intent.PhysicalDelete)
            {
                if (!item.IsEnabled)
                {
                    throw new DomainRuleException(
                        "BomItemAlreadyDisabled",
                        $"成品明细「{item.FinishedMaterialCode}」已处于停用状态；如需彻底移除记录，请切换为彻底物理删除。");
                }
                item.Disable(TimeProvider.GetUtcNow());
            }

            await BomRepository.RemoveItemAsync(item, expectedVersion, header, intent.PhysicalDelete, NextCursor(), cancellationToken).ConfigureAwait(false);
            return CommandExecutionResult.Completed();
        }
        catch (Exception ex) when (ex is JsonException or DomainRuleException)
        {
            return Failed(ex, "InvalidBomPayload");
        }
    }
}

internal sealed class BomBatchRemoveItemsCommandExecutor(
    IMaterialBomRepository bomRepository,
    IMaterialRepository materialRepository,
    IRuntimeVersionClock versionClock,
    TimeProvider timeProvider)
    : BomCommandExecutorBase(bomRepository, materialRepository, versionClock, timeProvider), ISingleWriterCommandExecutor
{
    public string CommandType => CommandTypes.BomBatchRemoveItems;

    public async ValueTask<CommandExecutionResult> ExecuteAsync(ProductionCommand command, CancellationToken cancellationToken)
    {
        try
        {
            var intent = JsonSerializer.Deserialize<BomBatchRemoveItemsIntent>(command.PayloadJson, JsonOptions)
                ?? throw new DomainRuleException("InvalidBomPayload", "批量删除 BOM 明细请求载荷不能为空。");

            var header = await BomRepository.FindHeaderAsync(intent.BomId, cancellationToken).ConfigureAwait(false)
                ?? throw new DomainRuleException("BomHeaderNotFound", "未找到所属的纸箱 BOM 头部，请刷新页面后重试。");

            var entries = (intent.Items ?? [])
                .Where(x => x.ItemId != Guid.Empty)
                .GroupBy(x => x.ItemId)
                .Select(g => g.First())
                .ToArray();

            if (entries.Length == 0)
            {
                throw new DomainRuleException("EmptyBomSelection", "请至少选择一条有效的成品明细记录。");
            }

            var now = TimeProvider.GetUtcNow();
            var toDisable = new List<(MaterialBomItem Item, long ExpectedVersion)>();
            var toPhysicalDelete = new List<(MaterialBomItem Item, long ExpectedVersion)>();

            foreach (var entry in entries)
            {
                var item = await BomRepository.FindItemAsync(entry.ItemId, cancellationToken).ConfigureAwait(false)
                    ?? throw new DomainRuleException("BomItemNotFound", "所选部分 BOM 明细已不存在，请刷新列表后重试。");
                if (item.BomId != header.Id)
                {
                    throw new DomainRuleException("BomItemHeaderMismatch", $"明细「{item.FinishedMaterialCode}」不属于当前 BOM 头部。");
                }

                if (intent.PhysicalDelete)
                {
                    toPhysicalDelete.Add((item, entry.ExpectedVersion));
                }
                else if (item.IsEnabled)
                {
                    item.Disable(now);
                    toDisable.Add((item, entry.ExpectedVersion));
                }
            }

            if (!intent.PhysicalDelete && toDisable.Count == 0)
            {
                throw new DomainRuleException(
                    "BomItemsAlreadyDisabled",
                    "所选成品明细均已处于「已停用」状态；如需彻底移除记录，请切换为彻底物理删除。");
            }

            await BomRepository.BatchRemoveItemsAsync(header, toDisable, toPhysicalDelete, NextCursor(), cancellationToken).ConfigureAwait(false);
            return CommandExecutionResult.Completed();
        }
        catch (Exception ex) when (ex is JsonException or DomainRuleException)
        {
            return Failed(ex, "InvalidBomPayload");
        }
    }
}

internal sealed class BomBatchImportCommandExecutor(
    IMaterialBomRepository bomRepository,
    IMaterialRepository materialRepository,
    IRuntimeVersionClock versionClock,
    TimeProvider timeProvider)
    : BomCommandExecutorBase(bomRepository, materialRepository, versionClock, timeProvider), ISingleWriterCommandExecutor
{
    public string CommandType => CommandTypes.BomBatchImport;

    public async ValueTask<CommandExecutionResult> ExecuteAsync(ProductionCommand command, CancellationToken cancellationToken)
    {
        try
        {
            var intent = JsonSerializer.Deserialize<BomBatchImportIntent>(command.PayloadJson, JsonOptions)
                ?? throw new DomainRuleException("InvalidBomPayload", "批量导入 BOM 请求载荷不能为空。");

            if (intent.Items is null || intent.Items.Count == 0)
            {
                throw new DomainRuleException("EmptyBomImportItems", "导入清单为空，请至少包含一条有效的 BOM 明细行。");
            }

            var now = TimeProvider.GetUtcNow();
            var materialCache = new Dictionary<string, Material>(StringComparer.OrdinalIgnoreCase);
            var pkgHeadersCache = new Dictionary<Guid, List<MaterialBomHeader>>();
            var headersByCode = new Dictionary<string, MaterialBomHeader>(StringComparer.OrdinalIgnoreCase);
            var newHeaders = new List<MaterialBomHeader>();
            var itemWrites = new List<(MaterialBomItem Item, long? ExpectedVersion, bool IsNew)>();
            var conflictsToDisable = new List<(MaterialBomItem ConflictItem, long ExpectedVersion)>();
            var disabledConflictIds = new HashSet<Guid>();
            var batchActiveFinishedToBom = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var seenPair = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var messages = new List<string>();
            var skippedCount = 0;
            var reassignedCount = 0;
            var autoDisabledInactiveCount = 0;

            for (var index = 0; index < intent.Items.Count; index++)
            {
                var row = intent.Items[index];
                var rowNo = index + 1;
                var pkgCode = row.PackagingMaterialCode?.Trim().ToUpperInvariant()
                    ?? throw new DomainRuleException("PackagingMaterialRequired", $"第 {rowNo} 行缺少包装物料编码（纸箱）。");
                var fgCode = row.FinishedMaterialCode?.Trim().ToUpperInvariant()
                    ?? throw new DomainRuleException("FinishedMaterialRequired", $"第 {rowNo} 行缺少成品物料编码。");
                if (string.IsNullOrWhiteSpace(pkgCode) || string.IsNullOrWhiteSpace(fgCode))
                {
                    throw new DomainRuleException("InvalidBomImportRow", $"第 {rowNo} 行的包装物料编码与成品物料编码均不能为空。");
                }

                MaterialBomHeader.ValidatePackParameters(row.PackQuantity, row.NominalGrossWeightKg, row.NominalNetWeightKg);

                var pkg = await ResolveMaterialAsync(pkgCode, materialCache, cancellationToken).ConfigureAwait(false)
                    ?? throw new DomainRuleException("PackagingMaterialNotFound", $"第 {rowNo} 行：未找到包装物料「{pkgCode}」，请先在物料管理中建档。");
                if (pkg.Kind != MaterialKind.Packaging)
                {
                    throw new DomainRuleException("PackagingMaterialRequiredForBomHeader", $"第 {rowNo} 行：物料「{pkgCode}」不是包装物料（纸箱），不能作为 BOM 头。");
                }

                var fg = await ResolveMaterialAsync(fgCode, materialCache, cancellationToken).ConfigureAwait(false)
                    ?? throw new DomainRuleException("FinishedMaterialNotFound", $"第 {rowNo} 行：未找到成品物料「{fgCode}」，请先在物料管理中建档。");
                if (fg.Kind != MaterialKind.FinishedGoods)
                {
                    throw new DomainRuleException("FinishedGoodsRequiredForBomItem", $"第 {rowNo} 行：物料「{fgCode}」不是成品物料，不能作为 BOM 明细。");
                }

                if (!pkgHeadersCache.TryGetValue(pkg.Id, out var pkgHeaders))
                {
                    pkgHeaders = (await BomRepository.FindHeadersByPackagingMaterialIdAsync(pkg.Id, cancellationToken).ConfigureAwait(false)).ToList();
                    pkgHeadersCache[pkg.Id] = pkgHeaders;
                    foreach (var existing in pkgHeaders)
                    {
                        headersByCode[existing.BomCode] = existing;
                    }
                }

                MaterialBomHeader? header = null;
                var explicitCode = string.IsNullOrWhiteSpace(row.BomCode) ? null : row.BomCode.Trim().ToUpperInvariant();
                if (explicitCode is not null)
                {
                    if (!headersByCode.TryGetValue(explicitCode, out header))
                    {
                        header = await BomRepository.FindHeaderByCodeAsync(explicitCode, cancellationToken).ConfigureAwait(false);
                        if (header is not null)
                        {
                            headersByCode[header.BomCode] = header;
                        }
                    }
                    if (header is not null && header.PackagingMaterialId != pkg.Id)
                    {
                        throw new DomainRuleException(
                            "BomCodeConflict",
                            $"第 {rowNo} 行：BOM 编码「{explicitCode}」已关联纸箱「{header.PackagingMaterialCode}」，与当前行纸箱「{pkg.Code}」不一致。");
                    }
                }
                else
                {
                    header = pkgHeaders.FirstOrDefault(h =>
                        h.PackQuantity == row.PackQuantity &&
                        h.NominalGrossWeightKg == row.NominalGrossWeightKg &&
                        h.NominalNetWeightKg == row.NominalNetWeightKg);
                }

                if (header is null)
                {
                    var candidateCode = explicitCode ?? await GenerateUniqueBomCodeAsync(pkg.Code, row.PackQuantity, headersByCode, cancellationToken).ConfigureAwait(false);
                    var headerEnabled = pkg.Status != MaterialStatus.Inactive;
                    header = MaterialBomHeader.Create(
                        Guid.NewGuid(),
                        candidateCode,
                        pkg,
                        row.PackQuantity,
                        row.NominalGrossWeightKg,
                        row.NominalNetWeightKg,
                        headerEnabled,
                        null,
                        command.ActorUserId,
                        now);
                    newHeaders.Add(header);
                    pkgHeaders.Add(header);
                    headersByCode[header.BomCode] = header;
                }

                var pairKey = $"{header.BomCode}::{fgCode}";
                if (!seenPair.Add(pairKey))
                {
                    skippedCount++;
                    messages.Add($"第 {rowNo} 行：同文件内重复的 BOM 方案「{header.BomCode}」- 成品「{fgCode}」组合已忽略。");
                    continue;
                }

                var effectiveEnabled = row.IsEnabled;
                if (effectiveEnabled && (pkg.Status == MaterialStatus.Inactive || fg.Status == MaterialStatus.Inactive))
                {
                    effectiveEnabled = false;
                    autoDisabledInactiveCount++;
                    messages.Add($"第 {rowNo} 行：关联物料处于已停用状态，成品「{fg.Code}」已自动按停用状态保留导入。");
                }

                if (effectiveEnabled)
                {
                    if (batchActiveFinishedToBom.TryGetValue(fg.Code, out var otherBatchBom) &&
                        !string.Equals(otherBatchBom, header.BomCode, StringComparison.OrdinalIgnoreCase))
                    {
                        throw new DomainRuleException(
                            "DuplicateActiveFinishedInImport",
                            $"第 {rowNo} 行：同一文件内成品「{fg.Code}」同时启用归属于 BOM 方案「{otherBatchBom}」与「{header.BomCode}」，违反成品单归属唯一性约束，请修正后重新导入。");
                    }

                    var dbConflict = await BomRepository.FindActiveConflictAsync(fg.Id, header.Id, cancellationToken).ConfigureAwait(false);
                    if (dbConflict is not null && !disabledConflictIds.Contains(dbConflict.ConflictingItemId))
                    {
                        switch (intent.ConflictStrategy)
                        {
                            case BomImportConflictStrategy.Fail:
                                throw new DomainRuleException(
                                    "FinishedMaterialAlreadyBoundToActiveBom",
                                    $"第 {rowNo} 行：成品「{fg.Code}」已在方案「{dbConflict.ConflictingBomCode}」（纸箱「{dbConflict.ConflictingPackagingMaterialCode}」）启用关联，当前策略禁止覆盖。请选择“跳过冲突”或“迁移并停用旧归属”。");
                            case BomImportConflictStrategy.SkipConflict:
                                skippedCount++;
                                messages.Add($"第 {rowNo} 行：成品「{fg.Code}」已启用归属于方案「{dbConflict.ConflictingBomCode}」，已按策略跳过。");
                                continue;
                            case BomImportConflictStrategy.Reassign:
                                var oldItem = await BomRepository.FindItemAsync(dbConflict.ConflictingItemId, cancellationToken).ConfigureAwait(false);
                                if (oldItem is not null && oldItem.IsEnabled)
                                {
                                    var oldVersion = oldItem.Version;
                                    oldItem.Disable(now);
                                    conflictsToDisable.Add((oldItem, oldVersion));
                                    disabledConflictIds.Add(oldItem.Id);
                                    reassignedCount++;
                                }
                                break;
                        }
                    }

                    batchActiveFinishedToBom[fg.Code] = header.BomCode;
                }

                var existingItem = header.Items.FirstOrDefault(i => i.FinishedMaterialId == fg.Id);
                if (existingItem is not null)
                {
                    var expectedItemVersion = existingItem.Version;
                    existingItem.Update(
                        effectiveEnabled,
                        row.Notes,
                        pkg.Status,
                        fg.Status,
                        now);
                    itemWrites.Add((existingItem, expectedItemVersion, IsNew: false));
                }
                else
                {
                    var newItem = header.AddItem(
                        Guid.NewGuid(),
                        fg,
                        pkg.Status,
                        effectiveEnabled,
                        row.Notes,
                        now);
                    itemWrites.Add((newItem, null, IsNew: true));
                }
            }

            await BomRepository.BatchImportAsync(
                newHeaders,
                itemWrites,
                conflictsToDisable,
                skippedCount,
                reassignedCount,
                autoDisabledInactiveCount,
                messages,
                NextCursor(),
                cancellationToken).ConfigureAwait(false);

            return CommandExecutionResult.Completed();
        }
        catch (Exception ex) when (ex is JsonException or DomainRuleException)
        {
            return Failed(ex, "InvalidBomPayload");
        }
    }

    private async ValueTask<Material?> ResolveMaterialAsync(
        string code,
        Dictionary<string, Material> cache,
        CancellationToken cancellationToken)
    {
        if (cache.TryGetValue(code, out var cached))
        {
            return cached;
        }
        var found = await MaterialRepository.FindByCodeAsync(code, cancellationToken).ConfigureAwait(false);
        if (found is not null)
        {
            cache[code] = found;
        }
        return found;
    }

    private async ValueTask<string> GenerateUniqueBomCodeAsync(
        string packagingCode,
        int packQuantity,
        Dictionary<string, MaterialBomHeader> headersByCode,
        CancellationToken cancellationToken)
    {
        var baseCode = $"BOM-{packagingCode}";
        if (!headersByCode.ContainsKey(baseCode) &&
            await BomRepository.FindHeaderByCodeAsync(baseCode, cancellationToken).ConfigureAwait(false) is null)
        {
            return baseCode;
        }

        var withQty = $"{baseCode}-{packQuantity}";
        if (!headersByCode.ContainsKey(withQty) &&
            await BomRepository.FindHeaderByCodeAsync(withQty, cancellationToken).ConfigureAwait(false) is null)
        {
            return withQty;
        }

        for (var seq = 2; seq <= 999; seq++)
        {
            var candidate = $"{withQty}-{seq}";
            if (!headersByCode.ContainsKey(candidate) &&
                await BomRepository.FindHeaderByCodeAsync(candidate, cancellationToken).ConfigureAwait(false) is null)
            {
                return candidate;
            }
        }

        return $"{baseCode}-{Guid.NewGuid():N}"[..Math.Min(64, baseCode.Length + 9)];
    }
}
