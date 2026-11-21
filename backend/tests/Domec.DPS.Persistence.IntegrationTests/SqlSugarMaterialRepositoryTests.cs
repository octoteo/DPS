using Domec.DPS.Application.Materials;
using Domec.DPS.Domain.Common;
using Domec.DPS.Domain.Materials;
using Domec.DPS.Persistence.SqlSugar;
using Domec.DPS.Persistence.SqlSugar.Migrations;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Domec.DPS.Persistence.IntegrationTests;

public sealed class SqlSugarMaterialRepositoryTests : IAsyncLifetime
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "Domec.DPS.Material.Tests", Guid.NewGuid().ToString("N"));

    public Task InitializeAsync() { Directory.CreateDirectory(_directory); return Task.CompletedTask; }
    public Task DisposeAsync() { SqliteConnection.ClearAllPools(); if (Directory.Exists(_directory)) Directory.Delete(_directory, true); return Task.CompletedTask; }

    [Fact]
    public async Task MigrationRepositoryPaginationUniqueCodeAndCasAreEnforced()
    {
        await using var provider = CreateProvider();
        var migrator = provider.GetRequiredService<IBusinessDatabaseMigrator>();
        await migrator.MigrateAsync(CancellationToken.None);
        Assert.Equal("0042", (await migrator.GetStatusAsync(CancellationToken.None)).Version);
        var repository = provider.GetRequiredService<IMaterialRepository>();
        var first = Material.Create(Guid.NewGuid(), "PKG-01", "Carton", MaterialKind.Packaging, MaterialStatus.Active,
            100, 200, 300, "box", "BAR-01", null, null, false, null, DateTimeOffset.UtcNow);
        await repository.SaveAsync(first, null, CancellationToken.None);
        Assert.Equal(first.Id, (await repository.FindByCodeAsync("pkg-01", CancellationToken.None))?.Id);

        var duplicate = Material.Create(Guid.NewGuid(), "pkg-01", "Other", MaterialKind.Packaging, MaterialStatus.Active,
            100, 200, 300, "box", null, null, null, false, null, DateTimeOffset.UtcNow);
        var conflict = await Assert.ThrowsAsync<DomainRuleException>(async () =>
            await repository.SaveAsync(duplicate, null, CancellationToken.None));
        Assert.Equal("MaterialCodeConflict", conflict.Code);

        first.Update("PKG-01", "Carton v2", MaterialKind.Packaging, MaterialStatus.Inactive,
            110, 210, 310, "box", "BAR-01", null, null, false, null, DateTimeOffset.UtcNow);
        await repository.SaveAsync(first, 1, CancellationToken.None);
        var stale = await Assert.ThrowsAsync<DomainRuleException>(async () =>
            await repository.SaveAsync(first, 1, CancellationToken.None));
        Assert.Equal("MaterialVersionConflict", stale.Code);

        var page = await repository.ReadPageAsync(new MaterialQuery(1, 20, MaterialKind.Packaging, MaterialStatus.Inactive, "Carton"), CancellationToken.None);
        Assert.Single(page.Items);
        Assert.Equal(2, page.Items[0].Version);

        var specMat = Material.Create(Guid.NewGuid(), "FG-SPEC-1", "Beverage", MaterialKind.FinishedGoods, MaterialStatus.Active,
            null, null, null, "bottle", null, null, null, false, null, DateTimeOffset.UtcNow, spec: "500ml*24");
        await repository.SaveAsync(specMat, null, CancellationToken.None);

        var specPage = await repository.ReadPageAsync(new MaterialQuery(1, 20, null, null, "500ml"), CancellationToken.None);
        Assert.Single(specPage.Items);
        Assert.Equal("FG-SPEC-1", specPage.Items[0].Code);
        Assert.Equal("500ml*24", specPage.Items[0].Spec);
    }

    [Theory]
    [InlineData("2026-11-19T03:00:260676Z")]
    [InlineData("2026-11-19T03:00:26.0676Z")]
    [InlineData("2026-11-19T03:00:26.000000Z")]
    [InlineData("2026-11-19T08:48:30.199855Z")]
    [InlineData("2026-11-19T08:48:30+00:00")]
    public async Task MaterialRepository_HandlesVariousIsoDateFormatsDefensively(string rawDate)
    {
        await using var provider = CreateProvider();
        var migrator = provider.GetRequiredService<IBusinessDatabaseMigrator>();
        await migrator.MigrateAsync(CancellationToken.None);
        var repository = provider.GetRequiredService<IMaterialRepository>();

        var dbPath = Path.Combine(_directory, "dps.db");
        await using var connection = new SqliteConnection($"Data Source={dbPath}");
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = @"
            INSERT INTO materials (
                material_id, code, code_normalized, name, kind, status,
                unit_of_measure, enabled_for_palletizing, version, created_at, updated_at
            ) VALUES (
                '00000000-0000-0000-0000-000000000001', 'DATE-TEST', 'DATE-TEST', 'Date Test Material',
                'Packaging', 'Active', 'PC', 1, 1, @date, @date
            );";
        command.Parameters.AddWithValue("@date", rawDate);
        await command.ExecuteNonQueryAsync();

        var page = await repository.ReadPageAsync(new MaterialQuery(1, 10, null, null, "DATE-TEST"), CancellationToken.None);
        Assert.Single(page.Items);
        Assert.Equal("DATE-TEST", page.Items[0].Code);
    }

    [Fact]
    public async Task ReadActualDevDbMaterialsSuccessfully()
    {
        var devDbPath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../src/Domec.DPS.Server/data/production.db"));
        if (!File.Exists(devDbPath))
        {
            devDbPath = Path.GetFullPath("../../../../../src/Domec.DPS.Server/data/production.db");
        }
        if (!File.Exists(devDbPath)) return;

        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Persistence:Dps:DatabasePath"] = devDbPath,
            ["Persistence:Dps:BusyTimeoutSeconds"] = "5",
        }).Build();
        var services = new ServiceCollection();
        services.AddDpsPersistence(configuration);
        await using var provider = services.BuildServiceProvider();
        var repository = provider.GetRequiredService<IMaterialRepository>();
        
        var page1 = await repository.ReadPageAsync(new MaterialQuery(1, 20, null, null, null), CancellationToken.None);
        Assert.Equal(20, page1.Items.Count);
        Assert.Equal(631, page1.Total);
    }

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
