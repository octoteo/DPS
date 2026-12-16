using System.Text.Json;
using Domec.DPS.Persistence.SqlSugar;
using Domec.DPS.Persistence.SqlSugar.Migrations;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Domec.DPS.Persistence.IntegrationTests;

public sealed class PalletStatusReadonlyMigrationTests
{
    [Fact]
    public async Task Migration0059_RestoresWholeArrayBindingAfterElementCorrection()
    {
        await using var database = new SqliteConnection("Data Source=:memory:;Cache=Private");
        await database.OpenAsync();
        await using (var setup = database.CreateCommand())
        {
            setup.CommandText =
                """
                CREATE TABLE device_ledger (
                    device_id TEXT PRIMARY KEY,
                    binding_profile TEXT NOT NULL,
                    updated_at_utc TEXT);
                CREATE TABLE device_config_assets (
                    asset_key TEXT PRIMARY KEY,
                    content_json TEXT NOT NULL);
                INSERT INTO device_ledger VALUES
                    ('ROBOT-01', '{"profileId":"PalletizerRobot.V1.OpcUa","points":{"PalletStation.Statuses":{"kind":"Point","nodeId":"旧状态写入"},"Watchdog.Heartbeat":{"kind":"Point","nodeId":"保留"}}}', NULL),
                    ('ROBOT-02', '{"profileId":"PalletizerRobot.V1.OpcUa","points":{"PalletStation.Statuses":{"kind":"Point","nodeId":"旧状态写入"}}}', NULL);
                INSERT INTO device_config_assets VALUES
                    ('ROBOT-01/binding', (SELECT binding_profile FROM device_ledger WHERE device_id = 'ROBOT-01')),
                    ('ROBOT-02/binding', (SELECT binding_profile FROM device_ledger WHERE device_id = 'ROBOT-02'));
                """;
            await setup.ExecuteNonQueryAsync();
        }

        await ExecuteMigrationAsync(database, "0058_pallet_status_readonly_points.sql");
        await ExecuteMigrationAsync(database, "0059_restore_pallet_status_array_binding.sql");

        await using var verify = database.CreateCommand();
        verify.CommandText =
            """
            SELECT binding_profile, (SELECT content_json FROM device_config_assets WHERE asset_key = device_id || '/binding')
            FROM device_ledger ORDER BY device_id;
            """;
        await using var rows = await verify.ExecuteReaderAsync();
        var robotCount = 0;
        while (await rows.ReadAsync())
        {
            robotCount++;
            var binding = rows.GetString(0);
            Assert.Equal(binding, rows.GetString(1));
            using var document = JsonDocument.Parse(binding);
            var points = document.RootElement.GetProperty("points");
            var status = points.GetProperty("PalletStation.Statuses");
            Assert.Equal("ns=3;s=\"上位机读写变量\".\"垛状态\"", status.GetProperty("nodeId").GetString());
            for (var index = 1; index <= 20; index++)
            {
                Assert.False(points.TryGetProperty($"Host.PalletStatus.{index:D2}", out _));
            }
        }

        Assert.Equal(2, robotCount);
    }

    private static async Task ExecuteMigrationAsync(SqliteConnection database, string fileName)
    {
        using var stream = typeof(IBusinessDatabaseMigrator).Assembly.GetManifestResourceStream(
            $"Domec.DPS.Persistence.SqlSugar.Migrations.{fileName}")!;
        using var reader = new StreamReader(stream);
        await using var migrate = database.CreateCommand();
        migrate.CommandText = await reader.ReadToEndAsync();
        await migrate.ExecuteNonQueryAsync();
    }
}
