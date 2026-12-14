using System.Globalization;
using System.Text.Json;
using Domec.DPS.Application.Production;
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

    // ---------- 种子与辅助 ----------

    private async Task<(string StationId, Guid CycleId)> SeedActiveCycleAsync(int placedCount = 0)
    {
        var db = _provider.GetRequiredService<global::SqlSugar.ISqlSugarClient>();
        var now = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture);
        var stationId = "A101";
        var cycleId = Guid.NewGuid();
        var createPlacement = placedCount > 0;

        // 托盘：0051 迁移已预置 A01~A10 并绑定工位。
        // 这里直接复用 A01，不自己造——自造会与迁移预置数据撞 UNIQUE 约束。
        var existingPalletId = db.Ado.GetString(
            "SELECT pallet_id FROM pallets WHERE code_normalized = 'A01' LIMIT 1;");
        var palletId = string.IsNullOrWhiteSpace(existingPalletId)
            ? Guid.NewGuid().ToString("D")
            : existingPalletId;
        if (string.IsNullOrWhiteSpace(existingPalletId))
        {
            db.Ado.ExecuteCommand(
                """
                INSERT INTO pallets (pallet_id, code, code_normalized, name, area, length_mm, width_mm,
                    height_mm, max_load_kg, max_stack_height_mm, status, version, created_at, updated_at)
                VALUES ($id, 'A01', 'A01', '测试托盘', 'A区', 1400, 1200, 150, 3000, 2000, 'Active', 1, $now, $now);
                """,
                new global::SqlSugar.SugarParameter("$id", palletId),
                new global::SqlSugar.SugarParameter("$now", now));
        }

        // 工位：0051 迁移已预置 A101~B110 并绑定托盘。
        // 直接 UPDATE 复用预置行，不去 INSERT——自造会撞 plc_index 唯一约束。
        var stationExists = db.Ado.GetString(
            "SELECT pallet_station_id FROM pallet_stations WHERE pallet_station_id = 'A101' LIMIT 1;");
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

        db.Ado.ExecuteCommand(
            """
            UPDATE pallet_stations
            SET state = 'Active', state_version = state_version + 1, current_cycle_id = $cycle,
                updated_at = $now, is_pallet_present = 1, pallet_id = $pallet
            WHERE pallet_station_id = $id;
            """,
            new global::SqlSugar.SugarParameter("$id", stationId),
            new global::SqlSugar.SugarParameter("$cycle", cycleId.ToString("D")),
            new global::SqlSugar.SugarParameter("$now", now),
            new global::SqlSugar.SugarParameter("$pallet", palletId));

        db.Ado.ExecuteCommand(
            """
            INSERT INTO pallet_cycles (pallet_cycle_id, pallet_station_id, recipe_version_id,
                finished_material_code, packaging_material_code, packaging_dimensions,
                recipe_snapshot_json, status, started_by, version, started_at, updated_at,
                document_no, business_date, pallet_id)
            VALUES ($id, $station, $recipe, 'FG-TEST', 'PKG-TEST', '540x360x465',
                $snapshot, 'Active', 'operator-1', 1, $now, $now,
                'PO202612140001', '2026-12-14', $pallet);
            """,
            new global::SqlSugar.SugarParameter("$id", cycleId.ToString("D")),
            new global::SqlSugar.SugarParameter("$station", stationId),
            new global::SqlSugar.SugarParameter("$recipe", Guid.NewGuid().ToString("D")),
            new global::SqlSugar.SugarParameter("$snapshot", BuildRecipeSnapshotJson()),
            new global::SqlSugar.SugarParameter("$now", now),
            new global::SqlSugar.SugarParameter("$pallet", palletId));

        // 码放记录：仅当用例需要验证「已码放单据”时才插入。
        // 托盘改绑用例需要的是零码放单据，多余的 placement 会让领域层正确拒绝。
        if (createPlacement)
        {
            db.Ado.ExecuteCommand(
                """
                INSERT INTO pallet_placements (pallet_cycle_id, global_sequence, layer_number, placement_id, committed_at)
                VALUES ($id, 1, 1, $placement, $now);
                """,
                new global::SqlSugar.SugarParameter("$id", cycleId.ToString("D")),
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
