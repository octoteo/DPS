using Domec.DPS.Application.Runtime;
using Domec.DPS.Domain.Commands;

namespace Domec.DPS.Application.Commands;

/// <summary>
/// 设备副作用的可证明结果。该状态机独立于公开的 <see cref="ProductionCommandStatus"/>。
/// </summary>
public enum SideEffectOutcome
{
    NotDispatched,
    DispatchedButUnknown,
    ProtocolRejected,
    RemoteRejected,
    RemoteFailed,
    Succeeded,
}

public static class SideEffectOutcomeExtensions
{
    /// <summary>
    /// 确定性预派发拒绝：无论重试多少次结果都不变（无效 payload、未知绑定、
    /// 不支持的操作键、配置错误）。这类拒绝必须转命令 Failed 终态，
    /// 不得进入 Pending 重试回路（COM-ADR-040：重试必须有上限）。
    /// 瞬态类别（队列容量满、设备停止态/断连）保留可重试。
    /// </summary>
    public static bool IsDeterministicPreDispatchRejection(SideEffectDispatchResult result) =>
        result.Outcome == SideEffectOutcome.NotDispatched &&
        (result.ProtocolCode is "InvalidSideEffectPayload" or "UnsupportedOperationKey" or "ConfigurationError"
            or "StalePickArrivalRecollect" ||
         RequiresPalletizerReadmission(result));

    public static bool RequiresPalletizerReadmission(SideEffectDispatchResult result) =>
        result.Outcome == SideEffectOutcome.NotDispatched &&
        result.ProtocolCode is "RestartRequiresReadmission" or "PickRequestOwnershipLost"
            or "ArrivalDataOwnershipLost" or "StaleArrivalHandshakeReset";

    public static ProductionCommandStatus ToCommandStatus(this SideEffectOutcome outcome) => outcome switch
    {
        SideEffectOutcome.DispatchedButUnknown => ProductionCommandStatus.Unknown,
        SideEffectOutcome.ProtocolRejected => ProductionCommandStatus.Failed,
        SideEffectOutcome.RemoteRejected => ProductionCommandStatus.Rejected,
        SideEffectOutcome.RemoteFailed => ProductionCommandStatus.Failed,
        SideEffectOutcome.Succeeded => ProductionCommandStatus.Completed,
        SideEffectOutcome.NotDispatched => throw new InvalidOperationException(
            "A side effect that was not dispatched has no terminal command projection. " +
            "Use IsDeterministicPreDispatchRejection to classify deterministic rejections as Failed."),
        _ => throw new ArgumentOutOfRangeException(nameof(outcome), outcome, null),
    };
}

public sealed record ProductionIntent(
    Guid IntentId,
    Guid CommandId,
    string IntentType,
    string PayloadJson,
    DateTimeOffset CreatedAt);

public sealed record DeviceSideEffectIntent(
    Guid EffectId,
    Guid CommandId,
    string DeviceId,
    string OperationKey,
    string PayloadJson,
    string IdempotencyKey,
    DateTimeOffset CreatedAt);

public sealed record ProductionSideEffectPlan(
    ProductionIntent BusinessIntent,
    DeviceSideEffectIntent SideEffect);

public sealed record DeviceSideEffectDispatch(
    Guid DispatchId,
    Guid EffectId,
    Guid CommandId,
    string DeviceId,
    string OperationKey,
    string PayloadJson,
    string IdempotencyKey,
    int Attempt,
    string ServerEpoch,
    DateTimeOffset DispatchStartedAt);

public sealed record SideEffectDispatchResult(
    Guid ResultId,
    Guid DispatchId,
    Guid EffectId,
    Guid CommandId,
    SideEffectOutcome Outcome,
    DateTimeOffset CompletedAt,
    string? ProtocolCode = null,
    string? Detail = null,
    string? ResponseJson = null);

public enum SideEffectStageKind
{
    Created,
    Duplicate,
    Conflict,
}

public sealed record SideEffectStageResult(SideEffectStageKind Kind, Guid EffectId);

public sealed record SideEffectCompletion(bool Duplicate, ProductionCommand Command);

/// <summary>
/// Tx A、Dispatch Journal 与 Tx B 的持久化端口。实现必须保证每个方法声明的事务原子性。
/// </summary>
public interface IProductionSideEffectStore
{
    ValueTask<SideEffectStageResult> StageAsync(
        ProductionCommand command,
        ProductionSideEffectPlan plan,
        RuntimeEventCursor cursor,
        CancellationToken cancellationToken);

    /// <summary>启动时隔离需要重新准入的历史码垛指令，仅供记录未派发结果。</summary>
    ValueTask<DeviceSideEffectDispatch?> TryClaimStalePalletizerAsync(
        string serverEpoch, DateTimeOffset now, CancellationToken cancellationToken) =>
        ValueTask.FromResult<DeviceSideEffectDispatch?>(null);

    ValueTask<DeviceSideEffectDispatch?> TryClaimPendingAsync(
        string serverEpoch,
        DateTimeOffset now,
        CancellationToken cancellationToken);

    ValueTask<SideEffectCompletion> CompleteAsync(
        ProductionCommand command,
        SideEffectDispatchResult result,
        RuntimeEventCursor cursor,
        CancellationToken cancellationToken);

    ValueTask<IReadOnlyList<DeviceSideEffectDispatch>> GetIncompleteDispatchesAsync(
        int batchSize,
        CancellationToken cancellationToken);
}

/// <summary>
/// 外部 I/O 端口。仅 Device Dispatch Worker 可以调用；Production Single Writer 不得依赖此端口。
/// </summary>
public interface IDeviceSideEffectDispatcher
{
    ValueTask<SideEffectDispatchResult> DispatchAsync(
        DeviceSideEffectDispatch dispatch,
        CancellationToken cancellationToken);
}

/// <summary>
/// 副作用完成通知端口。Dispatch Worker 在副作用成功落账后调用；
/// 观察者（如 Inspection 编排）由此派生后续业务信号。观察者异常不得影响派发记账。
/// </summary>
public interface ISideEffectResultObserver
{
    ValueTask OnSideEffectCompletedAsync(
        DeviceSideEffectDispatch dispatch,
        SideEffectDispatchResult result,
        CancellationToken cancellationToken);
}
