using Domec.DPS.Persistence.SqlSugar.Migrations;
using Microsoft.Data.Sqlite;

namespace Domec.DPS.Persistence.IntegrationTests;

public sealed class ProductionManagementMigrationTests
{
    [Fact]
    public async Task Migration_preserves_used_stations_cycles_placements_and_task_references()
    {
        await using var database = new SqliteConnection("Data Source=:memory:;Foreign Keys=True");
        await database.OpenAsync();
        await using var command = database.CreateCommand();
        command.CommandText =
            """
            CREATE TABLE pallet_stations (
                pallet_station_id TEXT PRIMARY KEY, state TEXT, state_version INTEGER, current_cycle_id TEXT,
                blocked_reason TEXT, created_at TEXT, updated_at TEXT
            );
            CREATE TABLE batches (batch_id TEXT PRIMARY KEY);
            CREATE TABLE pallet_cycles (
                pallet_cycle_id TEXT PRIMARY KEY, pallet_station_id TEXT REFERENCES pallet_stations(pallet_station_id),
                batch_id TEXT REFERENCES batches(batch_id), recipe_version_id TEXT, finished_material_id TEXT,
                recipe_snapshot_json TEXT, status TEXT, started_by TEXT, clear_reason TEXT, cleared_by TEXT,
                clear_device_result TEXT, version INTEGER, started_at TEXT, updated_at TEXT, ended_at TEXT, cleared_at TEXT
            );
            CREATE TABLE pallet_placements (
                pallet_cycle_id TEXT REFERENCES pallet_cycles(pallet_cycle_id), global_sequence INTEGER,
                layer_number INTEGER, placement_id TEXT, committed_at TEXT
            );
            CREATE TABLE barcode_labels (barcode TEXT PRIMARY KEY, batch_id TEXT);
            CREATE TABLE place_tasks (
                barcode TEXT REFERENCES barcode_labels(barcode), pallet_station_id TEXT REFERENCES pallet_stations(pallet_station_id)
            );
            CREATE TABLE materials (material_id TEXT PRIMARY KEY, code TEXT, name TEXT);
            CREATE TABLE outbox_events (event_type TEXT);

            INSERT INTO pallet_stations VALUES
                ('P01', 'Active', 2, 'cycle', NULL, '2026-12-06', '2026-12-06'),
                ('P02', 'Empty', 1, NULL, NULL, '2026-12-06', '2026-12-06');
            INSERT INTO batches VALUES ('old');
            INSERT INTO materials VALUES ('material', 'FG-01', '成品一');
            INSERT INTO pallet_cycles VALUES
                ('cycle', 'P01', 'old', 'recipe', 'material',
                '{"finishedMaterialCode":"FG-01","packagingMaterialCode":"PKG-01"}',
                'Active', 'operator', NULL, NULL, NULL, 2, '2026-12-06', '2026-12-06', NULL, NULL);
            INSERT INTO pallet_placements VALUES
                ('cycle', 1, 1, 'shared-slot', '2026-12-06'), ('cycle', 2, 2, 'shared-slot', '2026-12-06');
            INSERT INTO barcode_labels VALUES ('label', 'old');
            INSERT INTO place_tasks VALUES ('label', 'P01');
            INSERT INTO outbox_events VALUES ('BatchChanged'), ('PalletStationChanged');
            """;
        await command.ExecuteNonQueryAsync();

        using var stream = typeof(IBusinessDatabaseMigrator).Assembly.GetManifestResourceStream(
            "Domec.DPS.Persistence.SqlSugar.Migrations.0048_production_management_replace_batches.sql")!;
        using var sql = new StreamReader(stream);
        await using (var transaction = (SqliteTransaction)await database.BeginTransactionAsync())
        {
            command.Transaction = transaction;
            command.CommandText = await sql.ReadToEndAsync();
            await command.ExecuteNonQueryAsync();
            await transaction.CommitAsync();
        }
        command.Transaction = null;

        command.CommandText = "PRAGMA foreign_key_check;";
        await using (var violations = await command.ExecuteReaderAsync())
            Assert.False(await violations.ReadAsync());

        command.CommandText = "SELECT COUNT(*) FROM pallet_placements WHERE pallet_cycle_id = 'cycle';";
        Assert.Equal(2L, await command.ExecuteScalarAsync());
        command.CommandText = "SELECT finished_material_name FROM pallet_cycles WHERE pallet_cycle_id = 'cycle';";
        Assert.Equal("成品一", await command.ExecuteScalarAsync());
        command.CommandText = "SELECT COUNT(*) FROM pallet_stations;";
        Assert.Equal(21L, await command.ExecuteScalarAsync());
        command.CommandText = "SELECT COUNT(*) FROM pallet_stations WHERE plc_index IS NOT NULL AND is_pallet_present = 0;";
        Assert.Equal(20L, await command.ExecuteScalarAsync());
        command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE name = 'batches';";
        Assert.Equal(0L, await command.ExecuteScalarAsync());
        command.CommandText = "SELECT event_type FROM outbox_events;";
        Assert.Equal("PalletStationChanged", await command.ExecuteScalarAsync());
    }
}
