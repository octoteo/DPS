using Domec.DPS.Application.Auditing;
using Domec.DPS.Persistence.SqlSugar;
using Domec.DPS.Persistence.SqlSugar.Migrations;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SqlSugar;

namespace Domec.DPS.Persistence.IntegrationTests;

public sealed class SqlSugarCommandAuditReaderTests : IAsyncLifetime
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
    public async Task ReadPageUsesStableServerPaginationWithoutMaterializingSensitivePayloads()
    {
        await using var provider = CreateProvider();
        await provider.GetRequiredService<IBusinessDatabaseMigrator>()
            .MigrateAsync(CancellationToken.None);
        var database = provider.GetRequiredService<ISqlSugarClient>();
        var ids = new[] { Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid() };
        for (var index = 0; index < ids.Length; index++)
        {
            database.Ado.ExecuteCommand(
                """
                INSERT INTO command_records(
                    command_id, command_type, payload_json, payload_hash, actor_user_id,
                    correlation_id, reason, expected_version, status, version, created_at,
                    updated_at, failure_code, failure_detail)
                VALUES (
                    @CommandId, 'System.Ping', @Payload, 'HASH', 'audit-user',
                    @CorrelationId, @Reason, @ExpectedVersion, @Status, @Version, @CreatedAt,
                    @UpdatedAt, @FailureCode, @FailureDetail);
                """,
                new SugarParameter("@CommandId", ids[index].ToString("D")),
                new SugarParameter("@Payload", $"{{\"secret\":\"DO-NOT-EXPOSE-{index}\"}}"),
                new SugarParameter("@CorrelationId", $"audit-correlation-{index}"),
                new SugarParameter("@Reason", index == 2 ? "operator reason" : null),
                new SugarParameter("@ExpectedVersion", index == 2 ? 12 : null),
                new SugarParameter("@Status", index == 1 ? "Completed" : "Unknown"),
                new SugarParameter("@Version", index + 1),
                new SugarParameter("@CreatedAt", $"2026-08-11T00:00:0{index}.0000000+00:00"),
                new SugarParameter("@UpdatedAt", $"2026-08-11T00:00:0{index}.0000000+00:00"),
                new SugarParameter("@FailureCode", index == 2 ? "RequiresReconciliation" : null),
                new SugarParameter("@FailureDetail", $"raw-device-detail-{index}"));
        }

        var reader = provider.GetRequiredService<ICommandAuditReader>();
        var first = await reader.ReadPageAsync(1, 2, CancellationToken.None);
        var second = await reader.ReadPageAsync(2, 2, CancellationToken.None);

        Assert.Equal(3, first.Total);
        Assert.Equal(1, first.Page);
        Assert.Equal(2, first.PageSize);
        Assert.Equal([ids[2], ids[1]], first.Items.Select(item => item.CommandId).ToArray());
        Assert.Equal([ids[0]], second.Items.Select(item => item.CommandId).ToArray());
        Assert.Equal("operator reason", first.Items[0].Reason);
        Assert.Equal(12, first.Items[0].ExpectedVersion);
        Assert.Equal("RequiresReconciliation", first.Items[0].FailureCode);
        Assert.DoesNotContain(
            typeof(Domec.DPS.Application.Auditing.CommandAuditItem).GetProperties(),
            property => property.Name is "PayloadJson" or "FailureDetail");
        Assert.Equal(
            1,
            database.Ado.GetInt(
                "SELECT COUNT(*) FROM sqlite_master WHERE type='index' AND name='ix_command_records_audit_updated';"));
    }

    [Fact]
    public async Task ReadPageRejectsInvalidPaginationBeforeQuerying()
    {
        await using var provider = CreateProvider();
        await provider.GetRequiredService<IBusinessDatabaseMigrator>()
            .MigrateAsync(CancellationToken.None);
        var reader = provider.GetRequiredService<ICommandAuditReader>();

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(async () =>
            await reader.ReadPageAsync(0, 50, CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(async () =>
            await reader.ReadPageAsync(1, 201, CancellationToken.None));
    }

    [Fact]
    public async Task ReadPageKeepsOneHundredThousandRecordsServerPagedAndIndexOrdered()
    {
        await using var provider = CreateProvider();
        await provider.GetRequiredService<IBusinessDatabaseMigrator>()
            .MigrateAsync(CancellationToken.None);
        var database = provider.GetRequiredService<ISqlSugarClient>();
        database.Ado.ExecuteCommand(
            """
            WITH digits(value) AS (
                VALUES (0), (1), (2), (3), (4), (5), (6), (7), (8), (9)
            ), sequence(value) AS (
                SELECT
                    d4.value * 10000 + d3.value * 1000 + d2.value * 100 + d1.value * 10 + d0.value
                FROM digits d0
                CROSS JOIN digits d1
                CROSS JOIN digits d2
                CROSS JOIN digits d3
                CROSS JOIN digits d4
            )
            INSERT INTO command_records(
                command_id, command_type, payload_json, payload_hash, actor_user_id,
                correlation_id, reason, expected_version, status, version, created_at,
                updated_at, failure_code, failure_detail)
            SELECT
                printf('00000000-0000-0000-0000-%012d', value),
                'System.Ping', '{"secret":"never-project"}', 'HASH', 'scale-audit-user',
                printf('scale-correlation-%d', value), NULL, NULL, 'Completed', 3,
                '2026-01-01T00:00:00.0000000+00:00',
                strftime('%Y-%m-%dT%H:%M:%fZ', '2026-01-01T00:00:00Z', printf('+%d seconds', value)),
                NULL, 'raw-device-detail'
            FROM sequence;
            """);

        var reader = provider.GetRequiredService<ICommandAuditReader>();
        var page = await reader.ReadPageAsync(500, 200, CancellationToken.None);
        var plan = database.Ado.GetDataTable(
            """
            EXPLAIN QUERY PLAN
            SELECT command_id, command_type, status, actor_user_id, reason, expected_version,
                   version, created_at, updated_at, correlation_id, failure_code
            FROM command_records
            ORDER BY updated_at DESC, command_id DESC
            LIMIT 200 OFFSET 99800;
            """);
        var planText = string.Join(
            ' ',
            plan.Rows.Cast<System.Data.DataRow>().Select(row => row["detail"]?.ToString()));

        Assert.Equal(100_000, page.Total);
        Assert.Equal(200, page.Items.Count);
        Assert.Equal(500, page.Page);
        Assert.Contains("ix_command_records_audit_updated", planText, StringComparison.OrdinalIgnoreCase);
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
