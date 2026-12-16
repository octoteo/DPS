using System.Security.Cryptography;
using System.Text;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Realtime;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Domain.Commands;
using Domec.DPS.Persistence.SqlSugar;
using Domec.DPS.Persistence.SqlSugar.Migrations;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SqlSugar;

namespace Domec.DPS.Persistence.IntegrationTests;

public sealed class SqlSugarCommandStoreTests : IAsyncLifetime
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
    public async Task MigrationAndCommandTransactions_AreIdempotentAndVersioned()
    {
        await using var provider = CreateProvider();
        var migrator = provider.GetRequiredService<IBusinessDatabaseMigrator>();
        await migrator.MigrateAsync(CancellationToken.None);
        await migrator.MigrateAsync(CancellationToken.None);

        var store = provider.GetRequiredService<ICommandStore>();
        var now = DateTimeOffset.UtcNow;
        var command = CreateCommand(Guid.NewGuid(), "payload-a", now);
        command.TransitionTo(ProductionCommandStatus.Validating, now);
        command.TransitionTo(ProductionCommandStatus.Accepted, now);

        var created = await store.AcceptAsync(command, Cursor(1), CancellationToken.None);
        var duplicate = await store.AcceptAsync(command, Cursor(99), CancellationToken.None);
        var conflict = await store.AcceptAsync(
            CreateAcceptedCommand(command.Id, "payload-b", now),
            Cursor(100),
            CancellationToken.None);

        Assert.Equal(CommandAcceptanceKind.Created, created.Kind);
        Assert.Equal(CommandAcceptanceKind.Duplicate, duplicate.Kind);
        Assert.Equal(CommandAcceptanceKind.Conflict, conflict.Kind);

        command.TransitionTo(ProductionCommandStatus.Executing, now.AddSeconds(1));
        await store.UpdateAsync(command, "CommandExecuting", Cursor(2), CancellationToken.None);
        command.TransitionTo(ProductionCommandStatus.Completed, now.AddSeconds(2));
        await store.UpdateAsync(command, "CommandCompleted", Cursor(3), CancellationToken.None);

        var persisted = await store.FindAsync(command.Id, CancellationToken.None);
        Assert.NotNull(persisted);
        Assert.Equal(ProductionCommandStatus.Completed, persisted.Status);
        Assert.Equal(command.Version, persisted.Version);

        var database = provider.GetRequiredService<ISqlSugarClient>();
        Assert.Equal("wal", database.Ado.GetString("PRAGMA journal_mode;").ToLowerInvariant());
        Assert.Equal("ok", database.Ado.GetString("PRAGMA quick_check;"));
        Assert.Equal(3, database.Ado.GetInt("SELECT COUNT(*) FROM outbox_events;"));
        Assert.Equal(3, database.Ado.GetInt("SELECT COUNT(*) FROM outbox_events WHERE server_epoch = 'test-epoch';"));

        var outbox = provider.GetRequiredService<IRealtimeOutboxStore>();
        var pending = await outbox.GetPendingAsync("test-epoch", 10, CancellationToken.None);
        Assert.Equal([1L, 2L, 3L], pending.Select(item => item.Notification.StreamSequence).ToArray());
        Assert.Equal(
            [ProductionCommandStatus.Accepted, ProductionCommandStatus.Executing, ProductionCommandStatus.Completed],
            pending.Select(item => Assert.IsType<CommandStateNotification>(item.Notification).State).ToArray());

        await outbox.MarkFailedAsync(pending[0].EventId, "Injected delivery failure", CancellationToken.None);
        var retried = await outbox.GetPendingAsync("test-epoch", 10, CancellationToken.None);
        Assert.Equal(1, retried[0].Attempts);
        await outbox.MarkPublishedAsync(retried[0].EventId, now.AddMinutes(1), CancellationToken.None);
        Assert.Equal(2, (await outbox.GetPendingAsync("test-epoch", 10, CancellationToken.None)).Count);

        database.Ado.ExecuteCommand(
            """
            INSERT INTO outbox_events(
                event_id, aggregate_id, aggregate_type, event_type, payload_json, occurred_at,
                server_epoch, snapshot_version, stream_sequence, published_at, attempts, last_error)
            VALUES (
                @eventId, @aggregateId, 'ProductionCommand', 'CommandCorrupted', '{', @occurredAt,
                'test-epoch', 100, 99, NULL, 0, NULL);
            """,
            new SugarParameter("@eventId", Guid.NewGuid().ToString("D")),
            new SugarParameter("@aggregateId", command.Id.ToString("D")),
            new SugarParameter("@occurredAt", now.ToString("O")));
        await Assert.ThrowsAsync<InvalidDataException>(async () =>
            await outbox.GetPendingAsync("test-epoch", 100, CancellationToken.None));
    }

    [Fact]
    public async Task ValidateAcceptsOnlyCurrentSchemaAndUsesConfiguredBusyTimeout()
    {
        await using var provider = CreateProvider(busyTimeoutSeconds: 17);
        var migrator = provider.GetRequiredService<IBusinessDatabaseMigrator>();
        await migrator.MigrateAsync(CancellationToken.None);

        var database = provider.GetRequiredService<ISqlSugarClient>();
        var historyBefore = database.Ado.GetInt("SELECT COUNT(*) FROM schema_history;");
        var appliedAtBefore = database.Ado.GetString(
            "SELECT applied_at FROM schema_history WHERE version = '0007';");
        await migrator.ValidateAsync(CancellationToken.None);

        Assert.Equal(historyBefore, database.Ado.GetInt("SELECT COUNT(*) FROM schema_history;"));
        Assert.Equal(17_000, database.Ado.GetInt("PRAGMA busy_timeout;"));
        var status = await migrator.GetStatusAsync(CancellationToken.None);
        Assert.True(status.Writable);
        Assert.Equal("0059", status.Version);
        Assert.Equal(
            appliedAtBefore,
            database.Ado.GetString("SELECT applied_at FROM schema_history WHERE version = '0007';"));
    }

    [Fact]
    public async Task StatusRejectsReadOnlyBusinessDatabaseInsteadOfReportingWritable()
    {
        await using var provider = CreateProvider();
        var migrator = provider.GetRequiredService<IBusinessDatabaseMigrator>();
        await migrator.MigrateAsync(CancellationToken.None);
        var database = provider.GetRequiredService<ISqlSugarClient>();
        database.Ado.Connection.Close();
        SqliteConnection.ClearAllPools();
        var databasePath = Path.Combine(_directory, "dps.db");
        File.SetAttributes(databasePath, File.GetAttributes(databasePath) | FileAttributes.ReadOnly);
        try
        {
            var status = await migrator.GetStatusAsync(CancellationToken.None);

            Assert.False(status.Writable);
            Assert.Contains("readonly", status.DisabledReason, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            File.SetAttributes(databasePath, FileAttributes.Normal);
        }
    }

    [Fact]
    public async Task ValidateRejectsPendingMigrationWithoutApplyingIt()
    {
        await using var provider = CreateProvider();
        var migrator = provider.GetRequiredService<IBusinessDatabaseMigrator>();
        await migrator.MigrateAsync(CancellationToken.None);
        var database = provider.GetRequiredService<ISqlSugarClient>();
        database.Ado.ExecuteCommand("DELETE FROM schema_history WHERE version = '0004';");

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => migrator.ValidateAsync(CancellationToken.None));

        Assert.Contains("missing required migration 0004", exception.Message);
        Assert.Equal(0, database.Ado.GetInt("SELECT COUNT(*) FROM schema_history WHERE version = '0004';"));
    }

    [Fact]
    public async Task ValidateRejectsFutureMigrationAndChecksumMismatch()
    {
        await using var provider = CreateProvider();
        var migrator = provider.GetRequiredService<IBusinessDatabaseMigrator>();
        await migrator.MigrateAsync(CancellationToken.None);
        var database = provider.GetRequiredService<ISqlSugarClient>();
        database.Ado.ExecuteCommand(
            "INSERT INTO schema_history(version, description, checksum, applied_at) " +
            "VALUES ('9999', 'future', 'future-checksum', '2026-08-11T00:00:00Z');");

        var future = await Assert.ThrowsAsync<InvalidOperationException>(
            () => migrator.ValidateAsync(CancellationToken.None));
        Assert.Contains("unsupported future migration", future.Message);

        database.Ado.ExecuteCommand("DELETE FROM schema_history WHERE version = '9999';");
        database.Ado.ExecuteCommand("UPDATE schema_history SET checksum = 'tampered' WHERE version = '0001';");
        var checksum = await Assert.ThrowsAsync<InvalidOperationException>(
            () => migrator.ValidateAsync(CancellationToken.None));
        Assert.True(checksum.Message.Contains("checksum mismatch", StringComparison.OrdinalIgnoreCase));
    }

    private static RuntimeEventCursor Cursor(long sequence) =>
        new("test-epoch", sequence + 1, sequence);

    private ServiceProvider CreateProvider(int busyTimeoutSeconds = 5)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Persistence:Dps:DatabasePath"] = Path.Combine(_directory, "dps.db"),
                ["Persistence:Dps:BusyTimeoutSeconds"] = busyTimeoutSeconds.ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
            })
            .Build();
        var services = new ServiceCollection();
        services.AddDpsPersistence(configuration);
        return services.BuildServiceProvider(validateScopes: true);
    }

    private static ProductionCommand CreateAcceptedCommand(Guid id, string payload, DateTimeOffset now)
    {
        var command = CreateCommand(id, payload, now);
        command.TransitionTo(ProductionCommandStatus.Validating, now);
        command.TransitionTo(ProductionCommandStatus.Accepted, now);
        return command;
    }

    private static ProductionCommand CreateCommand(Guid id, string payload, DateTimeOffset now) =>
        ProductionCommand.Create(
            id,
            "System.Ping",
            payload,
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(payload))),
            "user-1",
            Guid.NewGuid().ToString("N"),
            null,
            null,
            now);
}
