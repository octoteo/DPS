using System.Security.Cryptography;
using System.Text;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Application.Production;
using System.Text.Json;
using Domec.DPS.Domain.Commands;
using Domec.DPS.Persistence.SqlSugar;
using Domec.DPS.Persistence.SqlSugar.Migrations;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SqlSugar;

namespace Domec.DPS.Persistence.IntegrationTests;

public sealed class SqlSugarProductionSideEffectStoreTests : IAsyncLifetime
{
    private readonly string _directory = Path.Combine(
        Path.GetTempPath(),
        "Domec.DPS.Tests.SideEffects",
        Guid.NewGuid().ToString("N"));

    public Task InitializeAsync()
    {
        Directory.CreateDirectory(_directory);
        return Task.CompletedTask;
    }

    public Task DisposeAsync()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }

        return Task.CompletedTask;
    }

    [Fact]
    public async Task Conveyor_checkpoint_survives_restart_and_replayed_request_after_reset()
    {
        const string point = "Station3011.ScanRequest";
        var cycleId = Guid.NewGuid();
        var high = Command(InspectionSignalKinds.QrRequest);
        var low = Command(InspectionSignalKinds.ConveyorReset);
        await using (var first = await CreateProviderAsync("checkpoint.db"))
        {
            var store = first.GetRequiredService<ICommandStore>();
            await store.AcceptAsync(high, Cursor(1), CancellationToken.None);
        }
        await using var restarted = await CreateProviderAsync("checkpoint.db");
        var commands = restarted.GetRequiredService<ICommandStore>();
        var checkpoints = restarted.GetRequiredService<IConveyorCheckpointReader>();
        Assert.Equal(new ConveyorCheckpoint(point, true, cycleId), Assert.Single(await checkpoints.ReadAsync(CancellationToken.None)));
        await commands.AcceptAsync(low, Cursor(2), CancellationToken.None);
        var replay = await commands.AcceptAsync(high, Cursor(3), CancellationToken.None);
        Assert.Equal(CommandAcceptanceKind.Duplicate, replay.Kind);
        Assert.Equal(new ConveyorCheckpoint(point, false, cycleId), Assert.Single(await checkpoints.ReadAsync(CancellationToken.None)));

        ProductionCommand Command(string kind)
        {
            var intent = new InspectionSignalIntent(kind, ConveyorPoint: point, CycleId: cycleId);
            var json = JsonSerializer.Serialize(intent);
            var command = ProductionCommand.Create(Guid.NewGuid(), CommandTypes.InspectionProcessSignal,
                json, "hash", "system:inspection", "test", null, null, DateTimeOffset.UtcNow);
            command.TransitionTo(ProductionCommandStatus.Validating, DateTimeOffset.UtcNow);
            command.TransitionTo(ProductionCommandStatus.Accepted, DateTimeOffset.UtcNow);
            return command;
        }
    }

    [Theory]
    [InlineData("PalletizerRobot.V1:Operation.WritePickTask")]
    [InlineData("PalletizerRobot.V1:Operation.WritePlaceTask")]
    [InlineData("Conveyor.V1:Operation.StationPickDoneWriteback")]
    [InlineData("Conveyor.V1:Operation.PickChannelAdmission")]
    public async Task RestartRetiresPendingMotionWithoutSendingIt(string operation)
    {
        await using var provider = await CreateProviderAsync();
        var effects = provider.GetRequiredService<IProductionSideEffectStore>();
        var store = provider.GetRequiredService<ICommandStore>();
        var now = DateTimeOffset.UtcNow;
        var command = await CreateExecutingAsync(store, now);
        var plan = CreatePlan(command.Id, now.AddSeconds(1));
        plan = plan with { SideEffect = plan.SideEffect with { OperationKey = operation } };
        await effects.StageAsync(command, plan, Cursor(3), CancellationToken.None);
        var stale = await effects.TryClaimStalePalletizerAsync("next", now.AddSeconds(2), CancellationToken.None);
        Assert.NotNull(stale);
        var result = new SideEffectDispatchResult(Guid.NewGuid(), stale.DispatchId, stale.EffectId, command.Id,
            SideEffectOutcome.NotDispatched, now.AddSeconds(3), "RestartRequiresReadmission", "重启后重新核对");
        command.TransitionTo(ProductionCommandStatus.Failed, result.CompletedAt, result.ProtocolCode, result.Detail);
        await effects.CompleteAsync(command, result, Cursor(4), CancellationToken.None);
        Assert.Equal(ProductionCommandStatus.Failed, (await store.FindAsync(command.Id, CancellationToken.None))!.Status);
        Assert.Null(await effects.TryClaimPendingAsync("next", now.AddSeconds(4), CancellationToken.None));
        Assert.Equal("NotDispatched", Text(provider.GetRequiredService<ISqlSugarClient>(),
            "SELECT outcome FROM device_dispatch_journal;"));
    }

    [Fact]
    public async Task PendingPlaceDispatchGuardsOnlyItsOwnTask()
    {
        await using var provider = await CreateProviderAsync();
        var repository = provider.GetRequiredService<Domec.DPS.Application.Production.IInspectionRepository>();
        var effects = provider.GetRequiredService<IProductionSideEffectStore>();
        var now = DateTimeOffset.UtcNow;
        var command = await CreateExecutingAsync(provider.GetRequiredService<ICommandStore>(), now);
        var taskId = Guid.NewGuid();
        var plan = CreatePlan(command.Id, now.AddSeconds(1));
        var payload = System.Text.Json.JsonSerializer.Serialize(new { taskId });
        plan = plan with
        {
            BusinessIntent = plan.BusinessIntent with { PayloadJson = payload },
            SideEffect = plan.SideEffect with { OperationKey = "PalletizerRobot.V1:Operation.WritePlaceTask", PayloadJson = payload }
        };
        Assert.False(await repository.HasPlaceDispatchAsync(taskId, CancellationToken.None));
        await effects.StageAsync(command, plan, Cursor(3), CancellationToken.None);
        Assert.True(await repository.HasPlaceDispatchAsync(taskId, CancellationToken.None));
        Assert.False(await repository.HasPlaceDispatchAsync(Guid.NewGuid(), CancellationToken.None));
    }

    [Fact]
    public async Task StageAndSucceededResultCommitEachAtomicBoundaryAndDeduplicateInboxReplay()
    {
        await using var provider = await CreateProviderAsync();
        var commandStore = provider.GetRequiredService<ICommandStore>();
        var sideEffects = provider.GetRequiredService<IProductionSideEffectStore>();
        var database = provider.GetRequiredService<ISqlSugarClient>();
        var now = new DateTimeOffset(2026, 8, 26, 1, 2, 3, TimeSpan.Zero);
        var command = await CreateExecutingAsync(commandStore, now);
        var plan = CreatePlan(command.Id, now.AddSeconds(1));

        var staged = await sideEffects.StageAsync(command, plan, Cursor(3), CancellationToken.None);

        Assert.Equal(SideEffectStageKind.Created, staged.Kind);
        Assert.Equal(1, Scalar(database, "SELECT COUNT(*) FROM production_intents;"));
        Assert.Equal(1, Scalar(database, "SELECT COUNT(*) FROM device_outbox;"));
        Assert.Equal(3, Scalar(database, "SELECT COUNT(*) FROM outbox_events;"));
        var checkpoints = provider.GetRequiredService<IConveyorCheckpointReader>();
        Assert.False(await checkpoints.HasWritebackAsync(command.Id, Guid.Empty, "Test.Intent", CancellationToken.None));
        Assert.Equal("Pending", Text(database, "SELECT state FROM device_outbox;"));

        var dispatch = await sideEffects.TryClaimPendingAsync(
            "epoch-r2",
            now.AddSeconds(2),
            CancellationToken.None);
        Assert.NotNull(dispatch);
        Assert.Equal(1, dispatch.Attempt);
        Assert.Equal("Dispatching", Text(database, "SELECT state FROM device_outbox;"));
        Assert.Equal(1, Scalar(database, "SELECT COUNT(*) FROM device_dispatch_journal;"));

        var result = new SideEffectDispatchResult(
            Guid.NewGuid(),
            dispatch.DispatchId,
            dispatch.EffectId,
            dispatch.CommandId,
            SideEffectOutcome.Succeeded,
            now.AddSeconds(3),
            "PLC-DONE");
        command.TransitionTo(ProductionCommandStatus.Completed, result.CompletedAt);
        var completion = await sideEffects.CompleteAsync(command, result, Cursor(4), CancellationToken.None);

        Assert.False(completion.Duplicate);
        Assert.Equal(ProductionCommandStatus.Completed, completion.Command.Status);
        Assert.Equal("Completed", Text(database, "SELECT status FROM production_intents;"));
        Assert.Equal("Completed", Text(database, "SELECT state FROM device_outbox;"));
        Assert.Equal("Succeeded", Text(database, "SELECT outcome FROM device_outbox;"));
        Assert.Equal(1, Scalar(database, "SELECT COUNT(*) FROM device_inbox;"));
        Assert.Equal(1, Scalar(database, "SELECT COUNT(*) FROM side_effect_audit;"));
        Assert.Equal(4, Scalar(database, "SELECT COUNT(*) FROM outbox_events;"));

        var replay = await sideEffects.CompleteAsync(command, result, Cursor(5), CancellationToken.None);

        Assert.True(replay.Duplicate);
        Assert.True(await checkpoints.HasWritebackAsync(Guid.Empty, command.Id, "Test.Intent", CancellationToken.None));
        Assert.False(await checkpoints.HasWritebackAsync(command.Id, Guid.Empty, "Other", CancellationToken.None));
        Assert.Equal(ProductionCommandStatus.Completed, replay.Command.Status);
        Assert.Equal(1, Scalar(database, "SELECT COUNT(*) FROM device_inbox;"));
        Assert.Equal(1, Scalar(database, "SELECT COUNT(*) FROM side_effect_audit;"));
        Assert.Equal(4, Scalar(database, "SELECT COUNT(*) FROM outbox_events;"));
    }

    [Fact]
    public async Task HasWriteback_unblocks_after_terminal_writeback_failure()
    {
        await using var provider = await CreateProviderAsync();
        var commandStore = provider.GetRequiredService<ICommandStore>();
        var sideEffects = provider.GetRequiredService<IProductionSideEffectStore>();
        var checkpoints = provider.GetRequiredService<IConveyorCheckpointReader>();
        var now = new DateTimeOffset(2026, 8, 26, 2, 0, 0, TimeSpan.Zero);
        var command = await CreateExecutingAsync(commandStore, now);
        var plan = CreatePlan(command.Id, now.AddSeconds(1));
        await sideEffects.StageAsync(command, plan, Cursor(3), CancellationToken.None);
        Assert.False(await checkpoints.HasWritebackAsync(Guid.Empty, command.Id, "Test.Intent", CancellationToken.None));

        var dispatch = Assert.IsType<DeviceSideEffectDispatch>(await sideEffects.TryClaimPendingAsync(
            "epoch-1", now.AddSeconds(2), CancellationToken.None));
        var failed = new SideEffectDispatchResult(
            Guid.NewGuid(),
            dispatch.DispatchId,
            dispatch.EffectId,
            dispatch.CommandId,
            SideEffectOutcome.RemoteFailed,
            now.AddSeconds(3),
            "PLC-ERR",
            "write failed");
        command.TransitionTo(ProductionCommandStatus.Failed, failed.CompletedAt, "SideEffectRemoteFailed", failed.Detail);
        await sideEffects.CompleteAsync(command, failed, Cursor(4), CancellationToken.None);

        Assert.True(await checkpoints.HasWritebackAsync(Guid.Empty, command.Id, "Test.Intent", CancellationToken.None));
    }

    [Fact]
    public async Task NotDispatchedReturnsTheSameDurableIntentToPendingForANewAttempt()
    {
        await using var provider = await CreateProviderAsync();
        var commandStore = provider.GetRequiredService<ICommandStore>();
        var sideEffects = provider.GetRequiredService<IProductionSideEffectStore>();
        var database = provider.GetRequiredService<ISqlSugarClient>();
        var now = new DateTimeOffset(2026, 8, 26, 2, 0, 0, TimeSpan.Zero);
        var command = await CreateExecutingAsync(commandStore, now);
        var plan = CreatePlan(command.Id, now.AddSeconds(1));
        await sideEffects.StageAsync(command, plan, Cursor(3), CancellationToken.None);
        var first = Assert.IsType<DeviceSideEffectDispatch>(await sideEffects.TryClaimPendingAsync(
            "epoch-r2", now.AddSeconds(2), CancellationToken.None));
        var result = new SideEffectDispatchResult(
            Guid.NewGuid(), first.DispatchId, first.EffectId, first.CommandId,
            SideEffectOutcome.NotDispatched, now.AddSeconds(3), Detail: "Binding rejected before I/O.");

        var completion = await sideEffects.CompleteAsync(command, result, Cursor(4), CancellationToken.None);
        var second = Assert.IsType<DeviceSideEffectDispatch>(await sideEffects.TryClaimPendingAsync(
            "epoch-r2", now.AddSeconds(4), CancellationToken.None));

        Assert.False(completion.Duplicate);
        Assert.Equal(ProductionCommandStatus.Executing, completion.Command.Status);
        Assert.Equal(first.EffectId, second.EffectId);
        Assert.NotEqual(first.DispatchId, second.DispatchId);
        Assert.Equal(2, second.Attempt);
        Assert.Equal(1, Scalar(database, "SELECT COUNT(*) FROM device_outbox;"));
        Assert.Equal(2, Scalar(database, "SELECT COUNT(*) FROM device_dispatch_journal;"));
        Assert.Equal("Staged", Text(database, "SELECT status FROM production_intents;"));
    }

    [Fact]
    public async Task ClaimedButUnfinishedDispatchIsDiscoverableAfterRestartBoundary()
    {
        await using var provider = await CreateProviderAsync();
        var commandStore = provider.GetRequiredService<ICommandStore>();
        var sideEffects = provider.GetRequiredService<IProductionSideEffectStore>();
        var now = new DateTimeOffset(2026, 8, 26, 3, 0, 0, TimeSpan.Zero);
        var command = await CreateExecutingAsync(commandStore, now);
        await sideEffects.StageAsync(command, CreatePlan(command.Id, now.AddSeconds(1)), Cursor(3), CancellationToken.None);
        var claimed = Assert.IsType<DeviceSideEffectDispatch>(await sideEffects.TryClaimPendingAsync(
            "epoch-before-crash", now.AddSeconds(2), CancellationToken.None));

        var incomplete = await sideEffects.GetIncompleteDispatchesAsync(10, CancellationToken.None);

        var recovered = Assert.Single(incomplete);
        Assert.Equal(claimed, recovered);
    }

    [Fact]
    public async Task TxARollsBackIntentOutboxAndRealtimeTogetherWhenAnyInsertFails()
    {
        await using var provider = await CreateProviderAsync();
        var commandStore = provider.GetRequiredService<ICommandStore>();
        var sideEffects = provider.GetRequiredService<IProductionSideEffectStore>();
        var database = provider.GetRequiredService<ISqlSugarClient>();
        var now = new DateTimeOffset(2026, 8, 26, 4, 0, 0, TimeSpan.Zero);
        var firstCommand = await CreateExecutingAsync(commandStore, now);
        var firstPlan = CreatePlan(firstCommand.Id, now.AddSeconds(1));
        await sideEffects.StageAsync(firstCommand, firstPlan, Cursor(3), CancellationToken.None);

        var secondCommand = await CreateExecutingAsync(commandStore, now.AddMinutes(1), sequenceOffset: 10);
        var conflictingPlan = CreatePlan(secondCommand.Id, now.AddMinutes(1).AddSeconds(1)) with
        {
            BusinessIntent = CreatePlan(secondCommand.Id, now).BusinessIntent with
            {
                IntentId = firstPlan.BusinessIntent.IntentId,
            },
        };
        var intentsBefore = Scalar(database, "SELECT COUNT(*) FROM production_intents;");
        var effectsBefore = Scalar(database, "SELECT COUNT(*) FROM device_outbox;");
        var realtimeBefore = Scalar(database, "SELECT COUNT(*) FROM outbox_events;");

        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await sideEffects.StageAsync(secondCommand, conflictingPlan, Cursor(13), CancellationToken.None));

        Assert.Equal(intentsBefore, Scalar(database, "SELECT COUNT(*) FROM production_intents;"));
        Assert.Equal(effectsBefore, Scalar(database, "SELECT COUNT(*) FROM device_outbox;"));
        Assert.Equal(realtimeBefore, Scalar(database, "SELECT COUNT(*) FROM outbox_events;"));
    }

    [Theory]
    [InlineData(SideEffectOutcome.DispatchedButUnknown, ProductionCommandStatus.Unknown)]
    [InlineData(SideEffectOutcome.ProtocolRejected, ProductionCommandStatus.Failed)]
    [InlineData(SideEffectOutcome.RemoteRejected, ProductionCommandStatus.Rejected)]
    [InlineData(SideEffectOutcome.RemoteFailed, ProductionCommandStatus.Failed)]
    [InlineData(SideEffectOutcome.Succeeded, ProductionCommandStatus.Completed)]
    public async Task EveryTerminalOutcomePersistsWithoutCollapsingItsSideEffectClassification(
        SideEffectOutcome outcome,
        ProductionCommandStatus commandStatus)
    {
        await using var provider = await CreateProviderAsync();
        var commandStore = provider.GetRequiredService<ICommandStore>();
        var sideEffects = provider.GetRequiredService<IProductionSideEffectStore>();
        var database = provider.GetRequiredService<ISqlSugarClient>();
        var now = new DateTimeOffset(2026, 8, 26, 5, 0, 0, TimeSpan.Zero);
        var command = await CreateExecutingAsync(commandStore, now);
        await sideEffects.StageAsync(command, CreatePlan(command.Id, now), Cursor(3), CancellationToken.None);
        var dispatch = Assert.IsType<DeviceSideEffectDispatch>(await sideEffects.TryClaimPendingAsync(
            "epoch-outcome", now.AddSeconds(1), CancellationToken.None));
        var result = new SideEffectDispatchResult(
            Guid.NewGuid(), dispatch.DispatchId, dispatch.EffectId, dispatch.CommandId,
            outcome, now.AddSeconds(2), "RAW-CODE", "outcome evidence");
        command.TransitionTo(commandStatus, result.CompletedAt, outcome.ToString(), result.Detail);

        await sideEffects.CompleteAsync(command, result, Cursor(4), CancellationToken.None);

        Assert.Equal(commandStatus, Enum.Parse<ProductionCommandStatus>(
            Text(database, "SELECT status FROM command_records;")));
        Assert.Equal(outcome.ToString(), Text(database, "SELECT outcome FROM device_outbox;"));
        Assert.Equal(outcome.ToString(), Text(database, "SELECT outcome FROM side_effect_audit;"));
        Assert.Equal("RAW-CODE", Text(database, "SELECT protocol_code FROM side_effect_audit;"));
    }

    [Fact]
    public async Task TxBRollsBackInboxFactAuditAndOutboxWhenRealtimeInsertFails()
    {
        await using var provider = await CreateProviderAsync();
        var commandStore = provider.GetRequiredService<ICommandStore>();
        var sideEffects = provider.GetRequiredService<IProductionSideEffectStore>();
        var database = provider.GetRequiredService<ISqlSugarClient>();
        var now = new DateTimeOffset(2026, 8, 26, 6, 0, 0, TimeSpan.Zero);
        var command = await CreateExecutingAsync(commandStore, now);
        await sideEffects.StageAsync(command, CreatePlan(command.Id, now), Cursor(3), CancellationToken.None);
        var dispatch = Assert.IsType<DeviceSideEffectDispatch>(await sideEffects.TryClaimPendingAsync(
            "epoch-txb", now.AddSeconds(1), CancellationToken.None));
        var result = new SideEffectDispatchResult(
            Guid.NewGuid(), dispatch.DispatchId, dispatch.EffectId, dispatch.CommandId,
            SideEffectOutcome.Succeeded, now.AddSeconds(2), "DONE");
        command.TransitionTo(ProductionCommandStatus.Completed, result.CompletedAt);

        // Cursor(3) 与 Tx A 的 Realtime Outbox 唯一键冲突，故障发生在 Tx B 的最后一步。
        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await sideEffects.CompleteAsync(command, result, Cursor(3), CancellationToken.None));

        Assert.Equal(0, Scalar(database, "SELECT COUNT(*) FROM device_inbox;"));
        Assert.Equal(0, Scalar(database, "SELECT COUNT(*) FROM side_effect_audit;"));
        Assert.Equal("Dispatching", Text(database, "SELECT state FROM device_outbox;"));
        Assert.Equal("Staged", Text(database, "SELECT status FROM production_intents;"));
        Assert.Equal("Executing", Text(database, "SELECT status FROM command_records;"));
        Assert.Equal(0, Scalar(database,
            "SELECT COUNT(*) FROM device_dispatch_journal WHERE completed_at IS NOT NULL;"));

        var retried = await sideEffects.CompleteAsync(command, result, Cursor(4), CancellationToken.None);
        Assert.False(retried.Duplicate);
        Assert.Equal("Completed", Text(database, "SELECT status FROM command_records;"));
        Assert.Equal(1, Scalar(database, "SELECT COUNT(*) FROM device_inbox;"));
        Assert.Equal(1, Scalar(database, "SELECT COUNT(*) FROM side_effect_audit;"));
    }

    private async Task<ServiceProvider> CreateProviderAsync(string? databaseFile = null)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Persistence:Dps:DatabasePath"] = Path.Combine(_directory, databaseFile ?? $"production-{Guid.NewGuid():N}.db"),
                ["Persistence:Dps:BusyTimeoutSeconds"] = "5",
            })
            .Build();
        var services = new ServiceCollection();
        services.AddDpsPersistence(configuration);
        var provider = services.BuildServiceProvider(validateScopes: true);
        await provider.GetRequiredService<IBusinessDatabaseMigrator>().MigrateAsync(CancellationToken.None);
        return provider;
    }

    private static async Task<ProductionCommand> CreateExecutingAsync(
        ICommandStore store,
        DateTimeOffset now,
        long sequenceOffset = 0)
    {
        var payload = "{}";
        var command = ProductionCommand.Create(
            Guid.NewGuid(),
            "Test.DeviceSideEffect",
            payload,
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(payload))),
            "operator-r2",
            Guid.NewGuid().ToString("N"),
            "R2 integration test",
            null,
            now);
        command.TransitionTo(ProductionCommandStatus.Validating, now);
        command.TransitionTo(ProductionCommandStatus.Accepted, now);
        await store.AcceptAsync(command, Cursor(sequenceOffset + 1), CancellationToken.None);
        command.TransitionTo(ProductionCommandStatus.Executing, now.AddMilliseconds(1));
        await store.UpdateAsync(command, "CommandExecuting", Cursor(sequenceOffset + 2), CancellationToken.None);
        return command;
    }

    private static ProductionSideEffectPlan CreatePlan(Guid commandId, DateTimeOffset now)
    {
        var intentId = Guid.NewGuid();
        return new ProductionSideEffectPlan(
            new ProductionIntent(intentId, commandId, "Test.Intent", "{\"target\":\"S1\"}", now),
            new DeviceSideEffectIntent(
                Guid.NewGuid(), commandId, "PLC-01", "Test.Invoke", "{\"reqSeq\":1}",
                $"{commandId:D}:Test.Invoke", now));
    }

    private static RuntimeEventCursor Cursor(long sequence) => new("epoch-r2", sequence, sequence);

    private static int Scalar(ISqlSugarClient database, string sql) => database.Ado.GetInt(sql);

    private static string Text(ISqlSugarClient database, string sql) => database.Ado.GetString(sql);
}
