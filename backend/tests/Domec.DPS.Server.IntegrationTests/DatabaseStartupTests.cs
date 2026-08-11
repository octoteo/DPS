using Domec.DPS.Identity;
using Domec.DPS.Identity.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Domec.DPS.Server.IntegrationTests;

public sealed class DatabaseStartupTests : IDisposable
{
    private readonly string _directory = Path.Combine(
        Path.GetTempPath(),
        "Domec.DPS.DatabaseStartup.Tests",
        Guid.NewGuid().ToString("N"));

    public DatabaseStartupTests()
    {
        Directory.CreateDirectory(_directory);
    }

    [Fact]
    public void ProductionDefaultsToValidateOnlyAndDoesNotCreateMissingDatabases()
    {
        using var factory = new DpsWebApplicationFactory(
            environment: "Production",
            databaseStartupMode: null);

        var exception = Assert.ThrowsAny<Exception>(() => factory.CreateClient());

        Assert.Contains("Business database does not exist", exception.ToString());
        Assert.False(File.Exists(Path.Combine(factory.DataRoot, "dps.db")));
        Assert.False(File.Exists(Path.Combine(factory.DataRoot, "identity.db")));
    }

    [Fact]
    public void ProductionRejectsExplicitMigrateModeBeforeCreatingDatabases()
    {
        using var factory = new DpsWebApplicationFactory(
            environment: "Production",
            databaseStartupMode: "Migrate");

        var exception = Assert.ThrowsAny<Exception>(() => factory.CreateClient());

        Assert.Contains("Production only supports DatabaseStartup Mode ValidateOnly", exception.ToString());
        Assert.False(File.Exists(Path.Combine(factory.DataRoot, "dps.db")));
        Assert.False(File.Exists(Path.Combine(factory.DataRoot, "identity.db")));
    }

    [Fact]
    public async Task SecondServerForSameCanonicalDataRootFailsBeforeListening()
    {
        using var firstFactory = new DpsWebApplicationFactory();
        using var firstClient = firstFactory.CreateClient();
        Assert.Equal(System.Net.HttpStatusCode.OK, (await firstClient.GetAsync("/health/live")).StatusCode);

        using var secondFactory = new DpsWebApplicationFactory(dataRoot: firstFactory.DataRoot);
        var exception = Assert.ThrowsAny<Exception>(() => secondFactory.CreateClient());

        Assert.Contains("already in use by another process", exception.ToString());
        Assert.Equal(System.Net.HttpStatusCode.OK, (await firstClient.GetAsync("/health/live")).StatusCode);
    }

    [Fact]
    public async Task IdentityMigrationInitializesWalFullAndConfiguredBusyTimeout()
    {
        await using var provider = CreateIdentityProvider(busyTimeoutSeconds: 17);
        var migrator = provider.GetRequiredService<IIdentityDatabaseMigrator>();

        await migrator.MigrateAsync(CancellationToken.None);
        await migrator.ValidateAsync(CancellationToken.None);

        await using var context = await provider
            .GetRequiredService<IDbContextFactory<DpsIdentityDbContext>>()
            .CreateDbContextAsync();
        var connection = (SqliteConnection)context.Database.GetDbConnection();
        Assert.Equal(17, connection.DefaultTimeout);
        await connection.OpenAsync();
        Assert.Equal("wal", await ScalarAsync(connection, "PRAGMA journal_mode;"));
        Assert.Equal("2", await ScalarAsync(connection, "PRAGMA synchronous;"));
        Assert.Equal("17000", await ScalarAsync(connection, "PRAGMA busy_timeout;"));

        var productVersionBefore = await ScalarAsync(
            connection,
            "SELECT ProductVersion FROM __EFMigrationsHistory ORDER BY MigrationId DESC LIMIT 1;");

        var status = await migrator.GetStatusAsync(CancellationToken.None);
        Assert.True(status.Writable);
        Assert.NotEqual("0000", status.Version);
        Assert.Equal(
            productVersionBefore,
            await ScalarAsync(
                connection,
                "SELECT ProductVersion FROM __EFMigrationsHistory ORDER BY MigrationId DESC LIMIT 1;"));
    }

    [Fact]
    public async Task IdentityStatusRejectsReadOnlyDatabaseInsteadOfReportingWritable()
    {
        await using var provider = CreateIdentityProvider();
        var migrator = provider.GetRequiredService<IIdentityDatabaseMigrator>();
        await migrator.MigrateAsync(CancellationToken.None);
        SqliteConnection.ClearAllPools();
        File.SetAttributes(
            IdentityDatabasePath,
            File.GetAttributes(IdentityDatabasePath) | FileAttributes.ReadOnly);
        try
        {
            var status = await migrator.GetStatusAsync(CancellationToken.None);

            Assert.False(status.Writable);
            Assert.Contains("readonly", status.DisabledReason, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            File.SetAttributes(IdentityDatabasePath, FileAttributes.Normal);
        }
    }

    [Fact]
    public async Task IdentityValidateRejectsMissingMigrationWithoutApplyingIt()
    {
        await using var provider = CreateIdentityProvider();
        var migrator = provider.GetRequiredService<IIdentityDatabaseMigrator>();
        await migrator.MigrateAsync(CancellationToken.None);

        await using (var connection = new SqliteConnection($"Data Source={IdentityDatabasePath}"))
        {
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = "DELETE FROM __EFMigrationsHistory;";
            await command.ExecuteNonQueryAsync();
        }

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => migrator.ValidateAsync(CancellationToken.None));
        Assert.Contains("missing required migration", exception.Message);

        await using var verification = new SqliteConnection($"Data Source={IdentityDatabasePath}");
        await verification.OpenAsync();
        Assert.Equal("0", await ScalarAsync(
            verification,
            "SELECT COUNT(*) FROM __EFMigrationsHistory;"));
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    private string IdentityDatabasePath => Path.Combine(_directory, "identity.db");

    private ServiceProvider CreateIdentityProvider(int busyTimeoutSeconds = 5)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Persistence:Identity:DatabasePath"] = IdentityDatabasePath,
                ["Persistence:Identity:PasswordRequiredLength"] = "12",
                ["Persistence:Identity:MaxFailedAccessAttempts"] = "5",
                ["Persistence:Identity:LockoutMinutes"] = "15",
                ["Persistence:Identity:BusyTimeoutSeconds"] = busyTimeoutSeconds.ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
            })
            .Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddHttpContextAccessor();
        services.AddDpsIdentity(configuration);
        return services.BuildServiceProvider(validateScopes: true);
    }

    private static async Task<string?> ScalarAsync(SqliteConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToString(
            await command.ExecuteScalarAsync(),
            System.Globalization.CultureInfo.InvariantCulture);
    }
}
