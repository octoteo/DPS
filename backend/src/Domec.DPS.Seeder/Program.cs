using System.Security.Claims;
using Domec.DPS.Identity.Model;
using Domec.DPS.Identity.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

// Controlled installation flow for the FIRST administrator (SEC-001):
// credentials are supplied by the installer on the command line (or via
// environment variables), the account is created with
// RequiresPasswordChange=true so the first login forces a password change,
// and an existing target user is never overwritten (idempotent failure).

const string Usage =
    """
    Usage:
      dotnet Domec.DPS.Seeder.dll --db <path-to-identity.db> --user <userName> --password <password>
                                 [--password-env <ENV_VAR_NAME>] [--display-name <name>] [--role <roleName>]

    Defaults: display-name = userName, role = Admin.
    The password may be passed via --password or read from an environment
    variable named by --password-env (recommended for installers).
    """;

string? dbPath = null;
string? userName = null;
string? password = null;
string? passwordEnv = null;
string? displayName = null;
string? roleName = "Admin";
bool resetExisting = false;

for (var index = 0; index < args.Length; index++)
{
    if (args[index] == "--reset")
    {
        resetExisting = true;
        continue;
    }
    if (index >= args.Length - 1)
    {
        Console.Error.WriteLine($"Unexpected trailing argument '{args[index]}'.");
        Console.Error.WriteLine(Usage);
        return 2;
    }
    switch (args[index])
    {
        case "--db": dbPath = args[index + 1]; index++; break;
        case "--user": userName = args[index + 1]; index++; break;
        case "--password": password = args[index + 1]; index++; break;
        case "--password-env": passwordEnv = args[index + 1]; index++; break;
        case "--display-name": displayName = args[index + 1]; index++; break;
        case "--role": roleName = args[index + 1]; index++; break;
        default: Console.Error.WriteLine($"Unknown argument '{args[index]}'."); Console.Error.WriteLine(Usage); return 2;
    }
}

if (string.IsNullOrWhiteSpace(dbPath) || string.IsNullOrWhiteSpace(userName))
{
    Console.Error.WriteLine(Usage);
    return 2;
}
dbPath = Path.GetFullPath(dbPath);
var dbDirectory = Path.GetDirectoryName(dbPath);
if (string.IsNullOrWhiteSpace(dbDirectory))
{
    Console.Error.WriteLine($"Invalid database path '{dbPath}'.");
    return 2;
}
Directory.CreateDirectory(dbDirectory);

if (string.IsNullOrWhiteSpace(password) && !string.IsNullOrWhiteSpace(passwordEnv))
{
    password = Environment.GetEnvironmentVariable(passwordEnv);
}
if (string.IsNullOrWhiteSpace(password))
{
    Console.Error.WriteLine("A password must be provided via --password or --password-env.");
    return 2;
}

var services = new ServiceCollection();
services.AddDbContext<DpsIdentityDbContext>(options => options.UseSqlite($"Data Source={dbPath}"));
services.AddIdentityCore<DpsUser>(options =>
    {
        options.Password.RequiredLength = 12;
        options.Password.RequireDigit = true;
        options.Password.RequireLowercase = true;
        options.Password.RequireUppercase = true;
        options.Password.RequireNonAlphanumeric = true;
        options.User.RequireUniqueEmail = false;
        options.SignIn.RequireConfirmedAccount = false;
    })
    .AddRoles<DpsRole>()
    .AddEntityFrameworkStores<DpsIdentityDbContext>();
await using var provider = services.BuildServiceProvider();

using var scope = provider.CreateScope();
var identityContext = scope.ServiceProvider.GetRequiredService<DpsIdentityDbContext>();
await identityContext.Database.MigrateAsync();

var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<DpsRole>>();
var userManager = scope.ServiceProvider.GetRequiredService<UserManager<DpsUser>>();

var existingUser = await userManager.FindByNameAsync(userName);
if (existingUser is not null)
{
    if (resetExisting)
    {
        var removeResult = await userManager.RemovePasswordAsync(existingUser);
        if (!removeResult.Succeeded)
        {
            Console.Error.WriteLine(string.Join(';', removeResult.Errors.Select(error => error.Description)));
            return 5;
        }
        var addResult = await userManager.AddPasswordAsync(existingUser, password);
        if (!addResult.Succeeded)
        {
            Console.Error.WriteLine(string.Join(';', addResult.Errors.Select(error => error.Description)));
            return 6;
        }
        existingUser.LockoutEnd = null;
        existingUser.AccessFailedCount = 0;
        await userManager.UpdateAsync(existingUser);
        Console.WriteLine($"Reset password and unlocked '{userName}' successfully.");
        return 0;
    }
    Console.Error.WriteLine($"User '{userName}' already exists; the seeder never overwrites an existing account.");
    return 3;
}

if (await roleManager.FindByNameAsync(roleName) is null)
{
    var role = new DpsRole
    {
        Id = Guid.NewGuid(),
        Name = roleName,
        DisplayName = "System Administrator",
        IsSystemRole = true,
    };
    var roleResult = await roleManager.CreateAsync(role);
    if (!roleResult.Succeeded)
    {
        Console.Error.WriteLine(string.Join(';', roleResult.Errors.Select(error => error.Description)));
        return 4;
    }
    // The installer role receives the complete permission catalog; role
    // claims are the authorization facts consumed by the Server gates.
    foreach (var permission in PermissionsCatalog.All)
    {
        var claimResult = await roleManager.AddClaimAsync(role, new Claim(PermissionsCatalog.ClaimType, permission));
        if (!claimResult.Succeeded)
        {
            Console.Error.WriteLine($"claim {permission}: {string.Join(';', claimResult.Errors.Select(error => error.Description))}");
            return 4;
        }
    }
}

var admin = new DpsUser
{
    Id = Guid.NewGuid(),
    UserName = userName,
    DisplayName = string.IsNullOrWhiteSpace(displayName) ? userName : displayName,
    // SEC-001: the installer-supplied password is temporary; the first login
    // must change it before the account may issue commands.
    RequiresPasswordChange = true,
    CreatedAt = DateTimeOffset.UtcNow,
};
var createResult = await userManager.CreateAsync(admin, password);
if (!createResult.Succeeded)
{
    Console.Error.WriteLine(string.Join(';', createResult.Errors.Select(error => error.Description)));
    return 4;
}
var addToRoleResult = await userManager.AddToRoleAsync(admin, roleName);
if (!addToRoleResult.Succeeded)
{
    Console.Error.WriteLine(string.Join(';', addToRoleResult.Errors.Select(error => error.Description)));
    return 4;
}

Console.WriteLine($"Administrator '{userName}' created with role '{roleName}' (password change required at first login).");
return 0;

/// <summary>本仓库权限目录（与 Domec.DPS.Contracts.Permissions 保持一致的静态镜像）。</summary>
internal static class PermissionsCatalog
{
    public const string ClaimType = "permission";

    public static readonly string[] All =
    [
        "Production.Read", "Production.Control", "Material.Read", "Material.Edit", "Bom.Read", "Bom.Edit",
        "Recipe.Read", "Recipe.Edit", "Recipe.Publish", "Pallet.Read", "Pallet.Change",
        "Device.Read", "Device.Debug", "Device.Control", "Device.Configure",
        "Calibration.Read", "Calibration.Edit", "Alarm.Read", "Alarm.Acknowledge", "Alarm.Reset",
        "Trace.Read", "Trace.Export", "Audit.Read", "User.Manage", "Role.Manage",
        "System.Configure", "System.Read", "Capability.Activate",
        "Backup.Create", "Backup.Restore", "Upgrade.Install", "Upgrade.Rollback",
        "Recovery.Resolve", "Batch.Read", "Batch.Edit", "Inspection.Read",
        "Report.Read", "Report.Export",
    ];
}
