using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Runtime;

namespace Domec.DPS.Runtime.Projection;

internal sealed class RuntimeProjectionReader(
    ICommandStore commandStore,
    IRuntimeVersionClock versionClock,
    RuntimeConsistencyGate consistencyGate,
    TimeProvider timeProvider) : IRuntimeProjectionReader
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
                "Unknown",
                "Maintenance",
                ServiceReady: true,
                OperationalReady: false,
                disabledReasons,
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
        finally
        {
            consistencyGate.Exit();
        }
    }
}
