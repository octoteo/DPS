using Domec.DPS.Application.Commands;
using Domec.DPS.Domain.Commands;
using Domec.DPS.Persistence.SqlSugar;
using Domec.DPS.Persistence.SqlSugar.Migrations;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SqlSugar;

namespace Domec.DPS.Persistence.IntegrationTests;

public sealed class SqlSugarActiveCommandScaleTests : IAsyncLifetime
{
    private readonly string _directory = Path.Combine(
        Path.GetTempPath(),
        "Domec.DPS.Tests",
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
    public async Task ActiveQueryDoesNotHideInterruptedCommandBehindMoreThan256UnknownCommands()
    {
        await using var provider = CreateProvider();
        await provider.GetRequiredService<IBusinessDatabaseMigrator>()
            .MigrateAsync(CancellationToken.None);
        var database = provider.GetRequiredService<ISqlSugarClient>();
        var timestamp = DateTimeOffset.UtcNow.ToString("O");
        database.Ado.ExecuteCommand(
            """
            WITH RECURSIVE sequence(value) AS (
                SELECT 1
                UNION ALL
                SELECT value + 1 FROM sequence WHERE value < 300
            )
            INSERT INTO command_records(
                command_id, command_type, payload_json, payload_hash, actor_user_id,
                correlation_id, reason, expected_version, status, version, created_at,
                updated_at, failure_code, failure_detail)
            SELECT
                printf('00000000-0000-0000-0000-%012d', value),
                'System.Ping', '{}', 'HASH', 'scale-test-user', printf('correlation-%d', value),
                NULL, NULL, 'Unknown', 4, @timestamp,
                strftime('%Y-%m-%dT%H:%M:%fZ', 'now', printf('+%d seconds', value)),
                'RequiresReconciliation', NULL
            FROM sequence;
            """,
            new SugarParameter("@timestamp", timestamp));

        var interruptedId = Guid.NewGuid();
        database.Ado.ExecuteCommand(
            """
            INSERT INTO command_records(
                command_id, command_type, payload_json, payload_hash, actor_user_id,
                correlation_id, reason, expected_version, status, version, created_at,
                updated_at, failure_code, failure_detail)
            VALUES (
                @commandId, 'System.Ping', '{}', 'HASH', 'scale-test-user', 'interrupted-command',
                NULL, NULL, 'Accepted', 3, @timestamp, '2000-01-01T00:00:00.0000000+00:00', NULL, NULL);
            """,
            new SugarParameter("@commandId", interruptedId.ToString("D")),
            new SugarParameter("@timestamp", timestamp));

        var store = provider.GetRequiredService<ICommandStore>();
        var active = await store.GetActiveAsync(256, CancellationToken.None);
        var recovery = await store.GetRecoveryCandidatesAsync(256, CancellationToken.None);

        Assert.Equal(301, active.TotalCount);
        Assert.True(active.Truncated);
        Assert.Equal(256, active.Commands.Count);
        Assert.Contains(recovery, command =>
            command.Id == interruptedId && command.Status == ProductionCommandStatus.Accepted);
    }

    private ServiceProvider CreateProvider()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Persistence:Dps:DatabasePath"] = Path.Combine(_directory, "dps.db"),
                ["Persistence:Dps:BusyTimeoutSeconds"] = "5",
            })
            .Build();
        var services = new ServiceCollection();
        services.AddDpsPersistence(configuration);
        return services.BuildServiceProvider(validateScopes: true);
    }
}
