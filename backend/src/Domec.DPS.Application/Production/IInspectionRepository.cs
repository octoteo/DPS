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

    /// <summary>原托盘失效后同区改派：记录原工位/周期、新工位/周期、箱号与原因。</summary>
    public const string PickStationReallocated = "PickStationReallocated";

    /// <summary>原托盘失效且无可用替代：机械手保持持箱，等待人工恢复工位条件。</summary>
    public const string PickReallocationUnavailable = "PickReallocationUnavailable";
}

public sealed record InspectionRejectionCommit(bool Committed, long ResultSeq);

/// <summary>读取输送线已受理的边沿和已完成的结果回写。</summary>
public interface IConveyorCheckpointReader
{
    ValueTask<IReadOnlyList<ConveyorCheckpoint>> ReadAsync(CancellationToken cancellationToken);
    ValueTask<bool> HasWritebackAsync(Guid requestId, Guid resultId, string intentType, CancellationToken cancellationToken);
}

public sealed record ConveyorCheckpoint(string Point, bool High, Guid? CycleId);

/// <summary>
/// 到位周期握手复位记录的状态分类（用于重启补偿决策）。
/// </summary>
public enum ArrivalHandshakeResetState
{
    /// <summary>从未派发、被重启隔离或确定性预派发拒绝：允许重新生成幂等复位。</summary>
    NotDispatched = 0,

    /// <summary>仍在待派发或派发中：等待原命令收尾或重启隔离，不重复生成。</summary>
    InFlight = 1,

    /// <summary>物理写入已成功：禁止重放，避免清除下一箱输出。</summary>
    Succeeded = 2,

    /// <summary>协议/远端明确失败：不等于成功，允许在归属复核通过后补偿。</summary>
    Failed = 3,

    /// <summary>派发结果未知：仅在严格证明仍属于原箱且无新周期时允许补偿。</summary>
    Unknown = 4,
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

    /// <summary>建立/激活扫码身份事实（INS-003）。</summary>
    ValueTask<long> CommitBarcodeLabelIdentityAsync(
        BarcodeLabel label,
        long? expectedExistingVersion,
        RuntimeEventCursor cursor,
        CancellationToken cancellationToken);

    /// <summary>批量新增或覆盖待上机标签（Excel 导入 / MES 同步）。</summary>
    ValueTask<BarcodeLabelBatchUpsertResult> BatchUpsertBarcodeLabelsAsync(
        IReadOnlyList<BarcodeLabel> toInsert,
        IReadOnlyList<(BarcodeLabel Label, long ExpectedVersion)> toUpdate,
        RuntimeEventCursor cursor,
        CancellationToken cancellationToken) =>
        throw new NotImplementedException();

    /// <summary>登记 QR 拒绝。</summary>
    ValueTask<InspectionRejectionCommit> TryCommitQrRejectionAsync(
        InspectionEvent inspectionEvent, RuntimeEventCursor cursor, CancellationToken cancellationToken);

    /// <summary>将流程推进到 Weighing。</summary>
    ValueTask<bool> TryCommitScaleRequestAsync(
        BarcodeLabel label, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken);

    /// <summary>登记身份错配拒绝。</summary>
    ValueTask<InspectionRejectionCommit> TryCommitScaleRejectionAsync(
        InspectionEvent inspectionEvent, RuntimeEventCursor cursor, CancellationToken cancellationToken);

    /// <summary>提交重量证据与判定事实（Tx A），持久化标签。</summary>
    ValueTask<long> CommitWeightResultAsync(
        BarcodeLabel label, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken);

    /// <summary>消费 PLC 完成证据（INS-007）。</summary>
    ValueTask<bool> TryCommitCompletionEvidenceAsync(
        BarcodeLabel? label, long? expectedVersion, InspectionEvent? inspectionEvent, RuntimeEventCursor cursor, CancellationToken cancellationToken);

    /// <summary>将流程推进到 Routing。</summary>
    ValueTask<bool> TryCommitRoutingRequestAsync(
        BarcodeLabel label, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken);

    /// <summary>登记 S2 拒绝。</summary>
    ValueTask<InspectionRejectionCommit> TryCommitRoutingRejectionAsync(
        InspectionEvent inspectionEvent, RuntimeEventCursor cursor, CancellationToken cancellationToken);

    /// <summary>原子提交路由决策与预占；首次使用空托盘时同事务开启托盘周期。</summary>
    ValueTask<long> CommitRouteDecisionAsync(
        BarcodeLabel label, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken,
        PalletCycleStart? cycleStart = null);

    /// <summary>消费 PLC 分流完成证据（RTE-005）。</summary>
    ValueTask<bool> TryCommitRoutingCompletionAsync(
        BarcodeLabel? label, long? expectedVersion, InspectionEvent? inspectionEvent, RuntimeEventCursor cursor, CancellationToken cancellationToken);

    /// <summary>创建 Pick 任务并推进至 Picking（PLZ-001/002）。</summary>
    ValueTask<long> TryCommitPickRequestAsync(
        PickTask task, BarcodeLabel label, long expectedLabelVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken);

    ValueTask<PickTask?> FindPickTaskAsync(Guid taskId, CancellationToken cancellationToken);

    ValueTask<IReadOnlyList<PickTask>> ReadPickTasksByBarcodeAsync(string barcode, CancellationToken cancellationToken);

    ValueTask<IReadOnlyList<PlaceTask>> ReadPlaceTasksByBarcodeAsync(string barcode, CancellationToken cancellationToken);

    ValueTask<bool> HasUnfinishedTaskForRobotAsync(string robotId, CancellationToken cancellationToken);

    /// <summary>
    /// 判断指定工位是否存在未完成的放料任务（Planned/Submitted/Executing/Unknown）。
    /// 默认实现显式失败（Why）：删除工位承载单据会复位工位，若该检查被静默当成「无任务」，
    /// 真实仓储遗漏实现时会放行删除并打断机械手放料任务。真实持久化实现必须覆盖。
    /// </summary>
    ValueTask<bool> HasUnfinishedPlaceTaskForStationAsync(string palletStationId, CancellationToken cancellationToken) =>
        throw new NotSupportedException("当前检验仓储未实现未完成放料任务查询，无法确认删除安全性。");

    /// <summary>
    /// 该执行域是否仍有纸箱由机械手持有：持箱、持箱待恢复以及放料失败但未确认释放。
    /// 取料任务 Done 之后、放料任务提交之前的窗口里，仅凭任务状态会把机械手误判为空闲，
    /// 从而在同一区域重复派发第二条取料命令。
    /// </summary>
    ValueTask<bool> HasHeldBoxForAreaAsync(PalletRoute area, CancellationToken cancellationToken) =>
        ValueTask.FromResult(false);

    /// <summary>
    /// 机械手通道占用判断：未完成的取/放料任务或本执行域仍被持有的纸箱，任一成立即视为占用。
    /// 取料准入与订阅侧重试入口必须共用本判断，且占用状态必须能从持久化事实恢复。
    /// </summary>
    async ValueTask<bool> IsRobotOccupiedAsync(
        string robotId,
        PalletRoute area,
        CancellationToken cancellationToken) =>
        await HasUnfinishedTaskForRobotAsync(robotId, cancellationToken).ConfigureAwait(false) ||
        await HasHeldBoxForAreaAsync(area, cancellationToken).ConfigureAwait(false);

    ValueTask<PickTask?> FindActivePickTaskForRobotAsync(string robotId, CancellationToken cancellationToken);

    ValueTask UpdatePickTaskAsync(PickTask task, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken);

    ValueTask<BarcodeLabel> UpdateBarcodeLabelSimpleAsync(BarcodeLabel label, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken);

    /// <summary>
    /// 取料完成原子提交：取料任务终态、标签持箱事实与关联到位周期同事务落库。
    /// 任一版本冲突整体回滚，避免「任务已完成、标签仍在取料」的分段窗口；
    /// 只有本提交成功后才允许回写输送线 PickDone 并续派放料。
    /// </summary>
    async ValueTask<bool> TryCommitPickDoneAsync(
        PickTask task,
        long expectedTaskVersion,
        BarcodeLabel flow,
        long expectedFlowVersion,
        ConveyorArrivalCycle? arrival,
        long? expectedArrivalVersion,
        RuntimeEventCursor cursor,
        CancellationToken cancellationToken)
    {
        await UpdatePickTaskAsync(task, expectedTaskVersion, cursor, cancellationToken).ConfigureAwait(false);
        await UpdateBarcodeLabelSimpleAsync(flow, expectedFlowVersion, cursor, cancellationToken).ConfigureAwait(false);
        if (arrival is not null && expectedArrivalVersion is { } arrivalVersion)
        {
            await UpdateArrivalCycleAsync(arrival, arrivalVersion, cancellationToken).ConfigureAwait(false);
        }
        return true;
    }

    ValueTask<long> TryCommitPlaceTaskAsync(
        PlaceTask task, BarcodeLabel label, long expectedLabelVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken,
        PalletCycleStart? cycleStart = null);

    ValueTask<PlaceTask?> FindPlaceTaskAsync(Guid taskId, CancellationToken cancellationToken);

    // 无法核实派发记录的仓储禁止再次派发。
    ValueTask<bool> HasPlaceDispatchAsync(Guid taskId, CancellationToken cancellationToken) =>
        ValueTask.FromResult(true);

    ValueTask<PlaceTask?> FindActivePlaceTaskForRobotAsync(string robotId, CancellationToken cancellationToken);

    ValueTask UpdatePlaceTaskAsync(PlaceTask task, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken);

    /// <summary>读取指定工位、指定位周期的抓取位到位周期。</summary>
    ValueTask<ConveyorArrivalCycle?> FindArrivalCycleAsync(string stationPoint, Guid cycleId, CancellationToken cancellationToken) =>
        ValueTask.FromResult<ConveyorArrivalCycle?>(null);

    /// <summary>
    /// 记录抓取位 DataReady 数据。同工位同周期重放时保持幂等，不新建记录。
    /// </summary>
    ValueTask<ConveyorArrivalCycle> UpsertArrivalDataAsync(
        ConveyorArrivalCycle cycle, CancellationToken cancellationToken) => ValueTask.FromResult(cycle);

    /// <summary>更新到位周期状态（含并发版本校验）。</summary>
    ValueTask UpdateArrivalCycleAsync(
        ConveyorArrivalCycle cycle, long expectedVersion, CancellationToken cancellationToken) => ValueTask.CompletedTask;

    /// <summary>读取某工位尚未结案的最新到位周期，用于重订阅后恢复汇合状态。</summary>
    ValueTask<ConveyorArrivalCycle?> FindOpenArrivalCycleAsync(string stationPoint, CancellationToken cancellationToken) =>
        ValueTask.FromResult<ConveyorArrivalCycle?>(null);

    /// <summary>
    /// 到位周期握手复位记录（指定 scope 与本次取料完成事实之后）的最近结果分类。
    /// 同一到位周期可能发生多次取料请求与复位；查询必须锚定 <paramref name="pickDoneAt"/> 之后的记录，
    /// 并区分成功、未派发、派发中、明确失败与结果未知，避免早期成功记录掩盖最终复位失败。
    /// </summary>
    ValueTask<ArrivalHandshakeResetState> GetArrivalHandshakeResetStateAsync(
        Guid cycleId,
        DateTimeOffset? pickDoneAt,
        string scope,
        CancellationToken cancellationToken) =>
        ValueTask.FromResult(ArrivalHandshakeResetState.Succeeded);

    /// <summary>
    /// 标记抓取位通道已释放（输送线回写与机械手请求复位均已确认）。
    /// 用于区分「持箱已提交」与「通道可复用」两个阶段，供重启后从最后可证明阶段恢复。
    /// </summary>
    ValueTask<bool> TryMarkPickChannelReleasedAsync(
        ConveyorArrivalCycle cycle, long expectedVersion, CancellationToken cancellationToken) =>
        ValueTask.FromResult(true);

    /// <summary>
    /// 读取某箱当前未结案的抓取位到位周期。
    /// 生产管理需要据此展示抓取位侧阻断（如缺定位面标定），否则现场只看到空白。
    /// </summary>
    ValueTask<ConveyorArrivalCycle?> FindCurrentArrivalCycleByBarcodeAsync(string barcode, CancellationToken cancellationToken) =>
        ValueTask.FromResult<ConveyorArrivalCycle?>(null);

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
        RuntimeEventCursor cursor, RuntimeEventCursor stationCursor, CancellationToken cancellationToken);

    ValueTask<bool> TryCommitPlaceFailureAsync(
        PlaceTask task, long expectedTaskVersion,
        BarcodeLabel label, long expectedLabelVersion,
        string blockDetail, RuntimeEventCursor cursor, CancellationToken cancellationToken);

    /// <summary>
    /// 终止已提交但可证明尚未下发的放料任务，并把标签从放料阶段退回持箱阶段：
    /// 原目标失效时需要同一事务让旧任务退出，恢复流程才能同区重新规划，不会反复复用旧任务。
    /// </summary>
    async ValueTask<bool> TryCommitPlaceTaskAbandonmentAsync(
        PlaceTask task, long expectedTaskVersion,
        BarcodeLabel label, long expectedLabelVersion,
        RuntimeEventCursor cursor, CancellationToken cancellationToken)
    {
        await UpdatePlaceTaskAsync(task, expectedTaskVersion, cursor, cancellationToken).ConfigureAwait(false);
        await UpdateBarcodeLabelSimpleAsync(label, expectedLabelVersion, cursor, cancellationToken).ConfigureAwait(false);
        return true;
    }

    ValueTask<bool> TryCommitPickFailureAsync(
        PickTask task, long expectedTaskVersion,
        BarcodeLabel label, long expectedLabelVersion,
        string blockDetail, RuntimeEventCursor cursor, CancellationToken cancellationToken);

    /// <summary>
    /// 人工确认纸箱仍在抓取位时撤销本轮取料：取料任务终态、标签回退与到位周期重新等待取料同事务提交。
    /// 只有到位周期真正回到等待取料，PLC 持续高电平的取料请求才能重新规划命令 5。
    /// </summary>
    async ValueTask<bool> TryCommitPickFailureAsync(
        PickTask task, long expectedTaskVersion,
        BarcodeLabel label, long expectedLabelVersion,
        string blockDetail, RuntimeEventCursor cursor,
        ConveyorArrivalCycle? arrival, long? expectedArrivalVersion,
        CancellationToken cancellationToken)
    {
        var committed = await TryCommitPickFailureAsync(
            task, expectedTaskVersion, label, expectedLabelVersion, blockDetail, cursor, cancellationToken)
            .ConfigureAwait(false);
        if (committed && arrival is not null && expectedArrivalVersion is { } arrivalVersion)
        {
            await UpdateArrivalCycleAsync(arrival, arrivalVersion, cancellationToken).ConfigureAwait(false);
        }
        return committed;
    }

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

public sealed record PalletCycleStart(PalletStation Station, long ExpectedStateVersion, RuntimeEventCursor Cursor);

/// <summary>
/// 取料坐标解析结果：有坐标即可派发；无坐标时必须携带具体缺项说明以支撑派发前阻断。
/// </summary>
public sealed record PickCoordinateResolution(SpatialPoint4D? Coordinate, string? BlockDetail)
{
    public static PickCoordinateResolution Resolved(SpatialPoint4D coordinate) => new(coordinate, null);

    public static PickCoordinateResolution Blocked(string detail) => new(null, detail);
}
