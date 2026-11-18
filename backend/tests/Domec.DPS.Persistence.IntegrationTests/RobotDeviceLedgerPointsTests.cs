using System.Text.Json;
using Domec.DPS.Persistence.SqlSugar;
using Domec.DPS.Persistence.SqlSugar.Migrations;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Domec.DPS.Persistence.IntegrationTests;

public sealed class RobotDeviceLedgerPointsTests : IAsyncLifetime
{
    private readonly string _directory = Path.Combine(
        Path.GetTempPath(),
        "Domec.DPS.Tests.RobotLedger",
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
    public async Task Migration0031_SplitsRobotPointsOrthogonallyAndAlignsWithEdgeLink4840()
    {
        var dbPath = Path.Combine(_directory, "dps-robot-test.db");

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Persistence:Dps:DatabasePath"] = dbPath,
                ["Persistence:Dps:BusyTimeoutSeconds"] = "5",
            })
            .Build();

        var services = new ServiceCollection();
        services.AddDpsPersistence(configuration);
        await using var provider = services.BuildServiceProvider(validateScopes: true);

        var migrator = provider.GetRequiredService<IBusinessDatabaseMigrator>();
        await migrator.MigrateAsync(CancellationToken.None);

        SqliteConnection.ClearAllPools();

        await using var connection = new SqliteConnection($"Data Source={dbPath};Cache=Shared;Mode=ReadOnly");
        await connection.OpenAsync();

        // 1. 验证 ROBOT-01
        await using (var cmd = connection.CreateCommand())
        {
            cmd.CommandText = "SELECT enabled, connection_profile, binding_profile FROM device_ledger WHERE device_id = 'ROBOT-01';";
            await using var reader = await cmd.ExecuteReaderAsync();
            Assert.True(await reader.ReadAsync());

            Assert.Equal(1, reader.GetInt32(0));

            var connJson = reader.GetString(1);
            using var connDoc = JsonDocument.Parse(connJson);
            Assert.Equal("192.168.105.20", connDoc.RootElement.GetProperty("host").GetString());
            Assert.Equal(4840, connDoc.RootElement.GetProperty("port").GetInt32());
            Assert.Equal("opc.tcp://192.168.105.20:4840/", connDoc.RootElement.GetProperty("extraOptions").GetProperty("endpointUrl").GetString());
            Assert.Equal("http://opcfoundation.org/UA/SecurityPolicy#None", connDoc.RootElement.GetProperty("extraOptions").GetProperty("securityPolicyUri").GetString());
            Assert.Equal("true", connDoc.RootElement.GetProperty("extraOptions").GetProperty("allowNoneSecurityPolicy").GetString());

            var bindingJson = reader.GetString(2);
            using var bindingDoc = JsonDocument.Parse(bindingJson);
            var pointsObj = bindingDoc.RootElement.GetProperty("points");

            // 点位总数应为 256
            var pointsList = new List<string>();
            foreach (var prop in pointsObj.EnumerateObject())
            {
                pointsList.Add(prop.Name);
            }
            Assert.Equal(256, pointsList.Count);

            // 严禁包含任何 B 区专属点位
            Assert.DoesNotContain(pointsList, k => k.Contains(".B.", StringComparison.Ordinal) || k.StartsWith("Manual.B.", StringComparison.Ordinal) || k.Contains(".X2.", StringComparison.Ordinal) || k.Contains(".Y2.", StringComparison.Ordinal) || k.Contains(".Z2.", StringComparison.Ordinal) || k.Contains(".R2.", StringComparison.Ordinal));

            // 必须包含 A 区与公共点位
            Assert.Contains("Param.X1.StandbyPosition", pointsList);
            Assert.Contains("Param.Z1.StandbyPosition", pointsList);
            Assert.Contains("Watchdog.Heartbeat", pointsList);
            Assert.Contains("Status.A.Online", pointsList);
            Assert.Contains("Position.A.ActualX", pointsList);
            Assert.DoesNotContain("Status.Online", pointsList);
            Assert.DoesNotContain("Position.ActualX", pointsList);
        }

        // 2. 验证 ROBOT-02
        await using (var cmd = connection.CreateCommand())
        {
            cmd.CommandText = "SELECT enabled, connection_profile, binding_profile FROM device_ledger WHERE device_id = 'ROBOT-02';";
            await using var reader = await cmd.ExecuteReaderAsync();
            Assert.True(await reader.ReadAsync());

            Assert.Equal(1, reader.GetInt32(0));

            var connJson = reader.GetString(1);
            using var connDoc = JsonDocument.Parse(connJson);
            Assert.Equal("192.168.105.20", connDoc.RootElement.GetProperty("host").GetString());
            Assert.Equal(4840, connDoc.RootElement.GetProperty("port").GetInt32());
            Assert.Equal("opc.tcp://192.168.105.20:4840/", connDoc.RootElement.GetProperty("extraOptions").GetProperty("endpointUrl").GetString());
            Assert.Equal("http://opcfoundation.org/UA/SecurityPolicy#None", connDoc.RootElement.GetProperty("extraOptions").GetProperty("securityPolicyUri").GetString());
            Assert.Equal("true", connDoc.RootElement.GetProperty("extraOptions").GetProperty("allowNoneSecurityPolicy").GetString());

            var bindingJson = reader.GetString(2);
            using var bindingDoc = JsonDocument.Parse(bindingJson);
            var pointsObj = bindingDoc.RootElement.GetProperty("points");

            var pointsList = new List<string>();
            foreach (var prop in pointsObj.EnumerateObject())
            {
                pointsList.Add(prop.Name);
            }
            Assert.Equal(256, pointsList.Count);

            // 严禁包含任何 A 区专属点位
            Assert.DoesNotContain(pointsList, k => k.Contains(".A.", StringComparison.Ordinal) || k.StartsWith("Manual.A.", StringComparison.Ordinal) || k.Contains(".X1.", StringComparison.Ordinal) || k.Contains(".Y1.", StringComparison.Ordinal) || k.Contains(".Z1.", StringComparison.Ordinal) || k.Contains(".R1.", StringComparison.Ordinal));

            // 必须包含 B 区与公共点位
            Assert.Contains("Param.X2.StandbyPosition", pointsList);
            Assert.Contains("Param.Z2.StandbyPosition", pointsList);
            Assert.Contains("Watchdog.Heartbeat", pointsList);
            Assert.Contains("Status.B.Online", pointsList);
            Assert.Contains("Position.B.ActualX", pointsList);
            Assert.DoesNotContain("Status.Online", pointsList);
            Assert.DoesNotContain("Position.ActualX", pointsList);
        }
    }

    [Fact]
    public async Task Migration0033_FixesRobot01PointsToAZoneNamespaceAndPreservesRobot02BZone()
    {
        var dbPath = Path.Combine(_directory, "dps-robot-migration0033-test.db");

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Persistence:Dps:DatabasePath"] = dbPath,
                ["Persistence:Dps:BusyTimeoutSeconds"] = "5",
            })
            .Build();

        var services = new ServiceCollection();
        services.AddDpsPersistence(configuration);
        await using var provider = services.BuildServiceProvider(validateScopes: true);

        var migrator = provider.GetRequiredService<IBusinessDatabaseMigrator>();
        await migrator.MigrateAsync(CancellationToken.None);

        SqliteConnection.ClearAllPools();

        await using var connection = new SqliteConnection($"Data Source={dbPath};Cache=Shared;Mode=ReadOnly");
        await connection.OpenAsync();

        // 1. 验证 ROBOT-01 的 11 个测点已纠偏为 "读取A区变量"
        var aPoints = new[]
        {
            "Status.Online",
            "Status.RunState",
            "Position.ActualX",
            "Position.ActualY",
            "Position.ActualZ",
            "Position.ActualR",
            "Pallet.CurrentCode",
            "Pallet.CurrentTotalLayers",
            "Pallet.CurrentTotalBoxes",
            "Pallet.CurrentLayer",
            "Pallet.CurrentBox",
        };

        await using (var cmd = connection.CreateCommand())
        {
            cmd.CommandText = "SELECT binding_profile FROM device_ledger WHERE device_id = 'ROBOT-01';";
            var json = (string)(await cmd.ExecuteScalarAsync())!;
            using var doc = JsonDocument.Parse(json);
            var pointsObj = doc.RootElement.GetProperty("points");

            // 验证 11 个旧别名已从台账中彻底剥离
            foreach (var pointKey in aPoints)
            {
                Assert.False(pointsObj.TryGetProperty(pointKey, out _), $"ROBOT-01 should not contain legacy alias {pointKey}");
            }

            // 验证正交测点挂接正确
            Assert.True(pointsObj.TryGetProperty("Position.A.ActualX", out var posXProp));
            Assert.Contains("读取A区变量", posXProp.GetProperty("nodeId").GetString());
            Assert.True(pointsObj.TryGetProperty("Position.A.ActualZ", out var posZProp));
            Assert.Contains("读取A区变量", posZProp.GetProperty("nodeId").GetString());
        }

        // 2. 验证 ROBOT-02 保持 "读取B区变量"
        await using (var cmd = connection.CreateCommand())
        {
            cmd.CommandText = "SELECT binding_profile FROM device_ledger WHERE device_id = 'ROBOT-02';";
            var json = (string)(await cmd.ExecuteScalarAsync())!;
            using var doc = JsonDocument.Parse(json);
            var pointsObj = doc.RootElement.GetProperty("points");

            // 验证 11 个旧别名已从 ROBOT-02 台账中彻底剥离
            foreach (var pointKey in aPoints)
            {
                Assert.False(pointsObj.TryGetProperty(pointKey, out _), $"ROBOT-02 should not contain legacy alias {pointKey}");
            }

            // 验证 B 区正交测点挂接正确
            Assert.True(pointsObj.TryGetProperty("Position.B.ActualX", out var posXProp));
            Assert.Contains("读取B区变量", posXProp.GetProperty("nodeId").GetString());
            Assert.True(pointsObj.TryGetProperty("Position.B.ActualZ", out var posZProp));
            Assert.Contains("读取B区变量", posZProp.GetProperty("nodeId").GetString());
        }
    }
}
