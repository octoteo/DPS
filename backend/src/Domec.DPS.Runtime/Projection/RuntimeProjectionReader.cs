using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Runtime;
using Microsoft.Extensions.Options;

namespace Domec.DPS.Runtime.Projection;

/// <summary>
/// Single Writer 执行器已在一致性闸门内运行，不能再走加闸的读取路径
/// （否则自我死锁）；该内部接口提供不加闸的快照读取，仅供闸门内的
/// 执行器使用。
/// </summary>
internal interface IRuntimeProjectionSnapshot
{
    ValueTask<RuntimeProjection> GetSnapshotUnsynchronizedAsync(CancellationToken cancellationToken);
}

/// <summary>替身 reader 的委派适配：直接走 reader 的加闸路径（替身无闸）。</summary>
internal sealed class DelegatingRuntimeProjectionSnapshot(IRuntimeProjectionReader reader)
    : IRuntimeProjectionSnapshot
{
    public ValueTask<RuntimeProjection> GetSnapshotUnsynchronizedAsync(CancellationToken cancellationToken) =>
        reader.GetSnapshotAsync(cancellationToken);
}

/// <summary>
/// 宿主未注册任何 reader 时的兜底投影：fail-closed（Unknown/Maintenance/OperationalReady=false）。
/// </summary>
internal sealed class UnavailableRuntimeProjectionReader : IRuntimeProjectionReader
{
    public ValueTask<RuntimeProjection> GetSnapshotAsync(CancellationToken cancellationToken) =>
        ValueTask.FromResult(new RuntimeProjection(
            "unavailable", 0, 0, DateTimeOffset.UtcNow,
            "Unknown", "Maintenance",
            ServiceReady: false, OperationalReady: false,
            ["Runtime projection reader is not registered."],
            0, false, []));
}

internal sealed class RuntimeProjectionReader(
    ICommandStore commandStore,
    IRuntimeVersionClock versionClock,
    RuntimeConsistencyGate consistencyGate,
    IOptions<RuntimeProjectionOptions> projectionOptions,
    TimeProvider timeProvider,
    IRuntimeOperatingModeCoordinator? modeCoordinator = null) : IRuntimeProjectionReader, IRuntimeProjectionSnapshot
{
    private const int ActiveCommandSnapshotLimit = 256;
    private static readonly string[] DisabledReasons =
    [
        "TODO_SITE_CONFIRMATION: PLC/device ICD and safety interlocks are not frozen.",
        "TODO_SITE_CONFIRMATION: Production geometry and routing values are unconfigured.",
    ];

    public async ValueTask<RuntimeProjection> GetSnapshotAsync(CancellationToken cancellationToken)
    {
        await consistencyGate.EnterAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await GetSnapshotUnsynchronizedAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            consistencyGate.Exit();
        }
    }

    public async ValueTask<RuntimeProjection> GetSnapshotUnsynchronizedAsync(CancellationToken cancellationToken)
    {
        var options = projectionOptions.Value;
        var active = await commandStore.GetActiveAsync(
            ActiveCommandSnapshotLimit,
            cancellationToken).ConfigureAwait(false);
        var disabledReasons = active.Truncated
            ? DisabledReasons.Append(
                $"ActiveCommandProjectionTruncated: showing {active.Commands.Count} of {active.TotalCount}; use command reconciliation before high-risk actions.").ToArray()
            : DisabledReasons;
        return new RuntimeProjection(
            versionClock.ServerEpoch,
            versionClock.SnapshotVersion,
            versionClock.LastStreamSequence,
            timeProvider.GetUtcNow(),
            modeCoordinator?.GetCurrentMode() ?? options.OperatingMode,
            options.RuntimeState,
            ServiceReady: true,
            options.OperationalReady,
            options.OperationalDisabledReasons ?? (options.OperationalReady ? [] : disabledReasons),
            active.TotalCount,
            active.Truncated,
            active.Commands.Select(command => new RuntimeCommandProjection(
                command.Id,
                command.CommandType,
                command.Status,
                command.Version,
                command.UpdatedAt,
                command.CorrelationId,
                command.FailureCode,
                command.FailureDetail)).ToArray());
    }
}
