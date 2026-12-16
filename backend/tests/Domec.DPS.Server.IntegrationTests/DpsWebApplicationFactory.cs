using System.Security.Claims;
using Domec.DPS.Contracts;
using Domec.DPS.Identity.Model;
using Domec.DPS.Identity.Persistence;
using Domec.DPS.Identity.Sessions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Domec.DPS.Server.IntegrationTests;

internal sealed class DpsWebApplicationFactory : WebApplicationFactory<Program>
{
    private readonly Action<IServiceCollection>? _configureTestServices;
    private readonly string? _databaseStartupMode;
    private readonly string _environment;
    private readonly string? _sessionLifetimeMinutes;
    private readonly string _directory;
    private readonly bool _ownsDirectory;
    private readonly IReadOnlyDictionary<string, string?>? _extraConfiguration;

    public DpsWebApplicationFactory(
        Action<IServiceCollection>? configureTestServices = null,
        string environment = "Testing",
        string? databaseStartupMode = "Migrate",
        string? dataRoot = null,
        string? sessionLifetimeMinutes = "480",
        IReadOnlyDictionary<string, string?>? extraConfiguration = null)
    {
        _configureTestServices = configureTestServices;
        _environment = environment;
        _sessionLifetimeMinutes = sessionLifetimeMinutes;
        _databaseStartupMode = databaseStartupMode;
        _ownsDirectory = dataRoot is null;
        _extraConfiguration = extraConfiguration;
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
        // WebApplication top-level startup resolves DataRoot/Data Protection before
        // ConfigureAppConfiguration callbacks run. Host settings must therefore carry
        // test-isolated paths early enough to prevent touching machine-wide ProgramData.
        builder.UseSetting("Paths:DataRoot", _directory);
        builder.UseSetting("Persistence:Dps:DatabasePath", Path.Combine(_directory, "dps.db"));
        builder.UseSetting("Persistence:Identity:DatabasePath", Path.Combine(_directory, "identity.db"));
        builder.UseSetting("Security:DataProtectionKeysPath", Path.Combine(_directory, "data-protection-keys"));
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
                ["Release:ApiContractVersion"] = "4.0.0-candidate",
                ["Release:RealtimeContractVersion"] = "3.0.0-candidate",
                ["Runtime:ProductionQueueCapacity"] = "32",
                ["Runtime:ExecutionQueueCapacity"] = "8",
                ["Runtime:OutboxBatchSize"] = "64",
                ["Runtime:OutboxPollIntervalMilliseconds"] = "10",
                ["Runtime:OutboxHealthStaleAfterMilliseconds"] = "1000",
                ["Security:TransportMode"] = "HttpLan",
                ["Security:DataProtectionKeysPath"] = Path.Combine(_directory, "data-protection-keys"),
            };
            // 测试宿主代表已完成现场签署的站点：作业范围与安全抬升量取测试夹具值。
            // 这些数值只存在于测试配置，严禁写入生产 appsettings。
            AddPalletizerWorkArea(values, "Inspection:UpperPalletizerWorkArea");
            AddPalletizerWorkArea(values, "Inspection:LowerPalletizerWorkArea");
            if (_sessionLifetimeMinutes is not null)
            {
                values["Security:SessionLifetimeMinutes"] = _sessionLifetimeMinutes;
            }
            if (_databaseStartupMode is not null)
            {
                values["DatabaseStartup:Mode"] = _databaseStartupMode;
            }
            if (_extraConfiguration is not null)
            {
                foreach (var (key, value) in _extraConfiguration)
                {
                    values[key] = value;
                }
            }

            configuration.AddInMemoryCollection(values);
        });
        if (_configureTestServices is not null)
        {
            builder.ConfigureTestServices(_configureTestServices);
        }
    }

    private static void AddPalletizerWorkArea(Dictionary<string, string?> values, string section)
    {
        values[$"{section}:SafeLiftMm"] = "250";
        values[$"{section}:MinXmm"] = "-10000";
        values[$"{section}:MaxXmm"] = "10000";
        values[$"{section}:MinYmm"] = "-10000";
        values[$"{section}:MaxYmm"] = "10000";
        values[$"{section}:MinZmm"] = "0";
        values[$"{section}:MaxZmm"] = "10000";
        values[$"{section}:MinRdeg"] = "-180";
        values[$"{section}:MaxRdeg"] = "180";
    }

    public async Task<Guid> SeedOperatorAsync(
        string userName,
        string password,
        bool requiresPasswordChange = false,
        bool includeProductionRead = true,
        bool includeSystemRead = true,
        bool includeAuditRead = false,
        bool includeDeviceRead = false,
        bool includeMaterialRead = false,
        bool includeMaterialEdit = false,
        bool includeSystemConfigure = false,
        bool includeCapabilityActivate = false,
        bool includeDeviceConfigure = false,
        bool includeRecipeRead = false,
        bool includeRecipeEdit = false,
        bool includeRecipePublish = false,
        bool includeLabelEdit = false,
        bool includePalletRead = false,
        bool includePalletChange = false,
        bool includeProductionControl = false,
        bool includeTraceRead = false,
        bool includeRoleManage = false,
        bool includeUserManage = false,
        bool includeAlarmAcknowledge = false,
        bool includeAlarmReset = false,
        bool includeCalibrationRead = false,
        bool includeCalibrationEdit = false,
        bool includeDeviceDebug = false,
        bool includeDeviceControl = false,
        bool includeBomRead = false,
        bool includeBomEdit = false,
        bool includeInspectionRead = false)
    {
        using var scope = Services.CreateScope();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<DpsRole>>();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<DpsUser>>();
        var roleName = $"TestRole-{Convert.ToInt32(includeProductionRead)}{Convert.ToInt32(includeSystemRead)}" +
            $"{Convert.ToInt32(includeAuditRead)}{Convert.ToInt32(includeDeviceRead)}" +
            $"{Convert.ToInt32(includeMaterialRead)}{Convert.ToInt32(includeMaterialEdit)}" +
            $"{Convert.ToInt32(includeSystemConfigure)}{Convert.ToInt32(includeCapabilityActivate)}" +
            $"{Convert.ToInt32(includeDeviceConfigure)}{Convert.ToInt32(includeRecipeRead)}" +
            $"{Convert.ToInt32(includeRecipeEdit)}{Convert.ToInt32(includeRecipePublish)}" +
            $"{Convert.ToInt32(includeLabelEdit)}" +
            $"{Convert.ToInt32(includePalletRead)}{Convert.ToInt32(includePalletChange)}" +
            $"{Convert.ToInt32(includeProductionControl)}{Convert.ToInt32(includeTraceRead)}" +
            $"{Convert.ToInt32(includeProductionControl)}{Convert.ToInt32(includeTraceRead)}" +
            $"{Convert.ToInt32(includeRoleManage)}{Convert.ToInt32(includeUserManage)}" +
            $"{Convert.ToInt32(includeAlarmAcknowledge)}{Convert.ToInt32(includeAlarmReset)}" +
            $"{Convert.ToInt32(includeCalibrationRead)}{Convert.ToInt32(includeCalibrationEdit)}{Convert.ToInt32(includeDeviceDebug)}" +
            $"{Convert.ToInt32(includeDeviceControl)}{Convert.ToInt32(includeBomRead)}{Convert.ToInt32(includeBomEdit)}{Convert.ToInt32(includeInspectionRead)}";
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

            if (includeSystemRead)
            {
                AssertSucceeded(await roleManager.AddClaimAsync(
                    role,
                    new Claim(Permissions.ClaimType, Permissions.SystemRead)));
            }

            if (includeAuditRead)
            {
                AssertSucceeded(await roleManager.AddClaimAsync(
                    role,
                    new Claim(Permissions.ClaimType, Permissions.AuditRead)));
            }

            if (includeDeviceRead)
            {
                AssertSucceeded(await roleManager.AddClaimAsync(
                    role,
                    new Claim(Permissions.ClaimType, Permissions.DeviceRead)));
            }

            if (includeMaterialRead)
            {
                AssertSucceeded(await roleManager.AddClaimAsync(
                    role,
                    new Claim(Permissions.ClaimType, Permissions.MaterialRead)));
            }

            if (includeMaterialEdit)
            {
                AssertSucceeded(await roleManager.AddClaimAsync(
                    role,
                    new Claim(Permissions.ClaimType, Permissions.MaterialEdit)));
            }

            if (includeSystemConfigure)
            {
                AssertSucceeded(await roleManager.AddClaimAsync(
                    role,
                    new Claim(Permissions.ClaimType, Permissions.SystemConfigure)));
            }

            if (includeCapabilityActivate)
            {
                AssertSucceeded(await roleManager.AddClaimAsync(
                    role,
                    new Claim(Permissions.ClaimType, Permissions.CapabilityActivate)));
            }

            if (includeDeviceConfigure)
            {
                AssertSucceeded(await roleManager.AddClaimAsync(
                    role,
                    new Claim(Permissions.ClaimType, Permissions.DeviceConfigure)));
            }

            if (includeRecipeRead)
            {
                AssertSucceeded(await roleManager.AddClaimAsync(
                    role,
                    new Claim(Permissions.ClaimType, Permissions.RecipeRead)));
            }

            if (includeRecipeEdit)
            {
                AssertSucceeded(await roleManager.AddClaimAsync(
                    role,
                    new Claim(Permissions.ClaimType, Permissions.RecipeEdit)));
            }

            if (includeRecipePublish)
            {
                AssertSucceeded(await roleManager.AddClaimAsync(
                    role,
                    new Claim(Permissions.ClaimType, Permissions.RecipePublish)));
            }

            if (includeLabelEdit)
            {
                AssertSucceeded(await roleManager.AddClaimAsync(
                    role,
                    new Claim(Permissions.ClaimType, Permissions.LabelEdit)));
            }

            if (includePalletRead)
            {
                AssertSucceeded(await roleManager.AddClaimAsync(
                    role,
                    new Claim(Permissions.ClaimType, Permissions.PalletRead)));
            }

            if (includePalletChange)
            {
                AssertSucceeded(await roleManager.AddClaimAsync(
                    role,
                    new Claim(Permissions.ClaimType, Permissions.PalletChange)));
            }

            if (includeProductionControl)
            {
                AssertSucceeded(await roleManager.AddClaimAsync(
                    role,
                    new Claim(Permissions.ClaimType, Permissions.ProductionControl)));
            }

            if (includeTraceRead)
            {
                AssertSucceeded(await roleManager.AddClaimAsync(
                    role,
                    new Claim(Permissions.ClaimType, Permissions.TraceRead)));
            }

            if (includeRoleManage)
            {
                AssertSucceeded(await roleManager.AddClaimAsync(
                    role,
                    new Claim(Permissions.ClaimType, Permissions.RoleManage)));
            }

            if (includeUserManage)
            {
                AssertSucceeded(await roleManager.AddClaimAsync(
                    role,
                    new Claim(Permissions.ClaimType, Permissions.UserManage)));
            }

            if (includeAlarmAcknowledge)
            {
                AssertSucceeded(await roleManager.AddClaimAsync(
                    role,
                    new Claim(Permissions.ClaimType, Permissions.AlarmAcknowledge)));
            }

            if (includeAlarmReset)
            {
                AssertSucceeded(await roleManager.AddClaimAsync(
                    role,
                    new Claim(Permissions.ClaimType, Permissions.AlarmReset)));
            }

            if (includeCalibrationRead)
            {
                AssertSucceeded(await roleManager.AddClaimAsync(
                    role,
                    new Claim(Permissions.ClaimType, Permissions.CalibrationRead)));
            }

            if (includeCalibrationEdit)
            {
                AssertSucceeded(await roleManager.AddClaimAsync(
                    role,
                    new Claim(Permissions.ClaimType, Permissions.CalibrationEdit)));
            }

            if (includeDeviceDebug)
            {
                AssertSucceeded(await roleManager.AddClaimAsync(
                    role,
                    new Claim(Permissions.ClaimType, Permissions.DeviceDebug)));
            }

            if (includeDeviceControl)
            {
                AssertSucceeded(await roleManager.AddClaimAsync(
                    role,
                    new Claim(Permissions.ClaimType, Permissions.DeviceControl)));
            }

            if (includeBomRead)
            {
                AssertSucceeded(await roleManager.AddClaimAsync(
                    role,
                    new Claim(Permissions.ClaimType, Permissions.BomRead)));
            }

            if (includeBomEdit)
            {
                AssertSucceeded(await roleManager.AddClaimAsync(
                    role,
                    new Claim(Permissions.ClaimType, Permissions.BomEdit)));
            }

            if (includeInspectionRead)
            {
                AssertSucceeded(await roleManager.AddClaimAsync(
                    role,
                    new Claim(Permissions.ClaimType, Permissions.InspectionRead)));
            }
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
        return user.Id;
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

    public async Task UpdateSecurityStampAsync(string userName)
    {
        using var scope = Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<DpsUser>>();
        var user = await userManager.FindByNameAsync(userName)
            ?? throw new InvalidOperationException($"Test user '{userName}' does not exist.");
        AssertSucceeded(await userManager.UpdateSecurityStampAsync(user));
    }

    public async Task RemoveProductionReadPermissionAsync(string userName)
    {
        using var scope = Services.CreateScope();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<DpsRole>>();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<DpsUser>>();
        var user = await userManager.FindByNameAsync(userName)
            ?? throw new InvalidOperationException($"Test user '{userName}' does not exist.");
        var roleName = Assert.Single(await userManager.GetRolesAsync(user));
        var role = await roleManager.FindByNameAsync(roleName)
            ?? throw new InvalidOperationException($"Test role '{roleName}' does not exist.");
        var claim = (await roleManager.GetClaimsAsync(role))
            .Single(item => item.Type == Permissions.ClaimType && item.Value == Permissions.ProductionRead);
        AssertSucceeded(await roleManager.RemoveClaimAsync(role, claim));
    }

    public async Task<(Guid RoleId, long RowVersion)> CreateNonSystemRoleAsync(
        string roleName,
        IReadOnlyList<string> permissions)
    {
        using var scope = Services.CreateScope();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<DpsRole>>();
        var role = await roleManager.FindByNameAsync(roleName)
            ?? new DpsRole { Name = roleName, DisplayName = roleName, IsSystemRole = false };
        if (role.Id == Guid.Empty || (await roleManager.FindByNameAsync(roleName)) is null)
        {
            AssertSucceeded(await roleManager.CreateAsync(role));
        }
        foreach (var permission in permissions)
        {
            AssertSucceeded(await roleManager.AddClaimAsync(
                role,
                new Claim(Permissions.ClaimType, permission)));
        }
        return (role.Id, role.RowVersion);
    }

    public async Task<long> GetRoleRowVersionAsync(string roleName)
    {
        using var scope = Services.CreateScope();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<DpsRole>>();
        var role = await roleManager.FindByNameAsync(roleName)
            ?? throw new InvalidOperationException($"Test role '{roleName}' does not exist.");
        return role.RowVersion;
    }

    public async Task<Guid> GetRoleIdAsync(string roleName)
    {
        using var scope = Services.CreateScope();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<DpsRole>>();
        var role = await roleManager.FindByNameAsync(roleName)
            ?? throw new InvalidOperationException($"Test role '{roleName}' does not exist.");
        return role.Id;
    }

    public async Task<Guid> GetUserIdAsync(string userName)
    {
        using var scope = Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<DpsUser>>();
        var user = await userManager.FindByNameAsync(userName)
            ?? throw new InvalidOperationException($"Test user '{userName}' does not exist.");
        return user.Id;
    }

    public async Task<bool> IsUserDisabledAsync(Guid userId)
    {
        using var scope = Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<DpsUser>>();
        var user = await userManager.FindByIdAsync(userId.ToString("D"))
            ?? throw new InvalidOperationException($"Test user '{userId}' does not exist.");
        return user.IsDisabled;
    }

    public async Task DisableUserDirectAsync(Guid userId)
    {
        using var scope = Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<DpsUser>>();
        var user = await userManager.FindByIdAsync(userId.ToString("D"))
            ?? throw new InvalidOperationException($"Test user '{userId}' does not exist.");
        user.IsDisabled = true;
        AssertSucceeded(await userManager.UpdateAsync(user));
    }

    public async Task<DpsSessionState[]> GetSessionsAsync(string userName)
    {
        using var scope = Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<DpsUser>>();
        var user = await userManager.FindByNameAsync(userName)
            ?? throw new InvalidOperationException($"Test user '{userName}' does not exist.");
        var contextFactory = scope.ServiceProvider.GetRequiredService<IDbContextFactory<DpsIdentityDbContext>>();
        await using var context = await contextFactory.CreateDbContextAsync();
        return await context.Sessions
            .AsNoTracking()
            .Where(session => session.UserId == user.Id)
            .Select(session => new DpsSessionState(
                session.Id,
                session.UserId,
                session.IssuedAt,
                session.ExpiresAt,
                session.LockedAt,
                session.ReauthenticatedUntil,
                session.RevokedAt,
                session.SecurityStamp,
                session.Version))
            .ToArrayAsync();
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
            // SQLite WAL 连接释放与文件句柄关闭存在竞态（并行测试集合下尤甚），
            // 目录清理带退避重试，避免 Dispose 阶段的文件锁误报为测试失败。
            SqliteConnection.ClearAllPools();
            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    Directory.Delete(_directory, recursive: true);
                    break;
                }
                catch (IOException) when (attempt < 12)
                {
                    Thread.Sleep(200 * attempt);
                    SqliteConnection.ClearAllPools();
                }
            }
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
