using System.Collections.Concurrent;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Realtime;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Domain.Commands;
using Domec.DPS.Runtime.Projection;

namespace Domec.DPS.Runtime.Tests;

public sealed class SnapshotGapTests
{
    private static readonly DateTimeOffset Now =
        new(2026, 8, 14, 1, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Server_stream_sequence_is_strictly_monotonic_without_gaps()
    {
        var clock = new RuntimeVersionClock();

        Assert.Equal(0, clock.LastStreamSequence);
        Assert.Equal(1, clock.SnapshotVersion);
        Assert.False(string.IsNullOrEmpty(clock.ServerEpoch));

        var previousSnapshot = clock.SnapshotVersion;
        var previousStream = clock.LastStreamSequence;
        for (var index = 1; index <= 32; index++)
        {
            var (snapshotVersion, streamSequence) = clock.Advance();
            Assert.Equal(previousSnapshot + 1, snapshotVersion);
            Assert.Equal(previousStream + 1, streamSequence);
            Assert.Equal(snapshotVersion, clock.SnapshotVersion);
            Assert.Equal(streamSequence, clock.LastStreamSequence);
            previousSnapshot = snapshotVersion;
            previousStream = streamSequence;
        }
    }

    [Fact]
    public async Task Snapshot_last_stream_sequence_lets_client_drop_buffered_events_without_losing_data()
    {
        // The Bootstrap → SignalR(subscribe+buffer) → Snapshot ordering is the canonical
        // seamless-handoff scheme: the client discards every buffered event whose
        // streamSeq <= snapshot.lastStreamSeq and continues applying the rest.
        // The Server side of the contract is: snapshot.LastStreamSequence MUST be
        // >= every already-emitted event's streamSeq, so that the client never re-applies
        // a committed event and never misses a subsequent one.
        var clock = new RuntimeVersionClock();
        var store = new FakeCommandStore();
        var projectionReader = new RuntimeProjectionReader(
            store,
            clock,
            new RuntimeConsistencyGate(),
            Microsoft.Extensions.Options.Options.Create(new Domec.DPS.Runtime.Projection.RuntimeProjectionOptions()),
            new FixedTimeProvider(Now));

        // Emit three events that would be buffered by a connected SignalR client.
        var cursor1 = NextCursor(clock);
        var cursor2 = NextCursor(clock);
        var cursor3 = NextCursor(clock);
        Assert.Equal(1, cursor1.StreamSequence);
        Assert.Equal(2, cursor2.StreamSequence);
        Assert.Equal(3, cursor3.StreamSequence);

        var snapshot = await projectionReader.GetSnapshotAsync(CancellationToken.None);

        Assert.Equal(clock.LastStreamSequence, snapshot.LastStreamSequence);
        Assert.Equal(3, snapshot.LastStreamSequence);
        Assert.Equal(clock.ServerEpoch, snapshot.ServerEpoch);
        Assert.Equal(clock.SnapshotVersion, snapshot.SnapshotVersion);
    }

    [Fact]
    public void Server_epoch_changes_on_clock_reconstruction_so_clients_must_rebootstrap()
    {
        // When the Server Runtime restarts, RuntimeVersionClock generates a new ServerEpoch.
        // Clients observing a changed epoch MUST re-Bootstrap and re-Snapshot before applying
        // any further events, because the previous epoch's pending Outbox events are
        // superseded by SqlSugarRealtimeOutboxStore.SupersedeOtherEpochsAsync.
        var firstEpoch = new RuntimeVersionClock();
        var secondEpoch = new RuntimeVersionClock();

        Assert.False(
            string.Equals(firstEpoch.ServerEpoch, secondEpoch.ServerEpoch, StringComparison.Ordinal),
            "A reconstructed RuntimeVersionClock must produce a new ServerEpoch so clients detect the change.");

        // The durable Outbox persists events tagged with the producing epoch; the dispatcher
        // only reads events whose ServerEpoch matches the current clock. The contract
        // guarantee is that a changed epoch forces clients to re-Bootstrap, which the
        // Server enforces by superseding the prior epoch's pending events.
        Assert.NotEqual(firstEpoch.ServerEpoch, secondEpoch.ServerEpoch);
    }

    [Fact]
    public async Task Snapshot_includes_current_complete_active_command_state()
    {
        var clock = new RuntimeVersionClock();
        var store = new FakeCommandStore();
        var projectionReader = new RuntimeProjectionReader(
            store,
            clock,
            new RuntimeConsistencyGate(),
            Microsoft.Extensions.Options.Options.Create(new Domec.DPS.Runtime.Projection.RuntimeProjectionOptions()),
            new FixedTimeProvider(Now));

        var command = ProductionCommand.Create(
            Guid.NewGuid(),
            "System.Ping",
            "{}",
            "hash-1",
            "user-1",
            "corr-1",
            reason: null,
            expectedVersion: null,
            Now);
        var cursor = NextCursor(clock);
        await store.AcceptAsync(command, cursor, CancellationToken.None);

        var snapshot = await projectionReader.GetSnapshotAsync(CancellationToken.None);

        Assert.Equal(1, snapshot.ActiveCommandCount);
        Assert.False(snapshot.ActiveCommandsTruncated);
        Assert.Single(snapshot.ActiveCommands);
        Assert.Equal(command.Id, snapshot.ActiveCommands[0].CommandId);
        Assert.Equal(command.CommandType, snapshot.ActiveCommands[0].CommandType);
        Assert.Equal(command.Status, snapshot.ActiveCommands[0].State);
        Assert.Equal(cursor.StreamSequence, snapshot.LastStreamSequence);
    }

    [Fact]
    public async Task Snapshot_truncates_active_command_projection_when_store_exceeds_limit()
    {
        // RuntimeProjectionReader.ActiveCommandSnapshotLimit is 256. When the store
        // returns more, the Snapshot signals truncation and surfaces a disabled reason
        // so high-risk Commands cannot proceed against a partial Projection.
        var clock = new RuntimeVersionClock();
        var store = new FakeCommandStore();
        var projectionReader = new RuntimeProjectionReader(
            store,
            clock,
            new RuntimeConsistencyGate(),
            Microsoft.Extensions.Options.Options.Create(new Domec.DPS.Runtime.Projection.RuntimeProjectionOptions()),
            new FixedTimeProvider(Now));

        for (var index = 0; index < 300; index++)
        {
            var command = ProductionCommand.Create(
                Guid.NewGuid(),
                "System.Ping",
                "{}",
                $"hash-{index}",
                "user-1",
                $"corr-{index}",
                reason: null,
                expectedVersion: null,
                Now);
            await store.AcceptAsync(command, NextCursor(clock), CancellationToken.None);
        }

        var snapshot = await projectionReader.GetSnapshotAsync(CancellationToken.None);

        Assert.Equal(300, snapshot.ActiveCommandCount);
        Assert.True(snapshot.ActiveCommandsTruncated);
        Assert.NotEmpty(snapshot.OperationalDisabledReasons);
    }

    private static RuntimeEventCursor NextCursor(RuntimeVersionClock clock)
    {
        var (snapshotVersion, streamSequence) = clock.Advance();
        return new RuntimeEventCursor(clock.ServerEpoch, snapshotVersion, streamSequence);
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }

    private sealed class FakeCommandStore : ICommandStore
    {
        private readonly ConcurrentDictionary<Guid, ProductionCommand> _commands = new();

        public ValueTask<CommandAcceptance> AcceptAsync(
            ProductionCommand command,
            RuntimeEventCursor cursor,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            _commands[command.Id] = command;
            return ValueTask.FromResult(new CommandAcceptance(CommandAcceptanceKind.Created, command));
        }

        public ValueTask UpdateAsync(
            ProductionCommand command,
            string eventType,
            RuntimeEventCursor cursor,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            _commands[command.Id] = command;
            return ValueTask.CompletedTask;
        }

        public ValueTask<ProductionCommand?> FindAsync(Guid commandId, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            _commands.TryGetValue(commandId, out var command);
            return ValueTask.FromResult(command);
        }

        public ValueTask<ActiveCommandPage> GetActiveAsync(int limit, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var all = _commands.Values.ToArray();
            return ValueTask.FromResult(new ActiveCommandPage(all.Take(limit).ToArray(), all.Length));
        }

        public ValueTask<IReadOnlyList<ProductionCommand>> GetRecoveryCandidatesAsync(
            int batchSize,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            IReadOnlyList<ProductionCommand> result = _commands.Values
                .Where(command => command.Status is ProductionCommandStatus.Accepted or ProductionCommandStatus.Executing)
                .Take(batchSize)
                .ToArray();
            return ValueTask.FromResult(result);
        }
    }
}
