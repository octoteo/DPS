using System.Text.Json;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Dicts;
using Domec.DPS.Contracts.System;

namespace Domec.DPS.Server.Security;

/// <summary>
/// DictType.Save 门禁证据提供者：
/// 校验 Code/Name 格式、新增/更新预期版本乐观锁、防 ABA 实例 GUID 校验。
/// </summary>
internal sealed class DictTypeSaveGateEvidenceProvider(IDictStore dictStore) : ICommandTargetGateEvidenceProvider
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public string CommandType => CommandTypes.DictTypeSave;

    public async ValueTask<CommandTargetGateEvidence> EvaluateAsync(
        CommandTargetGateRequest request,
        CancellationToken cancellationToken)
    {
        DictTypeSavePayload? payload;
        try
        {
            payload = JsonSerializer.Deserialize<DictTypeSavePayload>(request.PayloadJson, JsonOptions);
        }
        catch (JsonException exception)
        {
            return Deny("InvalidDictPayload", exception.Message);
        }

        if (payload is null ||
            string.IsNullOrWhiteSpace(payload.Code) ||
            string.IsNullOrWhiteSpace(payload.Name))
        {
            return Deny("InvalidDictPayload", "Code and Name are required.");
        }

        if (payload.Code.Length > 64 || !IsValidCode(payload.Code))
        {
            return Deny("InvalidDictPayload", "Code must be an alphanumeric identifier up to 64 characters.");
        }

        var existing = await dictStore.FindTypeAsync(payload.Code, cancellationToken).ConfigureAwait(false);
        if (existing is null)
        {
            if (request.ExpectedVersion is not null)
            {
                return Deny(
                    "DictTypeNotFound",
                    $"Dict type '{payload.Code}' was not found; omit expectedVersion to create it.");
            }
            return CommandTargetGateEvidence.NotRequired;
        }

        if (request.ExpectedVersion is null)
        {
            return Deny(
                "ExpectedVersionRequired",
                $"expectedVersion is required to update Dict type '{payload.Code}'.");
        }

        if (existing.Version != request.ExpectedVersion.Value)
        {
            return Deny(
                "DictTypeVersionConflict",
                $"Expected Dict type version {request.ExpectedVersion.Value}, but current version is {existing.Version}.");
        }

        if (payload.TypeInstanceId.HasValue &&
            payload.TypeInstanceId.Value != Guid.Empty &&
            payload.TypeInstanceId.Value != existing.TypeInstanceId)
        {
            return Deny(
                "TypeInstanceMismatch",
                $"Provided TypeInstanceId '{payload.TypeInstanceId}' does not match existing instance '{existing.TypeInstanceId}'.");
        }

        return CommandTargetGateEvidence.NotRequired;
    }

    private static bool IsValidCode(string code) =>
        code.All(character => char.IsAsciiLetterOrDigit(character) || character is '_' or '-');

    private static CommandTargetGateEvidence Deny(string code, string reason) => new(
        GoodFreshDeviceEvidence: true,
        TargetStateEvidence: false,
        Code: code,
        DisabledReason: reason,
        RecoveryHint: "Reload the dict projection and submit a new CommandId.");
}

/// <summary>
/// DictType.Delete 门禁证据提供者：
/// 强校验字典类型存在性、预期版本、防 ABA 实例 GUID、系统内置类型保护。
/// </summary>
internal sealed class DictTypeDeleteGateEvidenceProvider(IDictStore dictStore) : ICommandTargetGateEvidenceProvider
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public string CommandType => CommandTypes.DictTypeDelete;

    public async ValueTask<CommandTargetGateEvidence> EvaluateAsync(
        CommandTargetGateRequest request,
        CancellationToken cancellationToken)
    {
        DictTypeDeletePayload? payload;
        try
        {
            payload = JsonSerializer.Deserialize<DictTypeDeletePayload>(request.PayloadJson, JsonOptions);
        }
        catch (JsonException exception)
        {
            return Deny("InvalidDictPayload", exception.Message);
        }

        if (payload is null || string.IsNullOrWhiteSpace(payload.Code) || payload.TypeInstanceId == Guid.Empty)
        {
            return Deny("InvalidDictPayload", "Code and TypeInstanceId are required.");
        }

        var existing = await dictStore.FindTypeAsync(payload.Code, cancellationToken).ConfigureAwait(false);
        if (existing is null)
        {
            return Deny("DictTypeNotFound", $"Dict type '{payload.Code}' was not found.");
        }

        if (request.ExpectedVersion is null)
        {
            return Deny("ExpectedVersionRequired", $"expectedVersion is required to delete Dict type '{payload.Code}'.");
        }

        if (existing.Version != request.ExpectedVersion.Value)
        {
            return Deny(
                "DictTypeVersionConflict",
                $"Expected Dict type version {request.ExpectedVersion.Value}, but current version is {existing.Version}.");
        }

        if (payload.TypeInstanceId != existing.TypeInstanceId)
        {
            return Deny(
                "TypeInstanceMismatch",
                $"Provided TypeInstanceId '{payload.TypeInstanceId}' does not match existing instance '{existing.TypeInstanceId}'.");
        }

        if (existing.IsSystem)
        {
            return Deny("SystemDictTypeCannotBeDeleted", $"Built-in Dict type '{payload.Code}' cannot be deleted.");
        }

        return CommandTargetGateEvidence.NotRequired;
    }

    private static CommandTargetGateEvidence Deny(string code, string reason) => new(
        GoodFreshDeviceEvidence: true,
        TargetStateEvidence: false,
        Code: code,
        DisabledReason: reason,
        RecoveryHint: "Reload the dict projection and submit a new CommandId.");
}

/// <summary>
/// DictData.Save 门禁证据提供者：
/// 校验所属类型存在性与 TypeInstanceId 一致性；
/// 封闭枚举类型（is_closed）禁止新增明细；核心项（is_core）禁止停用；
/// 计量单位 Value 长度限制；乐观锁 ExpectedVersion。
/// </summary>
internal sealed class DictDataSaveGateEvidenceProvider(IDictStore dictStore) : ICommandTargetGateEvidenceProvider
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public string CommandType => CommandTypes.DictDataSave;

    public async ValueTask<CommandTargetGateEvidence> EvaluateAsync(
        CommandTargetGateRequest request,
        CancellationToken cancellationToken)
    {
        DictDataSavePayload? payload;
        try
        {
            payload = JsonSerializer.Deserialize<DictDataSavePayload>(request.PayloadJson, JsonOptions);
        }
        catch (JsonException exception)
        {
            return Deny("InvalidDictPayload", exception.Message);
        }

        if (payload is null ||
            string.IsNullOrWhiteSpace(payload.TypeCode) ||
            payload.TypeInstanceId == Guid.Empty ||
            string.IsNullOrWhiteSpace(payload.Label) ||
            string.IsNullOrWhiteSpace(payload.Value))
        {
            return Deny("InvalidDictPayload", "TypeCode, TypeInstanceId, Label and Value are required.");
        }

        if (string.Equals(payload.TypeCode, "UnitOfMeasure", StringComparison.OrdinalIgnoreCase) &&
            payload.Value.Length > 16)
        {
            return Deny("InvalidDictPayload", "UnitOfMeasure value must not exceed 16 characters.");
        }

        var type = await dictStore.FindTypeAsync(payload.TypeCode, cancellationToken).ConfigureAwait(false);
        if (type is null)
        {
            return Deny("DictTypeNotFound", $"Dict type '{payload.TypeCode}' was not found.");
        }

        if (type.TypeInstanceId != payload.TypeInstanceId)
        {
            return Deny(
                "TypeInstanceMismatch",
                $"Provided TypeInstanceId '{payload.TypeInstanceId}' does not match existing type instance '{type.TypeInstanceId}'.");
        }

        DictDataRecord? existingData = null;
        if (payload.Id.HasValue && payload.Id.Value != Guid.Empty)
        {
            existingData = await dictStore.FindDataAsync(payload.Id.Value, cancellationToken).ConfigureAwait(false);
        }
        if (existingData is null)
        {
            existingData = await dictStore.FindDataByValueAsync(payload.TypeCode, payload.Value, cancellationToken).ConfigureAwait(false);
        }

        if (existingData is null)
        {
            // 新增项
            if (type.IsClosed)
            {
                return Deny("DictTypeIsClosed", $"Dict type '{payload.TypeCode}' is closed; adding new items is prohibited.");
            }

            if (request.ExpectedVersion is not null)
            {
                return Deny("DictDataNotFound", $"Dict item was not found; omit expectedVersion to create it.");
            }

            return CommandTargetGateEvidence.NotRequired;
        }

        // 更新项
        if (request.ExpectedVersion is null)
        {
            return Deny("ExpectedVersionRequired", $"expectedVersion is required to update Dict item '{payload.Value}'.");
        }

        if (existingData.Version != request.ExpectedVersion.Value)
        {
            return Deny(
                "DictDataVersionConflict",
                $"Expected Dict item version {request.ExpectedVersion.Value}, but current version is {existingData.Version}.");
        }

        if (existingData.IsCore && !payload.IsEnabled)
        {
            return Deny("CoreDictItemCannotBeDisabled", $"Core dict item '{payload.Value}' cannot be disabled.");
        }

        return CommandTargetGateEvidence.NotRequired;
    }

    private static CommandTargetGateEvidence Deny(string code, string reason) => new(
        GoodFreshDeviceEvidence: true,
        TargetStateEvidence: false,
        Code: code,
        DisabledReason: reason,
        RecoveryHint: "Reload the dict projection and submit a new CommandId.");
}

/// <summary>
/// DictData.Delete 门禁证据提供者：
/// 校验所属类型存在性、TypeInstanceId 一致性、封闭类型禁止删除明细；
/// 系统内置项保护；计量单位物料引用检查；乐观锁 ExpectedVersion。
/// </summary>
internal sealed class DictDataDeleteGateEvidenceProvider(IDictStore dictStore) : ICommandTargetGateEvidenceProvider
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public string CommandType => CommandTypes.DictDataDelete;

    public async ValueTask<CommandTargetGateEvidence> EvaluateAsync(
        CommandTargetGateRequest request,
        CancellationToken cancellationToken)
    {
        DictDataDeletePayload? payload;
        try
        {
            payload = JsonSerializer.Deserialize<DictDataDeletePayload>(request.PayloadJson, JsonOptions);
        }
        catch (JsonException exception)
        {
            return Deny("InvalidDictPayload", exception.Message);
        }

        if (payload is null ||
            string.IsNullOrWhiteSpace(payload.TypeCode) ||
            payload.TypeInstanceId == Guid.Empty ||
            payload.Id == Guid.Empty)
        {
            return Deny("InvalidDictPayload", "Id, TypeCode and TypeInstanceId are required.");
        }

        var type = await dictStore.FindTypeAsync(payload.TypeCode, cancellationToken).ConfigureAwait(false);
        if (type is null)
        {
            return Deny("DictTypeNotFound", $"Dict type '{payload.TypeCode}' was not found.");
        }

        if (type.TypeInstanceId != payload.TypeInstanceId)
        {
            return Deny(
                "TypeInstanceMismatch",
                $"Provided TypeInstanceId '{payload.TypeInstanceId}' does not match existing type instance '{type.TypeInstanceId}'.");
        }

        if (type.IsClosed)
        {
            return Deny("DictTypeIsClosed", $"Dict type '{payload.TypeCode}' is closed; deleting items is prohibited.");
        }

        var existingData = await dictStore.FindDataAsync(payload.Id, cancellationToken).ConfigureAwait(false);
        if (existingData is null && !string.IsNullOrWhiteSpace(payload.Value))
        {
            existingData = await dictStore.FindDataByValueAsync(payload.TypeCode, payload.Value, cancellationToken).ConfigureAwait(false);
        }

        if (existingData is null)
        {
            return Deny("DictDataNotFound", $"Dict item was not found.");
        }

        if (request.ExpectedVersion is null)
        {
            return Deny("ExpectedVersionRequired", $"expectedVersion is required to delete Dict item.");
        }

        if (existingData.Version != request.ExpectedVersion.Value)
        {
            return Deny(
                "DictDataVersionConflict",
                $"Expected Dict item version {request.ExpectedVersion.Value}, but current version is {existingData.Version}.");
        }

        if (existingData.IsSystem)
        {
            return Deny("SystemDictItemCannotBeDeleted", $"Built-in Dict item '{existingData.Value}' cannot be deleted.");
        }

        if (string.Equals(payload.TypeCode, "UnitOfMeasure", StringComparison.OrdinalIgnoreCase))
        {
            var refCount = await dictStore.CountMaterialReferencesAsync(existingData.Value, cancellationToken).ConfigureAwait(false);
            if (refCount > 0)
            {
                return Deny(
                    "DictItemReferencedByMaterial",
                    $"Cannot delete unit of measure '{existingData.Value}' because it is referenced by {refCount} material(s).");
            }
        }

        if (string.Equals(payload.TypeCode, "PalletArea", StringComparison.OrdinalIgnoreCase))
        {
            var refCount = await dictStore.CountPalletAreaReferencesAsync(existingData.Value, cancellationToken).ConfigureAwait(false);
            if (refCount > 0)
            {
                return Deny(
                    "DictItemReferencedByPallet",
                    $"Cannot delete pallet area '{existingData.Value}' because it is referenced by {refCount} pallet(s).");
            }
        }

        return CommandTargetGateEvidence.NotRequired;
    }

    private static CommandTargetGateEvidence Deny(string code, string reason) => new(
        GoodFreshDeviceEvidence: true,
        TargetStateEvidence: false,
        Code: code,
        DisabledReason: reason,
        RecoveryHint: "Reload the dict projection and submit a new CommandId.");
}
