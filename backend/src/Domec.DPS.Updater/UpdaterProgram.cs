using System.Security.Cryptography;
using System.Security.Claims;
using Domec.DPS.Contracts;
using Domec.DPS.Identity;
using Domec.DPS.Identity.Model;
using Domec.DPS.Identity.Persistence;
using Domec.DPS.Persistence.SqlSugar;
using Domec.DPS.Persistence.SqlSugar.Backup;
using Domec.DPS.Persistence.SqlSugar.Migrations;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Domec.DPS.Updater;

public static partial class UpdaterProgram
{
    public static async Task<int> RunAsync(string[] args)
    {
        if (args.Length == 0 || args[0] is "-h" or "--help")
        {
            PrintUsage();
            return args.Length == 0 ? 2 : 0;
        }

        if (string.Equals(args[0], "backup", StringComparison.Ordinal))
        {
            var backupOptions = ParseBackupOptions(args[1..]);
            return backupOptions is null
                ? 2
                : await BackupAsync(backupOptions).ConfigureAwait(false);
        }

        if (string.Equals(args[0], "verify-backup", StringComparison.Ordinal))
        {
            var verifyOptions = ParseVerifyBackupOptions(args[1..]);
            return verifyOptions is null
                ? 2
                : await VerifyBackupAsync(verifyOptions).ConfigureAwait(false);
        }

        if (string.Equals(args[0], "restore", StringComparison.Ordinal))
        {
            var restoreOptions = ParseRestoreOptions(args[1..]);
            return restoreOptions is null
                ? 2
                : await RestoreAsync(restoreOptions).ConfigureAwait(false);
        }

        if (string.Equals(args[0], "recover-restore", StringComparison.Ordinal))
        {
            var recoveryOptions = ParseRecoverRestoreOptions(args[1..]);
            return recoveryOptions is null
                ? 2
                : await RecoverRestoreAsync(recoveryOptions).ConfigureAwait(false);
        }

        if (string.Equals(args[0], "verify-upgrade-package", StringComparison.Ordinal))
        {
            var verificationOptions = ParseVerifyUpgradePackageOptions(args[1..]);
            return verificationOptions is null
                ? 2
                : await VerifyUpgradePackageAsync(verificationOptions).ConfigureAwait(false);
        }

        if (string.Equals(args[0], "upgrade", StringComparison.Ordinal))
        {
            var upgradeOptions = ParseUpgradeOptions(args[1..]);
            return upgradeOptions is null
                ? 2
                : await UpgradeAsync(upgradeOptions).ConfigureAwait(false);
        }

        if (string.Equals(args[0], "recover-upgrade", StringComparison.Ordinal))
        {
            var recoveryOptions = ParseRecoverUpgradeOptions(args[1..]);
            return recoveryOptions is null
                ? 2
                : await RecoverUpgradeAsync(recoveryOptions).ConfigureAwait(false);
        }

        if (string.Equals(args[0], "rollback", StringComparison.Ordinal))
        {
            var rollbackOptions = ParseRollbackOptions(args[1..]);
            return rollbackOptions is null
                ? 2
                : await RollbackAsync(rollbackOptions).ConfigureAwait(false);
        }

#if FT_FAULT_INJECTION
        if (string.Equals(args[0], "upgrade-ft", StringComparison.Ordinal))
        {
            var upgradeOptions = ParseUpgradeOptions(args[1..]);
            return upgradeOptions is null
                ? 2
                : await UpgradeAsync(upgradeOptions with { RequireAuthenticode = false }).ConfigureAwait(false);
        }

        if (string.Equals(args[0], "rollback-ft", StringComparison.Ordinal))
        {
            var rollbackOptions = ParseRollbackOptions(args[1..]);
            return rollbackOptions is null
                ? 2
                : await RollbackAsync(rollbackOptions with { RequireAuthenticode = false }).ConfigureAwait(false);
        }
#endif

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
            ? (await Console.In.ReadLineAsync().ConfigureAwait(false))?.TrimStart('\uFEFF')
            : ReadPasswordWithConfirmation();
        if (string.IsNullOrWhiteSpace(password))
        {
            Console.Error.WriteLine("A non-empty temporary password is required.");
            return 2;
        }

        return await InitializeAsync(options, password).ConfigureAwait(false);
    }

    private static async Task<int> BackupAsync(BackupOptions options)
    {
        var dataRoot = Path.GetFullPath(options.DataRoot);
        var output = Path.GetFullPath(options.Output);
        if (File.Exists(output) || Directory.Exists(output))
        {
            Console.Error.WriteLine($"Backup refused: output '{output}' already exists.");
            return 3;
        }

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
            var productionDatabase = Path.Combine(dataRoot, DpsDatabaseOptions.CanonicalFileName);
            var identityDatabase = Path.Combine(dataRoot, "identity.db");
            if (!File.Exists(productionDatabase) || !File.Exists(identityDatabase))
            {
                Console.Error.WriteLine(
                    "Backup refused: the data root must contain canonical production.db and identity.db files.");
                return 3;
            }

            string? configuration = options.ConfigurationPath is null
                ? null
                : Path.GetFullPath(options.ConfigurationPath);
            if (configuration is not null && !File.Exists(configuration))
            {
                Console.Error.WriteLine($"Backup refused: configuration file '{configuration}' does not exist.");
                return 3;
            }

            var outputParent = Path.GetDirectoryName(output);
            if (string.IsNullOrWhiteSpace(outputParent))
            {
                Console.Error.WriteLine("Backup refused: output must have a parent directory.");
                return 3;
            }

            Directory.CreateDirectory(outputParent);
            var staging = Path.Combine(
                outputParent,
                $".{Path.GetFileName(output)}.partial-{Guid.NewGuid():N}");
            Directory.CreateDirectory(staging);

            try
            {
                var generator = new BackupManifestGenerator(NullLogger<BackupManifestGenerator>.Instance);
                var productionSnapshot = Path.Combine(staging, DpsDatabaseOptions.CanonicalFileName);
                var identitySnapshot = Path.Combine(staging, "identity.db");
                await generator.VacuumIntoAsync(
                    productionDatabase,
                    productionSnapshot,
                    CancellationToken.None).ConfigureAwait(false);
                await generator.VacuumIntoAsync(
                    identityDatabase,
                    identitySnapshot,
                    CancellationToken.None).ConfigureAwait(false);
                await VerifySqliteSnapshotAsync(productionSnapshot).ConfigureAwait(false);
                await VerifySqliteSnapshotAsync(identitySnapshot).ConfigureAwait(false);

                var configurationSha256 = string.Empty;
                if (configuration is not null)
                {
                    var configurationDirectory = Path.Combine(staging, "configuration");
                    Directory.CreateDirectory(configurationDirectory);
                    var configurationSnapshot = Path.Combine(configurationDirectory, "site-configuration.json");
                    File.Copy(configuration, configurationSnapshot, overwrite: false);
                    configurationSha256 = await ComputeSha256Async(configurationSnapshot).ConfigureAwait(false);
                }

                var manifest = await generator.GenerateAsync(
                    productionSnapshot,
                    identitySnapshot,
                    options.ReleaseId,
                    options.CreatedBy,
                    CancellationToken.None,
                    configurationVersion: options.ConfigurationVersion,
                    configurationSha256: configurationSha256).ConfigureAwait(false);
                await WriteTextDurablyAsync(
                    Path.Combine(staging, "backup-manifest.json"),
                    manifest.ToJson()).ConfigureAwait(false);

                await ValidateBackupSetAsync(staging, options.ReleaseId).ConfigureAwait(false);

                Directory.Move(staging, output);
                Console.WriteLine($"DPS backup created at '{output}'.");
                Console.WriteLine(
                    $"ReleaseId={manifest.ReleaseId}; ProductionSchema={manifest.DpsDbSchemaVersion}; " +
                    $"IdentitySchema={manifest.IdentityDbSchemaVersion}; BackupEpoch={manifest.BackupEpoch:O}.");
                if (configuration is null)
                {
                    Console.WriteLine(
                        "Configuration was not supplied; manifest configurationVersion remains TODO_SITE_CONFIRMATION.");
                }

                return 0;
            }
            catch (Exception exception)
            {
                Console.Error.WriteLine(
                    $"Backup failed before publication: {exception.Message} Partial evidence remains at '{staging}'.");
                return 4;
            }
        }
    }

    private static async Task<int> VerifyBackupAsync(VerifyBackupOptions options)
    {
        try
        {
            var manifest = await ValidateBackupSetAsync(
                Path.GetFullPath(options.BackupDirectory),
                options.ExpectedReleaseId).ConfigureAwait(false);
            Console.WriteLine(
                $"Backup verification passed. ReleaseId={manifest.ReleaseId}; " +
                $"ProductionSchema={manifest.DpsDbSchemaVersion}; " +
                $"IdentitySchema={manifest.IdentityDbSchemaVersion}; BackupEpoch={manifest.BackupEpoch:O}.");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"Backup verification failed: {exception.Message}");
            return 4;
        }
    }

    private static async Task<int> VerifyUpgradePackageAsync(VerifyUpgradePackageOptions options)
    {
        try
        {
            var result = await UpgradePackageVerifier.VerifyAsync(
                options.PackageRoot,
                options.TrustedCertificatePath,
                options.ExpectedProductId,
                options.CurrentReleaseId,
                options.ExpectedTargetReleaseId,
                options.ExpectedContractVersion).ConfigureAwait(false);
            Console.WriteLine(
                $"Upgrade package verification passed. ProductId={result.ProductId}; " +
                $"SourceReleaseId={result.SourceReleaseId}; TargetReleaseId={result.TargetReleaseId}; " +
                $"ContractVersion={result.ContractVersion}; ManifestEntries={result.ManifestEntryCount}; " +
                $"SignerCertificateSha256={result.SignerCertificateSha256}.");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"Upgrade package verification failed: {exception.Message}");
            return 4;
        }
    }

    private static async Task<BackupManifest> ValidateBackupSetAsync(
        string backupDirectory,
        string expectedReleaseId)
    {
        if (!Directory.Exists(backupDirectory))
        {
            throw new DirectoryNotFoundException($"Backup directory '{backupDirectory}' does not exist.");
        }

        var manifestPath = Path.Combine(backupDirectory, "backup-manifest.json");
        if (!File.Exists(manifestPath))
        {
            throw new FileNotFoundException("backup-manifest.json is missing.", manifestPath);
        }

        var manifest = BackupManifest.FromJson(await File.ReadAllTextAsync(manifestPath).ConfigureAwait(false));
        if (!string.Equals(manifest.ReleaseId, expectedReleaseId, StringComparison.Ordinal))
        {
            throw new InvalidDataException(
                $"ReleaseId mismatch: expected '{expectedReleaseId}', manifest contains '{manifest.ReleaseId}'.");
        }

        var productionSnapshot = Path.Combine(backupDirectory, DpsDatabaseOptions.CanonicalFileName);
        var identitySnapshot = Path.Combine(backupDirectory, "identity.db");
        if (!File.Exists(productionSnapshot) || !File.Exists(identitySnapshot))
        {
            throw new InvalidDataException("Backup set must contain production.db and identity.db.");
        }

        await VerifySqliteSnapshotAsync(productionSnapshot).ConfigureAwait(false);
        await VerifySqliteSnapshotAsync(identitySnapshot).ConfigureAwait(false);
        var generator = new BackupManifestGenerator(NullLogger<BackupManifestGenerator>.Instance);
        var observed = await generator.GenerateAsync(
            productionSnapshot,
            identitySnapshot,
            manifest.ReleaseId,
            manifest.CreatedBy,
            CancellationToken.None,
            manifest.BackupMethod,
            manifest.ConfigurationVersion,
            manifest.ConfigurationSha256).ConfigureAwait(false);
        RequireManifestValue("production.db SHA256", manifest.DpsDbSha256, observed.DpsDbSha256);
        RequireManifestValue("identity.db SHA256", manifest.IdentityDbSha256, observed.IdentityDbSha256);
        RequireManifestValue("production.db SchemaVersion", manifest.DpsDbSchemaVersion, observed.DpsDbSchemaVersion);
        RequireManifestValue("identity.db SchemaVersion", manifest.IdentityDbSchemaVersion, observed.IdentityDbSchemaVersion);

        var configurationSnapshot = Path.Combine(
            backupDirectory,
            "configuration",
            "site-configuration.json");
        if (string.IsNullOrWhiteSpace(manifest.ConfigurationSha256))
        {
            if (File.Exists(configurationSnapshot))
            {
                throw new InvalidDataException(
                    "Backup contains a configuration snapshot but the manifest has no configurationSha256.");
            }
        }
        else
        {
            if (!File.Exists(configurationSnapshot))
            {
                throw new InvalidDataException(
                    "Manifest declares a configurationSha256 but the configuration snapshot is missing.");
            }

            RequireManifestValue(
                "configuration SHA256",
                manifest.ConfigurationSha256,
                await ComputeSha256Async(configurationSnapshot).ConfigureAwait(false));
        }

        return manifest;
    }

    private static void RequireManifestValue(string name, string expected, string actual)
    {
        if (!string.Equals(expected, actual, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException(
                $"{name} mismatch: manifest='{expected}', observed='{actual}'.");
        }
    }

    private static async Task VerifySqliteSnapshotAsync(string path)
    {
        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadOnly,
            Cache = SqliteCacheMode.Private,
            Pooling = false,
        }.ToString();
        await using var connection = new SqliteConnection(connectionString);
        await connection.OpenAsync().ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA integrity_check;";
        var result = Convert.ToString(
            await command.ExecuteScalarAsync().ConfigureAwait(false),
            System.Globalization.CultureInfo.InvariantCulture);
        if (!string.Equals(result, "ok", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException($"SQLite integrity_check failed for '{path}': {result}.");
        }
    }

    private static async Task<string> ComputeSha256Async(string path)
    {
        await using var stream = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            81920,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        return Convert.ToHexString(await SHA256.HashDataAsync(stream).ConfigureAwait(false)).ToLowerInvariant();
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

    private static BackupOptions? ParseBackupOptions(string[] args)
    {
        string? dataRoot = null;
        string? output = null;
        string? releaseId = null;
        string? createdBy = null;
        string? configurationPath = null;
        string configurationVersion = "TODO_SITE_CONFIRMATION";

        for (var index = 0; index < args.Length; index++)
        {
            switch (args[index])
            {
                case "--data-root" when index + 1 < args.Length:
                    dataRoot = args[++index];
                    break;
                case "--output" when index + 1 < args.Length:
                    output = args[++index];
                    break;
                case "--release-id" when index + 1 < args.Length:
                    releaseId = args[++index];
                    break;
                case "--created-by" when index + 1 < args.Length:
                    createdBy = args[++index];
                    break;
                case "--configuration" when index + 1 < args.Length:
                    configurationPath = args[++index];
                    break;
                case "--configuration-version" when index + 1 < args.Length:
                    configurationVersion = args[++index];
                    break;
                default:
                    Console.Error.WriteLine($"Invalid backup option '{args[index]}'.");
                    PrintUsage();
                    return null;
            }
        }

        if (string.IsNullOrWhiteSpace(dataRoot) ||
            string.IsNullOrWhiteSpace(output) ||
            string.IsNullOrWhiteSpace(releaseId) ||
            string.IsNullOrWhiteSpace(createdBy))
        {
            Console.Error.WriteLine("--data-root, --output, --release-id, and --created-by are required.");
            PrintUsage();
            return null;
        }

        if ((configurationPath is null && configurationVersion != "TODO_SITE_CONFIRMATION") ||
            (configurationPath is not null && string.Equals(
                configurationVersion,
                "TODO_SITE_CONFIRMATION",
                StringComparison.Ordinal)))
        {
            Console.Error.WriteLine(
                "--configuration and an explicit --configuration-version must be supplied together.");
            return null;
        }

        return new BackupOptions(
            dataRoot,
            output,
            releaseId,
            createdBy,
            configurationPath,
            configurationVersion);
    }

    private static VerifyBackupOptions? ParseVerifyBackupOptions(string[] args)
    {
        string? backupDirectory = null;
        string? expectedReleaseId = null;
        for (var index = 0; index < args.Length; index++)
        {
            switch (args[index])
            {
                case "--backup" when index + 1 < args.Length:
                    backupDirectory = args[++index];
                    break;
                case "--expected-release-id" when index + 1 < args.Length:
                    expectedReleaseId = args[++index];
                    break;
                default:
                    Console.Error.WriteLine($"Invalid verify-backup option '{args[index]}'.");
                    PrintUsage();
                    return null;
            }
        }

        if (string.IsNullOrWhiteSpace(backupDirectory) || string.IsNullOrWhiteSpace(expectedReleaseId))
        {
            Console.Error.WriteLine("--backup and --expected-release-id are required.");
            PrintUsage();
            return null;
        }

        return new VerifyBackupOptions(backupDirectory, expectedReleaseId);
    }

    private static VerifyUpgradePackageOptions? ParseVerifyUpgradePackageOptions(string[] args)
    {
        string? packageRoot = null;
        string? trustedCertificatePath = null;
        string? expectedProductId = null;
        string? currentReleaseId = null;
        string? expectedTargetReleaseId = null;
        string? expectedContractVersion = null;
        for (var index = 0; index < args.Length; index++)
        {
            switch (args[index])
            {
                case "--package" when index + 1 < args.Length:
                    packageRoot = args[++index];
                    break;
                case "--trusted-certificate" when index + 1 < args.Length:
                    trustedCertificatePath = args[++index];
                    break;
                case "--expected-product-id" when index + 1 < args.Length:
                    expectedProductId = args[++index];
                    break;
                case "--current-release-id" when index + 1 < args.Length:
                    currentReleaseId = args[++index];
                    break;
                case "--expected-target-release-id" when index + 1 < args.Length:
                    expectedTargetReleaseId = args[++index];
                    break;
                case "--expected-contract-version" when index + 1 < args.Length:
                    expectedContractVersion = args[++index];
                    break;
                default:
                    Console.Error.WriteLine($"Invalid verify-upgrade-package option '{args[index]}'.");
                    PrintUsage();
                    return null;
            }
        }

        if (string.IsNullOrWhiteSpace(packageRoot) ||
            string.IsNullOrWhiteSpace(trustedCertificatePath) ||
            string.IsNullOrWhiteSpace(expectedProductId) ||
            string.IsNullOrWhiteSpace(currentReleaseId) ||
            string.IsNullOrWhiteSpace(expectedTargetReleaseId) ||
            string.IsNullOrWhiteSpace(expectedContractVersion))
        {
            Console.Error.WriteLine(
                "--package, --trusted-certificate, --expected-product-id, --current-release-id, " +
                "--expected-target-release-id, and --expected-contract-version are required.");
            PrintUsage();
            return null;
        }

        return new VerifyUpgradePackageOptions(
            packageRoot,
            trustedCertificatePath,
            expectedProductId,
            currentReleaseId,
            expectedTargetReleaseId,
            expectedContractVersion);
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
        Console.WriteLine("Usage:");
        Console.WriteLine(
            "  Domec.DPS.Updater initialize --data-root <path> --user <name> " +
            "--display-name <name> [--password-stdin]");
        Console.WriteLine(
            "  Domec.DPS.Updater backup --data-root <path> --output <directory> " +
            "--release-id <id> --created-by <actor> " +
            "[--configuration <path> --configuration-version <version>]");
        Console.WriteLine(
            "  Domec.DPS.Updater verify-backup --backup <directory> --expected-release-id <id>");
        Console.WriteLine(
            "  Domec.DPS.Updater restore --data-root <path> --backup <directory> " +
            "--expected-release-id <id> --recovery-output <directory> --created-by <actor> " +
            "--configuration-target <path> --current-configuration-version <version>");
        Console.WriteLine("  Domec.DPS.Updater recover-restore --data-root <path>");
        Console.WriteLine(
            "  Domec.DPS.Updater verify-upgrade-package --package <directory> " +
            "--trusted-certificate <cer> --expected-product-id <id> --current-release-id <id> " +
            "--expected-target-release-id <id> --expected-contract-version <version>");
        Console.WriteLine(
            "  Domec.DPS.Updater upgrade --install-root <path> --data-root <path> --package <directory> " +
            "--trusted-certificate <target-cer> --current-trusted-certificate <current-cer> " +
            "--expected-product-id <id> --expected-current-release-id <id> " +
            "--expected-target-release-id <id> --expected-contract-version <version> " +
            "--recovery-output <directory> --created-by <actor> --configuration <path> " +
            "--configuration-version <version>");
        Console.WriteLine("  Domec.DPS.Updater recover-upgrade --data-root <path>");
        Console.WriteLine(
            "  Domec.DPS.Updater rollback --install-root <path> --data-root <path> " +
            "--trusted-certificate <source-cer> --current-trusted-certificate <current-cer> " +
            "--expected-current-release-id <id> " +
            "--safety-output <directory> --created-by <actor> --configuration <path> " +
            "--configuration-version <version>");
    }

    private sealed record InitializeOptions(
        string DataRoot,
        string UserName,
        string DisplayName,
        bool PasswordFromStandardInput);

    private sealed record BackupOptions(
        string DataRoot,
        string Output,
        string ReleaseId,
        string CreatedBy,
        string? ConfigurationPath,
        string ConfigurationVersion);

    private sealed record VerifyBackupOptions(
        string BackupDirectory,
        string ExpectedReleaseId);

    private sealed record VerifyUpgradePackageOptions(
        string PackageRoot,
        string TrustedCertificatePath,
        string ExpectedProductId,
        string CurrentReleaseId,
        string ExpectedTargetReleaseId,
        string ExpectedContractVersion);
}
