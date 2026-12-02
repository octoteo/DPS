using Domec.DPS.Domain.Commands;
using Domec.DPS.Domain.Production;
using Domec.DPS.Domain.Recipes;

namespace Domec.DPS.Application.Realtime;

public interface IRealtimeEventPublisher
{
    ValueTask PublishCommandChangedAsync(
        CommandStateNotification notification,
        CancellationToken cancellationToken);

    ValueTask PublishAsync(
        RealtimeNotification notification,
        CancellationToken cancellationToken) => notification switch
        {
            CommandStateNotification command => PublishCommandChangedAsync(command, cancellationToken),
            _ => ValueTask.FromException(
                new InvalidOperationException($"Realtime publisher does not support '{notification.EventType}'.")),
        };
}

public abstract record RealtimeNotification(
    string EventType,
    DateTimeOffset OccurredAt,
    long SnapshotVersion,
    long StreamSequence);

public sealed record CommandStateNotification(
    Guid CommandId,
    string CommandType,
    ProductionCommandStatus State,
    long Version,
    DateTimeOffset OccurredAt,
    string CorrelationId,
    string? FailureCode,
    string? FailureDetail,
    long SnapshotVersion,
    long StreamSequence) : RealtimeNotification(
        "CommandStateChanged",
        OccurredAt,
        SnapshotVersion,
        StreamSequence);

public sealed record RecipeVersionNotification(
    Guid RecipeVersionId,
    Guid RecipeId,
    long Revision,
    long Version,
    RecipeLifecycle Lifecycle,
    ProductionEligibilityStatus ProductionEligibility,
    string? ContentHash,
    DateTimeOffset OccurredAt,
    long SnapshotVersion,
    long StreamSequence) : RealtimeNotification(
        "RecipeVersionChanged",
        OccurredAt,
        SnapshotVersion,
        StreamSequence);

public sealed record BatchNotification(
    Guid BatchId,
    long Version,
    BatchStatus Status,
    int ActualQuantity,
    DateTimeOffset OccurredAt,
    long SnapshotVersion,
    long StreamSequence) : RealtimeNotification(
        "BatchChanged",
        OccurredAt,
        SnapshotVersion,
        StreamSequence);

public sealed record PalletStationNotification(
    string PalletStationId,
    long StateVersion,
    PalletStationState State,
    Guid? PalletCycleId,
    int TotalPlacedCount,
    DateTimeOffset OccurredAt,
    long SnapshotVersion,
    long StreamSequence) : RealtimeNotification(
        "PalletStationChanged",
        OccurredAt,
        SnapshotVersion,
        StreamSequence);

public sealed record BarcodeLabelNotification(
    string Barcode,
    long Version,
    LabelStatus Status,
    LinePassStage LineStage,
    WeightVerdict? Verdict,
    PalletRoute? Route,
    LabelBlockReason? BlockedReason,
    DateTimeOffset OccurredAt,
    long SnapshotVersion,
    long StreamSequence) : RealtimeNotification(
        "BarcodeLabelChanged",
        OccurredAt,
        SnapshotVersion,
        StreamSequence);

public sealed record RecoveryCaseNotification(
    Guid CaseId,
    RecoveryTargetKind TargetKind,
    string TargetId,
    RecoveryCaseStatus Status,
    RecoveryVerdict? Verdict,
    DateTimeOffset OccurredAt,
    long SnapshotVersion,
    long StreamSequence) : RealtimeNotification(
        "RecoveryCaseChanged",
        OccurredAt,
        SnapshotVersion,
        StreamSequence);

/// <summary>
/// 控制权投影事件（R10）：Lease 变更时携带 Lease 快照（RemoteControlEnabled 为 null 表示未变）；
/// RemoteControlPolicy 变更时携带策略开关（Lease 为 null）。心跳超时由 Server 发布侧 stamp。
/// </summary>
public sealed record ControlLeaseNotification(
    Guid? LeaseId,
    string? Target,
    string? OwnerUserId,
    ControlLeaseStatus? Status,
    DateTimeOffset? LastHeartbeatAt,
    DateTimeOffset? EndedAt,
    long? LeaseVersion,
    bool? RemoteControlEnabled,
    DateTimeOffset OccurredAt,
    long SnapshotVersion,
    long StreamSequence) : RealtimeNotification(
        "ControlLeaseChanged",
        OccurredAt,
        SnapshotVersion,
        StreamSequence);

public sealed record SystemDictUpdatedNotification(
    string TypeCode,
    Guid TypeInstanceId,
    long Version,
    string Action,
    DateTimeOffset OccurredAt,
    long SnapshotVersion,
    long StreamSequence) : RealtimeNotification(
        "SystemDictUpdated",
        OccurredAt,
        SnapshotVersion,
        StreamSequence);

/// <summary>
/// PLC 模态报警弹窗实时通知（Feature 16）。
/// </summary>
public sealed record PlcDialogNotification(
    string Area,
    string DialogCode,
    string DialogType,
    string DialogMessage,
    bool IsRequested,
    DateTimeOffset OccurredAt,
    long SnapshotVersion,
    long StreamSequence) : RealtimeNotification(
        "PlcDialogChanged",
        OccurredAt,
        SnapshotVersion,
        StreamSequence);

public sealed record BomChangedNotification(
    Guid BomId,
    string BomCode,
    string PackagingMaterialCode,
    string ChangeKind,
    long Version,
    DateTimeOffset OccurredAt,
    long SnapshotVersion,
    long StreamSequence) : RealtimeNotification(
        "BomChanged",
        OccurredAt,
        SnapshotVersion,
        StreamSequence);

