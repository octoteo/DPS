using Domec.DPS.Application.Runtime;
using Domec.DPS.Domain.Production;

namespace Domec.DPS.Application.Production;

public sealed record BoxFlowQuery(
    int Page,
    int PageSize,
    BoxFlowStage? Stage,
    string? Search);

public sealed record BoxFlowPage(
    IReadOnlyList<BoxFlow> Items,
    int Page,
    int PageSize,
    int Total);

/// <summary>
/// 只追加的检测异常/拒绝事件：QR 拒绝、身份重复、身份错配、孤儿完成证据。
/// 这些事实不属于任何 BoxFlow 聚合，但必须持久化并可追溯（INS-008/009）。
/// </summary>
public sealed record InspectionEvent(
    Guid Id,
    string Kind,
    long Seq,
    string? Barcode,
    string Code,
    string Detail,
    DateTimeOffset OccurredAt);

public static class InspectionEventKinds
{
    public const string QrTriggered = "QrTriggered";
    public const string QrRequestRejected = "QrRequestRejected";
    public const string QrReadFailed = "QrReadFailed";
    public const string QrIdentityDuplicate = "QrIdentityDuplicate";
    public const string ScaleIdentityMismatch = "ScaleIdentityMismatch";
    public const string OrphanScaleResult = "OrphanScaleResult";
    public const string OrphanCompletionEvidence = "OrphanCompletionEvidence";
    public const string RouteIdentityMismatch = "RouteIdentityMismatch";
    public const string RouteReadFailed = "RouteReadFailed";
    public const string OrphanRoutingEvidence = "OrphanRoutingEvidence";
}

public sealed record InspectionRejectionCommit(bool Committed, long ResultSeq);

/// <summary>Seq 幂等游标键。同一键内 Seq 单调推进，游标推进与业务事实同事务。</summary>
public static class InspectionSeqCursors
{
    public const string QrRequest = "qr-request";
    public const string ScaleRequest = "scale-request";
    public const string QrResult = "qr-result";
    public const string WeightResult = "weight-result";
    public const string DoneEvidence = "done-evidence";
    public const string RoutingRequest = "routing-request";
    public const string RoutingResult = "routing-result";
    public const string RoutingDone = "routing-done";
}

/// <summary>
/// S1 检测仓储端口。所有 Commit 方法各自构成一个原子事务：
/// Seq 游标推进、结果序号分配、业务事实与 Realtime Outbox 事件同事务落库。
/// </summary>
public interface IInspectionRepository
{
    ValueTask<BoxFlow?> FindBoxFlowAsync(string barcode, CancellationToken cancellationToken);

    ValueTask<BoxFlow?> FindFirstBoxFlowInStageAsync(BoxFlowStage stage, CancellationToken cancellationToken);

    ValueTask<BoxFlowPage> ReadBoxFlowsAsync(BoxFlowQuery query, CancellationToken cancellationToken);

    /// <summary>Seq 游标是否已越过该请求（重复请求检测，INS-001）。</summary>
    ValueTask<bool> IsSeqProcessedAsync(string cursorKey, long seq, CancellationToken cancellationToken);

    /// <summary>推进 QR 请求游标并登记触发事件；重复 Seq 返回 false，不产生第二个业务效果。</summary>
    ValueTask<bool> TryCommitQrTriggerAsync(long seq, RuntimeEventCursor cursor, CancellationToken cancellationToken);

    /// <summary>建立身份事实（INS-003）：box_flows 插入与 QR 结果序号分配同事务；重复身份抛出 IdentityDuplicate。</summary>
    ValueTask<long> CommitBoxFlowIdentityAsync(BoxFlow flow, RuntimeEventCursor cursor, CancellationToken cancellationToken);

    /// <summary>登记 QR 拒绝并分配回写结果序号；同一 Seq 的重复拒绝幂等。</summary>
    ValueTask<InspectionRejectionCommit> TryCommitQrRejectionAsync(
        InspectionEvent inspectionEvent, RuntimeEventCursor cursor, CancellationToken cancellationToken);

    /// <summary>推进称重请求游标并把流程推进到 Weighing；重复 Seq 返回 false。</summary>
    ValueTask<bool> TryCommitScaleRequestAsync(
        BoxFlow flow, long expectedVersion, long seq, RuntimeEventCursor cursor, CancellationToken cancellationToken);

    /// <summary>登记身份错配拒绝并分配称重结果序号；同一 Seq 幂等。</summary>
    ValueTask<InspectionRejectionCommit> TryCommitScaleRejectionAsync(
        InspectionEvent inspectionEvent, RuntimeEventCursor cursor, CancellationToken cancellationToken);

    /// <summary>提交重量证据与判定事实（Tx A），分配称重回写结果序号并持久化流程。</summary>
    ValueTask<long> CommitWeightResultAsync(
        BoxFlow flow, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken);

    /// <summary>消费 PLC 完成证据（INS-007）：推进 Done 游标，可选更新流程终态，可选登记孤儿证据事件。</summary>
    ValueTask<bool> TryCommitCompletionEvidenceAsync(
        BoxFlow? flow, long? expectedVersion, InspectionEvent? inspectionEvent, long seq, RuntimeEventCursor cursor, CancellationToken cancellationToken);

    /// <summary>推进 S2 到位游标并把流程推进到 Routing；重复 Seq 返回 false。</summary>
    ValueTask<bool> TryCommitRoutingRequestAsync(
        BoxFlow flow, long expectedVersion, long seq, RuntimeEventCursor cursor, CancellationToken cancellationToken);

    /// <summary>登记 S2 拒绝并分配回写结果序号；同一 Seq 幂等。</summary>
    ValueTask<InspectionRejectionCommit> TryCommitRoutingRejectionAsync(
        InspectionEvent inspectionEvent, RuntimeEventCursor cursor, CancellationToken cancellationToken);

    /// <summary>提交路由决策事实（Tx A），分配路由回写结果序号并持久化流程。</summary>
    ValueTask<long> CommitRouteDecisionAsync(
        BoxFlow flow, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken);

    /// <summary>消费 PLC 分流完成证据（RTE-005）：推进 RoutingDone 游标，可选更新流程终态。</summary>
    ValueTask<bool> TryCommitRoutingCompletionAsync(
        BoxFlow? flow, long? expectedVersion, InspectionEvent? inspectionEvent, long seq, RuntimeEventCursor cursor, CancellationToken cancellationToken);
}

/// <summary>
/// 版本化重量判定策略端口（SITE-001）。未配置时返回 null，判定引擎 fail-closed。
/// </summary>
public interface IWeightJudgmentPolicyProvider
{
    ValueTask<WeightPolicyV1?> GetPolicyAsync(CancellationToken cancellationToken);
}

/// <summary>
/// 版本化 S2 路由策略端口（SITE-005）。未配置时返回 null，路由判定 fail-closed。
/// </summary>
public interface IRoutingPolicyProvider
{
    ValueTask<RoutingPolicyV1?> GetPolicyAsync(CancellationToken cancellationToken);
}
