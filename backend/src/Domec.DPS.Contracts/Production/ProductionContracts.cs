using System.Text.Json.Serialization;
using Domec.DPS.Contracts.Recipes;

namespace Domec.DPS.Contracts.Production;

[JsonConverter(typeof(JsonStringEnumConverter<PalletStationState>))]
public enum PalletStationState
{
    Empty,
    Active,
    Full,
    Clearing,
    Reconciling,
    Blocked,
}

[JsonConverter(typeof(JsonStringEnumConverter<PalletCycleStatus>))]
public enum PalletCycleStatus
{
    Active,
    Clearing,
    Completed,
    ForceEnded,
    Terminated,
    Deleted,
}

public sealed record PalletPositionSnapshotResponse(
    int GlobalSequence,
    int LayerNumber,
    Guid PlacementId,
    int LayerSequence,
    decimal XMm,
    decimal YMm,
    decimal ZMm,
    BoxRotation Rotation,
    string LabelFace);

public sealed record RecipeProductionSnapshotResponse(
    Guid RecipeVersionId,
    Guid RecipeId,
    long RecipeRevision,
    long RecipeVersion,
    string RecipeCode,
    string RecipeName,
    Guid FinishedMaterialId,
    long FinishedMaterialVersion,
    string FinishedMaterialCode,
    Guid PackagingMaterialId,
    long PackagingMaterialVersion,
    string PackagingMaterialCode,
    int LayerCount,
    int TotalBoxes,
    decimal? NominalPackedUnitWeightKg,
    string ContentHash,
    string RuleSetVersion,
    IReadOnlyList<PalletPositionSnapshotResponse> Positions,
    decimal PackagingMaterialLengthMm,
    decimal PackagingMaterialWidthMm,
    decimal PackagingMaterialHeightMm);

public sealed record PalletPlacementResponse(
    int GlobalSequence,
    int LayerNumber,
    Guid PlacementId,
    DateTimeOffset CommittedAt);

public sealed record PalletBindingSnapshotResponse(
    Guid PalletId,
    string Code,
    string Name,
    string Area,
    decimal? LengthMm,
    decimal? WidthMm,
    decimal? HeightMm,
    decimal? MaxLoadKg);

public sealed record PalletCycleResponse(
    Guid PalletCycleId,
    string PalletStationId,
    string FinishedMaterialCode,
    string? FinishedMaterialName,
    Guid RecipeVersionId,
    RecipeProductionSnapshotResponse Recipe,
    PalletCycleStatus Status,
    int TotalPlacedCount,
    int CurrentLayer,
    int CurrentLayerCount,
    IReadOnlyList<PalletPlacementResponse> Placements,
    string StartedBy,
    string? ClearReason,
    string? ClearedBy,
    string? ClearDeviceResult,
    long Version,
    DateTimeOffset StartedAt,
    DateTimeOffset UpdatedAt,
    DateTimeOffset? EndedAt,
    DateTimeOffset? ClearedAt,
    string DocumentNo = "",
    string BusinessDate = "",
    Guid? PalletId = null,
    string? PalletCode = null,
    string? PalletName = null,
    decimal? PalletLengthMm = null,
    decimal? PalletWidthMm = null,
    decimal? PalletHeightMm = null,
    decimal? PalletMaxLoadKg = null,
    string? Remark = null,
    DateTimeOffset? DeletedAt = null,
    string? DeletedBy = null,
    string? DeleteReason = null);

public sealed record PalletStationResponse(
    string PalletStationId,
    PalletStationState State,
    long StateVersion,
    PalletCycleResponse? CurrentCycle,
    string? BlockedReason,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    string? RecipeCode,
    PalletRouteDomain RouteDomain,
    string ZoneName,
    int DisplayOrder,
    int? PlcIndex,
    bool IsEnabled,
    bool IsPalletPresent,
    PalletDispatchMode DispatchMode,
    string? LockedMaterialCode,
    PalletBindingSnapshotResponse? Pallet = null,
    bool? ObservedPalletPresent = null);

[JsonConverter(typeof(JsonStringEnumConverter<PalletRouteDomain>))]
public enum PalletRouteDomain { Upper, Lower, ManualOrAgv }

[JsonConverter(typeof(JsonStringEnumConverter<PalletDispatchMode>))]
public enum PalletDispatchMode { Auto, Locked }

public sealed record CompletedPalletCyclePageResponse(IReadOnlyList<PalletCycleResponse> Items, int Page, int PageSize, int Total,
    IReadOnlyList<CompletedMaterialTotalResponse> MaterialTotals);

public sealed record CompletedMaterialTotalResponse(string FinishedMaterialCode, string? FinishedMaterialName, int Pallets, long Boxes);

public sealed record ProductionOrderSummaryResponse(int TotalOrders, int ActiveOrders, int CompletedOrders, long TotalBoxes);

public sealed record ProductionOrderPageResponse(
    IReadOnlyList<PalletCycleResponse> Items,
    int Page,
    int PageSize,
    int Total,
    ProductionOrderSummaryResponse Summary);

public sealed record StationConfigPayload(string PalletStationId, PalletRouteDomain RouteDomain, string ZoneName,
    int DisplayOrder, bool IsEnabled, PalletDispatchMode DispatchMode, string? LockedMaterialCode, Guid? PalletId = null);

public sealed record StationSetPalletPresencePayload(string PalletStationId, bool IsPalletPresent, Guid? PalletId = null);

public sealed record PalletStartCyclePayload(string PalletStationId, string FinishedMaterialCode, Guid? PalletId = null);

/// <summary>
/// 人工确认后重新采集抓取位当前到位数据命令载荷。
/// 仅用于抓取位身份冲突阻断后的现场核实恢复。
/// </summary>
public sealed record RecollectPickArrivalPayload(
    string Barcode,
    PalletRoute Area,
    bool PhysicalBoxConfirmed = false);

public sealed record PalletStationPageResponse(IReadOnlyList<PalletStationResponse> Items);

public sealed record PalletRequestClearPayload(string PalletStationId);

public sealed record PalletConfirmClearedPayload(
    string PalletStationId,
    bool PhysicalPalletAbsentConfirmed,
    string PlcResult);

/// <summary>
/// 单据编辑载荷。null 表示不修改；备注用 ClearRemark 显式区分「不改」与「清空」。
/// </summary>
public sealed record PalletUpdateOrderPayload(
    Guid PalletCycleId,
    Guid? PalletId,
    string? FinishedMaterialCode,
    string? Remark,
    bool ClearRemark);

public sealed record PalletDeleteOrderPayload(
    Guid PalletCycleId,
    bool PhysicalDelete,
    string? Reason);

public sealed record PalletBatchDeleteOrderEntryPayload(Guid PalletCycleId, long ExpectedVersion);

public sealed record PalletBatchDeleteOrdersPayload(
    IReadOnlyList<PalletBatchDeleteOrderEntryPayload> Orders,
    bool PhysicalDelete,
    string? Reason);

public sealed record PalletStationChanged(
    string PalletStationId,
    long StateVersion,
    PalletStationState State,
    Guid? PalletCycleId,
    int TotalPlacedCount,
    bool IsEnabled,
    bool IsPalletPresent,
    DateTimeOffset ChangedAt);

[JsonConverter(typeof(JsonStringEnumConverter<LabelSource>))]
public enum LabelSource
{
    MesSync,
    ExcelImport,
    LineScan,
    Manual,
}

[JsonConverter(typeof(JsonStringEnumConverter<LabelStatus>))]
public enum LabelStatus
{
    Created,
    InProgress,
    Completed,
    Ng,
    Voided,
}

[JsonConverter(typeof(JsonStringEnumConverter<LinePassStage>))]
public enum LinePassStage
{
    Idle,
    Identified,
    Weighing,
    Judged,
    Weighed,
    RejectedNg,
    Routing,
    RouteCommitted,
    Routed,
    Picking,
    HeldByRobot,
    Placing,
    Placed,
    Blocked,
}

[JsonConverter(typeof(JsonStringEnumConverter<LabelBlockReason>))]
public enum LabelBlockReason
{
    WeightEvidenceInvalid,
    WeightPolicyUnconfigured,
    WeightBaselineMissing,
    ScaleResultUnknown,
    CompletionConflict,
    RouteIdentityMismatch,
    RouteReadFailed,
    RoutePolicyUnconfigured,
    RouteDomainUnavailable,
    RouteCompletionConflict,
    PickIdentityMismatch,
    RobotBusy,
    PickFailed,
    PlaceTargetUnavailable,
    PlaceFailed,
}

[JsonConverter(typeof(JsonStringEnumConverter<WeightVerdict>))]
public enum WeightVerdict
{
    Continue,
    Ng,
}

[JsonConverter(typeof(JsonStringEnumConverter<PalletRoute>))]
public enum PalletRoute
{
    Upper,
    Lower,
    Manual, // 人工码垛区域 / 溢出旁路（防死锁）
}

public sealed record BarcodeLabelResponse(
    string Barcode,
    string? WorkOrderCode,
    string? FinishedMaterialCode,
    string? FinishedMaterialName,
    DateTimeOffset? ProducedAt,
    decimal? GrossWeightKg,
    decimal? NetWeightKg,
    decimal? WeightKg,
    string? Remark,
    LabelSource Source,
    string MaterialBindingStatus,
    LabelStatus Status,
    LinePassStage LineStage,
    DateTimeOffset? MesSyncedAt,
    Guid? RecipeVersionId,
    string? RecipeCode,
    string? WeightUnit,
    string WeightQuality,
    string WeightFreshness,
    bool WeightStable,
    DateTimeOffset? WeightObservedAt,
    decimal? NominalPackedUnitWeightKg,
    decimal? DeviationKg,
    decimal? DeviationPercent,
    WeightVerdict? Verdict,
    string? JudgmentReason,
    string? PolicyVersion,
    PalletRoute? Route,
    string? RoutingPolicyVersion,
    DateTimeOffset? RoutedAt,
    LabelBlockReason? BlockedReason,
    string? BlockDetail,
    string? CreatedBy,
    DateTimeOffset CreatedAt,
    DateTimeOffset? IdentifiedAt,
    DateTimeOffset UpdatedAt,
    DateTimeOffset? EndedAt,
    long Version)
{
    /// <summary>
    /// S2 扫码时为该箱分配的具体托盘工位。
    /// 取料完成后到放料前的改派以事件留痕，前端据此显示「已分配托盘」。
    /// </summary>
    public string? ReservedPalletStationId { get; init; }

    /// <summary>放料进行时的目标箱位序号（1 起）；尚未锁定箱位时为 null。</summary>
    public int? TargetBoxSequence { get; init; }

    /// <summary>
    /// 抓取位侧当前阻断与处置指引（如缺定位面标定）。
    /// 与标签自身阻断原因分开携带，避免现场只看到空白却无法定位缺项。
    /// </summary>
    public string? PickStationBlockDetail { get; init; }

    /// <summary>
    /// 抓取位侧当前阻断原因码（如 PickArrivalIdentityConflict），
    /// 供前端确定性判断是否展示人工重新采集入口，不直接向操作员展示技术代码。
    /// </summary>
    public string? PickStationBlockReason { get; init; }
};

public sealed record BarcodeLabelPageResponse(
    IReadOnlyList<BarcodeLabelResponse> Items,
    int Page,
    int PageSize,
    int Total,
    int PendingBindingCount = 0,
    int BoundCount = 0,
    int InProgressCount = 0,
    bool MesConnected = false);

public sealed record BarcodeLabelImportItemPayload(
    string Barcode,
    string? WorkOrderCode = null,
    string? FinishedMaterialCode = null,
    string? FinishedMaterialName = null,
    decimal? GrossWeightKg = null,
    decimal? NetWeightKg = null,
    decimal? MeasuredWeightKg = null,
    DateTimeOffset? ProducedAt = null,
    string? Remark = null);

public sealed record LabelBindMaterialPayload(
    string Barcode,
    string? FinishedMaterialCode = null,
    Guid? RecipeVersionId = null);

public sealed record LabelCreatePayload(
    string Barcode,
    string? WorkOrderCode = null,
    string? FinishedMaterialCode = null,
    Guid? RecipeVersionId = null,
    decimal? GrossWeightKg = null,
    decimal? NetWeightKg = null,
    decimal? MeasuredWeightKg = null,
    string? Remark = null);

public sealed record LabelRemovePayload(
    string Barcode,
    string? Reason = null,
    bool PhysicalDelete = false);

public sealed record LabelBatchRemovePayload(
    IReadOnlyList<string> Barcodes,
    string? Reason = null,
    bool PhysicalDelete = false);

public sealed record LabelUpdatePayload(
    string Barcode,
    string? WorkOrderCode = null,
    string? FinishedMaterialCode = null,
    Guid? RecipeVersionId = null,
    decimal? GrossWeightKg = null,
    decimal? NetWeightKg = null,
    decimal? MeasuredWeightKg = null,
    string? Remark = null);

public sealed record LabelBatchImportPayload(
    IReadOnlyList<BarcodeLabelImportItemPayload> Items,
    string? Source = null);

public sealed record LabelSyncFromMesPayload(
    string WorkOrderCode,
    IReadOnlyList<BarcodeLabelImportItemPayload> Items);

public sealed record MesWorkOrderLabelsPreviewResponse(
    bool Success,
    int StatusCode,
    string Message,
    IReadOnlyList<BarcodeLabelImportItemPayload> Items);

public sealed record BarcodeLabelChanged(
    string Barcode,
    long Version,
    LabelStatus Status,
    LinePassStage LineStage,
    WeightVerdict? Verdict,
    PalletRoute? Route,
    LabelBlockReason? BlockedReason,
    DateTimeOffset ChangedAt);


[JsonConverter(typeof(JsonStringEnumConverter<RecoveryCaseStatus>))]
public enum RecoveryCaseStatus
{
    Open,
    Resolved,
    Cancelled,
}

[JsonConverter(typeof(JsonStringEnumConverter<RecoveryTargetKind>))]
public enum RecoveryTargetKind
{
    PickTask,
    PlaceTask,
    BarcodeLabel,
}

[JsonConverter(typeof(JsonStringEnumConverter<RecoveryReason>))]
public enum RecoveryReason
{
    RobotTaskUnknown,
    HeldByRobotStalled,
    BarcodeLabelBlocked,
}

[JsonConverter(typeof(JsonStringEnumConverter<RecoveryVerdict>))]
public enum RecoveryVerdict
{
    ConfirmedStillAtPickStation,
    ConfirmedHeldByRobot,
    ConfirmedPlaced,
}

public sealed record RecoveryCaseResponse(
    Guid CaseId,
    RecoveryTargetKind TargetKind,
    string TargetId,
    string? Barcode,
    RecoveryReason Reason,
    string ReasonDetail,
    RecoveryCaseStatus Status,
    RecoveryVerdict? Verdict,
    string? ResolvedBy,
    string? ResolutionReason,
    long Version,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    DateTimeOffset? ResolvedAt);

public sealed record RecoveryCasePageResponse(
    IReadOnlyList<RecoveryCaseResponse> Items,
    int Page,
    int PageSize,
    int Total);

public sealed record RecoveryCaseChanged(
    Guid CaseId,
    RecoveryTargetKind TargetKind,
    string TargetId,
    RecoveryCaseStatus Status,
    RecoveryVerdict? Verdict,
    DateTimeOffset ChangedAt);

[JsonConverter(typeof(JsonStringEnumConverter<ControlLeaseStatus>))]
public enum ControlLeaseStatus
{
    Held,
    Released,
    Expired,
    TakenOver,
}

/// <summary>
/// 控制权投影（R10）：Lease 快照 + RemoteControlPolicy。
/// HeartbeatTimeoutSeconds 由 Server 端 stamp（权威配置值），HMI 只用于展示倒计时，
/// 不参与任何本地判定（Dead-man 判定权在 Server）。
/// </summary>
public sealed record ControlLeaseSnapshot(
    Guid LeaseId,
    string Target,
    string OwnerUserId,
    ControlLeaseStatus Status,
    DateTimeOffset LastHeartbeatAt,
    DateTimeOffset? EndedAt,
    long Version);

public sealed record ControlLeaseStateResponse(
    ControlLeaseSnapshot? Lease,
    bool RemoteControlEnabled,
    int HeartbeatTimeoutSeconds,
    DateTimeOffset GeneratedAt);

public sealed record ControlLeaseChanged(
    ControlLeaseSnapshot? Lease,
    bool? RemoteControlEnabled,
    int HeartbeatTimeoutSeconds,
    DateTimeOffset ChangedAt);

[JsonConverter(typeof(JsonStringEnumConverter<RobotTaskStatus>))]
public enum RobotTaskStatus
{
    Planned,
    Submitted,
    Executing,
    Done,
    Failed,
    Unknown,
}

/// <summary>追溯查询（R12）：单箱流程 + 抓取/放箱任务聚合（Trace.Read）。</summary>
public sealed record TracePickTaskResponse(
    Guid TaskId,
    string Barcode,
    PalletRoute Area,
    string RobotId,
    long PickReqSeq,
    long? TaskSeq,
    RobotTaskStatus Status,
    string? FailureDetail,
    long Version,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    DateTimeOffset? FinishedAt);

public sealed record TracePlaceTaskResponse(
    Guid TaskId,
    string Barcode,
    PalletRoute Area,
    string RobotId,
    string PalletStationId,
    int GlobalSequence,
    int LayerNumber,
    Guid PlacementId,
    long? TaskSeq,
    RobotTaskStatus Status,
    string? FailureDetail,
    long Version,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    DateTimeOffset? FinishedAt);

public sealed record TraceDetailResponse(
    BarcodeLabelResponse Label,
    IReadOnlyList<TracePickTaskResponse> PickTasks,
    IReadOnlyList<TracePlaceTaskResponse> PlaceTasks);

/// <summary>角色与权限声明投影（Role.Manage）。</summary>
public sealed record SystemRoleResponse(
    Guid RoleId,
    string Name,
    string DisplayName,
    bool IsSystemRole,
    IReadOnlyList<string> Permissions,
    int UserCount,
    long RowVersion);

/// <summary>角色投影与原子权限目录（授权编辑器数据源；目录来自服务端 Permissions.All，前端不维护副本）。</summary>
public sealed record SystemRolesResponse(
    IReadOnlyList<SystemRoleResponse> Items,
    IReadOnlyList<string> PermissionCatalog);

/// <summary>用户管理投影（User.Manage）。version 为 RowVersion，供 AssignRoles/ResetPassword 的 expectedVersion 证据。</summary>
public sealed record SystemUserResponse(
    Guid UserId,
    string UserName,
    string DisplayName,
    IReadOnlyList<string> Roles,
    bool IsDisabled,
    bool RequiresPasswordChange,
    DateTimeOffset CreatedAt,
    DateTimeOffset? LastLoginAt,
    long Version);

public sealed record SystemUsersResponse(IReadOnlyList<SystemUserResponse> Items);

/// <summary>禁用用户；该动作是单向且幂等的，重新启用需要独立受控 Contract。</summary>
public sealed record UserDisablePayload(Guid UserId);

/// <summary>系统参数项投影（System.Read）：version 为 RowVersion，供 Save 的 expectedVersion 乐观并发。</summary>
public sealed record SystemConfigResponse(
    string Code,
    string Name,
    string? Value,
    string? GroupCode,
    bool IsSystem,
    int OrderNo,
    string? Remark,
    long Version,
    string? UpdatedBy,
    DateTimeOffset UpdatedAt);

public sealed record SystemConfigsResponse(
    IReadOnlyList<SystemConfigResponse> Items,
    int Page,
    int PageSize,
    int Total);

/// <summary>部署参数只读投影（System.Read）：appsettings 生效值，不接受在线写。</summary>
public sealed record DeploymentSettingsResponse(
    string TransportMode,
    int SessionLifetimeMinutesDefault,
    int RuntimeQueueCapacity,
    int ExecutionQueueCapacity,
    int OutboxBatchSize,
    int OutboxPollIntervalMilliseconds,
    int CommunicationDefaultTimeoutMs,
    int CommunicationReconnectMinMs,
    int CommunicationReconnectMaxMs,
    int PersistenceBusyTimeoutSeconds,
    string ServerReleaseId,
    string HmiReleaseId,
    string ApiContractVersion,
    string RealtimeContractVersion,
    IReadOnlyList<DeploymentSettingConstraint> SiteConstraints);

/// <summary>现场工艺约束投影（Recipes:SiteConstraints 存在时暴露；部署事实只读）。</summary>
public sealed record DeploymentSettingConstraint(string Key, string Value);

/// <summary>
/// 新增或更新系统参数（按 code 定位，创建后 code 不可变）；
/// 更新需 expectedVersion 命中当前 RowVersion；内置参数仅可改值不可删。
/// </summary>
public sealed record SystemConfigSavePayload(
    string Code,
    string Name,
    string Value,
    string? GroupCode,
    int OrderNo,
    string? Remark);

/// <summary>删除自定义系统参数（内置参数拒绝删除）。</summary>
public sealed record SystemConfigDeletePayload(string Code);

/// <summary>确认报警：操作员知悉报警事实；幂等（已确认的报警重复确认返回 Completed）。</summary>
public sealed record AlarmAcknowledgePayload(string AlarmId);

/// <summary>复位报警：仅允许对已确认（Acknowledged）的报警执行，复位为终态。</summary>
public sealed record AlarmResetPayload(string AlarmId);

/// <summary>
/// 管理员重置目标用户密码为临时密码：强制首登改密 + 撤销全部会话。
/// </summary>
public sealed record UserResetPasswordPayload(Guid UserId, string TemporaryPassword);

/// <summary>整体替换角色权限声明集（系统角色冻结不可改）。</summary>
public sealed record RoleSavePermissionsPayload(string RoleName, IReadOnlyList<string> Permissions);

/// <summary>新增用户：临时密码 + 强制首登改密 + 初始角色指派；用户名唯一且不可改名。</summary>
public sealed record UserCreatePayload(
    string UserName,
    string DisplayName,
    string TemporaryPassword,
    IReadOnlyList<string> RoleNames);

/// <summary>整体替换用户角色集（角色必须存在；不得移除操作者自身全部管理角色）。</summary>
public sealed record UserAssignRolesPayload(Guid UserId, IReadOnlyList<string> RoleNames);

/// <summary>新增非系统角色；角色名唯一，创建后通过 Role.SavePermissions 配置权限。</summary>
public sealed record RoleCreatePayload(string RoleName, string DisplayName);
