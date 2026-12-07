using Domec.DPS.Application.Runtime;
using Domec.DPS.Domain.Production;

namespace Domec.DPS.Application.Production;

public sealed record BarcodeLabelQuery(
    int Page,
    int PageSize,
    string? Keyword = null,
    LabelSource? Source = null,
    string? BindingStatus = null,
    LabelStatus? Status = null,
    string? WorkOrderCode = null,
    LinePassStage? LineStage = null);

public sealed record BarcodeLabelPage(
    IReadOnlyList<BarcodeLabel> Items,
    int Page,
    int PageSize,
    int Total,
    int PendingBindingCount,
    int BoundCount,
    int InProgressCount);

public sealed record BarcodeLabelImportEntry(
    string Barcode,
    string? WorkOrderCode = null,
    string? FinishedMaterialCode = null,
    string? FinishedMaterialName = null,
    decimal? GrossWeightKg = null,
    decimal? NetWeightKg = null,
    decimal? MeasuredWeightKg = null,
    DateTimeOffset? ProducedAt = null,
    string? Remark = null);

public sealed record BarcodeLabelBatchUpsertResult(
    int CreatedCount,
    int UpdatedCount,
    int SkippedCount,
    IReadOnlyList<string> SkippedReasons);

public sealed record BarcodeLabelBatchRemoveResult(
    int SoftVoidedCount,
    int PhysicalDeletedCount);

/// <summary>
/// 只追加的检测异常/拒绝事件：QR 拒绝、身份重复、身份错配、孤儿完成证据。
/// 这些事实不属于任何 BarcodeLabel 聚合，但必须持久化并可追溯（INS-008/009）。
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
    public const string PickIdentityMismatch = "PickIdentityMismatch";
    public const string RobotBusy = "RobotBusy";
    public const string OrphanRobotAccepted = "OrphanRobotAccepted";
    public const string OrphanRobotDone = "OrphanRobotDone";
    public const string PickFailed = "PickFailed";
    public const string PlaceFailed = "PlaceFailed";
    public const string PlaceTargetUnavailable = "PlaceTargetUnavailable";
}

public sealed record InspectionRejectionCommit(bool Committed, long ResultSeq);

/// <summary>读取输送线已受理的边沿和已完成的结果回写。</summary>
public interface IConveyorCheckpointReader
{
    ValueTask<IReadOnlyList<ConveyorCheckpoint>> ReadAsync(CancellationToken cancellationToken);
    ValueTask<bool> HasWritebackAsync(Guid requestId, Guid resultId, string intentType, CancellationToken cancellationToken);
}

public sealed record ConveyorCheckpoint(string Point, long Seq, bool High);

/// <summary>Seq 幂等游标键。同一键内 Seq 单调推进，游标推进与业务事实同事务。</summary>
public static class InspectionSeqCursors
{
    public const string QrRequest = "qr-request";
    public const string ScaleRequest = "scale-request";
    public const string QrResult = "qr-result";
    public const string WeightResult = "weight-result";
    public static string QrScanFor(string barcode) => $"qr-scan/{barcode}";
    public static string ScaleRequestFor(string barcode) => $"scale-request/{barcode}";
    public const string DoneEvidence = "done-evidence";
    public const string RoutingRequest = "routing-request";
    public const string RoutingResult = "routing-result";
    public const string RoutingDone = "routing-done";
    public const string PickRequest = "pick-request";
    public const string PickAccepted = "pick-accepted";
    public const string PickDone = "pick-done";
    public const string PlaceAccepted = "place-accepted";
    public const string PlaceDone = "place-done";
}

/// <summary>
/// 条码标签与 S1/S2 产线过站仓储端口。
/// </summary>
public interface IInspectionRepository
{
    ValueTask<BarcodeLabel?> FindBarcodeLabelAsync(string barcode, CancellationToken cancellationToken);

    ValueTask<BarcodeLabel?> FindFirstBarcodeLabelInStageAsync(LinePassStage stage, CancellationToken cancellationToken);

    ValueTask<BarcodeLabel?> FindMatchingBarcodeLabelForCompletionAsync(
        string? barcode,
        WeightVerdict? physicalVerdict,
        CancellationToken cancellationToken) =>
        FindFirstBarcodeLabelInStageAsync(LinePassStage.Judged, cancellationToken);

    ValueTask<BarcodeLabel?> FindMatchingBarcodeLabelForRoutingCompletionAsync(
        string? barcode,
        PalletRoute? physicalRoute,
        CancellationToken cancellationToken) =>
        FindFirstBarcodeLabelInStageAsync(LinePassStage.RouteCommitted, cancellationToken);

    ValueTask<BarcodeLabelPage> ReadBarcodeLabelsAsync(BarcodeLabelQuery query, CancellationToken cancellationToken);

    /// <summary>在途产线过站标签查询：读取当前处于产线作业中的标签。</summary>
    ValueTask<IReadOnlyList<BarcodeLabel>> ReadInFlightBarcodeLabelsAsync(CancellationToken cancellationToken);

    /// <summary>Seq 游标是否已越过该请求（重复请求检测，INS-001）。</summary>
    ValueTask<bool> IsSeqProcessedAsync(string cursorKey, long seq, CancellationToken cancellationToken);

    /// <summary>推进 QR 请求游标并登记触发事件；重复 Seq 返回 false。</summary>
    ValueTask<bool> TryCommitQrTriggerAsync(long seq, RuntimeEventCursor cursor, CancellationToken cancellationToken);

    /// <summary>建立/激活扫码身份事实（INS-003）。</summary>
    ValueTask<long> CommitBarcodeLabelIdentityAsync(
        BarcodeLabel label,
        long? expectedExistingVersion,
        RuntimeEventCursor cursor,
        CancellationToken cancellationToken);

    ValueTask<long> CommitScanIdentityAsync(
        BarcodeLabel label, long? expectedExistingVersion, long seq, RuntimeEventCursor cursor, CancellationToken cancellationToken) =>
        CommitBarcodeLabelIdentityAsync(label, expectedExistingVersion, cursor, cancellationToken);

    /// <summary>批量新增或覆盖待上机标签（Excel 导入 / MES 同步）。</summary>
    ValueTask<BarcodeLabelBatchUpsertResult> BatchUpsertBarcodeLabelsAsync(
        IReadOnlyList<BarcodeLabel> toInsert,
        IReadOnlyList<(BarcodeLabel Label, long ExpectedVersion)> toUpdate,
        RuntimeEventCursor cursor,
        CancellationToken cancellationToken) =>
        throw new NotImplementedException();

    /// <summary>登记 QR 拒绝并分配回写结果序号；同一 Seq 的重复拒绝幂等。</summary>
    ValueTask<InspectionRejectionCommit> TryCommitQrRejectionAsync(
        InspectionEvent inspectionEvent, RuntimeEventCursor cursor, CancellationToken cancellationToken);

    /// <summary>推进称重请求游标并把流程推进到 Weighing；重复 Seq 返回 false。</summary>
    ValueTask<bool> TryCommitScaleRequestAsync(
        BarcodeLabel label, long expectedVersion, long seq, RuntimeEventCursor cursor, CancellationToken cancellationToken);

    /// <summary>登记身份错配拒绝并分配称重结果序号；同一 Seq 幂等。</summary>
    ValueTask<InspectionRejectionCommit> TryCommitScaleRejectionAsync(
        InspectionEvent inspectionEvent, RuntimeEventCursor cursor, CancellationToken cancellationToken);

    /// <summary>提交重量证据与判定事实（Tx A），分配称重回写结果序号并持久化标签。</summary>
    ValueTask<long> CommitWeightResultAsync(
        BarcodeLabel label, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken);

    /// <summary>消费 PLC 完成证据（INS-007）。</summary>
    ValueTask<bool> TryCommitCompletionEvidenceAsync(
        BarcodeLabel? label, long? expectedVersion, InspectionEvent? inspectionEvent, long seq, RuntimeEventCursor cursor, CancellationToken cancellationToken);

    /// <summary>推进 S2 到位游标并把流程推进到 Routing；重复 Seq 返回 false。</summary>
    ValueTask<bool> TryCommitRoutingRequestAsync(
        BarcodeLabel label, long expectedVersion, long seq, RuntimeEventCursor cursor, CancellationToken cancellationToken);

    /// <summary>登记 S2 拒绝并分配回写结果序号；同一 Seq 幂等。</summary>
    ValueTask<InspectionRejectionCommit> TryCommitRoutingRejectionAsync(
        InspectionEvent inspectionEvent, RuntimeEventCursor cursor, CancellationToken cancellationToken);

    /// <summary>提交路由决策事实（Tx A），分配路由回写结果序号并持久化标签。</summary>
    ValueTask<long> CommitRouteDecisionAsync(
        BarcodeLabel label, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken);

    /// <summary>消费 PLC 分流完成证据（RTE-005）。</summary>
    ValueTask<bool> TryCommitRoutingCompletionAsync(
        BarcodeLabel? label, long? expectedVersion, InspectionEvent? inspectionEvent, long seq, RuntimeEventCursor cursor, CancellationToken cancellationToken);

    /// <summary>创建 Pick 任务并推进 PickRequest 游标（PLZ-001/002）。</summary>
    ValueTask<long> TryCommitPickRequestAsync(
        PickTask task, BarcodeLabel label, long expectedLabelVersion, long seq, RuntimeEventCursor cursor, CancellationToken cancellationToken);

    ValueTask<PickTask?> FindPickTaskAsync(Guid taskId, CancellationToken cancellationToken);

    ValueTask<IReadOnlyList<PickTask>> ReadPickTasksByBarcodeAsync(string barcode, CancellationToken cancellationToken);

    ValueTask<IReadOnlyList<PlaceTask>> ReadPlaceTasksByBarcodeAsync(string barcode, CancellationToken cancellationToken);

    ValueTask<bool> HasUnfinishedTaskForRobotAsync(string robotId, CancellationToken cancellationToken);

    ValueTask<PickTask?> FindActivePickTaskForRobotAsync(string robotId, CancellationToken cancellationToken);

    ValueTask UpdatePickTaskAsync(PickTask task, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken);

    ValueTask<BarcodeLabel> UpdateBarcodeLabelSimpleAsync(BarcodeLabel label, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken);

    ValueTask<long> TryCommitPlaceTaskAsync(
        PlaceTask task, BarcodeLabel label, long expectedLabelVersion, long seq, RuntimeEventCursor cursor, CancellationToken cancellationToken,
        PlaceTaskCycleStart? cycleStart = null);

    ValueTask<PlaceTask?> FindPlaceTaskAsync(Guid taskId, CancellationToken cancellationToken);

    ValueTask<PlaceTask?> FindActivePlaceTaskForRobotAsync(string robotId, CancellationToken cancellationToken);

    ValueTask UpdatePlaceTaskAsync(PlaceTask task, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken);

    /// <summary>彻底物理删除条码标签记录（生产运维/误建档清理）。</summary>
    ValueTask<bool> DeleteBarcodeLabelPermanentlyAsync(
        string barcode,
        RuntimeEventCursor cursor,
        CancellationToken cancellationToken) => ValueTask.FromResult(false);

    /// <summary>批量软删除（作废）或物理删除条码标签记录。</summary>
    async ValueTask<BarcodeLabelBatchRemoveResult> BatchRemoveBarcodeLabelsAsync(
        IReadOnlyList<(BarcodeLabel Label, long ExpectedVersion)> toSoftVoid,
        IReadOnlyList<string> toPhysicalDelete,
        RuntimeEventCursor cursor,
        CancellationToken cancellationToken)
    {
        foreach (var (label, expectedVersion) in toSoftVoid)
        {
            await UpdateBarcodeLabelSimpleAsync(label, expectedVersion, cursor, cancellationToken).ConfigureAwait(false);
        }

        var deletedCount = 0;
        foreach (var barcode in toPhysicalDelete)
        {
            if (await DeleteBarcodeLabelPermanentlyAsync(barcode, cursor, cancellationToken).ConfigureAwait(false))
            {
                deletedCount += 1;
            }
        }

        return new BarcodeLabelBatchRemoveResult(toSoftVoid.Count, deletedCount);
    }

    ValueTask<bool> TryCommitPlaceDoneAsync(
        PlaceTask task, long expectedTaskVersion,
        PalletStation station, long expectedStationVersion,
        BarcodeLabel label, long expectedLabelVersion,
        long seq, RuntimeEventCursor cursor, RuntimeEventCursor stationCursor, CancellationToken cancellationToken);

    ValueTask<bool> TryCommitPlaceFailureAsync(
        PlaceTask task, long expectedTaskVersion,
        BarcodeLabel label, long expectedLabelVersion,
        string blockDetail, long seq, RuntimeEventCursor cursor, CancellationToken cancellationToken);

    ValueTask<bool> TryCommitPickFailureAsync(
        PickTask task, long expectedTaskVersion,
        BarcodeLabel label, long expectedLabelVersion,
        string blockDetail, long seq, RuntimeEventCursor cursor, CancellationToken cancellationToken);

    ValueTask<bool> MarkRobotTaskUnknownAsync(
        Guid taskId, bool isPickTask, string detail, RuntimeEventCursor cursor, CancellationToken cancellationToken);
}

public interface IWeightJudgmentPolicyProvider
{
    ValueTask<WeightPolicyV1?> GetPolicyAsync(CancellationToken cancellationToken);
}

public interface IRoutingPolicyProvider
{
    ValueTask<RoutingPolicyV1?> GetPolicyAsync(CancellationToken cancellationToken);
}

public sealed record PlaceTaskCycleStart(PalletStation Station, long ExpectedStateVersion, RuntimeEventCursor Cursor);
