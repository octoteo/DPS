using Domec.DPS.Application.Runtime;

namespace Domec.DPS.Runtime;

internal sealed class RuntimeVersionClock : IRuntimeVersionClock
{
    private long _snapshotVersion = 1;
    private long _streamSequence;

    public RuntimeVersionClock()
    {
        ServerEpoch = Guid.NewGuid().ToString("D");
    }

    public string ServerEpoch { get; }

    public long SnapshotVersion => Interlocked.Read(ref _snapshotVersion);

    public long LastStreamSequence => Interlocked.Read(ref _streamSequence);

    public (long SnapshotVersion, long StreamSequence) Advance()
    {
        var snapshot = Interlocked.Increment(ref _snapshotVersion);
        var sequence = Interlocked.Increment(ref _streamSequence);
        return (snapshot, sequence);
    }
}
