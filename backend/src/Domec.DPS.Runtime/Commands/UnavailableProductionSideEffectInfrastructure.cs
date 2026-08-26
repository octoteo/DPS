using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Domain.Commands;

namespace Domec.DPS.Runtime.Commands;

internal sealed class UnavailableProductionSideEffectStore : IProductionSideEffectStore
{
    public ValueTask<SideEffectStageResult> StageAsync(
        ProductionCommand command,
        ProductionSideEffectPlan plan,
        RuntimeEventCursor cursor,
        CancellationToken cancellationToken) =>
        ValueTask.FromException<SideEffectStageResult>(new InvalidOperationException(
            "Production side-effect persistence is not registered."));

    public ValueTask<DeviceSideEffectDispatch?> TryClaimPendingAsync(
        string serverEpoch,
        DateTimeOffset now,
        CancellationToken cancellationToken) =>
        ValueTask.FromResult<DeviceSideEffectDispatch?>(null);

    public ValueTask<SideEffectCompletion> CompleteAsync(
        ProductionCommand command,
        SideEffectDispatchResult result,
        RuntimeEventCursor cursor,
        CancellationToken cancellationToken) =>
        ValueTask.FromException<SideEffectCompletion>(new InvalidOperationException(
            "Production side-effect persistence is not registered."));

    public ValueTask<IReadOnlyList<DeviceSideEffectDispatch>> GetIncompleteDispatchesAsync(
        int batchSize,
        CancellationToken cancellationToken) =>
        ValueTask.FromResult<IReadOnlyList<DeviceSideEffectDispatch>>([]);
}

internal sealed class UnavailableDeviceSideEffectDispatcher : IDeviceSideEffectDispatcher
{
    public ValueTask<SideEffectDispatchResult> DispatchAsync(
        DeviceSideEffectDispatch dispatch,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(new SideEffectDispatchResult(
            Guid.NewGuid(),
            dispatch.DispatchId,
            dispatch.EffectId,
            dispatch.CommandId,
            SideEffectOutcome.NotDispatched,
            DateTimeOffset.UtcNow,
            Detail: "No device side-effect dispatcher is registered; no I/O was attempted."));
    }
}
