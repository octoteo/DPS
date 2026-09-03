using System.Text.Json;
using Domec.DPS.Identity;
using Domec.DPS.Identity.Persistence;
using Domec.DPS.Persistence.SqlSugar;
using Domec.DPS.Persistence.SqlSugar.Backup;
using Domec.DPS.Persistence.SqlSugar.Migrations;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Domec.DPS.Updater;

public static partial class UpdaterProgram
{
    private static readonly JsonSerializerOptions RestoreJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
    };

    private static async Task<int> RestoreAsync(RestoreOptions options)
    {
        var dataRoot = Path.GetFullPath(options.DataRoot);
        var backupDirectory = Path.GetFullPath(options.BackupDirectory);
        var recoveryDirectory = Path.GetFullPath(options.RecoveryOutput);
        var configurationTarget = Path.GetFullPath(options.ConfigurationTarget);
        if (File.Exists(recoveryDirectory) || Directory.Exists(recoveryDirectory))
        {
            Console.Error.WriteLine($"Restore refused: recovery output '{recoveryDirectory}' already exists.");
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
            var journalPath = DataRootRecoveryGuard.GetRestoreJournalPath(dataRoot);
            if (File.Exists(journalPath))
            {
                Console.Error.WriteLine(
                    $"Restore refused: incomplete restore journal exists at '{journalPath}'. " +
                    "Run recover-restore before starting another restore.");
                return 5;
            }

            RestoreJournal? journal = null;
            try
            {
                var sourceManifest = await ValidateBackupSetAsync(
                    backupDirectory,
                    options.ExpectedReleaseId).ConfigureAwait(false);
                await ValidateBackupSchemaAgainstCurrentUpdaterAsync(backupDirectory).ConfigureAwait(false);
                RequireRestorableConfiguration(sourceManifest, backupDirectory, configurationTarget);
                if (!File.Exists(configurationTarget))
                {
                    throw new FileNotFoundException(
                        "Current site configuration does not exist; a pre-restore recovery snapshot cannot be created.",
                        configurationTarget);
                }

                var recoveryManifest = await CreateRecoveryBackupAsync(
                    dataRoot,
                    recoveryDirectory,
                    options.ExpectedReleaseId,
                    $"restore-preflight:{options.CreatedBy}",
                    configurationTarget,
                    options.CurrentConfigurationVersion).ConfigureAwait(false);

                journal = new RestoreJournal(
                    Guid.NewGuid(),
                    "PreRestoreBackupCreated",
                    dataRoot,
                    backupDirectory,
                    recoveryDirectory,
                    options.ExpectedReleaseId,
                    configurationTarget,
                    options.CreatedBy,
                    DateTimeOffset.UtcNow,
                    sourceManifest.BackupEpoch,
                    recoveryManifest.BackupEpoch);
                await WriteRestoreJournalAsync(journalPath, journal).ConfigureAwait(false);

                var validation = await ApplyBackupSetAsync(
                    backupDirectory,
                    dataRoot,
                    configurationTarget,
                    sourceManifest,
                    async phase =>
                    {
                        journal = journal with { Phase = phase };
                        await WriteRestoreJournalAsync(journalPath, journal).ConfigureAwait(false);
                    }).ConfigureAwait(false);

                journal = journal with { Phase = "Validated" };
                await WriteRestoreJournalAsync(journalPath, journal).ConfigureAwait(false);
                await WriteRestoreReportAsync(
                    recoveryDirectory,
                    journal,
                    "Succeeded",
                    null,
                    validation).ConfigureAwait(false);
                File.Delete(journalPath);
                Console.WriteLine(
                    $"DPS restore completed from '{backupDirectory}'. " +
                    $"Pre-restore recovery backup is retained at '{recoveryDirectory}'.");
                Console.WriteLine(
                    "Runtime must remain stopped until PLC/device reconciliation and the site acceptance gate are completed.");
                Console.WriteLine(
                    $"ServiceReady={validation.ServiceReady}; OperationalReady={validation.OperationalReady}.");
                return 0;
            }
            catch (Exception restoreException)
            {
                Console.Error.WriteLine($"Restore failed: {restoreException.Message}");
                if (journal is null)
                {
                    return 4;
                }

                try
                {
                    journal = journal with { Phase = "AutomaticRollback" };
                    await WriteRestoreJournalAsync(journalPath, journal).ConfigureAwait(false);
                    var recoveryManifest = await ValidateBackupSetAsync(
                        recoveryDirectory,
                        journal.ExpectedReleaseId).ConfigureAwait(false);
                    var rollbackValidation = await ApplyBackupSetAsync(
                        recoveryDirectory,
                        dataRoot,
                        configurationTarget,
                        recoveryManifest,
                        async phase =>
                        {
                            journal = journal with { Phase = $"AutomaticRollback:{phase}" };
                            await WriteRestoreJournalAsync(journalPath, journal).ConfigureAwait(false);
                        }).ConfigureAwait(false);
                    await WriteRestoreReportAsync(
                        recoveryDirectory,
                        journal,
                        "FailedRolledBack",
                        restoreException.Message,
                        rollbackValidation).ConfigureAwait(false);
                    File.Delete(journalPath);
                    Console.Error.WriteLine(
                        "Restore failed, but the pre-restore database and configuration snapshot was restored successfully.");
                    return 4;
                }
                catch (Exception rollbackException)
                {
                    Console.Error.WriteLine(
                        $"Automatic rollback also failed: {rollbackException.Message} " +
                        $"The journal remains at '{journalPath}'; Runtime will refuse to start.");
                    return 5;
                }
            }
        }
    }

    private static async Task<int> RecoverRestoreAsync(RecoverRestoreOptions options)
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
            var journalPath = DataRootRecoveryGuard.GetRestoreJournalPath(dataRoot);
            if (!File.Exists(journalPath))
            {
                Console.Error.WriteLine("Recovery refused: no incomplete restore journal exists.");
                return 3;
            }

            try
            {
                var journal = JsonSerializer.Deserialize<RestoreJournal>(
                    await File.ReadAllTextAsync(journalPath).ConfigureAwait(false),
                    RestoreJsonOptions) ?? throw new InvalidDataException("Restore journal deserialized to null.");
                if (!string.Equals(
                    Path.TrimEndingDirectorySeparator(Path.GetFullPath(journal.DataRoot)),
                    Path.TrimEndingDirectorySeparator(dataRoot),
                    OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
                {
                    throw new InvalidDataException("Restore journal dataRoot does not match the requested data root.");
                }

                var recoveryManifest = await ValidateBackupSetAsync(
                    journal.RecoveryDirectory,
                    journal.ExpectedReleaseId).ConfigureAwait(false);
                await ValidateBackupSchemaAgainstCurrentUpdaterAsync(journal.RecoveryDirectory).ConfigureAwait(false);
                journal = journal with { Phase = "ManualRecovery" };
                await WriteRestoreJournalAsync(journalPath, journal).ConfigureAwait(false);
                var validation = await ApplyBackupSetAsync(
                    journal.RecoveryDirectory,
                    dataRoot,
                    journal.ConfigurationTarget,
                    recoveryManifest,
                    async phase =>
                    {
                        journal = journal with { Phase = $"ManualRecovery:{phase}" };
                        await WriteRestoreJournalAsync(journalPath, journal).ConfigureAwait(false);
                    }).ConfigureAwait(false);
                await WriteRestoreReportAsync(
                    journal.RecoveryDirectory,
                    journal,
                    "RecoveredAfterInterruption",
                    null,
                    validation).ConfigureAwait(false);
                File.Delete(journalPath);
                Console.WriteLine(
                    $"Interrupted restore recovered from '{journal.RecoveryDirectory}'. " +
                    "Runtime startup is unblocked; PLC/device reconciliation is still required.");
                Console.WriteLine(
                    $"ServiceReady={validation.ServiceReady}; OperationalReady={validation.OperationalReady}.");
                return 0;
            }
            catch (Exception exception)
            {
                Console.Error.WriteLine(
                    $"Restore recovery failed: {exception.Message} The journal remains at '{journalPath}'.");
                return 5;
            }
        }
    }

    private static async Task<BackupManifest> CreateRecoveryBackupAsync(
        string dataRoot,
        string output,
        string releaseId,
        string createdBy,
        string configuration,
        string configurationVersion)
    {
        var outputParent = Path.GetDirectoryName(output)
            ?? throw new InvalidOperationException("Recovery output must have a parent directory.");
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
                Path.Combine(dataRoot, DpsDatabaseOptions.CanonicalFileName),
                productionSnapshot,
                CancellationToken.None).ConfigureAwait(false);
            await generator.VacuumIntoAsync(
                Path.Combine(dataRoot, "identity.db"),
                identitySnapshot,
                CancellationToken.None).ConfigureAwait(false);
            var configurationDirectory = Path.Combine(staging, "configuration");
            Directory.CreateDirectory(configurationDirectory);
            var configurationSnapshot = Path.Combine(configurationDirectory, "site-configuration.json");
            File.Copy(configuration, configurationSnapshot, overwrite: false);
            var manifest = await generator.GenerateAsync(
                productionSnapshot,
                identitySnapshot,
                releaseId,
                createdBy,
                CancellationToken.None,
                configurationVersion: configurationVersion,
                configurationSha256: await ComputeSha256Async(configurationSnapshot).ConfigureAwait(false))
                .ConfigureAwait(false);
            await WriteTextDurablyAsync(
                Path.Combine(staging, "backup-manifest.json"),
                manifest.ToJson()).ConfigureAwait(false);
            await ValidateBackupSetAsync(staging, releaseId).ConfigureAwait(false);
            Directory.Move(staging, output);
            return manifest;
        }
        catch (Exception exception)
        {
            throw new InvalidOperationException(
                $"Recovery backup failed; partial evidence remains at '{staging}'.",
                exception);
        }
    }

    private static async Task<RestoreResult> ApplyBackupSetAsync(
        string backupDirectory,
        string dataRoot,
        string configurationTarget,
        BackupManifest manifest,
        Func<string, Task> recordPhase)
    {
        var productionTarget = Path.Combine(dataRoot, DpsDatabaseOptions.CanonicalFileName);
        var identityTarget = Path.Combine(dataRoot, "identity.db");
        await ReplaceDatabaseAsync(
            Path.Combine(backupDirectory, DpsDatabaseOptions.CanonicalFileName),
            productionTarget).ConfigureAwait(false);
        await recordPhase("ProductionDatabaseReplaced").ConfigureAwait(false);
        await ReplaceDatabaseAsync(
            Path.Combine(backupDirectory, "identity.db"),
            identityTarget).ConfigureAwait(false);
        await recordPhase("IdentityDatabaseReplaced").ConfigureAwait(false);
        await ReplaceFileDurablyAsync(
            Path.Combine(backupDirectory, "configuration", "site-configuration.json"),
            configurationTarget).ConfigureAwait(false);
        await recordPhase("ConfigurationReplaced").ConfigureAwait(false);

        await EnableWalAsync(productionTarget).ConfigureAwait(false);
        await EnableWalAsync(identityTarget).ConfigureAwait(false);
        var validator = new RestoreValidator(NullLogger<RestoreValidator>.Instance);
        var validation = await validator.ValidateAsync(
            productionTarget,
            identityTarget,
            manifest.ReleaseId,
            manifest.DpsDbSchemaVersion,
            manifest.IdentityDbSchemaVersion,
            CancellationToken.None).ConfigureAwait(false);
        if (validation.FailedChecks.Any())
        {
            throw new InvalidDataException(
                "Post-restore validation failed: " +
                string.Join("; ", validation.FailedChecks.Select(item => $"{item.CheckName}={item.Detail}")));
        }

        RequireManifestValue(
            "restored configuration SHA256",
            manifest.ConfigurationSha256,
            await ComputeSha256Async(configurationTarget).ConfigureAwait(false));
        await recordPhase("PostRestoreValidationPassed").ConfigureAwait(false);
        return validation;
    }

    private static async Task ReplaceDatabaseAsync(string source, string destination)
    {
        SqliteConnection.ClearAllPools();
        foreach (var suffix in new[] { "-wal", "-shm", "-journal" })
        {
            var sidecar = destination + suffix;
            if (File.Exists(sidecar))
            {
                File.Delete(sidecar);
            }
        }

        await ReplaceFileDurablyAsync(source, destination).ConfigureAwait(false);
    }

    private static async Task ReplaceFileDurablyAsync(string source, string destination)
    {
        if (!File.Exists(source))
        {
            throw new FileNotFoundException("Restore source is missing.", source);
        }

        Directory.CreateDirectory(Path.GetDirectoryName(destination)
            ?? throw new InvalidOperationException("Restore destination must have a parent directory."));
        var temporary = destination + $".restore-{Guid.NewGuid():N}.tmp";
        await using (var input = new FileStream(
            source,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            81920,
            FileOptions.Asynchronous | FileOptions.SequentialScan))
        await using (var output = new FileStream(
            temporary,
            FileMode.CreateNew,
            FileAccess.Write,
            FileShare.None,
            81920,
            FileOptions.Asynchronous | FileOptions.WriteThrough))
        {
            await input.CopyToAsync(output).ConfigureAwait(false);
            output.Flush(flushToDisk: true);
        }

        File.Move(temporary, destination, overwrite: true);
    }

    private static async Task EnableWalAsync(string databasePath)
    {
        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadWrite,
            Cache = SqliteCacheMode.Private,
            Pooling = false,
        }.ToString();
        await using var connection = new SqliteConnection(connectionString);
        await connection.OpenAsync().ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA journal_mode=WAL;";
        var mode = Convert.ToString(
            await command.ExecuteScalarAsync().ConfigureAwait(false),
            System.Globalization.CultureInfo.InvariantCulture);
        if (!string.Equals(mode, "wal", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException(
                $"Restored database '{databasePath}' could not enable WAL mode; SQLite returned '{mode}'.");
        }
    }

    private static async Task ValidateBackupSchemaAgainstCurrentUpdaterAsync(string backupDirectory)
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Logging.SetMinimumLevel(LogLevel.Warning);
        builder.Configuration["Persistence:Dps:DatabasePath"] = Path.Combine(
            backupDirectory,
            DpsDatabaseOptions.CanonicalFileName);
        builder.Configuration["Persistence:Dps:BusyTimeoutSeconds"] = "5";
        builder.Configuration["Persistence:Identity:DatabasePath"] = Path.Combine(
            backupDirectory,
            "identity.db");
        builder.Configuration["Persistence:Identity:PasswordRequiredLength"] = "12";
        builder.Configuration["Persistence:Identity:MaxFailedAccessAttempts"] = "5";
        builder.Configuration["Persistence:Identity:LockoutMinutes"] = "15";
        builder.Configuration["Persistence:Identity:BusyTimeoutSeconds"] = "5";
        builder.Services.AddHttpContextAccessor();
        builder.Services.AddDpsPersistence(builder.Configuration);
        builder.Services.AddDpsIdentity(builder.Configuration);
        using var host = builder.Build();
        using var scope = host.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<IBusinessDatabaseMigrator>()
            .ValidateAsync(CancellationToken.None).ConfigureAwait(false);
        await scope.ServiceProvider.GetRequiredService<IIdentityDatabaseMigrator>()
            .ValidateAsync(CancellationToken.None).ConfigureAwait(false);
        SqliteConnection.ClearAllPools();
    }

    private static void RequireRestorableConfiguration(
        BackupManifest manifest,
        string backupDirectory,
        string configurationTarget)
    {
        if (string.IsNullOrWhiteSpace(manifest.ConfigurationSha256) ||
            string.Equals(manifest.ConfigurationVersion, "TODO_SITE_CONFIRMATION", StringComparison.Ordinal))
        {
            throw new InvalidDataException(
                "Restore requires a backup with an explicit configurationVersion and configurationSha256.");
        }

        var snapshot = Path.Combine(backupDirectory, "configuration", "site-configuration.json");
        if (!File.Exists(snapshot))
        {
            throw new FileNotFoundException("Restore configuration snapshot is missing.", snapshot);
        }

        if (string.Equals(
            Path.GetFullPath(snapshot),
            Path.GetFullPath(configurationTarget),
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Backup configuration source and live configuration target must differ.");
        }
    }

    private static async Task WriteRestoreJournalAsync(string path, RestoreJournal journal)
    {
        var temporary = path + ".tmp";
        await WriteTextDurablyAsync(
            temporary,
            JsonSerializer.Serialize(journal, RestoreJsonOptions)).ConfigureAwait(false);
        File.Move(temporary, path, overwrite: true);
    }

    private static async Task WriteRestoreReportAsync(
        string recoveryDirectory,
        RestoreJournal journal,
        string outcome,
        string? failure,
        RestoreResult validation)
    {
        var report = new
        {
            journal.OperationId,
            outcome,
            failure,
            journal.BackupDirectory,
            journal.RecoveryDirectory,
            journal.ExpectedReleaseId,
            journal.CreatedBy,
            journal.StartedAt,
            validation.ServiceReady,
            validation.OperationalReady,
            checks = validation.Checks,
            completedAt = DateTimeOffset.UtcNow,
        };
        await WriteTextDurablyAsync(
            Path.Combine(recoveryDirectory, $"restore-{journal.OperationId:N}.json"),
            JsonSerializer.Serialize(report, RestoreJsonOptions)).ConfigureAwait(false);
    }

    private static async Task WriteTextDurablyAsync(string path, string content)
    {
        var fullPath = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(fullPath)
            ?? throw new InvalidOperationException("Durable file must have a parent directory.");
        Directory.CreateDirectory(directory);
        var temporary = Path.Combine(
            directory,
            $".{Path.GetFileName(fullPath)}.{Guid.NewGuid():N}.tmp");
        try
        {
            await using (var stream = new FileStream(
                             temporary,
                             FileMode.CreateNew,
                             FileAccess.Write,
                             FileShare.None,
                             4096,
                             FileOptions.Asynchronous | FileOptions.WriteThrough))
            {
                await using (var writer = new StreamWriter(
                                 stream,
                                 new System.Text.UTF8Encoding(false),
                                 leaveOpen: true))
                {
                    await writer.WriteAsync(content).ConfigureAwait(false);
                    await writer.FlushAsync().ConfigureAwait(false);
                }
                stream.Flush(flushToDisk: true);
            }

            File.Move(temporary, fullPath, overwrite: true);
        }
        catch
        {
            if (File.Exists(temporary))
            {
                File.Delete(temporary);
            }
            throw;
        }
    }

    private static RestoreOptions? ParseRestoreOptions(string[] args)
    {
        string? dataRoot = null;
        string? backup = null;
        string? expectedReleaseId = null;
        string? recoveryOutput = null;
        string? createdBy = null;
        string? configurationTarget = null;
        string? currentConfigurationVersion = null;
        for (var index = 0; index < args.Length; index++)
        {
            switch (args[index])
            {
                case "--data-root" when index + 1 < args.Length:
                    dataRoot = args[++index];
                    break;
                case "--backup" when index + 1 < args.Length:
                    backup = args[++index];
                    break;
                case "--expected-release-id" when index + 1 < args.Length:
                    expectedReleaseId = args[++index];
                    break;
                case "--recovery-output" when index + 1 < args.Length:
                    recoveryOutput = args[++index];
                    break;
                case "--created-by" when index + 1 < args.Length:
                    createdBy = args[++index];
                    break;
                case "--configuration-target" when index + 1 < args.Length:
                    configurationTarget = args[++index];
                    break;
                case "--current-configuration-version" when index + 1 < args.Length:
                    currentConfigurationVersion = args[++index];
                    break;
                default:
                    Console.Error.WriteLine($"Invalid restore option '{args[index]}'.");
                    PrintUsage();
                    return null;
            }
        }

        if (new[]
            {
                dataRoot,
                backup,
                expectedReleaseId,
                recoveryOutput,
                createdBy,
                configurationTarget,
                currentConfigurationVersion,
            }.Any(string.IsNullOrWhiteSpace))
        {
            Console.Error.WriteLine(
                "restore requires --data-root, --backup, --expected-release-id, --recovery-output, " +
                "--created-by, --configuration-target, and --current-configuration-version.");
            PrintUsage();
            return null;
        }

        return new RestoreOptions(
            dataRoot!,
            backup!,
            expectedReleaseId!,
            recoveryOutput!,
            createdBy!,
            configurationTarget!,
            currentConfigurationVersion!);
    }

    private static RecoverRestoreOptions? ParseRecoverRestoreOptions(string[] args)
    {
        if (args.Length == 2 && string.Equals(args[0], "--data-root", StringComparison.Ordinal) &&
            !string.IsNullOrWhiteSpace(args[1]))
        {
            return new RecoverRestoreOptions(args[1]);
        }

        Console.Error.WriteLine("recover-restore requires exactly --data-root <path>.");
        PrintUsage();
        return null;
    }

    private sealed record RestoreOptions(
        string DataRoot,
        string BackupDirectory,
        string ExpectedReleaseId,
        string RecoveryOutput,
        string CreatedBy,
        string ConfigurationTarget,
        string CurrentConfigurationVersion);

    private sealed record RecoverRestoreOptions(string DataRoot);

    private sealed record RestoreJournal(
        Guid OperationId,
        string Phase,
        string DataRoot,
        string BackupDirectory,
        string RecoveryDirectory,
        string ExpectedReleaseId,
        string ConfigurationTarget,
        string CreatedBy,
        DateTimeOffset StartedAt,
        DateTimeOffset SourceBackupEpoch,
        DateTimeOffset RecoveryBackupEpoch);
}
