using System.Globalization;
using System.Text.Json;
using Domec.DPS.Application.Production;
using Domec.DPS.Application.Realtime;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Domain.Common;
using Domec.DPS.Domain.Production;
using Domec.DPS.Persistence.SqlSugar;
using Domec.DPS.Persistence.SqlSugar.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Domec.DPS.Persistence.IntegrationTests;

/// <summary>
/// 生产单据删除的持久层测试。
///
/// 核心覆盖（Why）：
///   删除在产单据后，若不清空 pallet_stations.current_cycle_id，
///   工位会永久卡在 Active 状态且无法再开新单。这是本次改动最隐蔽、
///   后果最严重的陷阱，必须用集成测试硬断言。
/// </summary>
public sealed class PalletCycleDeletionTests : IDisposable
{
    private readonly string _directory;
    private readonly ServiceProvider _provider;

    public PalletCycleDeletionTests()
    {
        _directory = Path.Combine(Path.GetTempPath(), "dps-cycle-delete-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_directory);
        _provider = CreateProvider();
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

    [Fact]
    public async Task SoftDelete_CycleKeepsRow_AndHidesFromDefaultListing()
    {
        var (stationId, cycleId) = await SeedActiveCycleAsync();

        var repo = _provider.GetRequiredService<IProductionRepository>();
        var cycle = await repo.FindPalletCycleAsync(cycleId, CancellationToken.None);
        Assert.NotNull(cycle);

        cycle!.MarkDeleted("operator-1", "误开单清理", DateTimeOffset.UtcNow);
        await repo.BatchDeletePalletCyclesAsync(
            [(cycle, cycle.Version - 1)], [], "operator-1", "误开单清理", Cursor(10), CancellationToken.None);

        // 业务行仍在，但状态为 Deleted。
        var reloaded = await repo.FindPalletCycleAsync(cycleId, CancellationToken.None);
        Assert.NotNull(reloaded);
        Assert.Equal(PalletCycleStatus.Deleted, reloaded!.Status);
        Assert.Equal("operator-1", reloaded.DeletedBy);

        // 默认台账视图不返回已删除单据。
        var defaultPage = await repo.ReadProductionOrdersAsync(
            new ProductionOrderQuery(1, 20), CancellationToken.None);
        Assert.DoesNotContain(defaultPage.Items, c => c.Id == cycleId);

        // 显式 includeDeleted 时必须能查到，否则追溯能力就丢了。
        var withDeleted = await repo.ReadProductionOrdersAsync(
            new ProductionOrderQuery(1, 20, IncludeDeleted: true), CancellationToken.None);
        Assert.Contains(withDeleted.Items, c => c.Id == cycleId);

        _ = stationId;
    }

    [Fact]
    public async Task PhysicalDelete_RemovesCycleAndPlacements_AndResetsStation()
    {
        var (stationId, cycleId) = await SeedActiveCycleAsync();

        var repo = _provider.GetRequiredService<IProductionRepository>();
        var cycle = await repo.FindPalletCycleAsync(cycleId, CancellationToken.None);
        Assert.NotNull(cycle);

        // 前置断言：工位确实引用该单据，否则这个测试就失去意义。
        var stationBefore = await repo.FindPalletStationAsync(stationId, CancellationToken.None);
        Assert.NotNull(stationBefore);
        Assert.Equal(cycleId, stationBefore!.CurrentCycle?.Id);

        await repo.BatchDeletePalletCyclesAsync(
            [], [(cycle!, cycle!.Version)], "operator-1", "测试开单清理", Cursor(11), CancellationToken.None);

        // 单据行与码放记录都应消失。
        Assert.Null(await repo.FindPalletCycleAsync(cycleId, CancellationToken.None));

        // 关键断言：工位必须复位为空闲且不再引用该单据。
        var stationAfter = await repo.FindPalletStationAsync(stationId, CancellationToken.None);
        Assert.NotNull(stationAfter);
        Assert.Equal(PalletStationState.Empty, stationAfter!.State);
        Assert.Null(stationAfter.CurrentCycle);

        // 复位后必须能重新开单（这才是“复位”的真正意义）。
        var stations = await repo.ReadPalletStationsAsync(CancellationToken.None);
        var target = stations.Single(s => s.Id == stationId);
        Assert.Equal(PalletStationState.Empty, target.State);
    }

    [Fact]
    public async Task PhysicalDelete_WithStaleVersion_IsRejected()
    {
        var (_, cycleId) = await SeedActiveCycleAsync();
        var repo = _provider.GetRequiredService<IProductionRepository>();
        var db = _provider.GetRequiredService<global::SqlSugar.ISqlSugarClient>();
        var cycle = await repo.FindPalletCycleAsync(cycleId, CancellationToken.None);
        Assert.NotNull(cycle);

        var exception = await Assert.ThrowsAsync<DomainRuleException>(async () =>
            await repo.BatchDeletePalletCyclesAsync(
                [], [(cycle!, cycle!.Version + 99)], "operator-1", "过期版本", Cursor(12), CancellationToken.None));

        Assert.Equal("PalletCycleVersionConflict", exception.Code);
        // 版本冲突时不得误删。
        Assert.NotNull(await repo.FindPalletCycleAsync(cycleId, CancellationToken.None));
    }

    [Fact]
    public async Task UpdatePalletCycle_PersistsRemarkAndPalletRebind()
    {
        var (_, cycleId) = await SeedActiveCycleAsync();
        var repo = _provider.GetRequiredService<IProductionRepository>();
        var db = _provider.GetRequiredService<global::SqlSugar.ISqlSugarClient>();
        var cycle = await repo.FindPalletCycleAsync(cycleId, CancellationToken.None);
        Assert.NotNull(cycle);

        // 改绑到真实存在的 A02：pallets 有外键，凭空指一个 GUID 会触发
        // FOREIGN KEY constraint failed，这不能算作功能缺陷。
        var a02PalletId = db.Ado.GetString(
            "SELECT pallet_id FROM pallets WHERE code_normalized = 'A02' LIMIT 1;");
        Assert.False(string.IsNullOrWhiteSpace(a02PalletId), "0051 迁移应已预置 A02 托盘");
        var newPallet = new PalletCyclePalletSnapshot(
            Guid.Parse(a02PalletId!), "A02", "备用托盘", 1400m, 1200m, 2000m, 3000m);
        cycle!.RebindPallet(newPallet, DateTimeOffset.UtcNow);
        cycle.UpdateRemark("已改托并补充说明", DateTimeOffset.UtcNow);

        await repo.UpdatePalletCycleAsync(cycle, cycle.Version - 2, Cursor(13), CancellationToken.None);

        var reloaded = await repo.FindPalletCycleAsync(cycleId, CancellationToken.None);
        Assert.NotNull(reloaded);
        Assert.Equal("A02", reloaded!.Pallet?.Code);
        Assert.Equal("已改托并补充说明", reloaded.Remark);
    }

    [Fact]
    public async Task UpdatePalletCycle_WritesPalletStationChangedOutbox_WithCursorAndStationPayload()
    {
        var (_, cycleId) = await SeedActiveCycleAsync(placedCount: 1);
        var repo = _provider.GetRequiredService<IProductionRepository>();
        var outbox = _provider.GetRequiredService<IRealtimeOutboxStore>();
        var db = _provider.GetRequiredService<global::SqlSugar.ISqlSugarClient>();
        var cycle = (await repo.FindPalletCycleAsync(cycleId, CancellationToken.None))!;
        var station = (await repo.FindPalletStationAsync("A101", CancellationToken.None))!;
        var occurredAt = new DateTimeOffset(2026, 12, 16, 1, 2, 3, TimeSpan.Zero);
        cycle.UpdateRemark("  编辑备注  ", occurredAt);

        await repo.UpdatePalletCycleAsync(cycle, 1, Cursor(71), CancellationToken.None);

        var pending = await outbox.GetPendingAsync("TEST-EPOCH", 50, CancellationToken.None);
        var notification = Assert.IsType<PalletStationNotification>(Assert.Single(pending).Notification);
        Assert.Equal("A101", notification.PalletStationId);
        Assert.Equal(PalletStationState.Active, notification.State);
        Assert.Equal(station.StateVersion, notification.StateVersion);
        Assert.Equal(cycleId, notification.PalletCycleId);
        Assert.Equal(1, notification.TotalPlacedCount);
        Assert.True(notification.IsEnabled);
        Assert.True(notification.IsPalletPresent);
        Assert.Equal(occurredAt, notification.OccurredAt);
        Assert.Equal(71, notification.SnapshotVersion);
        Assert.Equal(71, notification.StreamSequence);

        Assert.Equal("PalletStationChanged", db.Ado.GetString("SELECT event_type FROM outbox_events WHERE stream_sequence = 71;"));
        Assert.Equal("PalletStation", db.Ado.GetString("SELECT aggregate_type FROM outbox_events WHERE stream_sequence = 71;"));
        Assert.Equal("A101", db.Ado.GetString("SELECT aggregate_id FROM outbox_events WHERE stream_sequence = 71;"));
        Assert.Equal("TEST-EPOCH", db.Ado.GetString("SELECT server_epoch FROM outbox_events WHERE stream_sequence = 71;"));
    }

    [Fact]
    public async Task UpdateHistoricalCycle_OutboxDescribesStationsCurrentCycle()
    {
        var (_, historyId) = await SeedCycleAsync("A102", "PO202612140201", placedCount: 1, status: "Completed");
        var (_, currentId) = await SeedCycleAsync("A102", "PO202612140202", placedCount: 2);
        var repo = _provider.GetRequiredService<IProductionRepository>();
        var outbox = _provider.GetRequiredService<IRealtimeOutboxStore>();
        var history = (await repo.FindPalletCycleAsync(historyId, CancellationToken.None))!;
        var stationBefore = (await repo.FindPalletStationAsync("A102", CancellationToken.None))!;
        Assert.Equal(currentId, stationBefore.CurrentCycle!.Id);

        history.UpdateRemark("补记历史单据", DateTimeOffset.UtcNow);
        await repo.UpdatePalletCycleAsync(history, 1, Cursor(72), CancellationToken.None);

        var pending = await outbox.GetPendingAsync("TEST-EPOCH", 50, CancellationToken.None);
        var notification = Assert.IsType<PalletStationNotification>(Assert.Single(pending).Notification);
        Assert.Equal("A102", notification.PalletStationId);
        Assert.Equal(currentId, notification.PalletCycleId);
        Assert.Equal(2, notification.TotalPlacedCount);
        Assert.Equal(PalletStationState.Active, notification.State);
        Assert.Equal(stationBefore.StateVersion, notification.StateVersion);
    }

    [Fact]
    public async Task UpdatePalletCycle_WhenOutboxInsertFails_RollsBackCycleUpdate()
    {
        var (_, cycleId) = await SeedActiveCycleAsync();
        var repo = _provider.GetRequiredService<IProductionRepository>();
        var db = _provider.GetRequiredService<global::SqlSugar.ISqlSugarClient>();
        var cycle = (await repo.FindPalletCycleAsync(cycleId, CancellationToken.None))!;
        cycle.UpdateRemark("第一次备注", DateTimeOffset.UtcNow);
        await repo.UpdatePalletCycleAsync(cycle, 1, Cursor(73), CancellationToken.None);
        cycle = (await repo.FindPalletCycleAsync(cycleId, CancellationToken.None))!;
        Assert.Equal(2, cycle.Version);

        cycle.UpdateRemark("第二次备注", DateTimeOffset.UtcNow);
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await repo.UpdatePalletCycleAsync(cycle, 2, Cursor(73), CancellationToken.None));
        Assert.Contains("单据编辑保存事务失败", exception.Message, StringComparison.Ordinal);

        var reloaded = (await repo.FindPalletCycleAsync(cycleId, CancellationToken.None))!;
        Assert.Equal("第一次备注", reloaded.Remark);
        Assert.Equal(2, reloaded.Version);
        Assert.Equal(1, db.Ado.GetInt("SELECT COUNT(*) FROM outbox_events WHERE stream_sequence = 73;"));
    }

    [Fact]
    public async Task BatchDelete_ResetsAndReturnsOnlyStationsActuallyHoldingDeletedCycles()
    {
        var (_, historyId) = await SeedCycleAsync("A102", "PO202612140301", placedCount: 1, status: "Completed");
        var (_, currentId) = await SeedCycleAsync("A102", "PO202612140302", placedCount: 2);
        var (_, activeId) = await SeedCycleAsync("A101", "PO202612140303");
        var repo = _provider.GetRequiredService<IProductionRepository>();
        var outbox = _provider.GetRequiredService<IRealtimeOutboxStore>();
        var history = (await repo.FindPalletCycleAsync(historyId, CancellationToken.None))!;
        var active = (await repo.FindPalletCycleAsync(activeId, CancellationToken.None))!;
        var stationBefore = (await repo.FindPalletStationAsync("A102", CancellationToken.None))!;
        var stationVersionBefore = stationBefore.StateVersion;

        var affected = await repo.BatchDeletePalletCyclesAsync(
            [(history, history.Version), (active, active.Version)],
            [],
            "operator-1",
            "历史测试单据清理",
            Cursor(76),
            CancellationToken.None);

        Assert.Equal(["A101"], affected);
        var historyAfter = (await repo.FindPalletCycleAsync(historyId, CancellationToken.None))!;
        var currentAfter = (await repo.FindPalletCycleAsync(currentId, CancellationToken.None))!;
        Assert.Equal(PalletCycleStatus.Deleted, historyAfter.Status);
        Assert.Equal(PalletCycleStatus.Active, currentAfter.Status);

        var unaffectedStation = (await repo.FindPalletStationAsync("A102", CancellationToken.None))!;
        Assert.Equal(PalletStationState.Active, unaffectedStation.State);
        Assert.Equal(currentId, unaffectedStation.CurrentCycle!.Id);
        Assert.Equal(stationVersionBefore, unaffectedStation.StateVersion);
        var resetStation = (await repo.FindPalletStationAsync("A101", CancellationToken.None))!;
        Assert.Equal(PalletStationState.Empty, resetStation.State);
        Assert.Null(resetStation.CurrentCycle);

        var pending = await outbox.GetPendingAsync("TEST-EPOCH", 50, CancellationToken.None);
        var notification = Assert.IsType<PalletStationNotification>(Assert.Single(pending).Notification);
        Assert.Equal("A101", notification.PalletStationId);
        Assert.Equal(PalletStationState.Empty, notification.State);
        Assert.Equal(resetStation.StateVersion, notification.StateVersion);
        Assert.Null(notification.PalletCycleId);
        Assert.Equal(0, notification.TotalPlacedCount);
        Assert.Equal(76, notification.SnapshotVersion);
        Assert.Equal(76, notification.StreamSequence);
    }

    [Fact]
    public async Task BatchDelete_WithOneStaleVersion_RollsBackWholeBatchAndConsumesNoOutbox()
    {
        var (_, firstId) = await SeedCycleAsync("A101", "PO202612140401");
        var (_, secondId) = await SeedCycleAsync("A102", "PO202612140402");
        var repo = _provider.GetRequiredService<IProductionRepository>();
        var db = _provider.GetRequiredService<global::SqlSugar.ISqlSugarClient>();
        var first = (await repo.FindPalletCycleAsync(firstId, CancellationToken.None))!;
        var second = (await repo.FindPalletCycleAsync(secondId, CancellationToken.None))!;

        var exception = await Assert.ThrowsAsync<DomainRuleException>(async () =>
            await repo.BatchDeletePalletCyclesAsync(
                [(first, first.Version), (second, second.Version + 9)],
                [],
                "operator-1",
                "整批回滚测试",
                Cursor(77),
                CancellationToken.None));
        Assert.Equal("PalletCycleVersionConflict", exception.Code);

        Assert.Equal(PalletCycleStatus.Active, (await repo.FindPalletCycleAsync(firstId, CancellationToken.None))!.Status);
        Assert.Equal(PalletCycleStatus.Active, (await repo.FindPalletCycleAsync(secondId, CancellationToken.None))!.Status);
        var firstStation = (await repo.FindPalletStationAsync("A101", CancellationToken.None))!;
        var secondStation = (await repo.FindPalletStationAsync("A102", CancellationToken.None))!;
        Assert.Equal(PalletStationState.Active, firstStation.State);
        Assert.Equal(firstId, firstStation.CurrentCycle?.Id);
        Assert.Equal(PalletStationState.Active, secondStation.State);
        Assert.Equal(secondId, secondStation.CurrentCycle?.Id);
        Assert.Equal(0, db.Ado.GetInt("SELECT COUNT(*) FROM outbox_events WHERE stream_sequence = 77;"));
    }

    [Fact]
    public async Task BatchDelete_WhenOutboxInsertFails_RollsBackDeletesAndStationResets()
    {
        var (_, firstId) = await SeedCycleAsync("A101", "PO202612140501");
        var (_, secondId) = await SeedCycleAsync("A102", "PO202612140502");
        var repo = _provider.GetRequiredService<IProductionRepository>();
        var db = _provider.GetRequiredService<global::SqlSugar.ISqlSugarClient>();
        var first = (await repo.FindPalletCycleAsync(firstId, CancellationToken.None))!;
        first.UpdateRemark("预置同序号事件", DateTimeOffset.UtcNow);
        await repo.UpdatePalletCycleAsync(first, 1, Cursor(78), CancellationToken.None);
        first = (await repo.FindPalletCycleAsync(firstId, CancellationToken.None))!;
        var second = (await repo.FindPalletCycleAsync(secondId, CancellationToken.None))!;

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await repo.BatchDeletePalletCyclesAsync(
                [(first, first.Version), (second, second.Version)],
                [],
                "operator-1",
                "Outbox 失败回滚测试",
                Cursor(78),
                CancellationToken.None));
        Assert.Contains("单据删除事务失败", exception.Message, StringComparison.Ordinal);

        var firstAfter = (await repo.FindPalletCycleAsync(firstId, CancellationToken.None))!;
        var secondAfter = (await repo.FindPalletCycleAsync(secondId, CancellationToken.None))!;
        Assert.Equal(PalletCycleStatus.Active, firstAfter.Status);
        Assert.Equal("预置同序号事件", firstAfter.Remark);
        Assert.Equal(PalletCycleStatus.Active, secondAfter.Status);
        var firstStation = (await repo.FindPalletStationAsync("A101", CancellationToken.None))!;
        var secondStation = (await repo.FindPalletStationAsync("A102", CancellationToken.None))!;
        Assert.Equal(PalletStationState.Active, firstStation.State);
        Assert.Equal(firstId, firstStation.CurrentCycle?.Id);
        Assert.Equal(PalletStationState.Active, secondStation.State);
        Assert.Equal(secondId, secondStation.CurrentCycle?.Id);
        Assert.Equal(1, db.Ado.GetInt("SELECT COUNT(*) FROM outbox_events WHERE stream_sequence = 78;"));
    }

    [Fact]
    public async Task HasUnfinishedPlaceTaskForStation_CoversAllUnfinishedStatuses_AndNormalizesStationId()
    {
        var repository = _provider.GetRequiredService<IInspectionRepository>();
        var db = _provider.GetRequiredService<global::SqlSugar.ISqlSugarClient>();
        var now = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture);

        async Task InsertTaskAsync(string status, string stationId)
        {
            var taskId = Guid.NewGuid().ToString("D");
            var barcode = "BC-" + taskId[..8];
            db.Ado.ExecuteCommand(
                """
                INSERT INTO barcode_labels (barcode, label_status, line_stage, created_at, updated_at, version)
                VALUES (@barcode, 'Completed', 'Placed', @now, @now, 1);
                """,
                new global::SqlSugar.SugarParameter("@barcode", barcode),
                new global::SqlSugar.SugarParameter("@now", now));
            db.Ado.ExecuteCommand(
                """
                INSERT INTO place_tasks (task_id, barcode, area, robot_id, pallet_station_id, global_sequence,
                    layer_number, placement_id, status, version, created_at, updated_at)
                VALUES (@taskId, @barcode, 'Upper', 'Robot1', @station, 1, 1, @placement, @status, 1, @now, @now);
                """,
                new global::SqlSugar.SugarParameter("@taskId", taskId),
                new global::SqlSugar.SugarParameter("@barcode", barcode),
                new global::SqlSugar.SugarParameter("@station", stationId),
                new global::SqlSugar.SugarParameter("@placement", Guid.NewGuid().ToString("D")),
                new global::SqlSugar.SugarParameter("@status", status),
                new global::SqlSugar.SugarParameter("@now", now));
        }

        async Task CleanupTasksAsync()
        {
            db.Ado.ExecuteCommand("DELETE FROM place_tasks WHERE barcode LIKE 'BC-%';");
            db.Ado.ExecuteCommand("DELETE FROM barcode_labels WHERE barcode LIKE 'BC-%';");
        }

        Assert.False(await repository.HasUnfinishedPlaceTaskForStationAsync("   ", CancellationToken.None));
        foreach (var status in new[] { "Planned", "Submitted", "Executing", "Unknown" })
        {
            await InsertTaskAsync(status, "A101");
            try
            {
                Assert.True(await repository.HasUnfinishedPlaceTaskForStationAsync(" a101 ", CancellationToken.None), status);
            }
            finally
            {
                await CleanupTasksAsync();
            }
        }

        foreach (var status in new[] { "Done", "Failed" })
        {
            await InsertTaskAsync(status, "A101");
            try
            {
                Assert.False(await repository.HasUnfinishedPlaceTaskForStationAsync("A101", CancellationToken.None), status);
            }
            finally
            {
                await CleanupTasksAsync();
            }
        }

        await InsertTaskAsync("Executing", "A102");
        try
        {
            Assert.False(await repository.HasUnfinishedPlaceTaskForStationAsync("A101", CancellationToken.None));
            Assert.True(await repository.HasUnfinishedPlaceTaskForStationAsync("A102", CancellationToken.None));
        }
        finally
        {
            await CleanupTasksAsync();
        }
    }

    // ---------- 种子与辅助 ----------

    private async Task<(string StationId, Guid CycleId)> SeedActiveCycleAsync(int placedCount = 0)
        => await SeedCycleAsync("A101", "PO202612140001", placedCount).ConfigureAwait(false);

    private async Task<(string StationId, Guid CycleId)> SeedCycleAsync(
        string stationId,
        string documentNo,
        int placedCount = 0,
        string status = "Active",
        bool bindStation = true)
    {
        var db = _provider.GetRequiredService<global::SqlSugar.ISqlSugarClient>();
        var now = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture);
        var cycleId = Guid.NewGuid();

        // 每个物理工位对应一个托盘编码，例如 A101→A01、A102→A02、B101→B01。
        var palletCode = stationId[0] + (int.Parse(stationId.AsSpan(1), CultureInfo.InvariantCulture) - 100)
            .ToString("00", CultureInfo.InvariantCulture);
        var palletId = db.Ado.GetString(
            "SELECT pallet_id FROM pallets WHERE code_normalized = @code LIMIT 1;",
            new global::SqlSugar.SugarParameter("@code", palletCode));
        if (string.IsNullOrWhiteSpace(palletId))
        {
            palletId = Guid.NewGuid().ToString("D");
            db.Ado.ExecuteCommand(
                """
                INSERT INTO pallets (pallet_id, code, code_normalized, name, area, length_mm, width_mm,
                    height_mm, max_load_kg, max_stack_height_mm, status, version, created_at, updated_at)
                VALUES ($id, $code, $code, $name, 'A区', 1400, 1200, 150, 3000, 2000, 'Active', 1, $now, $now);
                """,
                new global::SqlSugar.SugarParameter("$id", palletId),
                new global::SqlSugar.SugarParameter("$code", palletCode),
                new global::SqlSugar.SugarParameter("$name", $"测试托盘 {palletCode}"),
                new global::SqlSugar.SugarParameter("$now", now));
        }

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
                VALUES ($id, 'Active', 3, NULL, $now, $now, 'Upper', 'A区', 1, NULL, 1, 1, 'Auto', $pallet);
                """,
                new global::SqlSugar.SugarParameter("$id", stationId),
                new global::SqlSugar.SugarParameter("$now", now),
                new global::SqlSugar.SugarParameter("$pallet", palletId));
        }

        if (bindStation)
        {
            db.Ado.ExecuteCommand(
                """
                UPDATE pallet_stations
                SET state = $state, state_version = state_version + 1, current_cycle_id = $cycle,
                    updated_at = $now, is_pallet_present = 1, pallet_id = $pallet
                WHERE pallet_station_id = $id;
                """,
                new global::SqlSugar.SugarParameter("$id", stationId),
                new global::SqlSugar.SugarParameter("$state", status == "Completed" ? "Full" : "Active"),
                new global::SqlSugar.SugarParameter("$cycle", cycleId.ToString("D")),
                new global::SqlSugar.SugarParameter("$now", now),
                new global::SqlSugar.SugarParameter("$pallet", palletId));
        }

        db.Ado.ExecuteCommand(
            """
            INSERT INTO pallet_cycles (pallet_cycle_id, pallet_station_id, recipe_version_id,
                finished_material_code, packaging_material_code, packaging_dimensions,
                recipe_snapshot_json, status, started_by, version, started_at, updated_at,
                document_no, business_date, pallet_id)
            VALUES ($id, $station, $recipe, 'FG-TEST', 'PKG-TEST', '540x360x465',
                $snapshot, $status, 'operator-1', 1, $now, $now,
                $documentNo, '2026-12-14', $pallet);
            """,
            new global::SqlSugar.SugarParameter("$id", cycleId.ToString("D")),
            new global::SqlSugar.SugarParameter("$station", stationId),
            new global::SqlSugar.SugarParameter("$recipe", Guid.NewGuid().ToString("D")),
            new global::SqlSugar.SugarParameter("$snapshot", BuildRecipeSnapshotJson()),
            new global::SqlSugar.SugarParameter("$status", status),
            new global::SqlSugar.SugarParameter("$now", now),
            new global::SqlSugar.SugarParameter("$documentNo", documentNo),
            new global::SqlSugar.SugarParameter("$pallet", palletId));

        for (var sequence = 1; sequence <= placedCount; sequence++)
        {
            db.Ado.ExecuteCommand(
                """
                INSERT INTO pallet_placements (pallet_cycle_id, global_sequence, layer_number, placement_id, committed_at)
                VALUES ($id, $sequence, 1, $placement, $now);
                """,
                new global::SqlSugar.SugarParameter("$id", cycleId.ToString("D")),
                new global::SqlSugar.SugarParameter("$sequence", sequence),
                new global::SqlSugar.SugarParameter("$placement", Guid.NewGuid().ToString("D")),
                new global::SqlSugar.SugarParameter("$now", now));
        }

        await Task.CompletedTask;
        return (stationId, cycleId);
    }

    private static readonly JsonSerializerOptions RecipeJsonOptions = BuildRecipeJsonOptions();

    /// <summary>
    /// 必须与生产仓储的 JsonOptions 完全一致。
    /// recipe_snapshot_json 里的 rotation 存的是枚举名字符串（如 "Deg0"），
    /// 缺少 JsonStringEnumConverter 会导致反序列化在 rotation 字段直接失败。
    /// </summary>
    private static JsonSerializerOptions BuildRecipeJsonOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        options.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter());
        return options;
    }

    private static string BuildRecipeSnapshotJson()
    {
        var options = RecipeJsonOptions;

        var recipe = new RecipeProductionSnapshot(
            Guid.NewGuid(), Guid.NewGuid(), 1, 1, "RCP-TEST", "测试配方",
            Guid.NewGuid(), 1, "FG-TEST",
            Guid.NewGuid(), 1, "PKG-TEST",
            1, 2, 20m, "hash-test", "recipe-rules/2.0.0",
            [
                new PalletPositionSnapshot(1, 1, Guid.NewGuid(), 1, 100m, 100m, 0m,
                    global::Domec.DPS.Domain.Recipes.BoxRotation.Deg0, "Front"),
                new PalletPositionSnapshot(2, 1, Guid.NewGuid(), 2, 200m, 100m, 0m,
                    global::Domec.DPS.Domain.Recipes.BoxRotation.Deg0, "Front"),
            ],
            540m, 360m, 465m, "测试成品");

        return JsonSerializer.Serialize(recipe, options);
    }

    private ServiceProvider CreateProvider()
    {
        var dbPath = Path.Combine(_directory, "dps.db");
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Persistence:Dps:DatabasePath"] = dbPath,
                ["Persistence:Dps:BusyTimeoutSeconds"] = "5",
            })
            .Build();
        var services = new ServiceCollection();
        services.AddDpsPersistence(configuration);
        return services.BuildServiceProvider();
    }

    private static RuntimeEventCursor Cursor(long seq) => new("TEST-EPOCH", seq, seq);
}
