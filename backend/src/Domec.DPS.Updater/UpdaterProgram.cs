using System.Security.Claims;
using Domec.DPS.Contracts;
using Domec.DPS.Identity;
using Domec.DPS.Identity.Model;
using Domec.DPS.Identity.Persistence;
using Domec.DPS.Persistence.SqlSugar;
using Domec.DPS.Persistence.SqlSugar.Migrations;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Domec.DPS.Updater;

public static class UpdaterProgram
{
    public static async Task<int> RunAsync(string[] args)
    {
        if (args.Length == 0 || args[0] is "-h" or "--help")
        {
            PrintUsage();
            return args.Length == 0 ? 2 : 0;
        }

        if (!string.Equals(args[0], "initialize", StringComparison.Ordinal))
        {
            Console.Error.WriteLine($"Unknown command '{args[0]}'.");
            PrintUsage();
            return 2;
        }

        var options = ParseInitializeOptions(args[1..]);
        if (options is null)
        {
            return 2;
        }

        var password = options.PasswordFromStandardInput
            ? await Console.In.ReadLineAsync().ConfigureAwait(false)
            : ReadPasswordWithConfirmation();
        if (string.IsNullOrWhiteSpace(password))
        {
            Console.Error.WriteLine("A non-empty temporary password is required.");
            return 2;
        }

        return await InitializeAsync(options, password).ConfigureAwait(false);
    }

    private static async Task<int> InitializeAsync(InitializeOptions options, string password)
    {
        var dataRoot = Path.GetFullPath(options.DataRoot);
        DataRootExclusiveLock dataRootLock;
        try
        {
            dataRootLock = DataRootExclusiveLock.Acquire(dataRoot);
        }
        catch (DataRootLockUnavailableException exception)
        {
            Console.Error.WriteLine(exception.Message);
            return 3;
        }

        using (dataRootLock)
        {
            if (HasExistingSiteEvidence(dataRoot))
            {
                Console.Error.WriteLine(
                    "Initialization refused: the data root already contains site data or configuration. " +
                    "Use an authenticated upgrade or recovery workflow.");
                return 3;
            }

            var builder = Host.CreateApplicationBuilder();
            builder.Logging.SetMinimumLevel(LogLevel.Warning);
            builder.Configuration["Persistence:Dps:DatabasePath"] = Path.Combine(
                dataRoot,
                DpsDatabaseOptions.CanonicalFileName);
            builder.Configuration["Persistence:Dps:BusyTimeoutSeconds"] = "5";
            builder.Configuration["Persistence:Identity:DatabasePath"] = Path.Combine(dataRoot, "identity.db");
            builder.Configuration["Persistence:Identity:PasswordRequiredLength"] = "12";
            builder.Configuration["Persistence:Identity:MaxFailedAccessAttempts"] = "5";
            builder.Configuration["Persistence:Identity:LockoutMinutes"] = "15";
            builder.Configuration["Persistence:Identity:BusyTimeoutSeconds"] = "5";
            builder.Services.AddHttpContextAccessor();
            builder.Services.AddDpsPersistence(builder.Configuration);
            builder.Services.AddDpsIdentity(builder.Configuration);

            using var host = builder.Build();
            using var scope = host.Services.CreateScope();
            var services = scope.ServiceProvider;
            await services.GetRequiredService<IBusinessDatabaseMigrator>()
                .MigrateAsync(CancellationToken.None).ConfigureAwait(false);
            await services.GetRequiredService<IIdentityDatabaseMigrator>()
                .MigrateAsync(CancellationToken.None).ConfigureAwait(false);

            var userManager = services.GetRequiredService<UserManager<DpsUser>>();
            var roleManager = services.GetRequiredService<RoleManager<DpsRole>>();
            var identityDatabase = services.GetRequiredService<DpsIdentityDbContext>();
            await using var transaction = await identityDatabase.Database
                .BeginTransactionAsync().ConfigureAwait(false);
            if (await userManager.Users.AnyAsync().ConfigureAwait(false))
            {
                Console.Error.WriteLine(
                    "Initialization refused: identity.db already contains users. Use an authenticated administration workflow.");
                return 3;
            }

            const string administratorRole = "Administrator";
            var role = new DpsRole
            {
                Id = Guid.NewGuid(),
                Name = administratorRole,
                DisplayName = "Administrator",
                Description = "Built-in role with all DPS permissions.",
                IsSystemRole = true,
            };
            var roleResult = await roleManager.CreateAsync(role).ConfigureAwait(false);
            if (!roleResult.Succeeded)
            {
                return PrintIdentityErrors("Failed to create the Administrator role", roleResult);
            }

            foreach (var permission in Permissions.All)
            {
                var claimResult = await roleManager.AddClaimAsync(
                    role,
                    new Claim(Permissions.ClaimType, permission)).ConfigureAwait(false);
                if (!claimResult.Succeeded)
                {
                    return PrintIdentityErrors($"Failed to grant permission {permission}", claimResult);
                }
            }

            var user = new DpsUser
            {
                Id = Guid.NewGuid(),
                UserName = options.UserName,
                DisplayName = options.DisplayName,
                CreatedAt = DateTimeOffset.UtcNow,
                RequiresPasswordChange = true,
                IsDisabled = false,
            };
            var userResult = await userManager.CreateAsync(user, password).ConfigureAwait(false);
            if (!userResult.Succeeded)
            {
                return PrintIdentityErrors("Failed to create the initial administrator", userResult);
            }

            var assignment = await userManager.AddToRoleAsync(user, administratorRole).ConfigureAwait(false);
            if (!assignment.Succeeded)
            {
                return PrintIdentityErrors("Failed to assign the Administrator role", assignment);
            }

            await transaction.CommitAsync().ConfigureAwait(false);

            Console.WriteLine($"DPS initialized at '{dataRoot}'.");
            Console.WriteLine($"Initial administrator '{options.UserName}' must change the temporary password at first login.");
            return 0;
        }
    }

    private static bool HasExistingSiteEvidence(string dataRoot) =>
        Directory.EnumerateFileSystemEntries(dataRoot)
            .Any(path => !DataRootExclusiveLock.IsLockFile(path));

    private static InitializeOptions? ParseInitializeOptions(string[] args)
    {
        string? dataRoot = null;
        string? userName = null;
        string? displayName = null;
        var passwordFromStandardInput = false;

        for (var index = 0; index < args.Length; index++)
        {
            switch (args[index])
            {
                case "--data-root" when index + 1 < args.Length:
                    dataRoot = args[++index];
                    break;
                case "--user" when index + 1 < args.Length:
                    userName = args[++index];
                    break;
                case "--display-name" when index + 1 < args.Length:
                    displayName = args[++index];
                    break;
                case "--password-stdin":
                    passwordFromStandardInput = true;
                    break;
                default:
                    Console.Error.WriteLine($"Invalid initialize option '{args[index]}'.");
                    PrintUsage();
                    return null;
            }
        }

        if (string.IsNullOrWhiteSpace(dataRoot) ||
            string.IsNullOrWhiteSpace(userName) ||
            string.IsNullOrWhiteSpace(displayName))
        {
            Console.Error.WriteLine("--data-root, --user, and --display-name are required.");
            PrintUsage();
            return null;
        }

        return new InitializeOptions(dataRoot, userName, displayName, passwordFromStandardInput);
    }

    private static string? ReadPasswordWithConfirmation()
    {
        if (Console.IsInputRedirected)
        {
            Console.Error.WriteLine("Redirected input requires --password-stdin.");
            return null;
        }

        Console.Write("Temporary password: ");
        var first = ReadMaskedLine();
        Console.Write("Confirm password: ");
        var second = ReadMaskedLine();
        if (!string.Equals(first, second, StringComparison.Ordinal))
        {
            Console.Error.WriteLine("Passwords do not match.");
            return null;
        }

        return first;
    }

    private static string ReadMaskedLine()
    {
        var characters = new List<char>();
        while (true)
        {
            var key = Console.ReadKey(intercept: true);
            if (key.Key == ConsoleKey.Enter)
            {
                Console.WriteLine();
                return new string([.. characters]);
            }

            if (key.Key == ConsoleKey.Backspace && characters.Count > 0)
            {
                characters.RemoveAt(characters.Count - 1);
                continue;
            }

            if (!char.IsControl(key.KeyChar))
            {
                characters.Add(key.KeyChar);
            }
        }
    }

    private static int PrintIdentityErrors(string title, IdentityResult result)
    {
        Console.Error.WriteLine(title + ":");
        foreach (var error in result.Errors)
        {
            Console.Error.WriteLine($"- {error.Code}: {error.Description}");
        }

        return 4;
    }

    private static void PrintUsage()
    {
        Console.WriteLine(
            "Usage: Domec.DPS.Updater initialize --data-root <path> --user <name> " +
            "--display-name <name> [--password-stdin]");
    }

    private sealed record InitializeOptions(
        string DataRoot,
        string UserName,
        string DisplayName,
        bool PasswordFromStandardInput);
}
