using System.Security.Claims;
using Domec.DPS.Contracts;
using Domec.DPS.Identity.Model;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Data.Sqlite;

namespace Domec.DPS.Server.IntegrationTests;

internal sealed class DpsWebApplicationFactory : WebApplicationFactory<Program>
{
    private readonly Action<IServiceCollection>? _configureTestServices;
    private readonly string? _databaseStartupMode;
    private readonly string _environment;
    private readonly string _directory;
    private readonly bool _ownsDirectory;

    public DpsWebApplicationFactory(
        Action<IServiceCollection>? configureTestServices = null,
        string environment = "Testing",
        string? databaseStartupMode = "Migrate",
        string? dataRoot = null)
    {
        _configureTestServices = configureTestServices;
        _environment = environment;
        _databaseStartupMode = databaseStartupMode;
        _ownsDirectory = dataRoot is null;
        _directory = dataRoot ?? Path.Combine(
            Path.GetTempPath(),
            "Domec.DPS.Server.Tests",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_directory);
    }

    public string DataRoot => _directory;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(_environment);
        builder.ConfigureAppConfiguration((_, configuration) =>
        {
            var values = new Dictionary<string, string?>
            {
                ["Paths:DataRoot"] = _directory,
                ["Persistence:Dps:DatabasePath"] = Path.Combine(_directory, "dps.db"),
                ["Persistence:Dps:BusyTimeoutSeconds"] = "5",
                ["Persistence:Identity:DatabasePath"] = Path.Combine(_directory, "identity.db"),
                ["Persistence:Identity:PasswordRequiredLength"] = "12",
                ["Persistence:Identity:MaxFailedAccessAttempts"] = "5",
                ["Persistence:Identity:LockoutMinutes"] = "15",
                ["Persistence:Identity:BusyTimeoutSeconds"] = "5",
                ["Release:ServerReleaseId"] = "test-release",
                ["Release:HmiReleaseId"] = "test-release",
                ["Release:ApiContractVersion"] = "2.0.0-draft",
                ["Release:RealtimeContractVersion"] = "2.0.0-draft",
                ["Runtime:ProductionQueueCapacity"] = "32",
                ["Runtime:ExecutionQueueCapacity"] = "8",
                ["Runtime:OutboxBatchSize"] = "64",
                ["Runtime:OutboxPollIntervalMilliseconds"] = "10",
                ["Security:TransportMode"] = "HttpLan",
                ["Security:DataProtectionKeysPath"] = Path.Combine(_directory, "data-protection-keys"),
            };
            if (_databaseStartupMode is not null)
            {
                values["DatabaseStartup:Mode"] = _databaseStartupMode;
            }

            configuration.AddInMemoryCollection(values);
        });
        if (_configureTestServices is not null)
        {
            builder.ConfigureTestServices(_configureTestServices);
        }
    }

    public async Task SeedOperatorAsync(
        string userName,
        string password,
        bool requiresPasswordChange = false,
        bool includeProductionRead = true)
    {
        using var scope = Services.CreateScope();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<DpsRole>>();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<DpsUser>>();
        var roleName = includeProductionRead ? "TestOperator" : "TestSystemReader";
        var role = await roleManager.FindByNameAsync(roleName);
        if (role is null)
        {
            role = new DpsRole
            {
                Name = roleName,
                DisplayName = "Test Operator",
                IsSystemRole = true,
            };
            AssertSucceeded(await roleManager.CreateAsync(role));
            if (includeProductionRead)
            {
                AssertSucceeded(await roleManager.AddClaimAsync(
                    role,
                    new Claim(Permissions.ClaimType, Permissions.ProductionRead)));
            }

            AssertSucceeded(await roleManager.AddClaimAsync(
                role,
                new Claim(Permissions.ClaimType, Permissions.SystemRead)));
        }

        var user = await userManager.FindByNameAsync(userName);
        if (user is null)
        {
            user = new DpsUser
            {
                Id = Guid.NewGuid(),
                UserName = userName,
                DisplayName = "Integration Operator",
                CreatedAt = DateTimeOffset.UtcNow,
                RequiresPasswordChange = requiresPasswordChange,
            };
            AssertSucceeded(await userManager.CreateAsync(user, password));
            AssertSucceeded(await userManager.AddToRoleAsync(user, roleName));
        }
    }

    public async Task SetUserDisabledAsync(string userName, bool isDisabled)
    {
        using var scope = Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<DpsUser>>();
        var user = await userManager.FindByNameAsync(userName)
            ?? throw new InvalidOperationException($"Test user '{userName}' does not exist.");
        user.IsDisabled = isDisabled;
        AssertSucceeded(await userManager.UpdateAsync(user));
    }

    public async Task<(int AccessFailedCount, bool IsLockedOut)> GetLockoutStateAsync(string userName)
    {
        using var scope = Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<DpsUser>>();
        var user = await userManager.FindByNameAsync(userName)
            ?? throw new InvalidOperationException($"Test user '{userName}' does not exist.");
        return (
            await userManager.GetAccessFailedCountAsync(user),
            await userManager.IsLockedOutAsync(user));
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing && _ownsDirectory && Directory.Exists(_directory))
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(_directory, recursive: true);
        }
    }

    private static void AssertSucceeded(IdentityResult result)
    {
        if (!result.Succeeded)
        {
            throw new InvalidOperationException(string.Join("; ", result.Errors.Select(error => error.Description)));
        }
    }
}
