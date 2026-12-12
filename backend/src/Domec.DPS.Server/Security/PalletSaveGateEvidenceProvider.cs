using System.Text.Json;
using System.Text.Json.Serialization;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Dicts;
using Domec.DPS.Application.Pallets;
using Domec.DPS.Domain.Common;
using Domec.DPS.Domain.Pallets;

namespace Domec.DPS.Server.Security;

internal sealed class PalletSaveGateEvidenceProvider(
    IPalletRepository repository,
    IDictStore dictStore)
    : ICommandTargetGateEvidenceProvider
{
    private static readonly JsonSerializerOptions JsonOptions = CreateJsonOptions();

    public string CommandType => CommandTypes.PalletSave;

    public async ValueTask<CommandTargetGateEvidence> EvaluateAsync(
        CommandTargetGateRequest request,
        CancellationToken cancellationToken)
    {
        PalletSaveIntent? payload;
        try
        {
            payload = JsonSerializer.Deserialize<PalletSaveIntent>(request.PayloadJson, JsonOptions);
        }
        catch (JsonException exception)
        {
            return Deny("InvalidPalletPayload", exception.Message, "请修正托盘资料字段后重新提交。");
        }

        if (payload is null)
        {
            return Deny("InvalidPalletPayload", "Pallet payload is required.", "请提供完整的托盘资料内容。");
        }

        string normalizedCode;
        try
        {
            normalizedCode = Pallet.NormalizeCode(payload.Code);
        }
        catch (DomainRuleException exception)
        {
            return Deny(exception.Code, exception.Message, "请修正托盘编码格式后重新提交。");
        }

        var normalizedArea = payload.Area?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(normalizedArea) || normalizedArea.Length > 32)
        {
            return Deny("InvalidPalletArea", "PalletArea must contain 1..32 characters.", "请选择有效的所属区域。");
        }

        var areaRecord = await dictStore.FindDataByValueAsync("PalletArea", normalizedArea, cancellationToken)
            .ConfigureAwait(false);
        if (areaRecord is null)
        {
            return Deny(
                "InvalidPalletArea",
                $"Pallet area '{normalizedArea}' does not exist in PalletArea dictionary.",
                "请选择已在数据字典中配置的所属区域。");
        }

        var sameCode = await repository.FindByCodeAsync(normalizedCode, cancellationToken).ConfigureAwait(false);
        if (sameCode is not null && sameCode.Id != payload.PalletId)
        {
            return Deny(
                "DuplicatePalletCode",
                $"PalletCode '{normalizedCode}' already exists.",
                "该托盘编码已存在，请使用唯一编码或编辑现有托盘。");
        }

        if (payload.PalletId is null)
        {
            if (request.ExpectedVersion is not null)
            {
                return Deny(
                    "PalletCreateVersionNotAllowed",
                    "expectedVersion must be omitted for create.",
                    "新建托盘无需携带预期版本，请刷新页面后重试。");
            }

            if (!areaRecord.IsEnabled)
            {
                return Deny(
                    "InvalidPalletArea",
                    $"Pallet area '{normalizedArea}' is disabled and cannot be used for creating a pallet.",
                    "所选所属区域已停用，请选择启用状态的区域。");
            }

            try
            {
                _ = Pallet.Create(
                    Guid.NewGuid(),
                    payload.Code,
                    payload.Name,
                    normalizedArea,
                    payload.Status,
                    payload.LengthMm,
                    payload.WidthMm,
                    payload.HeightMm,
                    payload.MaxLoadKg,
                    payload.MaxStackHeightMm,
                    payload.Notes,
                    DateTimeOffset.UnixEpoch);
            }
            catch (DomainRuleException exception)
            {
                return Deny(exception.Code, exception.Message, "请修正托盘资料字段后重新提交。");
            }

            return CommandTargetGateEvidence.NotRequired;
        }

        if (request.ExpectedVersion is null)
        {
            return Deny(
                "ExpectedVersionRequired",
                "expectedVersion is required for Pallet update.",
                "请刷新托盘列表获取最新数据后再保存。");
        }

        var current = await repository.FindAsync(payload.PalletId.Value, cancellationToken).ConfigureAwait(false);
        if (current is null)
        {
            return Deny(
                "PalletNotFound",
                $"Pallet '{payload.PalletId}' was not found.",
                "当前托盘记录不存在或已被删除，请刷新列表。");
        }

        if (current.Version != request.ExpectedVersion.Value)
        {
            return Deny(
                "PalletVersionConflict",
                $"Expected version {request.ExpectedVersion.Value}, but current version is {current.Version}.",
                "该托盘资料已被其他操作更新，请刷新列表后重新编辑。");
        }

        var areaChanged = !string.Equals(current.Area, normalizedArea, StringComparison.Ordinal);
        if (!areaRecord.IsEnabled && (areaChanged || payload.Status == PalletStatus.Active))
        {
            return Deny(
                "InvalidPalletArea",
                $"Pallet area '{normalizedArea}' is disabled and cannot be used for active or area-changed pallets.",
                "当前所属区域已停用，无法启用托盘或切换至已停用区域。");
        }

        try
        {
            current.Update(
                payload.Code,
                payload.Name,
                normalizedArea,
                payload.Status,
                payload.LengthMm,
                payload.WidthMm,
                payload.HeightMm,
                payload.MaxLoadKg,
                payload.MaxStackHeightMm,
                payload.Notes,
                DateTimeOffset.UnixEpoch);
        }
        catch (DomainRuleException exception)
        {
            return Deny(exception.Code, exception.Message, "请修正托盘资料字段后重新提交。");
        }

        return CommandTargetGateEvidence.NotRequired;
    }

    private static CommandTargetGateEvidence Deny(string code, string reason, string recoveryHint) =>
        new(true, false, code, reason, recoveryHint);

    private static JsonSerializerOptions CreateJsonOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        options.Converters.Add(new JsonStringEnumConverter());
        return options;
    }
}
