using Domec.DPS.Persistence.SqlSugar;
using Domec.DPS.Server.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;

namespace Domec.DPS.Server.IntegrationTests;

public sealed class DpsPathBootstrapperTests : IDisposable
{
    private readonly string _directory = Path.Combine(
        Path.GetTempPath(),
        "Domec.DPS.PathBootstrap.Tests",
        Guid.NewGuid().ToString("N"));

    public DpsPathBootstrapperTests() => Directory.CreateDirectory(_directory);

    [Fact]
    public void Empty_data_root_uses_canonical_production_database_name()
    {
        var configuration = CreateConfiguration();

        DpsPathBootstrapper.Resolve(configuration, CreateEnvironment());

        Assert.Equal(
            Path.Combine(_directory, "production.db"),
            configuration[$"{DpsDatabaseOptions.SectionName}:DatabasePath"]);
    }

    [Fact]
    public void Existing_legacy_database_is_used_without_creating_a_parallel_empty_database()
    {
        var legacyPath = Path.Combine(_directory, "dps.db");
        File.WriteAllText(legacyPath, "legacy-site-evidence");
        var configuration = CreateConfiguration();

        DpsPathBootstrapper.Resolve(configuration, CreateEnvironment());

        Assert.Equal(
            legacyPath,
            configuration[$"{DpsDatabaseOptions.SectionName}:DatabasePath"]);
        Assert.False(File.Exists(Path.Combine(_directory, "production.db")));
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    private ConfigurationManager CreateConfiguration()
    {
        var configuration = new ConfigurationManager();
        configuration["Paths:DataRoot"] = _directory;
        configuration[$"{DpsDatabaseOptions.SectionName}:DatabasePath"] = "production.db";
        return configuration;
    }

    private TestHostEnvironment CreateEnvironment() => new()
    {
        ApplicationName = "Domec.DPS.Server.IntegrationTests",
        EnvironmentName = Environments.Development,
        ContentRootPath = _directory,
        ContentRootFileProvider = new PhysicalFileProvider(_directory),
    };

    private sealed class TestHostEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = string.Empty;

        public string ApplicationName { get; set; } = string.Empty;

        public string ContentRootPath { get; set; } = string.Empty;

        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
