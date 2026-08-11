using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Domec.DPS.Identity.Persistence;

internal sealed class IdentityDatabaseMigrator(
    IDbContextFactory<DpsIdentityDbContext> contextFactory,
    IOptions<DpsIdentityOptions> options) : IIdentityDatabaseMigrator
{
    private static readonly string[] RequiredTables =
    [
        "users",
        "roles",
        "user_claims",
        "user_logins",
        "user_tokens",
        "user_roles",
        "role_claims",
        "sessions",
    ];

    public async Task MigrateAsync(CancellationToken cancellationToken)
    {
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var connection = (SqliteConnection)context.Database.GetDbConnection();
        connection.DefaultTimeout = options.Value.BusyTimeoutSeconds;
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await ExecutePragmaAsync(
                connection,
                $"PRAGMA busy_timeout={options.Value.BusyTimeoutSeconds * 1000};",
                cancellationToken).ConfigureAwait(false);
            await ExecutePragmaAsync(connection, "PRAGMA foreign_keys=ON;", cancellationToken).ConfigureAwait(false);
            var journalMode = await ExecutePragmaScalarAsync(
                connection,
                "PRAGMA journal_mode=WAL;",
                cancellationToken).ConfigureAwait(false);
            if (!string.Equals(journalMode, "wal", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    $"Identity database could not enable WAL journal mode; SQLite returned '{journalMode}'.");
            }

            await ExecutePragmaAsync(connection, "PRAGMA synchronous=FULL;", cancellationToken).ConfigureAwait(false);
            await context.Database.MigrateAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            await connection.CloseAsync().ConfigureAwait(false);
        }

        await ValidateAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task ValidateAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var databasePath = Path.GetFullPath(options.Value.DatabasePath, AppContext.BaseDirectory);
        if (!File.Exists(databasePath))
        {
            throw new InvalidOperationException($"Identity database does not exist at '{databasePath}'.");
        }

        string[] expectedMigrations;
        await using (var context = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false))
        {
            expectedMigrations = context.Database.GetMigrations().ToArray();
        }

        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadOnly,
            Cache = SqliteCacheMode.Private,
            DefaultTimeout = options.Value.BusyTimeoutSeconds,
            ForeignKeys = true,
        }.ToString();
        await using var connection = new SqliteConnection(connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);

        var appliedMigrations = await ReadAppliedMigrationsAsync(connection, cancellationToken).ConfigureAwait(false);
        var expectedSet = expectedMigrations.ToHashSet(StringComparer.Ordinal);
        var unknownMigrations = appliedMigrations.Where(migration => !expectedSet.Contains(migration)).ToArray();
        if (unknownMigrations.Length > 0)
        {
            throw new InvalidOperationException(
                $"Identity database contains unsupported future migration(s): {string.Join(", ", unknownMigrations)}.");
        }

        var appliedSet = appliedMigrations.ToHashSet(StringComparer.Ordinal);
        var pendingMigrations = expectedMigrations.Where(migration => !appliedSet.Contains(migration)).ToArray();
        if (pendingMigrations.Length > 0)
        {
            throw new InvalidOperationException(
                $"Identity database is missing required migration(s): {string.Join(", ", pendingMigrations)}.");
        }

        await ValidateRequiredTablesAsync(connection, cancellationToken).ConfigureAwait(false);
        await ValidateIntegrityAsync(connection, cancellationToken).ConfigureAwait(false);
    }

    public async Task<IdentitySchemaStatus> GetStatusAsync(CancellationToken cancellationToken)
    {
        try
        {
            await ValidateAsync(cancellationToken).ConfigureAwait(false);
            await using var context = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            var current = context.Database.GetMigrations().LastOrDefault() ?? "0000";
            await ProbeWritableAsync(current, cancellationToken).ConfigureAwait(false);
            return new IdentitySchemaStatus(current, true, null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            return new IdentitySchemaStatus("unknown", false, $"Identity database is unavailable: {exception.Message}");
        }
    }

    private async Task ProbeWritableAsync(string currentMigration, CancellationToken cancellationToken)
    {
        if (string.Equals(currentMigration, "0000", StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Identity database has no migration row to probe.");
        }

        var databasePath = Path.GetFullPath(options.Value.DatabasePath, AppContext.BaseDirectory);
        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadWrite,
            Cache = SqliteCacheMode.Private,
            DefaultTimeout = options.Value.BusyTimeoutSeconds,
            ForeignKeys = true,
        }.ToString();
        await using var connection = new SqliteConnection(connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await ExecutePragmaAsync(
            connection,
            $"PRAGMA busy_timeout={options.Value.BusyTimeoutSeconds * 1000};",
            cancellationToken).ConfigureAwait(false);

        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.Transaction = (SqliteTransaction)transaction;
        command.CommandText =
            "UPDATE __EFMigrationsHistory SET ProductVersion = $probeValue WHERE MigrationId = $migrationId;";
        command.Parameters.AddWithValue("$probeValue", "DPS_WRITE_PROBE_ROLLBACK");
        command.Parameters.AddWithValue("$migrationId", currentMigration);
        var affected = await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        if (affected != 1)
        {
            throw new InvalidOperationException("Identity database write probe did not update the current migration row.");
        }

        await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task<string[]> ReadAppliedMigrationsAsync(
        SqliteConnection connection,
        CancellationToken cancellationToken)
    {
        var migrations = new List<string>();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT MigrationId FROM __EFMigrationsHistory ORDER BY MigrationId;";
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            migrations.Add(reader.GetString(0));
        }

        return migrations.ToArray();
    }

    private static async Task ValidateRequiredTablesAsync(
        SqliteConnection connection,
        CancellationToken cancellationToken)
    {
        foreach (var tableName in RequiredTables)
        {
            await using var command = connection.CreateCommand();
            command.CommandText =
                "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = $tableName;";
            command.Parameters.AddWithValue("$tableName", tableName);
            var count = Convert.ToInt32(
                await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false),
                System.Globalization.CultureInfo.InvariantCulture);
            if (count != 1)
            {
                throw new InvalidOperationException($"Identity database is missing required table {tableName}.");
            }
        }
    }

    private static async Task ValidateIntegrityAsync(
        SqliteConnection connection,
        CancellationToken cancellationToken)
    {
        var journalMode = await ExecutePragmaScalarAsync(
            connection,
            "PRAGMA journal_mode;",
            cancellationToken).ConfigureAwait(false);
        if (!string.Equals(journalMode, "wal", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"Identity database journal_mode must be WAL, but is {journalMode}.");
        }

        var quickCheck = await ExecutePragmaScalarAsync(
            connection,
            "PRAGMA quick_check;",
            cancellationToken).ConfigureAwait(false);
        if (!string.Equals(quickCheck, "ok", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"Identity database quick_check failed: {quickCheck}.");
        }

        await using var foreignKeyCommand = connection.CreateCommand();
        foreignKeyCommand.CommandText = "PRAGMA foreign_key_check;";
        await using var violations = await foreignKeyCommand.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (await violations.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException("Identity database foreign_key_check reported a violation.");
        }
    }

    private static async Task ExecutePragmaAsync(
        SqliteConnection connection,
        string commandText,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = commandText;
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task<string?> ExecutePragmaScalarAsync(
        SqliteConnection connection,
        string commandText,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = commandText;
        return Convert.ToString(
            await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false),
            System.Globalization.CultureInfo.InvariantCulture);
    }
}
