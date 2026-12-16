using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Materials;
using Domec.DPS.Application.Pallets;
using Domec.DPS.Application.Production;
using Domec.DPS.Application.Realtime;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Domain.Commands;
using Domec.DPS.Domain.Production;
using Domec.DPS.Persistence.SqlSugar;
using Domec.DPS.Persistence.SqlSugar.Migrations;
using Domec.DPS.Runtime.Commands;
using Domec.DPS.Runtime.Devices;
using Domec.DPS.Runtime.Production;
using Domec.DPS.Server.Security;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Domec.DPS.Server.IntegrationTests;

/// <summary>
/// 生产单据编辑/删除的执行器与门禁证据提供器一致性测试。
///
/// 使用真实 SQLite 持久化（含迁移）、真实执行器与真实门禁证据提供器，
/// 仅替换矩阵同步器以观察联动范围；叉车生命周期服务使用真实实现，
/// 从而覆盖「事务提交后不得因非物理工位抛出 ArgumentOutOfRangeException」回归。
/// </summary>
public sealed class PalletOrderGuardIntegrationTests : IDisposable
{
    private static readonly JsonSerializerOptions PayloadJsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly string _directory;
    private readonly ServiceProvider _provider;
    private readonly RecordingMatrixSynchronizer _matrix = new();
    private readonly ForkliftOfflineSafetyService _forklift = new();
    private readonly TestVersionClock _clock = new();

    public PalletOrderGuardIntegrationTests()
    {
        _directory = Path.Combine(Path.GetTempPath(), "dps-order-guards-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_directory);
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Persistence:Dps:DatabasePath"] = Path.Combine(_directory, "dps.db"),
                ["Persistence:Dps:BusyTimeoutSeconds"] = "5",
            })
            .Build();
        var services = new ServiceCollection();
        services.AddDpsPersistence(configuration);
        services.AddSingleton<IRuntimeVersionClock>(_clock);
        services.AddSingleton<TimeProvider>(TimeProvider.System);
        services.AddSingleton<IPalletStationMatrixSynchronizer>(_matrix);
        services.AddSingleton(_forklift);
        _provider = services.BuildServiceProvider();
        _provider.GetRequiredService<IBusinessDatabaseMigrator>()
            .MigrateAsync(CancellationToken.None).GetAwaiter().GetResult();
    }

    public void Dispose()
    {
        _provider.Dispose();
        try
        {
            Directory.Delete(_directory, recursive: true);
        }
        catch (IOException)
        {
            // 测试临时目录清理失败不影响断言结果。
        }
    }

    // ---------- 编辑：仅允许改绑工位当前绑定的启用托盘 ----------

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MaterialChangeSyncsNewRecipeOnlyAfterCommit(bool failOutbox)
    {
        var id = await SeedCycleAsync("A101", "PO202612160902");
        await ProductionApiTests.SeedOrderMaterialAsync(_provider, layers: 3);
        var intent = new PalletUpdateOrderIntent(id, null, "FG-API", null, false);
        var command = Command(CommandTypes.PalletUpdateOrder, intent, 1);
        if (failOutbox)
        {
            Database().Ado.ExecuteCommand("CREATE TRIGGER fail_edit BEFORE INSERT ON outbox_events BEGIN SELECT RAISE(ABORT,'failed'); END;");
            await Assert.ThrowsAsync<InvalidOperationException>(() => UpdateExecutor().ExecuteAsync(command, CancellationToken.None).AsTask());
            Assert.Empty(_matrix.SyncCalls);
            Assert.Equal(1, (await Production().FindPalletCycleAsync(id, CancellationToken.None))!.Version);
            return;
        }
        var result = await UpdateExecutor().ExecuteAsync(command, CancellationToken.None);
        Assert.Equal(ProductionCommandStatus.Completed, result.FinalState);
        Assert.Equal(["A101"], _matrix.SyncCalls);
        var cycle = (await Production().FindPalletStationAsync("A101", CancellationToken.None))!.CurrentCycle!;
        Assert.Equal("FG-API", cycle.Material.Code);
        Assert.Equal(3, cycle.Recipe.LayerCount);
        Assert.Equal(3, cycle.Recipe.TotalBoxes);
    }

    [Theory]
    [InlineData("Reserved")]
    [InlineData("Planned")]
    [InlineData("Submitted")]
    [InlineData("Executing")]
    [InlineData("Unknown")]
    [InlineData("Locked")]
    public async Task EditChecksStationBeforeChangingOrderButAllowsRemarks(string state)
    {
        var id = await SeedCycleAsync("A101", "PO202612160901", withCyclePallet: false);
        if (state == "Locked")
            Database().Ado.ExecuteCommand("UPDATE pallet_stations SET dispatch_mode='Locked', locked_material_code='A' WHERE pallet_station_id='A101'");
        else if (state == "Reserved")
            await InsertBarcodeLabelAsync("BC-EDIT", "InProgress", "Routed", "A101");
        else
        {
            await InsertBarcodeLabelAsync("BC-EDIT", "Completed", "Placed", null);
            await InsertPlaceTaskAsync("BC-EDIT", "A101", state);
        }

        var gate = new PalletUpdateOrderGateEvidenceProvider(Production(), Pallets(), Materials(), Inspection());
        var code = state == "Locked" ? "LockedMaterialMismatch" : "PalletCycleHasActiveTasks";
        var change = new PalletUpdateOrderIntent(id, null, "OTHER", null, false);
        var pallet = Guid.Parse(await EnsurePalletAsync("A01"));
        foreach (var intent in new[] { change, new PalletUpdateOrderIntent(id, pallet, null, null, false) })
        {
            if (state == "Locked" && intent.PalletId.HasValue) continue;
            var evidence = await gate.EvaluateAsync(GateRequest(CommandTypes.PalletUpdateOrder, intent, 1), CancellationToken.None);
            Assert.Equal(code, evidence.Code);
            var result = await UpdateExecutor().ExecuteAsync(Command(CommandTypes.PalletUpdateOrder, intent, 1), CancellationToken.None);
            Assert.Equal(code, result.FailureCode);
        }
        var remark = new PalletUpdateOrderIntent(id, null, null, "备注", false);
        var saved = await UpdateExecutor().ExecuteAsync(Command(CommandTypes.PalletUpdateOrder, remark, 1), CancellationToken.None);
        Assert.Equal(ProductionCommandStatus.Completed, saved.FinalState);
        Assert.Empty(_matrix.SyncCalls);
    }

    [Fact]
    public async Task UpdateGateAndExecutor_AllowRebindingToStationBoundActivePallet()
    {
        var cycleId = await SeedCycleAsync("A101", "PO202612160001", withCyclePallet: false);
        var palletId = Guid.Parse(await EnsurePalletAsync("A01"));
        var cycle = (await Production().FindPalletCycleAsync(cycleId, CancellationToken.None))!;
        var intent = new PalletUpdateOrderIntent(cycleId, palletId, null, null, false);

        var gate = new PalletUpdateOrderGateEvidenceProvider(Production(), Pallets(), Materials(), Inspection());
        var evidence = await gate.EvaluateAsync(GateRequest(CommandTypes.PalletUpdateOrder, intent, cycle.Version), CancellationToken.None);
        Assert.True(evidence.TargetStateEvidence, $"{evidence.Code}: {evidence.DisabledReason}");

        var result = await UpdateExecutor().ExecuteAsync(
            Command(CommandTypes.PalletUpdateOrder, intent, cycle.Version), CancellationToken.None);
        Assert.Equal(ProductionCommandStatus.Completed, result.FinalState);

        var reloaded = (await Production().FindPalletCycleAsync(cycleId, CancellationToken.None))!;
        Assert.Equal("A01", reloaded.Pallet?.Code);
        Assert.Equal(2, reloaded.Version);
        var pending = await Outbox().GetPendingAsync("EDGE-EPOCH", 50, CancellationToken.None);
        var notification = Assert.IsType<PalletStationNotification>(Assert.Single(pending).Notification);
        Assert.Equal("A101", notification.PalletStationId);
        Assert.Equal(PalletStationState.Active, notification.State);
        Assert.Equal(cycleId, notification.PalletCycleId);
        Assert.Equal(1, notification.StreamSequence);
    }

    [Fact]
    public async Task UpdateGateAndExecutor_RejectOtherPallet_WithSameBindingMismatch()
    {
        var cycleId = await SeedCycleAsync("A101", "PO202612160002", withCyclePallet: false);
        var otherPalletId = Guid.Parse(await EnsurePalletAsync("A02"));
        var cycle = (await Production().FindPalletCycleAsync(cycleId, CancellationToken.None))!;
        var intent = new PalletUpdateOrderIntent(cycleId, otherPalletId, null, null, false);

        var gate = new PalletUpdateOrderGateEvidenceProvider(Production(), Pallets(), Materials(), Inspection());
        var evidence = await gate.EvaluateAsync(GateRequest(CommandTypes.PalletUpdateOrder, intent, cycle.Version), CancellationToken.None);
        Assert.False(evidence.TargetStateEvidence);
        Assert.Equal("PalletStationPalletBindingMismatch", evidence.Code);

        var result = await UpdateExecutor().ExecuteAsync(
            Command(CommandTypes.PalletUpdateOrder, intent, cycle.Version), CancellationToken.None);
        Assert.Equal(ProductionCommandStatus.Failed, result.FinalState);
        Assert.Equal("PalletStationPalletBindingMismatch", result.FailureCode);
        Assert.Equal(evidence.DisabledReason, result.FailureDetail);
        Assert.Contains("只能使用工位当前绑定的托盘", result.FailureDetail, StringComparison.Ordinal);

        var reloaded = (await Production().FindPalletCycleAsync(cycleId, CancellationToken.None))!;
        Assert.Null(reloaded.Pallet);
        Assert.Equal(1, reloaded.Version);
        Assert.Equal(0, _clock.LastStreamSequence);
    }

    [Fact]
    public async Task UpdateGateAndExecutor_RejectUnboundStation_WithSameRequiredMessage()
    {
        var cycleId = await SeedCycleAsync("A101", "PO202612160003", withCyclePallet: false);
        var palletId = Guid.Parse(await EnsurePalletAsync("A01"));
        var db = Database();
        db.Ado.ExecuteCommand("UPDATE pallet_stations SET pallet_id = NULL WHERE pallet_station_id = 'A101';");
        var cycle = (await Production().FindPalletCycleAsync(cycleId, CancellationToken.None))!;
        var intent = new PalletUpdateOrderIntent(cycleId, palletId, null, null, false);

        var gate = new PalletUpdateOrderGateEvidenceProvider(Production(), Pallets(), Materials(), Inspection());
        var evidence = await gate.EvaluateAsync(GateRequest(CommandTypes.PalletUpdateOrder, intent, cycle.Version), CancellationToken.None);
        Assert.False(evidence.TargetStateEvidence);
        Assert.Equal("PalletStationPalletBindingRequired", evidence.Code);

        var result = await UpdateExecutor().ExecuteAsync(
            Command(CommandTypes.PalletUpdateOrder, intent, cycle.Version), CancellationToken.None);
        Assert.Equal(ProductionCommandStatus.Failed, result.FinalState);
        Assert.Equal("PalletStationPalletBindingRequired", result.FailureCode);
        Assert.Equal(evidence.DisabledReason, result.FailureDetail);
        Assert.Equal(0, _clock.LastStreamSequence);
    }

    [Fact]
    public async Task UpdateGateAndExecutor_RejectInactiveBoundPallet_WithSameMessage()
    {
        var cycleId = await SeedCycleAsync("A101", "PO202612160004");
        var inactivePalletId = Guid.Parse(await EnsurePalletAsync("A02"));
        var db = Database();
        db.Ado.ExecuteCommand(
            "UPDATE pallet_stations SET pallet_id = @pallet WHERE pallet_station_id = 'A101';",
            new global::SqlSugar.SugarParameter("@pallet", inactivePalletId.ToString("D")));
        db.Ado.ExecuteCommand("UPDATE pallets SET status = 'Inactive' WHERE pallet_id = @pallet;",
            new global::SqlSugar.SugarParameter("@pallet", inactivePalletId.ToString("D")));
        var cycle = (await Production().FindPalletCycleAsync(cycleId, CancellationToken.None))!;
        var intent = new PalletUpdateOrderIntent(cycleId, inactivePalletId, null, null, false);

        var gate = new PalletUpdateOrderGateEvidenceProvider(Production(), Pallets(), Materials(), Inspection());
        var evidence = await gate.EvaluateAsync(GateRequest(CommandTypes.PalletUpdateOrder, intent, cycle.Version), CancellationToken.None);
        Assert.False(evidence.TargetStateEvidence);
        Assert.Equal("ActivePalletRequiredForStart", evidence.Code);

        var result = await UpdateExecutor().ExecuteAsync(
            Command(CommandTypes.PalletUpdateOrder, intent, cycle.Version), CancellationToken.None);
        Assert.Equal(ProductionCommandStatus.Failed, result.FinalState);
        Assert.Equal("ActivePalletRequiredForStart", result.FailureCode);
        Assert.Equal(evidence.DisabledReason, result.FailureDetail);
        Assert.Contains("改绑托盘", result.FailureDetail, StringComparison.Ordinal);
        Assert.Equal(0, _clock.LastStreamSequence);
    }

    [Fact]
    public async Task UpdateGateAndExecutor_RejectPlacedOrder_WithSamePlacementMessage()
    {
        var cycleId = await SeedCycleAsync("A101", "PO202612160005", placedCount: 1);
        var otherPalletId = Guid.Parse(await EnsurePalletAsync("A02"));
        var cycle = (await Production().FindPalletCycleAsync(cycleId, CancellationToken.None))!;
        var intent = new PalletUpdateOrderIntent(cycleId, otherPalletId, null, null, false);

        var gate = new PalletUpdateOrderGateEvidenceProvider(Production(), Pallets(), Materials(), Inspection());
        var evidence = await gate.EvaluateAsync(GateRequest(CommandTypes.PalletUpdateOrder, intent, cycle.Version), CancellationToken.None);
        Assert.False(evidence.TargetStateEvidence);
        Assert.Equal("PalletCycleHasPlacements", evidence.Code);

        var result = await UpdateExecutor().ExecuteAsync(
            Command(CommandTypes.PalletUpdateOrder, intent, cycle.Version), CancellationToken.None);
        Assert.Equal(ProductionCommandStatus.Failed, result.FinalState);
        Assert.Equal("PalletCycleHasPlacements", result.FailureCode);
        Assert.Equal(evidence.DisabledReason, result.FailureDetail);
        Assert.Equal(1, (await Production().FindPalletCycleAsync(cycleId, CancellationToken.None))!.Version);
        Assert.Equal(0, _clock.LastStreamSequence);
    }

    [Theory]
    [InlineData("Completed", "满垛完成")]
    [InlineData("ForceEnded", "提前结垛")]
    [InlineData("Terminated", "已终止")]
    public async Task UpdateGateAndExecutor_RejectHistoricalOrderPalletChange_WithSameNotEditableMessage(
        string status, string statusLabel)
    {
        var cycleId = await SeedCycleAsync("A101", "PO202612160006", status: status, withCyclePallet: false);
        var palletId = Guid.Parse(await EnsurePalletAsync("A01"));
        var cycle = (await Production().FindPalletCycleAsync(cycleId, CancellationToken.None))!;
        var intent = new PalletUpdateOrderIntent(cycleId, palletId, null, null, false);

        var gate = new PalletUpdateOrderGateEvidenceProvider(Production(), Pallets(), Materials(), Inspection());
        var evidence = await gate.EvaluateAsync(GateRequest(CommandTypes.PalletUpdateOrder, intent, cycle.Version), CancellationToken.None);
        Assert.False(evidence.TargetStateEvidence);
        Assert.Equal("PalletCycleNotEditable", evidence.Code);
        Assert.Contains(statusLabel, evidence.DisabledReason, StringComparison.Ordinal);

        var result = await UpdateExecutor().ExecuteAsync(
            Command(CommandTypes.PalletUpdateOrder, intent, cycle.Version), CancellationToken.None);
        Assert.Equal(ProductionCommandStatus.Failed, result.FinalState);
        Assert.Equal("PalletCycleNotEditable", result.FailureCode);
        Assert.Equal(evidence.DisabledReason, result.FailureDetail);
        Assert.Equal(0, _clock.LastStreamSequence);
    }

    [Fact]
    public async Task UpdateGateAndExecutor_RejectDeletedOrder_WithSameDeletedMessage()
    {
        var cycleId = await SeedCycleAsync("A101", "PO202612160007", status: "Deleted", bindStation: false, withCyclePallet: false);
        var palletId = Guid.Parse(await EnsurePalletAsync("A01"));
        var cycle = (await Production().FindPalletCycleAsync(cycleId, CancellationToken.None))!;
        var intent = new PalletUpdateOrderIntent(cycleId, palletId, null, null, false);

        var gate = new PalletUpdateOrderGateEvidenceProvider(Production(), Pallets(), Materials(), Inspection());
        var evidence = await gate.EvaluateAsync(GateRequest(CommandTypes.PalletUpdateOrder, intent, cycle.Version), CancellationToken.None);
        Assert.False(evidence.TargetStateEvidence);
        Assert.Equal("PalletCycleDeleted", evidence.Code);

        var result = await UpdateExecutor().ExecuteAsync(
            Command(CommandTypes.PalletUpdateOrder, intent, cycle.Version), CancellationToken.None);
        Assert.Equal(ProductionCommandStatus.Failed, result.FinalState);
        Assert.Equal("PalletCycleDeleted", result.FailureCode);
        Assert.Equal(evidence.DisabledReason, result.FailureDetail);
        Assert.Equal(0, _clock.LastStreamSequence);
    }

    // ---------- 删除：在途预占 ----------

    [Theory]
    [InlineData("RouteCommitted")]
    [InlineData("Routed")]
    [InlineData("Picking")]
    [InlineData("HeldByRobot")]
    [InlineData("Placing")]
    [InlineData("Blocked")]
    public async Task DeleteOrder_WithInFlightReservation_IsRejected_BeforeConsumingCursor(string lineStage)
    {
        var cycleId = await SeedCycleAsync("A101", "PO202612160101");
        await InsertBarcodeLabelAsync("BC-INFLIGHT-" + lineStage, "InProgress", lineStage, "A101");

        var result = await DeleteExecutor().ExecuteAsync(
            Command(CommandTypes.PalletDeleteOrder,
                new PalletDeleteOrderIntent(cycleId, false, "误开单清理"), 1, "误开单清理"),
            CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Failed, result.FinalState);
        Assert.Equal("PalletCycleHasActiveTasks", result.FailureCode);
        Assert.Contains("在途", result.FailureDetail, StringComparison.Ordinal);
        var cycle = (await Production().FindPalletCycleAsync(cycleId, CancellationToken.None))!;
        Assert.Equal(PalletCycleStatus.Active, cycle.Status);
        var station = (await Production().FindPalletStationAsync("A101", CancellationToken.None))!;
        Assert.Equal(PalletStationState.Active, station.State);
        Assert.Equal(cycleId, station.CurrentCycle?.Id);
        Assert.Empty(_matrix.SyncCalls);
        Assert.Equal(0, _clock.LastStreamSequence);
        Assert.Equal(0, Database().Ado.GetInt("SELECT COUNT(*) FROM outbox_events;"));
    }

    [Fact]
    public async Task PhysicalDeleteOrder_WithReservedLabel_IsRejected()
    {
        var cycleId = await SeedCycleAsync("A101", "PO202612160102");
        await InsertBarcodeLabelAsync("BC-PHYSICAL", "InProgress", "Placing", "A101");

        var result = await DeleteExecutor().ExecuteAsync(
            Command(CommandTypes.PalletDeleteOrder,
                new PalletDeleteOrderIntent(cycleId, true, "误开单清理"), 1, "误开单清理"),
            CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Failed, result.FinalState);
        Assert.Equal("PalletCycleHasActiveTasks", result.FailureCode);
        Assert.NotNull(await Production().FindPalletCycleAsync(cycleId, CancellationToken.None));
        Assert.Equal(0, _clock.LastStreamSequence);
    }

    [Theory]
    [InlineData("Planned")]
    [InlineData("Submitted")]
    [InlineData("Executing")]
    [InlineData("Unknown")]
    public async Task DeleteOrder_WithUnfinishedPlaceTask_IsRejected(string taskStatus)
    {
        var cycleId = await SeedCycleAsync("A101", "PO202612160201");
        await InsertBarcodeLabelAsync("BC-TASK-" + taskStatus, "Completed", "Placed", null);
        await InsertPlaceTaskAsync("BC-TASK-" + taskStatus, "A101", taskStatus);

        var result = await DeleteExecutor().ExecuteAsync(
            Command(CommandTypes.PalletDeleteOrder,
                new PalletDeleteOrderIntent(cycleId, false, "误开单清理"), 1, "误开单清理"),
            CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Failed, result.FinalState);
        Assert.Equal("PalletCycleHasActiveTasks", result.FailureCode);
        Assert.Contains("机械手放料任务", result.FailureDetail, StringComparison.Ordinal);
        Assert.Equal(PalletCycleStatus.Active,
            (await Production().FindPalletCycleAsync(cycleId, CancellationToken.None))!.Status);
        Assert.Empty(_matrix.SyncCalls);
        Assert.Equal(0, _clock.LastStreamSequence);
    }

    [Theory]
    [InlineData("Done")]
    [InlineData("Failed")]
    public async Task DeleteOrder_WithFinishedPlaceTask_CompletesAndSyncsResetStation(string taskStatus)
    {
        var cycleId = await SeedCycleAsync("A101", "PO202612160301");
        await InsertBarcodeLabelAsync("BC-DONE-" + taskStatus, "Completed", "Placed", null);
        await InsertPlaceTaskAsync("BC-DONE-" + taskStatus, "A101", taskStatus);
        _forklift.ResetStationLifecycle("A101", ForkliftStationLifecycleState.OfflineRequested);

        var result = await DeleteExecutor().ExecuteAsync(
            Command(CommandTypes.PalletDeleteOrder,
                new PalletDeleteOrderIntent(cycleId, false, "误开单清理"), 1, "误开单清理"),
            CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Completed, result.FinalState);
        Assert.Equal(PalletCycleStatus.Deleted,
            (await Production().FindPalletCycleAsync(cycleId, CancellationToken.None))!.Status);
        var station = (await Production().FindPalletStationAsync("A101", CancellationToken.None))!;
        Assert.Equal(PalletStationState.Empty, station.State);
        Assert.Null(station.CurrentCycle);
        Assert.Equal(["A101"], _matrix.SyncCalls);
        Assert.Equal(ForkliftStationLifecycleState.InService, _forklift.GetStationState("A101"));
        Assert.Equal(1, _clock.LastStreamSequence);
        var pending = await Outbox().GetPendingAsync("EDGE-EPOCH", 50, CancellationToken.None);
        var notification = Assert.IsType<PalletStationNotification>(Assert.Single(pending).Notification);
        Assert.Equal("A101", notification.PalletStationId);
        Assert.Equal(PalletStationState.Empty, notification.State);
        Assert.Null(notification.PalletCycleId);
        Assert.Equal(1, notification.StreamSequence);
    }

    // ---------- 删除：批量已删除与整批原子 ----------

    [Fact]
    public async Task BatchDelete_WithAlreadyDeletedEntry_RejectsWholeBatch_AndMatchesGate()
    {
        var activeCycleId = await SeedCycleAsync("A101", "PO202612160401");
        var deletedCycleId = await SeedCycleAsync("A102", "PO202612160402", status: "Deleted", bindStation: false);
        var intent = new PalletBatchDeleteOrdersIntent(
            [
                new PalletBatchDeleteOrderEntry(activeCycleId, 1),
                new PalletBatchDeleteOrderEntry(deletedCycleId, 1),
            ],
            false,
            "误开单清理");

        var result = await BatchDeleteExecutor().ExecuteAsync(
            Command(CommandTypes.PalletBatchDeleteOrders, intent, null, "误开单清理"), CancellationToken.None);

        const string expected = "单据「PO202612160402」已处于「已删除」状态，已取消整批删除，请刷新台账后重试。";
        Assert.Equal(ProductionCommandStatus.Failed, result.FinalState);
        Assert.Equal("PalletCycleAlreadyDeleted", result.FailureCode);
        Assert.Equal(expected, result.FailureDetail);
        Assert.Equal(PalletCycleStatus.Active,
            (await Production().FindPalletCycleAsync(activeCycleId, CancellationToken.None))!.Status);
        var station = (await Production().FindPalletStationAsync("A101", CancellationToken.None))!;
        Assert.Equal(PalletStationState.Active, station.State);
        Assert.Equal(activeCycleId, station.CurrentCycle?.Id);
        Assert.Empty(_matrix.SyncCalls);
        Assert.Equal(0, _clock.LastStreamSequence);
        Assert.Equal(0, Database().Ado.GetInt("SELECT COUNT(*) FROM outbox_events;"));

        var gate = new PalletBatchDeleteOrdersGateEvidenceProvider(Production(), Inspection());
        var evidence = await gate.EvaluateAsync(
            GateRequest(CommandTypes.PalletBatchDeleteOrders, intent, null), CancellationToken.None);
        Assert.False(evidence.TargetStateEvidence);
        Assert.Equal("PalletCycleAlreadyDeleted", evidence.Code);
        Assert.Equal(expected, evidence.DisabledReason);
    }

    [Fact]
    public async Task SingleDelete_AlreadyDeleted_ReturnsSingleMessage_AndMatchesGate()
    {
        var cycleId = await SeedCycleAsync("A101", "PO202612160403", status: "Deleted", bindStation: false);

        var result = await DeleteExecutor().ExecuteAsync(
            Command(CommandTypes.PalletDeleteOrder,
                new PalletDeleteOrderIntent(cycleId, false, "误开单清理"), 1, "误开单清理"),
            CancellationToken.None);

        const string expected = "单据「PO202612160403」已处于「已删除」状态，无需重复删除，请刷新台账后重试。";
        Assert.Equal(ProductionCommandStatus.Failed, result.FinalState);
        Assert.Equal("PalletCycleAlreadyDeleted", result.FailureCode);
        Assert.Equal(expected, result.FailureDetail);
        Assert.DoesNotContain("整批", result.FailureDetail, StringComparison.Ordinal);
        Assert.Equal(0, _clock.LastStreamSequence);

        var gate = new PalletDeleteOrderGateEvidenceProvider(Production(), Inspection());
        var evidence = await gate.EvaluateAsync(
            GateRequest(CommandTypes.PalletDeleteOrder,
                new PalletDeleteOrderIntent(cycleId, false, "误开单清理"), 1), CancellationToken.None);
        Assert.False(evidence.TargetStateEvidence);
        Assert.Equal("PalletCycleAlreadyDeleted", evidence.Code);
        Assert.Equal(expected, evidence.DisabledReason);
    }

    [Fact]
    public async Task BatchDelete_DuplicateSelections_UseFirstEntryConsistentlyInGateAndExecutor()
    {
        var firstCycleId = await SeedCycleAsync("A101", "PO202612160404");
        var secondCycleId = await SeedCycleAsync("A102", "PO202612160405");
        var intent = new PalletBatchDeleteOrdersIntent(
            [
                new PalletBatchDeleteOrderEntry(firstCycleId, 1),
                new PalletBatchDeleteOrderEntry(secondCycleId, 1),
                new PalletBatchDeleteOrderEntry(secondCycleId, 99),
            ],
            false,
            "重复勾选清理");

        var gate = new PalletBatchDeleteOrdersGateEvidenceProvider(Production(), Inspection());
        var evidence = await gate.EvaluateAsync(
            GateRequest(CommandTypes.PalletBatchDeleteOrders, intent, null), CancellationToken.None);
        Assert.True(evidence.TargetStateEvidence, $"{evidence.Code}: {evidence.DisabledReason}");

        var result = await BatchDeleteExecutor().ExecuteAsync(
            Command(CommandTypes.PalletBatchDeleteOrders, intent, null, "重复勾选清理"), CancellationToken.None);
        Assert.Equal(ProductionCommandStatus.Completed, result.FinalState);
        Assert.Equal(PalletCycleStatus.Deleted,
            (await Production().FindPalletCycleAsync(firstCycleId, CancellationToken.None))!.Status);
        Assert.Equal(PalletCycleStatus.Deleted,
            (await Production().FindPalletCycleAsync(secondCycleId, CancellationToken.None))!.Status);
        Assert.Equal(["A101", "A102"], _matrix.SyncCalls);
        Assert.Equal(1, _clock.LastStreamSequence);
    }

    // ---------- 删除：仅联动实际被复位的工位 ----------

    [Fact]
    public async Task BatchDelete_SyncsOnlyActuallyResetStations_AndOutboxDescribesResetStation()
    {
        var activeCycleId = await SeedCycleAsync("A101", "PO202612160501");
        var historicalCycleId = await SeedCycleAsync("A102", "PO202612160502", placedCount: 1, status: "Completed");
        var currentCycleId = await SeedCycleAsync("A102", "PO202612160503", placedCount: 2);
        // A102 当前周期正在生产：历史单据清理不得被其阻断，也不得复位 A102 的矩阵/叉车联动。
        await InsertBarcodeLabelAsync("BC-A102-INFLIGHT", "InProgress", "Placing", "A102");
        await InsertBarcodeLabelAsync("BC-A102-TASK", "Completed", "Placed", null);
        await InsertPlaceTaskAsync("BC-A102-TASK", "A102", "Executing");
        var stationA102Before = (await Production().FindPalletStationAsync("A102", CancellationToken.None))!;
        Assert.Equal(currentCycleId, stationA102Before.CurrentCycle!.Id);
        _forklift.ResetStationLifecycle("A101", ForkliftStationLifecycleState.OfflineRequested);
        _forklift.ResetStationLifecycle("A102", ForkliftStationLifecycleState.OfflineRequested);
        var intent = new PalletBatchDeleteOrdersIntent(
            [
                new PalletBatchDeleteOrderEntry(activeCycleId, 1),
                new PalletBatchDeleteOrderEntry(historicalCycleId, 1),
            ],
            false,
            "历史测试单据清理");

        var result = await BatchDeleteExecutor().ExecuteAsync(
            Command(CommandTypes.PalletBatchDeleteOrders, intent, null, "历史测试单据清理"), CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Completed, result.FinalState);
        Assert.Equal(PalletCycleStatus.Deleted,
            (await Production().FindPalletCycleAsync(activeCycleId, CancellationToken.None))!.Status);
        Assert.Equal(PalletCycleStatus.Deleted,
            (await Production().FindPalletCycleAsync(historicalCycleId, CancellationToken.None))!.Status);
        Assert.Equal(PalletCycleStatus.Active,
            (await Production().FindPalletCycleAsync(currentCycleId, CancellationToken.None))!.Status);

        var stationA101 = (await Production().FindPalletStationAsync("A101", CancellationToken.None))!;
        Assert.Equal(PalletStationState.Empty, stationA101.State);
        Assert.Null(stationA101.CurrentCycle);
        var stationA102After = (await Production().FindPalletStationAsync("A102", CancellationToken.None))!;
        Assert.Equal(PalletStationState.Active, stationA102After.State);
        Assert.Equal(currentCycleId, stationA102After.CurrentCycle?.Id);
        Assert.Equal(stationA102Before.StateVersion, stationA102After.StateVersion);

        Assert.Equal(["A101"], _matrix.SyncCalls);
        Assert.Equal(ForkliftStationLifecycleState.InService, _forklift.GetStationState("A101"));
        Assert.Equal(ForkliftStationLifecycleState.OfflineRequested, _forklift.GetStationState("A102"));
        Assert.Equal(1, _clock.LastStreamSequence);
        var pending = await Outbox().GetPendingAsync("EDGE-EPOCH", 50, CancellationToken.None);
        var notification = Assert.IsType<PalletStationNotification>(Assert.Single(pending).Notification);
        Assert.Equal("A101", notification.PalletStationId);
        Assert.Equal(PalletStationState.Empty, notification.State);
        Assert.Null(notification.PalletCycleId);
        Assert.Equal(0, notification.TotalPlacedCount);
        Assert.Equal(stationA101.StateVersion, notification.StateVersion);
        Assert.Equal(1, notification.StreamSequence);
    }

    [Fact]
    public async Task BatchDelete_DeletingOnlyHistoricalOrder_DoesNotResetOrSyncStationRunningNewCycle()
    {
        var historicalCycleId = await SeedCycleAsync("A102", "PO202612160601", placedCount: 1, status: "Completed");
        var currentCycleId = await SeedCycleAsync("A102", "PO202612160602", placedCount: 2);
        await InsertBarcodeLabelAsync("BC-A102-CURRENT", "InProgress", "Placing", "A102");
        await InsertBarcodeLabelAsync("BC-A102-CURRENT-TASK", "Completed", "Placed", null);
        await InsertPlaceTaskAsync("BC-A102-CURRENT-TASK", "A102", "Unknown");
        var stationBefore = (await Production().FindPalletStationAsync("A102", CancellationToken.None))!;
        _forklift.ResetStationLifecycle("A102", ForkliftStationLifecycleState.OfflineRequested);
        var intent = new PalletBatchDeleteOrdersIntent(
            [new PalletBatchDeleteOrderEntry(historicalCycleId, 1)], false, "历史测试单据清理");

        var result = await BatchDeleteExecutor().ExecuteAsync(
            Command(CommandTypes.PalletBatchDeleteOrders, intent, null, "历史测试单据清理"), CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Completed, result.FinalState);
        Assert.Equal(PalletCycleStatus.Deleted,
            (await Production().FindPalletCycleAsync(historicalCycleId, CancellationToken.None))!.Status);
        var stationAfter = (await Production().FindPalletStationAsync("A102", CancellationToken.None))!;
        Assert.Equal(PalletStationState.Active, stationAfter.State);
        Assert.Equal(currentCycleId, stationAfter.CurrentCycle?.Id);
        Assert.Equal(stationBefore.StateVersion, stationAfter.StateVersion);
        Assert.Empty(_matrix.SyncCalls);
        Assert.Equal(ForkliftStationLifecycleState.OfflineRequested, _forklift.GetStationState("A102"));
        Assert.Equal(1, _clock.LastStreamSequence);

        // 无工位被复位时，代表事件回退到首条单据所属工位，但载荷必须是该工位当前真实状态。
        var pending = await Outbox().GetPendingAsync("EDGE-EPOCH", 50, CancellationToken.None);
        var notification = Assert.IsType<PalletStationNotification>(Assert.Single(pending).Notification);
        Assert.Equal("A102", notification.PalletStationId);
        Assert.Equal(currentCycleId, notification.PalletCycleId);
        Assert.Equal(2, notification.TotalPlacedCount);
        Assert.Equal(PalletStationState.Active, notification.State);
        Assert.Equal(stationBefore.StateVersion, notification.StateVersion);
    }

    [Fact]
    public async Task DeleteOrder_AtLogicalStationOutsidePhysicalIndex_CompletesWithoutForkliftGuardFailure()
    {
        var cycleId = await SeedCycleAsync("C101", "PO202612160701");

        var result = await DeleteExecutor().ExecuteAsync(
            Command(CommandTypes.PalletDeleteOrder,
                new PalletDeleteOrderIntent(cycleId, false, "逻辑工位误开单清理"), 1, "逻辑工位误开单清理"),
            CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Completed, result.FinalState);
        Assert.Equal(PalletCycleStatus.Deleted,
            (await Production().FindPalletCycleAsync(cycleId, CancellationToken.None))!.Status);
        var station = (await Production().FindPalletStationAsync("C101", CancellationToken.None))!;
        Assert.Equal(PalletStationState.Empty, station.State);
        Assert.Null(station.CurrentCycle);
        Assert.Equal(["C101"], _matrix.SyncCalls);
        Assert.Equal(1, _clock.LastStreamSequence);
    }

    // ---------- 生产 DI 装配 ----------

    [Fact]
    public async Task ProductionDi_ResolvesOrderGuardExecutorsAndGateProviders()
    {
        using var factory = new DpsWebApplicationFactory();
        using var scope = factory.Services.CreateScope();
        var guardedCommands = new[]
        {
            CommandTypes.PalletUpdateOrder,
            CommandTypes.PalletDeleteOrder,
            CommandTypes.PalletBatchDeleteOrders,
        };
        var executors = scope.ServiceProvider.GetServices<ICommandExecutor>()
            .Where(executor => guardedCommands.Contains(executor.CommandType))
            .Select(executor => executor.CommandType)
            .OrderBy(type => type, StringComparer.Ordinal)
            .ToArray();
        var gates = scope.ServiceProvider.GetServices<ICommandTargetGateEvidenceProvider>()
            .Where(provider => guardedCommands.Contains(provider.CommandType))
            .Select(provider => provider.CommandType)
            .OrderBy(type => type, StringComparer.Ordinal)
            .ToArray();
        Assert.Equal(guardedCommands.OrderBy(type => type, StringComparer.Ordinal).ToArray(), executors);
        Assert.Equal(guardedCommands.OrderBy(type => type, StringComparer.Ordinal).ToArray(), gates);
        await Task.CompletedTask;
    }

    // ---------- 执行器与门禁装配 ----------

    private IProductionRepository Production() => _provider.GetRequiredService<IProductionRepository>();
    private IInspectionRepository Inspection() => _provider.GetRequiredService<IInspectionRepository>();
    private IPalletRepository Pallets() => _provider.GetRequiredService<IPalletRepository>();
    private IMaterialRepository Materials() => _provider.GetRequiredService<IMaterialRepository>();
    private IRealtimeOutboxStore Outbox() => _provider.GetRequiredService<IRealtimeOutboxStore>();
    private global::SqlSugar.ISqlSugarClient Database() => _provider.GetRequiredService<global::SqlSugar.ISqlSugarClient>();

    private PalletUpdateOrderCommandExecutor UpdateExecutor()
        => ActivatorUtilities.CreateInstance<PalletUpdateOrderCommandExecutor>(_provider);

    private PalletDeleteOrderCommandExecutor DeleteExecutor()
        => ActivatorUtilities.CreateInstance<PalletDeleteOrderCommandExecutor>(_provider);

    private PalletBatchDeleteOrdersCommandExecutor BatchDeleteExecutor()
        => ActivatorUtilities.CreateInstance<PalletBatchDeleteOrdersCommandExecutor>(_provider);

    private static ProductionCommand Command(string commandType, object payload, long? expectedVersion, string? reason = null)
        => ProductionCommand.Create(
            Guid.NewGuid(),
            commandType,
            JsonSerializer.Serialize(payload, PayloadJsonOptions),
            "payload-hash",
            "operator-1",
            "correlation-1",
            reason,
            expectedVersion,
            DateTimeOffset.UtcNow);

    private static CommandTargetGateRequest GateRequest(string commandType, object payload, long? expectedVersion)
        => new(commandType, JsonSerializer.Serialize(payload, PayloadJsonOptions), "operator-1", expectedVersion);

    // ---------- 种子数据 ----------

    private static string PalletCodeFor(string stationId)
        => stationId[0] + (int.Parse(stationId.AsSpan(1), CultureInfo.InvariantCulture) - 100)
            .ToString("00", CultureInfo.InvariantCulture);

    private async Task<string> EnsurePalletAsync(string code)
    {
        var db = Database();
        var existing = db.Ado.GetString(
            "SELECT pallet_id FROM pallets WHERE code_normalized = @code LIMIT 1;",
            new global::SqlSugar.SugarParameter("@code", code));
        if (!string.IsNullOrWhiteSpace(existing))
        {
            // 基线迁移预置的 A01~B10 为 Inactive 且缺少尺寸；测试需要可用于改绑的启用托盘。
            db.Ado.ExecuteCommand(
                """
                UPDATE pallets
                SET status = 'Active', length_mm = COALESCE(length_mm, 1400), width_mm = COALESCE(width_mm, 1200),
                    height_mm = COALESCE(height_mm, 150), max_load_kg = COALESCE(max_load_kg, 3000),
                    max_stack_height_mm = COALESCE(max_stack_height_mm, 2000)
                WHERE pallet_id = @id;
                """,
                new global::SqlSugar.SugarParameter("@id", existing));
            return existing;
        }
        var id = Guid.NewGuid().ToString("D");
        var now = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture);
        db.Ado.ExecuteCommand(
            """
            INSERT INTO pallets (pallet_id, code, code_normalized, name, area, length_mm, width_mm,
                height_mm, max_load_kg, max_stack_height_mm, status, version, created_at, updated_at)
            VALUES (@id, @code, @code, @name, 'A区', 1400, 1200, 150, 3000, 2000, 'Active', 1, @now, @now);
            """,
            new global::SqlSugar.SugarParameter("@id", id),
            new global::SqlSugar.SugarParameter("@code", code),
            new global::SqlSugar.SugarParameter("@name", $"测试托盘 {code}"),
            new global::SqlSugar.SugarParameter("@now", now));
        await Task.CompletedTask;
        return id;
    }

    private async Task<Guid> SeedCycleAsync(
        string stationId,
        string documentNo,
        int placedCount = 0,
        string status = "Active",
        bool bindStation = true,
        bool withCyclePallet = true)
    {
        var db = Database();
        var nowStr = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture);
        var cycleId = Guid.NewGuid();
        var palletCode = PalletCodeFor(stationId);
        var palletId = await EnsurePalletAsync(palletCode);
        var stationExists = db.Ado.GetString(
            "SELECT pallet_station_id FROM pallet_stations WHERE pallet_station_id = @station LIMIT 1;",
            new global::SqlSugar.SugarParameter("@station", stationId));
        if (string.IsNullOrWhiteSpace(stationExists))
        {
            db.Ado.ExecuteCommand(
                """
                INSERT INTO pallet_stations (pallet_station_id, state, state_version, current_cycle_id,
                    created_at, updated_at, route_domain, zone_name, display_order, plc_index,
                    is_enabled, is_pallet_present, dispatch_mode, pallet_id)
                VALUES (@station, 'Active', 3, NULL, @now, @now, 'ManualOrAgv', 'C区', 21, NULL, 1, 1, 'Auto', @pallet);
                """,
                new global::SqlSugar.SugarParameter("@station", stationId),
                new global::SqlSugar.SugarParameter("@now", nowStr),
                new global::SqlSugar.SugarParameter("@pallet", palletId));
        }
        else if (bindStation)
        {
            // 测试用托盘关系：把工位绑定到自身托盘，确保改绑校验有确定事实。
            db.Ado.ExecuteCommand(
                "UPDATE pallet_stations SET pallet_id = @pallet WHERE pallet_station_id = @station;",
                new global::SqlSugar.SugarParameter("@pallet", palletId),
                new global::SqlSugar.SugarParameter("@station", stationId));
        }

        if (bindStation)
        {
            var stationState = status == "Completed" ? "Full" : "Active";
            db.Ado.ExecuteCommand(
                """
                UPDATE pallet_stations
                SET state = @state, state_version = state_version + 1, current_cycle_id = @cycle,
                    updated_at = @now, is_pallet_present = 1
                WHERE pallet_station_id = @station;
                """,
                new global::SqlSugar.SugarParameter("@state", stationState),
                new global::SqlSugar.SugarParameter("@cycle", cycleId.ToString("D")),
                new global::SqlSugar.SugarParameter("@now", nowStr),
                new global::SqlSugar.SugarParameter("@station", stationId));
        }

        db.Ado.ExecuteCommand(
            """
            INSERT INTO pallet_cycles (pallet_cycle_id, pallet_station_id, recipe_version_id,
                finished_material_code, packaging_material_code, packaging_dimensions,
                recipe_snapshot_json, status, started_by, version, started_at, updated_at,
                document_no, business_date, pallet_id, pallet_code)
            VALUES (@id, @station, @recipe, 'FG-TEST', 'PKG-TEST', '540x360x465',
                @snapshot, @status, 'operator-1', 1, @now, @now,
                @documentNo, '2026-12-16', @cyclePallet, @cyclePalletCode);
            """,
            new global::SqlSugar.SugarParameter("@id", cycleId.ToString("D")),
            new global::SqlSugar.SugarParameter("@station", stationId),
            new global::SqlSugar.SugarParameter("@recipe", Guid.NewGuid().ToString("D")),
            new global::SqlSugar.SugarParameter("@snapshot", BuildRecipeSnapshotJson()),
            new global::SqlSugar.SugarParameter("@status", status),
            new global::SqlSugar.SugarParameter("@now", nowStr),
            new global::SqlSugar.SugarParameter("@documentNo", documentNo),
            new global::SqlSugar.SugarParameter("@cyclePallet", withCyclePallet ? palletId : null),
            new global::SqlSugar.SugarParameter("@cyclePalletCode", withCyclePallet ? palletCode : null));

        for (var sequence = 1; sequence <= placedCount; sequence++)
        {
            db.Ado.ExecuteCommand(
                """
                INSERT INTO pallet_placements (pallet_cycle_id, global_sequence, layer_number, placement_id, committed_at)
                VALUES (@id, @sequence, 1, @placement, @now);
                """,
                new global::SqlSugar.SugarParameter("@id", cycleId.ToString("D")),
                new global::SqlSugar.SugarParameter("@sequence", sequence),
                new global::SqlSugar.SugarParameter("@placement", Guid.NewGuid().ToString("D")),
                new global::SqlSugar.SugarParameter("@now", nowStr));
        }

        return cycleId;
    }

    private async Task InsertBarcodeLabelAsync(string barcode, string labelStatus, string lineStage, string? reservedStation)
    {
        var db = Database();
        var now = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture);
        db.Ado.ExecuteCommand(
            """
            INSERT INTO barcode_labels (barcode, label_status, line_stage, reserved_pallet_station_id,
                created_at, updated_at, version)
            VALUES (@barcode, @status, @stage, @reserved, @now, @now, 1);
            """,
            new global::SqlSugar.SugarParameter("@barcode", barcode),
            new global::SqlSugar.SugarParameter("@status", labelStatus),
            new global::SqlSugar.SugarParameter("@stage", lineStage),
            new global::SqlSugar.SugarParameter("@reserved", reservedStation),
            new global::SqlSugar.SugarParameter("@now", now));
        await Task.CompletedTask;
    }

    private async Task InsertPlaceTaskAsync(string barcode, string stationId, string status)
    {
        var db = Database();
        var now = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture);
        db.Ado.ExecuteCommand(
            """
            INSERT INTO place_tasks (task_id, barcode, area, robot_id, pallet_station_id, global_sequence,
                layer_number, placement_id, status, version, created_at, updated_at)
            VALUES (@taskId, @barcode, 'Upper', 'Robot1', @station, 1, 1, @placement, @status, 1, @now, @now);
            """,
            new global::SqlSugar.SugarParameter("@taskId", Guid.NewGuid().ToString("D")),
            new global::SqlSugar.SugarParameter("@barcode", barcode),
            new global::SqlSugar.SugarParameter("@station", stationId),
            new global::SqlSugar.SugarParameter("@placement", Guid.NewGuid().ToString("D")),
            new global::SqlSugar.SugarParameter("@status", status),
            new global::SqlSugar.SugarParameter("@now", now));
        await Task.CompletedTask;
    }

    private static readonly JsonSerializerOptions RecipeJsonOptions = CreateRecipeJsonOptions();

    private static JsonSerializerOptions CreateRecipeJsonOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        options.Converters.Add(new JsonStringEnumConverter());
        return options;
    }

    private static string BuildRecipeSnapshotJson()
    {
        var recipe = new RecipeProductionSnapshot(
            Guid.NewGuid(), Guid.NewGuid(), 1, 1, "RCP-TEST", "测试配方",
            Guid.NewGuid(), 1, "FG-TEST",
            Guid.NewGuid(), 1, "PKG-TEST",
            1, 2, 20m, "hash-test", "recipe-rules/2.0.0",
            [
                new PalletPositionSnapshot(1, 1, Guid.NewGuid(), 1, 100m, 100m, 0m,
                    Domec.DPS.Domain.Recipes.BoxRotation.Deg0, "Front"),
                new PalletPositionSnapshot(2, 1, Guid.NewGuid(), 2, 200m, 100m, 0m,
                    Domec.DPS.Domain.Recipes.BoxRotation.Deg0, "Front"),
            ],
            540m, 360m, 465m, "测试成品");
        return JsonSerializer.Serialize(recipe, RecipeJsonOptions);
    }

    // ---------- 测试替身 ----------

    private sealed class TestVersionClock : IRuntimeVersionClock
    {
        private long _snapshotVersion = 1;
        private long _streamSequence;

        public string ServerEpoch { get; } = "EDGE-EPOCH";
        public long SnapshotVersion => _snapshotVersion;
        public long LastStreamSequence => _streamSequence;

        public (long SnapshotVersion, long StreamSequence) Advance()
        {
            _snapshotVersion++;
            _streamSequence++;
            return (_snapshotVersion, _streamSequence);
        }
    }

    private sealed class RecordingMatrixSynchronizer : IPalletStationMatrixSynchronizer
    {
        public List<string> SyncCalls { get; } = [];

        public ValueTask SyncAllStationsAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        public void EnqueueStation(PalletStation station) { }

        public ValueTask SyncStationDeltaAsync(string stationId, CancellationToken cancellationToken = default)
        {
            SyncCalls.Add(stationId);
            return ValueTask.CompletedTask;
        }

        public ValueTask SyncStationDeltaAsync(string stationId, int currentBox, int currentLayer, CancellationToken cancellationToken = default)
        {
            SyncCalls.Add(stationId);
            return ValueTask.CompletedTask;
        }

        public ValueTask UpdateStationStatusAsync(string stationId, bool inService, CancellationToken cancellationToken = default)
            => ValueTask.CompletedTask;

        public ValueTask ResetStationCountersAsync(string stationId, CancellationToken cancellationToken = default)
            => ValueTask.CompletedTask;

        public StationMatrixSnapshot GetMatrixSnapshot()
            => new(new string[21], new bool[21], new int[21], new int[21], new int[21], new int[21]);
    }
}
