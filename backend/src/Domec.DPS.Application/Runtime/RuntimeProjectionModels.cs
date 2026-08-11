using Domec.DPS.Domain.Commands;

namespace Domec.DPS.Application.Runtime;

public sealed record RuntimeCommandProjection(
    Guid CommandId,
    string CommandType,
    ProductionCommandStatus State,
    long Version,
    DateTimeOffset UpdatedAt,
    string CorrelationId,
    string? FailureCode,
    string? FailureDetail);

public sealed record RuntimeProjection(
    string ServerEpoch,
    long SnapshotVersion,
    long LastStreamSequence,
    DateTimeOffset GeneratedAt,
    string OperatingMode,
    string RuntimeState,
    bool ServiceReady,
    bool OperationalReady,
    IReadOnlyList<string> OperationalDisabledReasons,
    int ActiveCommandCount,
    bool ActiveCommandsTruncated,
    IReadOnlyList<RuntimeCommandProjection> ActiveCommands);

public interface IRuntimeProjectionReader
{
    ValueTask<RuntimeProjection> GetSnapshotAsync(CancellationToken cancellationToken);
}

public interface IRuntimeVersionClock
{
    string ServerEpoch { get; }

    long SnapshotVersion { get; }

    long LastStreamSequence { get; }

    (long SnapshotVersion, long StreamSequence) Advance();
}

public sealed record RuntimeEventCursor(
    string ServerEpoch,
    long SnapshotVersion,
    long StreamSequence);
