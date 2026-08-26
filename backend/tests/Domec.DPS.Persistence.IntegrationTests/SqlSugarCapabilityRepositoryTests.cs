using Domec.DPS.Application.Capabilities;
using Domec.DPS.Domain.Capabilities;
using Domec.DPS.Domain.Common;
using Domec.DPS.Persistence.SqlSugar;
using Domec.DPS.Persistence.SqlSugar.Migrations;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Domec.DPS.Persistence.IntegrationTests;

public sealed class SqlSugarCapabilityRepositoryTests : IAsyncLifetime
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "Domec.DPS.Capability.Tests", Guid.NewGuid().ToString("N"));

    public Task InitializeAsync() { Directory.CreateDirectory(_directory); return Task.CompletedTask; }
    public Task DisposeAsync() { SqliteConnection.ClearAllPools(); if (Directory.Exists(_directory)) Directory.Delete(_directory, true); return Task.CompletedTask; }

    [Fact]
    public async Task MigrationDraftCasAndAtomicActivationAreEnforced()
    {
        await using var provider = CreateProvider();
        var migrator = provider.GetRequiredService<IBusinessDatabaseMigrator>();
        await migrator.MigrateAsync(CancellationToken.None);
        Assert.Equal("0007", (await migrator.GetStatusAsync(CancellationToken.None)).Version);
        var repository = provider.GetRequiredService<ICapabilityRepository>();
        var first = Draft(CapabilityScope.Mechanical, 1, 100, 500);
        await repository.SaveDraftAsync(first, null, CancellationToken.None);
        first.Activate("engineer", DateTimeOffset.UtcNow);
        await repository.ActivateAsync(first, null, 1, CancellationToken.None);
        Assert.Equal(CapabilityLifecycle.Active,
            (await repository.FindActiveAsync(CapabilityScope.Mechanical, CancellationToken.None))?.Lifecycle);

        var second = Draft(CapabilityScope.Mechanical, 2, 120, 480);
        await repository.SaveDraftAsync(second, null, CancellationToken.None);
        var previous = await repository.FindActiveAsync(CapabilityScope.Mechanical, CancellationToken.None);
        previous!.Supersede(DateTimeOffset.UtcNow);
        second.Activate("engineer", DateTimeOffset.UtcNow);
        await repository.ActivateAsync(second, previous, 1, CancellationToken.None);
        Assert.Equal(second.Id,
            (await repository.FindActiveAsync(CapabilityScope.Mechanical, CancellationToken.None))?.Id);

        var stale = Assert.Throws<DomainRuleException>(() => second.UpdateDraft(
            DimensionPolicy.AxisLocked, 130, 470, 100, 400, 50, 300, "stale", DateTimeOffset.UtcNow));
        Assert.Equal("ActiveCapabilityImmutable", stale.Code);
    }

    private static PackagingCapabilityProfile Draft(
        CapabilityScope scope, long revision, decimal minimum, decimal maximum) =>
        PackagingCapabilityProfile.CreateDraft(Guid.NewGuid(), scope, revision, DimensionPolicy.AxisLocked,
            minimum, maximum, 100, 400, 50, 300, null, null, "test only", "test-user", DateTimeOffset.UtcNow);

    private ServiceProvider CreateProvider()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Persistence:Dps:DatabasePath"] = Path.Combine(_directory, "dps.db"),
            ["Persistence:Dps:BusyTimeoutSeconds"] = "5",
        }).Build();
        var services = new ServiceCollection();
        services.AddDpsPersistence(configuration);
        return services.BuildServiceProvider(validateScopes: true);
    }
}
