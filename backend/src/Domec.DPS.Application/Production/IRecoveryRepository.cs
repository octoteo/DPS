using Domec.DPS.Application.Runtime;
using Domec.DPS.Domain.Production;

namespace Domec.DPS.Application.Production;

public sealed record RecoveryResolveTaskIntent(
    Guid CaseId,
    string Verdict,
    string? PalletStationId = null,
    int? GlobalSequence = null);

public sealed record RecoveryCaseQuery(
    int Page,
    int PageSize,
    string? Status,
    string? Search);

/// <summary>
/// 恢复案例仓储端口。Open 案例的创建幂等：同一目标同因不存在 Open 案例时才创建。
/// </summary>
public interface IRecoveryRepository
{
    ValueTask<RecoveryCase?> FindCaseAsync(Guid caseId, CancellationToken cancellationToken);

    ValueTask<RecoveryCase?> FindOpenCaseForTargetAsync(
        RecoveryTargetKind targetKind, string targetId, RecoveryReason reason, CancellationToken cancellationToken);

    /// <summary>按目标类型与目标 ID 检索处于 Open 状态的案例（用于防重复建案）。</summary>
    ValueTask<RecoveryCase?> FindOpenCaseForTargetAsync(
        RecoveryTargetKind targetKind, string targetId, CancellationToken cancellationToken) =>
        ValueTask.FromResult<RecoveryCase?>(null);

    ValueTask<IReadOnlyList<RecoveryCase>> ReadOpenCasesAsync(CancellationToken cancellationToken);

    ValueTask<RecoveryCasePage> ReadCasesAsync(RecoveryCaseQuery query, CancellationToken cancellationToken);

    ValueTask CreateCaseAsync(RecoveryCase recoveryCase, RuntimeEventCursor cursor, CancellationToken cancellationToken);

    ValueTask UpdateCaseAsync(
        RecoveryCase recoveryCase, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken);

    ValueTask<IReadOnlyList<PickTask>> ReadUnknownPickTasksAsync(CancellationToken cancellationToken);

    ValueTask<IReadOnlyList<PlaceTask>> ReadUnknownPlaceTasksAsync(CancellationToken cancellationToken);

    /// <summary>读取断电前处于活动状态（Submitted/Executing）的残留抓取任务。</summary>
    ValueTask<IReadOnlyList<PickTask>> ReadActivePickTasksAsync(CancellationToken cancellationToken) =>
        ValueTask.FromResult<IReadOnlyList<PickTask>>([]);

    /// <summary>读取断电前处于活动状态（Submitted/Executing）的残留放箱任务。</summary>
    ValueTask<IReadOnlyList<PlaceTask>> ReadActivePlaceTasksAsync(CancellationToken cancellationToken) =>
        ValueTask.FromResult<IReadOnlyList<PlaceTask>>([]);

    ValueTask<IReadOnlyList<BarcodeLabel>> ReadStalledBarcodeLabelsAsync(CancellationToken cancellationToken);
}

public sealed record RecoveryCasePage(
    IReadOnlyList<RecoveryCase> Items,
    int Page,
    int PageSize,
    int Total);
