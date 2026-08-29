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

    ValueTask<IReadOnlyList<RecoveryCase>> ReadOpenCasesAsync(CancellationToken cancellationToken);

    ValueTask<RecoveryCasePage> ReadCasesAsync(RecoveryCaseQuery query, CancellationToken cancellationToken);

    ValueTask CreateCaseAsync(RecoveryCase recoveryCase, RuntimeEventCursor cursor, CancellationToken cancellationToken);

    ValueTask UpdateCaseAsync(
        RecoveryCase recoveryCase, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken);

    ValueTask<IReadOnlyList<PickTask>> ReadUnknownPickTasksAsync(CancellationToken cancellationToken);

    ValueTask<IReadOnlyList<PlaceTask>> ReadUnknownPlaceTasksAsync(CancellationToken cancellationToken);

    ValueTask<IReadOnlyList<BoxFlow>> ReadStalledBoxFlowsAsync(CancellationToken cancellationToken);
}

public sealed record RecoveryCasePage(
    IReadOnlyList<RecoveryCase> Items,
    int Page,
    int PageSize,
    int Total);
