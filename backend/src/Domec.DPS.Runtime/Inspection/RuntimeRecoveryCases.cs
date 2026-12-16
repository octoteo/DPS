using Domec.DPS.Application.Production;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Domain.Production;

namespace Domec.DPS.Runtime.Inspection;

/// <summary>
/// 运行期与启动对账共用的恢复工单建案规则：
/// 同一目标已存在 Open 工单时绝不重复建案，避免操作员看到重复入口。
/// 建案只登记待核实事实，禁止自动产生对账结论。
/// </summary>
internal static class RuntimeRecoveryCases
{
    public static async ValueTask<RecoveryCase?> EnsureOpenCaseAsync(
        IRecoveryRepository recoveryRepository,
        RecoveryTargetKind targetKind,
        string targetId,
        string? barcode,
        RecoveryReason reason,
        string detail,
        RuntimeEventCursor cursor,
        CancellationToken cancellationToken)
    {
        var existing = await recoveryRepository
            .FindOpenCaseForTargetAsync(targetKind, targetId, cancellationToken)
            .ConfigureAwait(false);
        if (existing is not null)
        {
            return existing;
        }
        var recoveryCase = RecoveryCase.Open(
            Guid.NewGuid(), targetKind, targetId, barcode, reason, detail, DateTimeOffset.UtcNow);
        await recoveryRepository.CreateCaseAsync(recoveryCase, cursor, cancellationToken).ConfigureAwait(false);
        return recoveryCase;
    }
}
