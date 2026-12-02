using System.Text.Json;
using System.Text.Json.Serialization;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Materials;
using Domec.DPS.Contracts.Materials;
using Domec.DPS.Domain.Common;
using Domec.DPS.Domain.Materials;

namespace Domec.DPS.Server.Security;

internal abstract class BomGateEvidenceProviderBase
{
    protected static readonly JsonSerializerOptions JsonOptions = CreateJsonOptions();

    private static JsonSerializerOptions CreateJsonOptions()
    {
        var opts = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        opts.Converters.Add(new JsonStringEnumConverter());
        return opts;
    }

    protected static CommandTargetGateEvidence Deny(string code, string detail, string guidance) =>
        new(true, false, code, detail, guidance);
}

internal sealed class BomCreateHeaderGateEvidenceProvider(
    IMaterialBomRepository bomRepository,
    IMaterialRepository materialRepository)
    : BomGateEvidenceProviderBase, ICommandTargetGateEvidenceProvider
{
    public string CommandType => CommandTypes.BomCreateHeader;

    public async ValueTask<CommandTargetGateEvidence> EvaluateAsync(
        CommandTargetGateRequest request,
        CancellationToken cancellationToken)
    {
        if (request.ExpectedVersion is not null)
        {
            return Deny("BomCreateVersionNotAllowed", "创建 BOM 头部时不得传入版本号。", "请清除期望版本号后重新发起操作。");
        }

        BomCreateHeaderPayload? payload;
        try
        {
            payload = JsonSerializer.Deserialize<BomCreateHeaderPayload>(request.PayloadJson, JsonOptions);
        }
        catch (JsonException ex)
        {
            return Deny("InvalidBomPayload", ex.Message, "请检查请求参数格式后重试。");
        }

        if (payload is null || payload.PackagingMaterialId == Guid.Empty)
        {
            return Deny("InvalidBomPayload", "必须选择包装物料（纸箱）。", "请选择有效的包装纸箱物料。");
        }

        var pkg = await materialRepository.FindAsync(payload.PackagingMaterialId, cancellationToken).ConfigureAwait(false);
        if (pkg is null)
        {
            return Deny("PackagingMaterialNotFound", "未找到指定的包装物料，请刷新物料列表。", "请核对包装物料是否已被删除。");
        }

        try
        {
            var probe = MaterialBomHeader.Create(
                Guid.NewGuid(),
                payload.BomCode,
                pkg,
                payload.PackQuantity,
                payload.NominalGrossWeightKg,
                payload.NominalNetWeightKg,
                payload.IsEnabled,
                payload.Notes,
                null,
                DateTimeOffset.UnixEpoch);

            var existingByCode = await bomRepository.FindHeaderByCodeAsync(probe.BomCode, cancellationToken).ConfigureAwait(false);
            if (existingByCode is not null)
            {
                return Deny(
                    "BomCodeConflict",
                    $"BOM 编码「{probe.BomCode}」已存在。",
                    $"请为包装纸箱「{pkg.Code}」的当前装箱方案指定唯一 BOM 编码（如 {probe.BomCode}-{payload.PackQuantity}）。");
            }
        }
        catch (DomainRuleException ex)
        {
            return Deny(ex.Code, ex.Message, "请按提示修正 BOM 头部参数后重试。");
        }

        return CommandTargetGateEvidence.NotRequired;
    }
}

internal sealed class BomUpdateHeaderGateEvidenceProvider(
    IMaterialBomRepository bomRepository,
    IMaterialRepository materialRepository)
    : BomGateEvidenceProviderBase, ICommandTargetGateEvidenceProvider
{
    public string CommandType => CommandTypes.BomUpdateHeader;

    public async ValueTask<CommandTargetGateEvidence> EvaluateAsync(
        CommandTargetGateRequest request,
        CancellationToken cancellationToken)
    {
        if (request.ExpectedVersion is null)
        {
            return Deny("ExpectedVersionRequired", "更新 BOM 头部必须提供当前版本号。", "请刷新 BOM 页面以获取最新数据后重试。");
        }

        BomUpdateHeaderPayload? payload;
        try
        {
            payload = JsonSerializer.Deserialize<BomUpdateHeaderPayload>(request.PayloadJson, JsonOptions);
        }
        catch (JsonException ex)
        {
            return Deny("InvalidBomPayload", ex.Message, "请检查请求参数格式后重试。");
        }

        if (payload is null || payload.BomId == Guid.Empty)
        {
            return Deny("InvalidBomPayload", "BOM 头部标识不能为空。", "请选择有效的 BOM 头部。");
        }

        var current = await bomRepository.FindHeaderAsync(payload.BomId, cancellationToken).ConfigureAwait(false);
        if (current is null)
        {
            return Deny("BomHeaderNotFound", "未找到指定的物料清单头部，可能已被删除。", "请刷新 BOM 列表后确认目标记录。");
        }

        if (current.Version != request.ExpectedVersion.Value)
        {
            return Deny("BomVersionConflict", "当前 BOM 头部已被其他操作员更新，版本已过期。", "请刷新列表读取最新内容后再提交更新。");
        }

        var pkg = await materialRepository.FindAsync(current.PackagingMaterialId, cancellationToken).ConfigureAwait(false);
        if (pkg is null)
        {
            return Deny("PackagingMaterialNotFound", $"未找到关联包装纸箱「{current.PackagingMaterialCode}」。", "请检查基础物料库中的包装物料是否存在。");
        }

        try
        {
            var probe = MaterialBomHeader.Rehydrate(
                current.Id, current.BomCode, current.PackagingMaterialId, current.PackagingMaterialCode,
                current.PackQuantity, current.NominalGrossWeightKg, current.NominalNetWeightKg,
                current.IsEnabled, current.Notes, current.CreatedBy, current.Version, current.CreatedAt, current.UpdatedAt);
            probe.Update(
                payload.BomCode,
                payload.PackQuantity,
                payload.NominalGrossWeightKg,
                payload.NominalNetWeightKg,
                payload.IsEnabled,
                payload.Notes,
                pkg.Status,
                DateTimeOffset.UnixEpoch);

            var existingByCode = await bomRepository.FindHeaderByCodeAsync(probe.BomCode, cancellationToken).ConfigureAwait(false);
            if (existingByCode is not null && existingByCode.Id != current.Id)
            {
                return Deny("BomCodeConflict", $"BOM 编码「{probe.BomCode}」已被其他方案占用。", "请使用唯一的 BOM 编码。");
            }
        }
        catch (DomainRuleException ex)
        {
            return Deny(ex.Code, ex.Message, "请按提示修正 BOM 头部参数后重试。");
        }

        return CommandTargetGateEvidence.NotRequired;
    }
}

internal sealed class BomDeleteHeaderGateEvidenceProvider(
    IMaterialBomRepository bomRepository)
    : BomGateEvidenceProviderBase, ICommandTargetGateEvidenceProvider
{
    public string CommandType => CommandTypes.BomDeleteHeader;

    public async ValueTask<CommandTargetGateEvidence> EvaluateAsync(
        CommandTargetGateRequest request,
        CancellationToken cancellationToken)
    {
        if (request.ExpectedVersion is null)
        {
            return Deny("ExpectedVersionRequired", "删除或停用 BOM 头部必须提供当前版本号。", "请刷新 BOM 列表后重试。");
        }

        BomDeleteHeaderPayload? payload;
        try
        {
            payload = JsonSerializer.Deserialize<BomDeleteHeaderPayload>(request.PayloadJson, JsonOptions);
        }
        catch (JsonException ex)
        {
            return Deny("InvalidBomPayload", ex.Message, "请检查请求参数格式后重试。");
        }

        if (payload is null || payload.BomId == Guid.Empty)
        {
            return Deny("InvalidBomPayload", "BOM 头部标识不能为空。", "请选择有效的 BOM 头部。");
        }

        var current = await bomRepository.FindHeaderAsync(payload.BomId, cancellationToken).ConfigureAwait(false);
        if (current is null)
        {
            return Deny("BomHeaderNotFound", "未找到指定的物料清单头部，可能已被物理删除。", "请刷新 BOM 列表。");
        }

        if (current.Version != request.ExpectedVersion.Value)
        {
            return Deny("BomVersionConflict", "当前 BOM 头部已被其他操作员修改，版本已过期。", "请刷新列表后再次确认删除。");
        }

        if (payload.PhysicalDelete)
        {
            var enabledCount = await bomRepository.CountEnabledItemsAsync(current.Id, cancellationToken).ConfigureAwait(false);
            if (enabledCount > 0)
            {
                return Deny(
                    "BomHeaderHasEnabledItems",
                    $"物料清单「{current.BomCode}」下仍有 {enabledCount} 条启用中的成品明细，禁止直接物理删除。",
                    "请先停用或移除其下所有启用明细行，或改用软停用模式。");
            }
        }
        else if (!current.IsEnabled)
        {
            return Deny(
                "BomHeaderAlreadyDisabled",
                $"物料清单「{current.BomCode}」已处于停用状态。",
                "如需彻底清除记录，请切换为彻底物理删除。");
        }

        return CommandTargetGateEvidence.NotRequired;
    }
}

internal sealed class BomAddItemGateEvidenceProvider(
    IMaterialBomRepository bomRepository,
    IMaterialRepository materialRepository)
    : BomGateEvidenceProviderBase, ICommandTargetGateEvidenceProvider
{
    public string CommandType => CommandTypes.BomAddItem;

    public async ValueTask<CommandTargetGateEvidence> EvaluateAsync(
        CommandTargetGateRequest request,
        CancellationToken cancellationToken)
    {
        if (request.ExpectedVersion is not null)
        {
            return Deny("BomItemCreateVersionNotAllowed", "新增 BOM 明细时不得传入版本号。", "请清除期望版本号后重试。");
        }

        BomAddItemPayload? payload;
        try
        {
            payload = JsonSerializer.Deserialize<BomAddItemPayload>(request.PayloadJson, JsonOptions);
        }
        catch (JsonException ex)
        {
            return Deny("InvalidBomPayload", ex.Message, "请检查明细参数格式后重试。");
        }

        if (payload is null || payload.BomId == Guid.Empty || payload.FinishedMaterialId == Guid.Empty)
        {
            return Deny("InvalidBomPayload", "所属 BOM 头部与成品物料标识不能为空。", "请选择有效的 BOM 头部与成品物料。");
        }

        var header = await bomRepository.FindHeaderAsync(payload.BomId, cancellationToken).ConfigureAwait(false);
        if (header is null)
        {
            return Deny("BomHeaderNotFound", "未找到指定的 BOM 头部，可能已被删除。", "请刷新 BOM 列表后重试。");
        }

        var pkg = await materialRepository.FindAsync(header.PackagingMaterialId, cancellationToken).ConfigureAwait(false);
        if (pkg is null)
        {
            return Deny("PackagingMaterialNotFound", $"未找到包装纸箱「{header.PackagingMaterialCode}」。", "请检查基础物料库中包装物料是否存在。");
        }

        var fg = await materialRepository.FindAsync(payload.FinishedMaterialId, cancellationToken).ConfigureAwait(false);
        if (fg is null)
        {
            return Deny("FinishedMaterialNotFound", "未找到指定的成品物料。", "请刷新物料列表后重新选择成品物料。");
        }

        if (payload.IsEnabled && !payload.ReassignFromConflict)
        {
            var conflict = await bomRepository.FindActiveConflictAsync(fg.Id, excludeBomId: null, cancellationToken).ConfigureAwait(false);
            if (conflict is not null)
            {
                var detail = conflict.ConflictingBomId == header.Id
                    ? $"成品物料「{fg.Code}」已存在于当前纸箱 BOM「{header.BomCode}」的启用明细中。"
                    : $"成品物料「{fg.Code}」当前已启用归属于纸箱「{conflict.ConflictingPackagingMaterialCode}」（{conflict.ConflictingBomCode}），全厂产线同时只允许归属一个有效纸箱。";
                return Deny("BomFinishedMaterialConflict", detail, "如需改箱迁移，请勾选「将原冲突明细自动停用并改箱归属本纸箱」后提交。");
            }
        }

        try
        {
            _ = MaterialBomItem.Create(
                Guid.NewGuid(), header.Id, fg, pkg.Status,
                payload.IsEnabled, payload.Notes, DateTimeOffset.UnixEpoch);
        }
        catch (DomainRuleException ex)
        {
            return Deny(ex.Code, ex.Message, "请按提示修正成品或启用状态。");
        }

        return CommandTargetGateEvidence.NotRequired;
    }
}

internal sealed class BomUpdateItemGateEvidenceProvider(
    IMaterialBomRepository bomRepository,
    IMaterialRepository materialRepository)
    : BomGateEvidenceProviderBase, ICommandTargetGateEvidenceProvider
{
    public string CommandType => CommandTypes.BomUpdateItem;

    public async ValueTask<CommandTargetGateEvidence> EvaluateAsync(
        CommandTargetGateRequest request,
        CancellationToken cancellationToken)
    {
        if (request.ExpectedVersion is null)
        {
            return Deny("ExpectedVersionRequired", "更新 BOM 明细必须提供当前版本号。", "请刷新 BOM 详情后重试。");
        }

        BomUpdateItemPayload? payload;
        try
        {
            payload = JsonSerializer.Deserialize<BomUpdateItemPayload>(request.PayloadJson, JsonOptions);
        }
        catch (JsonException ex)
        {
            return Deny("InvalidBomPayload", ex.Message, "请检查明细参数格式后重试。");
        }

        if (payload is null || payload.ItemId == Guid.Empty)
        {
            return Deny("InvalidBomPayload", "BOM 明细标识不能为空。", "请选择有效的 BOM 明细行。");
        }

        var current = await bomRepository.FindItemAsync(payload.ItemId, cancellationToken).ConfigureAwait(false);
        if (current is null)
        {
            return Deny("BomItemNotFound", "未找到指定的 BOM 成品明细，可能已被移除。", "请刷新当前纸箱 BOM 详情。");
        }

        if (current.Version != request.ExpectedVersion.Value)
        {
            return Deny("BomVersionConflict", "该 BOM 明细行已被其他操作员修改，版本已过期。", "请刷新 BOM 详情后再提交保存。");
        }

        var header = await bomRepository.FindHeaderAsync(current.BomId, cancellationToken).ConfigureAwait(false);
        if (header is null)
        {
            return Deny("BomHeaderNotFound", "未找到明细所属的 BOM 头部。", "请刷新 BOM 列表。");
        }

        var pkg = await materialRepository.FindAsync(header.PackagingMaterialId, cancellationToken).ConfigureAwait(false);
        var fg = await materialRepository.FindAsync(current.FinishedMaterialId, cancellationToken).ConfigureAwait(false);
        if (pkg is null || fg is null)
        {
            return Deny("MaterialNotFound", "关联的包装纸箱或成品物料已不存在。", "请检查基础物料主数据。");
        }

        if (payload.IsEnabled && !payload.ReassignFromConflict)
        {
            var conflict = await bomRepository.FindActiveConflictAsync(current.FinishedMaterialId, excludeBomId: header.Id, cancellationToken).ConfigureAwait(false);
            if (conflict is not null)
            {
                return Deny(
                    "BomFinishedMaterialConflict",
                    $"成品物料「{current.FinishedMaterialCode}」当前正启用归属于另一纸箱「{conflict.ConflictingPackagingMaterialCode}」（{conflict.ConflictingBomCode}）。",
                    "请先停用对方明细，或勾选「自动停用对方明细并迁移到本纸箱」。");
            }
        }

        try
        {
            var probe = MaterialBomItem.Rehydrate(
                current.Id, current.BomId, current.FinishedMaterialId, current.FinishedMaterialCode,
                current.IsEnabled, current.Notes, current.Version, current.CreatedAt, current.UpdatedAt);
            probe.Update(
                payload.IsEnabled, payload.Notes, pkg.Status, fg.Status, DateTimeOffset.UnixEpoch);
        }
        catch (DomainRuleException ex)
        {
            return Deny(ex.Code, ex.Message, "请按提示修正启用状态或备注。");
        }

        return CommandTargetGateEvidence.NotRequired;
    }
}

internal sealed class BomRemoveItemGateEvidenceProvider(
    IMaterialBomRepository bomRepository)
    : BomGateEvidenceProviderBase, ICommandTargetGateEvidenceProvider
{
    public string CommandType => CommandTypes.BomRemoveItem;

    public async ValueTask<CommandTargetGateEvidence> EvaluateAsync(
        CommandTargetGateRequest request,
        CancellationToken cancellationToken)
    {
        if (request.ExpectedVersion is null)
        {
            return Deny("ExpectedVersionRequired", "删除或停用 BOM 明细必须提供当前版本号。", "请刷新 BOM 详情后重试。");
        }

        BomRemoveItemPayload? payload;
        try
        {
            payload = JsonSerializer.Deserialize<BomRemoveItemPayload>(request.PayloadJson, JsonOptions);
        }
        catch (JsonException ex)
        {
            return Deny("InvalidBomPayload", ex.Message, "请检查请求参数格式后重试。");
        }

        if (payload is null || payload.ItemId == Guid.Empty)
        {
            return Deny("InvalidBomPayload", "BOM 明细标识不能为空。", "请选择有效的明细行。");
        }

        var current = await bomRepository.FindItemAsync(payload.ItemId, cancellationToken).ConfigureAwait(false);
        if (current is null)
        {
            return Deny("BomItemNotFound", "未找到指定的 BOM 成品明细，可能已被移除。", "请刷新 BOM 详情。");
        }

        if (current.Version != request.ExpectedVersion.Value)
        {
            return Deny("BomVersionConflict", "该 BOM 明细行已被其他操作员修改，版本已过期。", "请刷新 BOM 详情后再提交操作。");
        }

        if (!payload.PhysicalDelete && !current.IsEnabled)
        {
            return Deny(
                "BomItemAlreadyDisabled",
                $"成品明细「{current.FinishedMaterialCode}」已处于停用状态。",
                "如需彻底移除记录，请切换为彻底物理删除。");
        }

        return CommandTargetGateEvidence.NotRequired;
    }
}
