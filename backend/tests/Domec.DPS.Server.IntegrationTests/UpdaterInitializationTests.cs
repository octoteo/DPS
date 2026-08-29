extern alias DpsUpdater;

using System.Globalization;
using System.Security.Cryptography;
using Domec.DPS.Persistence.SqlSugar;
using Microsoft.Data.Sqlite;
using UpdaterProgram = DpsUpdater::Domec.DPS.Updater.UpdaterProgram;

namespace Domec.DPS.Server.IntegrationTests;

[CollectionDefinition(CollectionName, DisableParallelization = true)]
public sealed class UpdaterConsoleTestGroup
{
    public const string CollectionName = "UpdaterConsole";
}

[Collection(UpdaterConsoleTestGroup.CollectionName)]
public sealed class UpdaterInitializationTests : IDisposable
{
    private static readonly SemaphoreSlim ConsoleGate = new(1, 1);
    private readonly string _directory = Path.Combine(
        Path.GetTempPath(),
        "Domec.DPS.Updater.Tests",
        Guid.NewGuid().ToString("N"));

    public UpdaterInitializationTests()
    {
        Directory.CreateDirectory(_directory);
    }

    [Fact]
    public async Task InitializeCreatesBothCurrentDatabasesForAnEmptyDataRoot()
    {
        var dataRoot = Path.Combine(_directory, "new-site");

        var result = await RunInitializeAsync(dataRoot);

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("must change the temporary password", result.StandardOutput);
        var dpsDatabase = Path.Combine(dataRoot, "production.db");
        var identityDatabase = Path.Combine(dataRoot, "identity.db");
        Assert.True(File.Exists(dpsDatabase));
        Assert.True(File.Exists(identityDatabase));
        Assert.Equal("0012", await ScalarAsync(
            dpsDatabase,
            "SELECT MAX(version) FROM schema_history;"));
        Assert.Equal("1", await ScalarAsync(
            identityDatabase,
            "SELECT COUNT(*) FROM users;"));
        Assert.Equal("wal", await ScalarAsync(identityDatabase, "PRAGMA journal_mode;"));
    }

    [Fact]
    public async Task ExistingSiteEvidenceIsRejectedBeforeAnySchemaMutation()
    {
        var dataRoot = Path.Combine(_directory, "existing-site");
        Directory.CreateDirectory(dataRoot);
        var dpsDatabase = Path.Combine(dataRoot, "dps.db");
        await using (var connection = new SqliteConnection($"Data Source={dpsDatabase}"))
        {
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = "CREATE TABLE existing_site_marker(value TEXT NOT NULL);";
            await command.ExecuteNonQueryAsync();
        }

        SqliteConnection.ClearAllPools();
        var hashBefore = await Sha256Async(dpsDatabase);
        var result = await RunInitializeAsync(dataRoot);

        Assert.Equal(3, result.ExitCode);
        Assert.Contains("already contains site data", result.StandardError);
        Assert.Equal(hashBefore, await Sha256Async(dpsDatabase));
        Assert.Equal("0", await ScalarAsync(
            dpsDatabase,
            "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'schema_history';"));
        Assert.False(File.Exists(Path.Combine(dataRoot, "identity.db")));
    }

    [Fact]
    public async Task CompetingDataRootLockRefusesInitializationWithoutCreatingDatabases()
    {
        var dataRoot = Path.Combine(_directory, "locked-site");
        using var heldLock = DataRootExclusiveLock.Acquire(dataRoot);

        var result = await RunInitializeAsync(dataRoot);

        Assert.Equal(3, result.ExitCode);
        Assert.Contains("already in use by another process", result.StandardError);
        Assert.False(File.Exists(Path.Combine(dataRoot, "production.db")));
        Assert.False(File.Exists(Path.Combine(dataRoot, "identity.db")));
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    private static async Task<UpdaterResult> RunInitializeAsync(string dataRoot)
    {
        await ConsoleGate.WaitAsync();
        var originalIn = Console.In;
        var originalOut = Console.Out;
        var originalError = Console.Error;
        using var output = new StringWriter(CultureInfo.InvariantCulture);
        using var error = new StringWriter(CultureInfo.InvariantCulture);
        try
        {
            Console.SetIn(new StringReader("Temporary-Admin-Passw0rd!" + Environment.NewLine));
            Console.SetOut(output);
            Console.SetError(error);
            var exitCode = await UpdaterProgram.RunAsync(
            [
                "initialize",
                "--data-root",
                dataRoot,
                "--user",
                "site-admin",
                "--display-name",
                "Site Administrator",
                "--password-stdin",
            ]);
            return new UpdaterResult(exitCode, output.ToString(), error.ToString());
        }
        finally
        {
            Console.SetIn(originalIn);
            Console.SetOut(originalOut);
            Console.SetError(originalError);
            ConsoleGate.Release();
        }
    }

    private static async Task<string?> ScalarAsync(string databasePath, string sql)
    {
        await using var connection = new SqliteConnection($"Data Source={databasePath}");
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToString(await command.ExecuteScalarAsync(), CultureInfo.InvariantCulture);
    }

    private static async Task<string> Sha256Async(string path) =>
        Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(path)));

    private sealed record UpdaterResult(int ExitCode, string StandardOutput, string StandardError);
}
