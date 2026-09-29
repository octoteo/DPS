using System.Text.Json;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Pallets;
using Domec.DPS.Domain.Pallets;

namespace Domec.DPS.Server.Security;

internal sealed class PalletDeleteGateEvidenceProvider(
    IPalletRepository repository)
    : ICommandTargetGateEvidenceProvider
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public string CommandType => CommandTypes.PalletDelete;

    public async ValueTask<CommandTargetGateEvidence> EvaluateAsync(
        CommandTargetGateRequest request,
        CancellationToken cancellationToken)
    {
        PalletDeleteIntent? payload;
        try
        {
            payload = JsonSerializer.Deserialize<PalletDeleteIntent>(request.PayloadJson, JsonOptions);
        }
        catch (JsonException exception)
        {
            return Deny("InvalidPalletPayload", exception.Message, "请提供有效的托盘标识。");
        }

        if (payload is null || payload.PalletId == Guid.Empty)
        {
            return Deny("InvalidPalletPayload", "palletId is required.", "请提供有效的托盘标识。");
        }

        if (request.ExpectedVersion is null)
        {
            return Deny(
                "ExpectedVersionRequired",
                "expectedVersion is required for Pallet delete.",
                "请刷新托盘列表后重新执行删除。");
        }

        var current = await repository.FindAsync(payload.PalletId, cancellationToken).ConfigureAwait(false);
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
                "该托盘资料已被其他操作更新，请刷新列表后重试。");
        }

        if (current.Status != PalletStatus.Inactive)
        {
            return Deny(
                "ActivePalletCannotBeDeleted",
                "Active pallet cannot be deleted; deactivate it first.",
                "启用状态的托盘不可直接删除，请先停用该托盘。");
        }

        var refCount = await repository.CountRuntimeReferencesAsync(current.Code, cancellationToken).ConfigureAwait(false);
        if (refCount > 0)
        {
            return Deny(
                "PalletReferencedByProduction",
                $"Pallet '{current.Code}' is referenced by {refCount} production runtime record(s).",
                "该托盘存在生产或周期引用记录，禁止删除，请保持停用状态。");
        }

        return CommandTargetGateEvidence.NotRequired;
    }

    private static CommandTargetGateEvidence Deny(string code, string reason, string recoveryHint) =>
        new(true, false, code, reason, recoveryHint);
}
