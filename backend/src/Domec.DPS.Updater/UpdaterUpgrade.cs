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

namespace Domec.DPS.Updater;

public static partial class UpdaterProgram
{
    private const string CurrentDirectoryName = "current";
    private const string UpgradeRollbackDirectoryName = "rollback";
    private const string UpgradeAuditDirectoryName = "audit";
    private const string LastUpgradeReceiptFileName = "last-upgrade.json";
    private const string InstallLockFileName = ".dps-install-root.lock";

    private static async Task<int> UpgradeAsync(UpgradeOptions options)
    {
        try
        {
            var result = await ExecuteUpgradeAsync(options).ConfigureAwait(false);
            Console.WriteLine(
                $"DPS upgrade completed. SourceReleaseId={result.SourceReleaseId}; " +
                $"TargetReleaseId={result.TargetReleaseId}; OperationId={result.OperationId:D}; " +
                $"RecoveryBackup='{result.RecoveryBackupDirectory}'.");
            Console.WriteLine(
                "Service remains stopped. Start it under controlled supervision and complete PLC/device reconciliation " +
                "before declaring OperationalReady.");
            return 0;
        }
        catch (DataRootLockUnavailableException exception)
        {
            Console.Error.WriteLine(exception.Message);
            return 3;
        }
        catch (InstallRootLockUnavailableException exception)
        {
            Console.Error.WriteLine(exception.Message);
            return 3;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"Upgrade failed: {exception.Message}");
            return 5;
        }
    }

    internal static async Task<UpgradeResult> ExecuteUpgradeAsync(UpgradeOptions options)
    {
        var installRoot = Path.GetFullPath(options.InstallRoot).TrimEnd(
            Path.DirectorySeparatorChar,
            Path.AltDirectorySeparatorChar);
        var dataRoot = Path.GetFullPath(options.DataRoot);
        var packageRoot = Path.GetFullPath(options.PackageRoot).TrimEnd(
            Path.DirectorySeparatorChar,
            Path.AltDirectorySeparatorChar);
        var configurationPath = Path.GetFullPath(options.ConfigurationPath);
        var recoveryOutput = Path.GetFullPath(options.RecoveryOutput);
        var currentDirectory = Path.Combine(installRoot, CurrentDirectoryName);
        var journalPath = DataRootRecoveryGuard.GetUpgradeJournalPath(dataRoot);

        EnsureIndependentPaths(installRoot, packageRoot, configurationPath, recoveryOutput);
        EnsureDataAndRecoveryPaths(installRoot, dataRoot, recoveryOutput);
        EnsureUpdaterRunsOutsideManagedCurrent(currentDirectory);
        if (!Directory.Exists(currentDirectory))
        {
            throw new DirectoryNotFoundException(
                $"Installed current Release directory '{currentDirectory}' does not exist.");
        }
        if (!File.Exists(configurationPath))
        {
            throw new FileNotFoundException("Site configuration does not exist.", configurationPath);
        }
        if (File.Exists(journalPath))
        {
            throw new InvalidOperationException(
                $"An incomplete upgrade journal already exists at '{journalPath}'. Run recover-upgrade first.");
        }
        if (File.Exists(recoveryOutput) || Directory.Exists(recoveryOutput))
        {
            throw new InvalidOperationException(
                $"Pre-upgrade recovery output '{recoveryOutput}' already exists.");
        }

        Directory.CreateDirectory(installRoot);
        using var installLock = InstallRootExclusiveLock.Acquire(installRoot);
        using var dataRootLock = DataRootExclusiveLock.Acquire(dataRoot);
        await RequireUpgradeQuiescenceAsync(dataRoot).ConfigureAwait(false);

        var currentMetadata = await ReadInstalledReleaseMetadataAsync(currentDirectory).ConfigureAwait(false);
        if (!string.Equals(currentMetadata.ProductId, options.ExpectedProductId, StringComparison.Ordinal))
        {
            throw new InvalidDataException(
                $"Installed ProductId mismatch: expected '{options.ExpectedProductId}', found '{currentMetadata.ProductId}'.");
        }
        if (!string.Equals(currentMetadata.ReleaseId, options.ExpectedCurrentReleaseId, StringComparison.Ordinal))
        {
            throw new InvalidDataException(
                $"Installed ReleaseId mismatch: expected '{options.ExpectedCurrentReleaseId}', " +
                $"found '{currentMetadata.ReleaseId}'.");
        }

        var currentVerification = await UpgradePackageVerifier.VerifyAsync(
            currentDirectory,
            options.CurrentTrustedCertificatePath,
            options.ExpectedProductId,
            currentMetadata.ReleaseId,
            currentMetadata.ReleaseId,
            currentMetadata.ContractVersion,
            options.RequireAuthenticode,
            requireSourceCompatibility: false).ConfigureAwait(false);

        var verification = await UpgradePackageVerifier.VerifyAsync(
            packageRoot,
            options.TrustedCertificatePath,
            options.ExpectedProductId,
            currentMetadata.ReleaseId,
            options.ExpectedTargetReleaseId,
            options.ExpectedContractVersion,
            options.RequireAuthenticode).ConfigureAwait(false);

        var operationId = Guid.NewGuid();
        var rollbackRoot = Path.Combine(
            installRoot,
            UpgradeRollbackDirectoryName,
            $"{DateTimeOffset.UtcNow:yyyyMMddTHHmmssfffZ}-{operationId:N}");
        var previousReleaseDirectory = Path.Combine(rollbackRoot, "release");
        var failedTargetDirectory = Path.Combine(rollbackRoot, "failed-target");
        var stagingDirectory = Path.Combine(installRoot, $".upgrade-staging-{operationId:N}");
        Directory.CreateDirectory(rollbackRoot);
        try
        {
            CopyDirectory(packageRoot, stagingDirectory);
            _ = await UpgradePackageVerifier.VerifyAsync(
                stagingDirectory,
                options.TrustedCertificatePath,
                options.ExpectedProductId,
                currentMetadata.ReleaseId,
                options.ExpectedTargetReleaseId,
                options.ExpectedContractVersion,
                options.RequireAuthenticode).ConfigureAwait(false);
        }
        catch
        {
            if (Directory.Exists(stagingDirectory))
            {
                Directory.Delete(stagingDirectory, recursive: true);
            }
            throw;
        }

        var recoveryManifest = await CreateRecoveryBackupAsync(
            dataRoot,
            recoveryOutput,
            currentMetadata.ReleaseId,
            options.CreatedBy,
            configurationPath,
            options.ConfigurationVersion).ConfigureAwait(false);
        var journal = new UpgradeJournal(
            operationId,
            "Prepared",
            installRoot,
            dataRoot,
            packageRoot,
            stagingDirectory,
            currentDirectory,
            previousReleaseDirectory,
            failedTargetDirectory,
            recoveryOutput,
            configurationPath,
            currentMetadata.ReleaseId,
            verification.TargetReleaseId,
            currentMetadata.ContractVersion,
            verification.ContractVersion,
            options.ExpectedProductId,
            options.CreatedBy,
            string.Empty,
            DateTimeOffset.UtcNow,
            recoveryManifest.BackupEpoch);
        await WriteUpgradeJournalAsync(journalPath, journal).ConfigureAwait(false);

        try
        {
            Directory.Move(currentDirectory, previousReleaseDirectory);
            journal = journal with { Phase = "CurrentReleaseMoved" };
            await WriteUpgradeJournalAsync(journalPath, journal).ConfigureAwait(false);

            Directory.Move(stagingDirectory, currentDirectory);
            journal = journal with { Phase = "TargetReleaseActivated" };
            await WriteUpgradeJournalAsync(journalPath, journal).ConfigureAwait(false);
            await PauseAtUpgradeFaultPointAsync(journal).ConfigureAwait(false);

            await MigrateAndValidateDataRootAsync(dataRoot).ConfigureAwait(false);
            journal = journal with { Phase = "DatabaseMigrated" };
            await WriteUpgradeJournalAsync(journalPath, journal).ConfigureAwait(false);

            var installed = await ReadInstalledReleaseMetadataAsync(currentDirectory).ConfigureAwait(false);
            if (!string.Equals(installed.ReleaseId, verification.TargetReleaseId, StringComparison.Ordinal) ||
                !string.Equals(installed.ProductId, verification.ProductId, StringComparison.Ordinal))
            {
                throw new InvalidDataException("Activated Release identity changed after staging verification.");
            }

            var receipt = new UpgradeReceipt(
                operationId,
                "Upgrade",
                "CommitPending",
                currentMetadata.ProductId,
                currentMetadata.ReleaseId,
                verification.TargetReleaseId,
                currentMetadata.ContractVersion,
                verification.ContractVersion,
                currentVerification.SignerCertificateSha256,
                verification.SignerCertificateSha256,
                previousReleaseDirectory,
                recoveryOutput,
                configurationPath,
                options.ConfigurationVersion,
                options.CreatedBy,
                journal.StartedAt,
                DateTimeOffset.UtcNow,
                "ServiceReady requires controlled startup validation; OperationalReady requires PLC/device reconciliation.");
            receipt = receipt with { Status = "Succeeded", CompletedAt = DateTimeOffset.UtcNow };
            await WriteUpgradeReceiptAsync(installRoot, receipt).ConfigureAwait(false);
            // Journal 是 Server startup 的最后一道 fail-closed 标记：只有程序、数据和
            // 最终 receipt/audit 全部耐久写入后才能清除。
            File.Delete(journalPath);
            return new UpgradeResult(
                operationId,
                currentMetadata.ReleaseId,
                verification.TargetReleaseId,
                recoveryOutput);
        }
        catch (Exception upgradeException)
        {
            try
            {
                await RollBackInterruptedUpgradeAsync(journal).ConfigureAwait(false);
                await DeleteMatchingLastUpgradeReceiptAsync(installRoot, operationId).ConfigureAwait(false);
                var failureReceipt = new UpgradeReceipt(
                    operationId,
                    "Upgrade",
                    "RolledBackAfterFailure",
                    currentMetadata.ProductId,
                    currentMetadata.ReleaseId,
                    verification.TargetReleaseId,
                    currentMetadata.ContractVersion,
                    verification.ContractVersion,
                    currentVerification.SignerCertificateSha256,
                    verification.SignerCertificateSha256,
                    previousReleaseDirectory,
                    recoveryOutput,
                    configurationPath,
                    options.ConfigurationVersion,
                    options.CreatedBy,
                    journal.StartedAt,
                    DateTimeOffset.UtcNow,
                    upgradeException.Message);
                await WriteUpgradeAuditAsync(installRoot, failureReceipt).ConfigureAwait(false);
                File.Delete(journalPath);
            }
            catch (Exception rollbackException)
            {
                throw new InvalidOperationException(
                    $"Upgrade failed and automatic rollback also failed. Journal remains at '{journalPath}'. " +
                    $"Upgrade error: {upgradeException.Message} Rollback error: {rollbackException.Message}",
                    rollbackException);
            }

            throw new InvalidOperationException(
                $"Upgrade failed and was automatically rolled back: {upgradeException.Message}",
                upgradeException);
        }
    }

    private static async Task<int> RecoverUpgradeAsync(RecoverUpgradeOptions options)
    {
        var dataRoot = Path.GetFullPath(options.DataRoot);
        var journalPath = DataRootRecoveryGuard.GetUpgradeJournalPath(dataRoot);
        if (!File.Exists(journalPath))
        {
            Console.Error.WriteLine($"No incomplete upgrade journal exists at '{journalPath}'.");
            return 3;
        }

        UpgradeJournal journal;
        try
        {
            journal = JsonSerializer.Deserialize<UpgradeJournal>(
                    await File.ReadAllTextAsync(journalPath).ConfigureAwait(false),
                    UpgradeJsonOptions)
                ?? throw new InvalidDataException("Upgrade journal is empty.");
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"Upgrade recovery refused: journal is invalid: {exception.Message}");
            return 5;
        }

        try
        {
            if (!string.Equals(Path.GetFullPath(journal.DataRoot), dataRoot, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException("Upgrade journal DataRoot does not match the requested DataRoot.");
            }
            ValidateUpgradeJournalPaths(journal);
            using var installLock = InstallRootExclusiveLock.Acquire(journal.InstallRoot);
            using var dataRootLock = DataRootExclusiveLock.Acquire(dataRoot);

            await RollBackInterruptedUpgradeAsync(journal).ConfigureAwait(false);
            await DeleteMatchingLastUpgradeReceiptAsync(
                journal.InstallRoot,
                journal.OperationId).ConfigureAwait(false);
            var receipt = new UpgradeReceipt(
                journal.OperationId,
                "RecoverUpgrade",
                "RecoveredToSource",
                journal.ProductId,
                journal.SourceReleaseId,
                journal.TargetReleaseId,
                journal.SourceContractVersion,
                journal.TargetContractVersion,
                string.Empty,
                string.Empty,
                journal.PreviousReleaseDirectory,
                journal.RecoveryBackupDirectory,
                journal.ConfigurationPath,
                "recovered-from-journal",
                journal.CreatedBy,
                journal.StartedAt,
                DateTimeOffset.UtcNow,
                $"Recovered interrupted phase {journal.Phase} to source Release and pre-upgrade data.");
            await WriteUpgradeAuditAsync(journal.InstallRoot, receipt).ConfigureAwait(false);
            File.Delete(journalPath);
            Console.WriteLine(
                $"Interrupted upgrade recovered to ReleaseId={journal.SourceReleaseId}; " +
                $"OperationId={journal.OperationId:D}.");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(
                $"Upgrade recovery failed: {exception.Message} Journal remains at '{journalPath}'.");
            return 5;
        }
    }

    private static async Task<int> RollbackAsync(RollbackOptions options)
    {
        try
        {
            var result = await ExecuteRollbackAsync(options).ConfigureAwait(false);
            Console.WriteLine(
                $"DPS rollback completed. SourceReleaseId={result.SourceReleaseId}; " +
                $"TargetReleaseId={result.TargetReleaseId}; OperationId={result.OperationId:D}; " +
                $"SafetyBackup='{result.RecoveryBackupDirectory}'.");
            Console.WriteLine(
                "Service remains stopped. Start it under controlled supervision and complete PLC/device reconciliation.");
            return 0;
        }
        catch (DataRootLockUnavailableException exception)
        {
            Console.Error.WriteLine(exception.Message);
            return 3;
        }
        catch (InstallRootLockUnavailableException exception)
        {
            Console.Error.WriteLine(exception.Message);
            return 3;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"Rollback failed: {exception.Message}");
            return 5;
        }
    }

    internal static async Task<UpgradeResult> ExecuteRollbackAsync(RollbackOptions options)
    {
        var installRoot = Path.GetFullPath(options.InstallRoot).TrimEnd(
            Path.DirectorySeparatorChar,
            Path.AltDirectorySeparatorChar);
        var dataRoot = Path.GetFullPath(options.DataRoot);
        var configurationPath = Path.GetFullPath(options.ConfigurationPath);
        var safetyOutput = Path.GetFullPath(options.SafetyOutput);
        var currentDirectory = Path.Combine(installRoot, CurrentDirectoryName);
        var journalPath = DataRootRecoveryGuard.GetUpgradeJournalPath(dataRoot);
        var receiptPath = Path.Combine(installRoot, LastUpgradeReceiptFileName);
        EnsureUpdaterRunsOutsideManagedCurrent(currentDirectory);
        EnsureExternalMutablePaths(installRoot, configurationPath, safetyOutput);
        EnsureDataAndRecoveryPaths(installRoot, dataRoot, safetyOutput);
        if (File.Exists(journalPath))
        {
            throw new InvalidOperationException(
                $"An incomplete upgrade journal already exists at '{journalPath}'. Run recover-upgrade first.");
        }
        if (!File.Exists(receiptPath))
        {
            throw new FileNotFoundException("No successful upgrade receipt is available for rollback.", receiptPath);
        }
        if (File.Exists(safetyOutput) || Directory.Exists(safetyOutput))
        {
            throw new InvalidOperationException($"Rollback safety output '{safetyOutput}' already exists.");
        }

        var priorReceiptJson = await File.ReadAllTextAsync(receiptPath).ConfigureAwait(false);
        var receipt = JsonSerializer.Deserialize<UpgradeReceipt>(
                priorReceiptJson,
                UpgradeJsonOptions)
            ?? throw new InvalidDataException("Upgrade receipt is empty.");
        if (!string.Equals(receipt.Operation, "Upgrade", StringComparison.Ordinal) ||
            receipt.Status is not ("Succeeded" or "CommitPending"))
        {
            throw new InvalidDataException("Only a successful Upgrade receipt can be rolled back.");
        }
        if (!string.Equals(receipt.TargetReleaseId, options.ExpectedCurrentReleaseId, StringComparison.Ordinal))
        {
            throw new InvalidDataException(
                $"Rollback current ReleaseId mismatch: expected '{options.ExpectedCurrentReleaseId}', " +
                $"receipt contains '{receipt.TargetReleaseId}'.");
        }
        ValidateReceiptPaths(installRoot, receipt);

        using var installLock = InstallRootExclusiveLock.Acquire(installRoot);
        using var dataRootLock = DataRootExclusiveLock.Acquire(dataRoot);
        await RequireUpgradeQuiescenceAsync(dataRoot).ConfigureAwait(false);
        var current = await ReadInstalledReleaseMetadataAsync(currentDirectory).ConfigureAwait(false);
        if (!string.Equals(current.ReleaseId, receipt.TargetReleaseId, StringComparison.Ordinal) ||
            !string.Equals(current.ProductId, receipt.ProductId, StringComparison.Ordinal))
        {
            throw new InvalidDataException("Current Release does not match the successful Upgrade receipt.");
        }

        var currentVerification = await UpgradePackageVerifier.VerifyAsync(
            currentDirectory,
            options.CurrentTrustedCertificatePath,
            receipt.ProductId,
            receipt.TargetReleaseId,
            receipt.TargetReleaseId,
            receipt.TargetContractVersion,
            options.RequireAuthenticode,
            requireSourceCompatibility: false).ConfigureAwait(false);
        if (!string.Equals(
                currentVerification.SignerCertificateSha256,
                receipt.TargetSignerCertificateSha256,
                StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("Current Release signer differs from the Upgrade receipt.");
        }

        var sourceVerification = await UpgradePackageVerifier.VerifyAsync(
            receipt.PreviousReleaseDirectory,
            options.SourceTrustedCertificatePath,
            receipt.ProductId,
            receipt.TargetReleaseId,
            receipt.SourceReleaseId,
            receipt.SourceContractVersion,
            options.RequireAuthenticode,
            requireSourceCompatibility: false).ConfigureAwait(false);
        if (!string.Equals(
                sourceVerification.SignerCertificateSha256,
                receipt.SourceSignerCertificateSha256,
                StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("Rollback source signer differs from the Upgrade receipt.");
        }
        var originalRecovery = await ValidateBackupSetAsync(
            receipt.RecoveryBackupDirectory,
            receipt.SourceReleaseId).ConfigureAwait(false);
        var safetyManifest = await CreateRecoveryBackupAsync(
            dataRoot,
            safetyOutput,
            receipt.TargetReleaseId,
            options.CreatedBy,
            configurationPath,
            options.ConfigurationVersion).ConfigureAwait(false);

        var operationId = Guid.NewGuid();
        var rollbackOperationRoot = Path.Combine(
            installRoot,
            UpgradeRollbackDirectoryName,
            $"rollback-{DateTimeOffset.UtcNow:yyyyMMddTHHmmssfffZ}-{operationId:N}");
        var safetyReleaseDirectory = Path.Combine(rollbackOperationRoot, "release");
        Directory.CreateDirectory(rollbackOperationRoot);
        var priorReceiptBackupPath = Path.Combine(rollbackOperationRoot, "prior-upgrade-receipt.json");
        await WriteTextDurablyAsync(priorReceiptBackupPath, priorReceiptJson).ConfigureAwait(false);
        var journal = new UpgradeJournal(
            operationId,
            "RollbackPrepared",
            installRoot,
            dataRoot,
            receipt.PreviousReleaseDirectory,
            string.Empty,
            currentDirectory,
            safetyReleaseDirectory,
            receipt.PreviousReleaseDirectory,
            safetyOutput,
            configurationPath,
            receipt.TargetReleaseId,
            receipt.SourceReleaseId,
            receipt.TargetContractVersion,
            receipt.SourceContractVersion,
            receipt.ProductId,
            options.CreatedBy,
            priorReceiptBackupPath,
            DateTimeOffset.UtcNow,
            safetyManifest.BackupEpoch);
        await WriteUpgradeJournalAsync(journalPath, journal).ConfigureAwait(false);

        UpgradeReceipt? rollbackReceipt = null;
        try
        {
            Directory.Move(currentDirectory, safetyReleaseDirectory);
            journal = journal with { Phase = "RollbackCurrentMoved" };
            await WriteUpgradeJournalAsync(journalPath, journal).ConfigureAwait(false);
            Directory.Move(receipt.PreviousReleaseDirectory, currentDirectory);
            journal = journal with { Phase = "RollbackSourceActivated" };
            await WriteUpgradeJournalAsync(journalPath, journal).ConfigureAwait(false);
            await PauseAtRollbackFaultPointAsync(journal).ConfigureAwait(false);

            var restore = await ApplyBackupSetAsync(
                receipt.RecoveryBackupDirectory,
                dataRoot,
                configurationPath,
                originalRecovery,
                _ => Task.CompletedTask).ConfigureAwait(false);
            if (!restore.ServiceReady)
            {
                throw new InvalidOperationException("Rollback data restore did not satisfy ServiceReady checks.");
            }
            journal = journal with { Phase = "RollbackDataRestored" };
            await WriteUpgradeJournalAsync(journalPath, journal).ConfigureAwait(false);

            var restored = await ReadInstalledReleaseMetadataAsync(currentDirectory).ConfigureAwait(false);
            if (!string.Equals(restored.ReleaseId, receipt.SourceReleaseId, StringComparison.Ordinal))
            {
                throw new InvalidDataException("Rollback activated an unexpected ReleaseId.");
            }
            rollbackReceipt = new UpgradeReceipt(
                operationId,
                "Rollback",
                "CommitPending",
                receipt.ProductId,
                receipt.TargetReleaseId,
                receipt.SourceReleaseId,
                receipt.TargetContractVersion,
                receipt.SourceContractVersion,
                receipt.TargetSignerCertificateSha256,
                receipt.SourceSignerCertificateSha256,
                safetyReleaseDirectory,
                safetyOutput,
                configurationPath,
                options.ConfigurationVersion,
                options.CreatedBy,
                journal.StartedAt,
                DateTimeOffset.UtcNow,
                $"Rollback of Upgrade operation {receipt.OperationId:D}; OperationalReady requires reconciliation.");
            rollbackReceipt = rollbackReceipt with
            {
                Status = "Succeeded",
                CompletedAt = DateTimeOffset.UtcNow,
            };
            await WriteUpgradeAuditAsync(installRoot, rollbackReceipt).ConfigureAwait(false);
            File.Delete(receiptPath);
            // last-upgrade receipt 与最终 rollback audit 均已提交后再解除启动阻断。
            File.Delete(journalPath);
            return new UpgradeResult(
                operationId,
                receipt.TargetReleaseId,
                receipt.SourceReleaseId,
                safetyOutput);
        }
        catch (Exception rollbackException)
        {
            try
            {
                await RollBackInterruptedUpgradeAsync(journal).ConfigureAwait(false);
                var recoveredReceipt = (rollbackReceipt ?? new UpgradeReceipt(
                    operationId,
                    "Rollback",
                    "CommitPending",
                    receipt.ProductId,
                    receipt.TargetReleaseId,
                    receipt.SourceReleaseId,
                    receipt.TargetContractVersion,
                    receipt.SourceContractVersion,
                    receipt.TargetSignerCertificateSha256,
                    receipt.SourceSignerCertificateSha256,
                    safetyReleaseDirectory,
                    safetyOutput,
                    configurationPath,
                    options.ConfigurationVersion,
                    options.CreatedBy,
                    journal.StartedAt,
                    DateTimeOffset.UtcNow,
                    rollbackException.Message)) with
                {
                    Status = "RecoveredToPreRollbackRelease",
                    CompletedAt = DateTimeOffset.UtcNow,
                    Detail = rollbackException.Message,
                };
                await WriteUpgradeAuditAsync(installRoot, recoveredReceipt).ConfigureAwait(false);
                File.Delete(journalPath);
            }
            catch (Exception recoveryException)
            {
                throw new InvalidOperationException(
                    $"Rollback failed and recovery to the pre-rollback Release also failed. " +
                    $"Journal remains at '{journalPath}'. Rollback error: {rollbackException.Message} " +
                    $"Recovery error: {recoveryException.Message}",
                    recoveryException);
            }
            throw new InvalidOperationException(
                $"Rollback failed and was recovered to ReleaseId '{receipt.TargetReleaseId}': {rollbackException.Message}",
                rollbackException);
        }
    }

    private static async Task RollBackInterruptedUpgradeAsync(UpgradeJournal journal)
    {
        var currentDirectory = Path.GetFullPath(journal.CurrentDirectory);
        var previousReleaseDirectory = Path.GetFullPath(journal.PreviousReleaseDirectory);
        var failedTargetDirectory = Path.GetFullPath(journal.FailedTargetDirectory);

        if (Directory.Exists(previousReleaseDirectory))
        {
            if (Directory.Exists(currentDirectory))
            {
                if (Directory.Exists(failedTargetDirectory))
                {
                    throw new InvalidOperationException(
                        $"Cannot preserve failed target because '{failedTargetDirectory}' already exists.");
                }
                Directory.Move(currentDirectory, failedTargetDirectory);
            }
            Directory.Move(previousReleaseDirectory, currentDirectory);
        }
        else if (!Directory.Exists(currentDirectory))
        {
            throw new InvalidOperationException(
                "Neither the source Release nor an active current Release is available for recovery.");
        }

        if (Directory.Exists(journal.StagingDirectory))
        {
            Directory.Delete(journal.StagingDirectory, recursive: true);
        }

        var backupManifest = await ValidateBackupSetAsync(
            journal.RecoveryBackupDirectory,
            journal.SourceReleaseId).ConfigureAwait(false);
        var restore = await ApplyBackupSetAsync(
            journal.RecoveryBackupDirectory,
            journal.DataRoot,
            journal.ConfigurationPath,
            backupManifest,
            _ => Task.CompletedTask).ConfigureAwait(false);
        if (!restore.ServiceReady)
        {
            throw new InvalidOperationException(
                "Pre-upgrade data rollback did not satisfy ServiceReady checks: " +
                string.Join("; ", restore.Checks.Where(check => check.Status is RestoreCheckStatus.Fail)
                    .Select(check => $"{check.CheckName}: {check.Detail}")));
        }

        var restored = await ReadInstalledReleaseMetadataAsync(currentDirectory).ConfigureAwait(false);
        if (!string.Equals(restored.ReleaseId, journal.SourceReleaseId, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"Recovered program ReleaseId '{restored.ReleaseId}' does not match source '{journal.SourceReleaseId}'.");
        }
        if (!string.IsNullOrWhiteSpace(journal.PriorUpgradeReceiptPath))
        {
            var priorReceiptPath = Path.GetFullPath(journal.PriorUpgradeReceiptPath);
            if (!File.Exists(priorReceiptPath))
            {
                throw new FileNotFoundException(
                    "Rollback recovery cannot restore the prior Upgrade receipt.",
                    priorReceiptPath);
            }
            await WriteTextDurablyAsync(
                Path.Combine(journal.InstallRoot, LastUpgradeReceiptFileName),
                await File.ReadAllTextAsync(priorReceiptPath).ConfigureAwait(false)).ConfigureAwait(false);
        }
    }

    private static async Task RequireUpgradeQuiescenceAsync(string dataRoot)
    {
        var databasePath = Path.Combine(dataRoot, DpsDatabaseOptions.CanonicalFileName);
        if (!File.Exists(databasePath) || !File.Exists(Path.Combine(dataRoot, "identity.db")))
        {
            throw new InvalidOperationException(
                "Upgrade requires canonical production.db and identity.db in the locked DataRoot.");
        }

        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadOnly,
            Cache = SqliteCacheMode.Private,
            Pooling = false,
        }.ToString();
        await using var connection = new SqliteConnection(connectionString);
        await connection.OpenAsync().ConfigureAwait(false);
        var blockers = new List<string>();
        foreach (var check in new[]
                 {
                     (Table: "command_records", Predicate: "status IN ('Accepted','Executing')", Name: "active commands"),
                     (Table: "device_outbox", Predicate: "state IN ('Pending','Dispatching')", Name: "device side effects"),
                     (Table: "device_dispatch_journal", Predicate: "completed_at IS NULL", Name: "incomplete device dispatches"),
                     (Table: "pick_tasks", Predicate: "status IN ('Planned','Submitted','Executing','Unknown')", Name: "unfinished pick tasks"),
                     (Table: "place_tasks", Predicate: "status IN ('Planned','Submitted','Executing','Unknown')", Name: "unfinished place tasks"),
                 })
        {
            await using var tableCommand = connection.CreateCommand();
            tableCommand.CommandText =
                "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name=$table;";
            tableCommand.Parameters.AddWithValue("$table", check.Table);
            var tableExists = Convert.ToInt64(
                await tableCommand.ExecuteScalarAsync().ConfigureAwait(false),
                System.Globalization.CultureInfo.InvariantCulture) == 1;
            if (!tableExists)
            {
                continue;
            }

            await using var command = connection.CreateCommand();
            command.CommandText = $"SELECT COUNT(*) FROM {check.Table} WHERE {check.Predicate};";
            var count = Convert.ToInt64(
                await command.ExecuteScalarAsync().ConfigureAwait(false),
                System.Globalization.CultureInfo.InvariantCulture);
            if (count > 0)
            {
                blockers.Add($"{check.Name}={count}");
            }
        }

        if (blockers.Count > 0)
        {
            throw new InvalidOperationException(
                "Upgrade refused because Runtime work has not drained to a safe state: " +
                string.Join(", ", blockers) + ". Reconcile or complete the work before stopping the Server.");
        }
    }

    private static async Task MigrateAndValidateDataRootAsync(string dataRoot)
    {
#if FT_FAULT_INJECTION
        if (string.Equals(
                Environment.GetEnvironmentVariable("DPS_FT_FAIL_MIGRATION"),
                "true",
                StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("FT injected Migration failure.");
        }
#endif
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
        await scope.ServiceProvider.GetRequiredService<IBusinessDatabaseMigrator>()
            .MigrateAsync(CancellationToken.None).ConfigureAwait(false);
        await scope.ServiceProvider.GetRequiredService<IIdentityDatabaseMigrator>()
            .MigrateAsync(CancellationToken.None).ConfigureAwait(false);
        await scope.ServiceProvider.GetRequiredService<IBusinessDatabaseMigrator>()
            .ValidateAsync(CancellationToken.None).ConfigureAwait(false);
        await scope.ServiceProvider.GetRequiredService<IIdentityDatabaseMigrator>()
            .ValidateAsync(CancellationToken.None).ConfigureAwait(false);
        SqliteConnection.ClearAllPools();
    }

    private static async Task<InstalledReleaseMetadata> ReadInstalledReleaseMetadataAsync(string releaseDirectory)
    {
        var path = Path.Combine(releaseDirectory, UpgradePackageVerifier.MetadataFileName);
        if (!File.Exists(path))
        {
            throw new FileNotFoundException("Installed Release metadata is missing.", path);
        }
        await using var stream = File.OpenRead(path);
        using var document = await JsonDocument.ParseAsync(stream).ConfigureAwait(false);
        var root = document.RootElement;
        if (!root.TryGetProperty("productId", out var productId) ||
            !root.TryGetProperty("releaseId", out var releaseId) ||
            !root.TryGetProperty("contractVersion", out var contractVersion) ||
            productId.ValueKind is not JsonValueKind.String ||
            releaseId.ValueKind is not JsonValueKind.String ||
            contractVersion.ValueKind is not JsonValueKind.String ||
            string.IsNullOrWhiteSpace(productId.GetString()) ||
            string.IsNullOrWhiteSpace(releaseId.GetString()) ||
            string.IsNullOrWhiteSpace(contractVersion.GetString()))
        {
            throw new InvalidDataException("Installed Release metadata lacks ProductId or ReleaseId.");
        }
        return new InstalledReleaseMetadata(
            productId.GetString()!,
            releaseId.GetString()!,
            contractVersion.GetString()!);
    }

    private static void EnsureIndependentPaths(
        string installRoot,
        string packageRoot,
        string configurationPath,
        string recoveryOutput)
    {
        var installPrefix = installRoot + Path.DirectorySeparatorChar;
        if (packageRoot.Equals(installRoot, StringComparison.OrdinalIgnoreCase) ||
            packageRoot.StartsWith(installPrefix, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Incoming upgrade package must be outside InstallRoot.");
        }
        EnsureExternalMutablePaths(installRoot, configurationPath, recoveryOutput);
    }

    private static void EnsureExternalMutablePaths(
        string installRoot,
        string configurationPath,
        string recoveryOutput)
    {
        var installPrefix = installRoot + Path.DirectorySeparatorChar;
        if (configurationPath.StartsWith(installPrefix, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Site configuration must remain outside the replaceable InstallRoot.");
        }
        if (recoveryOutput.StartsWith(installPrefix, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Recovery backup must remain outside the replaceable InstallRoot.");
        }
    }

    private static void EnsureDataAndRecoveryPaths(
        string installRoot,
        string dataRoot,
        string recoveryOutput)
    {
        if (IsSameOrUnder(installRoot, dataRoot))
        {
            throw new InvalidOperationException("DataRoot must remain outside the replaceable InstallRoot.");
        }
        if (IsSameOrUnder(dataRoot, recoveryOutput))
        {
            throw new InvalidOperationException("Recovery backup must remain outside DataRoot.");
        }
    }

    private static void ValidateReceiptPaths(string installRoot, UpgradeReceipt receipt)
    {
        RequireUnder(
            Path.Combine(installRoot, UpgradeRollbackDirectoryName),
            receipt.PreviousReleaseDirectory,
            "Upgrade receipt previous Release");
        if (IsSameOrUnder(installRoot, receipt.RecoveryBackupDirectory))
        {
            throw new InvalidDataException("Upgrade receipt recovery backup must be outside InstallRoot.");
        }
        if (IsSameOrUnder(installRoot, receipt.ConfigurationPath))
        {
            throw new InvalidDataException("Upgrade receipt configuration must be outside InstallRoot.");
        }
    }

    private static void ValidateUpgradeJournalPaths(UpgradeJournal journal)
    {
        var installRoot = Path.GetFullPath(journal.InstallRoot).TrimEnd(
            Path.DirectorySeparatorChar,
            Path.AltDirectorySeparatorChar);
        var expectedCurrent = Path.Combine(installRoot, CurrentDirectoryName);
        if (!string.Equals(
                Path.GetFullPath(journal.CurrentDirectory),
                expectedCurrent,
                StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("Upgrade journal current Release path is invalid.");
        }
        var rollbackRoot = Path.Combine(installRoot, UpgradeRollbackDirectoryName);
        RequireUnder(rollbackRoot, journal.PreviousReleaseDirectory, "Upgrade journal previous Release");
        RequireUnder(rollbackRoot, journal.FailedTargetDirectory, "Upgrade journal failed target");
        if (!string.IsNullOrWhiteSpace(journal.StagingDirectory))
        {
            RequireUnder(installRoot, journal.StagingDirectory, "Upgrade journal staging directory");
            if (!Path.GetFileName(journal.StagingDirectory).StartsWith(
                    ".upgrade-staging-",
                    StringComparison.Ordinal))
            {
                throw new InvalidDataException("Upgrade journal staging directory name is invalid.");
            }
        }
        if (!string.IsNullOrWhiteSpace(journal.PriorUpgradeReceiptPath))
        {
            RequireUnder(
                rollbackRoot,
                journal.PriorUpgradeReceiptPath,
                "Upgrade journal prior receipt backup");
        }
        if (IsSameOrUnder(installRoot, journal.RecoveryBackupDirectory) ||
            IsSameOrUnder(installRoot, journal.ConfigurationPath))
        {
            throw new InvalidDataException(
                "Upgrade journal recovery backup and configuration must remain outside InstallRoot.");
        }
    }

    private static void RequireUnder(string parent, string child, string description)
    {
        if (!IsSameOrUnder(parent, child) ||
            string.Equals(
                Path.GetFullPath(parent).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                Path.GetFullPath(child).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException($"{description} path is outside its allowed root.");
        }
    }

    private static bool IsSameOrUnder(string parent, string child)
    {
        var canonicalParent = Path.GetFullPath(parent).TrimEnd(
            Path.DirectorySeparatorChar,
            Path.AltDirectorySeparatorChar);
        var canonicalChild = Path.GetFullPath(child).TrimEnd(
            Path.DirectorySeparatorChar,
            Path.AltDirectorySeparatorChar);
        return string.Equals(canonicalParent, canonicalChild, StringComparison.OrdinalIgnoreCase) ||
            canonicalChild.StartsWith(
                canonicalParent + Path.DirectorySeparatorChar,
                StringComparison.OrdinalIgnoreCase);
    }

    private static void EnsureUpdaterRunsOutsideManagedCurrent(string currentDirectory)
    {
        var baseDirectory = Path.GetFullPath(AppContext.BaseDirectory);
        var currentPrefix = Path.GetFullPath(currentDirectory).TrimEnd(
            Path.DirectorySeparatorChar,
            Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (baseDirectory.StartsWith(currentPrefix, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                "Upgrade must run from trusted external media or a stable management directory, not InstallRoot/current.");
        }
    }

    private static void CopyDirectory(string source, string destination)
    {
        if (Directory.Exists(destination) || File.Exists(destination))
        {
            throw new IOException($"Staging destination already exists: {destination}");
        }
        Directory.CreateDirectory(destination);
        foreach (var directory in Directory.EnumerateDirectories(source, "*", SearchOption.AllDirectories))
        {
            Directory.CreateDirectory(Path.Combine(destination, Path.GetRelativePath(source, directory)));
        }
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(destination, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target, overwrite: false);
        }
    }

    private static async Task WriteUpgradeJournalAsync(string path, UpgradeJournal journal) =>
        await WriteTextDurablyAsync(path, JsonSerializer.Serialize(journal, UpgradeJsonOptions))
            .ConfigureAwait(false);

    private static async Task PauseAtUpgradeFaultPointAsync(UpgradeJournal journal)
    {
#if FT_FAULT_INJECTION
        var markerPath = Environment.GetEnvironmentVariable("DPS_FT_UPGRADE_PAUSE_MARKER");
        if (!string.IsNullOrWhiteSpace(markerPath))
        {
            await WriteTextDurablyAsync(
                Path.GetFullPath(markerPath),
                JsonSerializer.Serialize(new
                {
                    journal.OperationId,
                    journal.Phase,
                    journal.SourceReleaseId,
                    journal.TargetReleaseId,
                }, UpgradeJsonOptions)).ConfigureAwait(false);
            var releasePath = markerPath + ".release";
            var deadline = DateTimeOffset.UtcNow.AddMinutes(5);
            while (!File.Exists(releasePath) && DateTimeOffset.UtcNow < deadline)
            {
                await Task.Delay(100).ConfigureAwait(false);
            }
            if (!File.Exists(releasePath))
            {
                throw new TimeoutException("FT upgrade fault point was not released within five minutes.");
            }
        }
#else
        await Task.CompletedTask.ConfigureAwait(false);
#endif
    }

    private static async Task PauseAtRollbackFaultPointAsync(UpgradeJournal journal)
    {
#if FT_FAULT_INJECTION
        var markerPath = Environment.GetEnvironmentVariable("DPS_FT_ROLLBACK_PAUSE_MARKER");
        if (!string.IsNullOrWhiteSpace(markerPath))
        {
            await WriteTextDurablyAsync(
                markerPath,
                $"{journal.OperationId:D}|{journal.Phase}|{DateTimeOffset.UtcNow:O}").ConfigureAwait(false);
            await Task.Delay(Timeout.InfiniteTimeSpan).ConfigureAwait(false);
        }
#else
        await Task.CompletedTask.ConfigureAwait(false);
#endif
    }

    private static async Task WriteUpgradeReceiptAsync(string installRoot, UpgradeReceipt receipt)
    {
        await WriteUpgradeAuditAsync(installRoot, receipt).ConfigureAwait(false);
        await WriteTextDurablyAsync(
            Path.Combine(installRoot, LastUpgradeReceiptFileName),
            JsonSerializer.Serialize(receipt, UpgradeJsonOptions)).ConfigureAwait(false);
    }

    private static async Task DeleteMatchingLastUpgradeReceiptAsync(string installRoot, Guid operationId)
    {
        var path = Path.Combine(installRoot, LastUpgradeReceiptFileName);
        if (!File.Exists(path))
        {
            return;
        }
        var receipt = JsonSerializer.Deserialize<UpgradeReceipt>(
            await File.ReadAllTextAsync(path).ConfigureAwait(false),
            UpgradeJsonOptions);
        if (receipt is not null && receipt.OperationId == operationId)
        {
            File.Delete(path);
        }
    }

    private static async Task WriteUpgradeAuditAsync(string installRoot, UpgradeReceipt receipt)
    {
        var auditDirectory = Path.Combine(installRoot, UpgradeAuditDirectoryName);
        Directory.CreateDirectory(auditDirectory);
        await WriteTextDurablyAsync(
            Path.Combine(auditDirectory, $"{receipt.Operation}-{receipt.OperationId:N}.json"),
            JsonSerializer.Serialize(receipt, UpgradeJsonOptions)).ConfigureAwait(false);
    }

    private static UpgradeOptions? ParseUpgradeOptions(string[] args)
    {
        string? installRoot = null;
        string? dataRoot = null;
        string? packageRoot = null;
        string? trustedCertificatePath = null;
        string? currentTrustedCertificatePath = null;
        string? expectedProductId = null;
        string? expectedCurrentReleaseId = null;
        string? expectedTargetReleaseId = null;
        string? expectedContractVersion = null;
        string? recoveryOutput = null;
        string? createdBy = null;
        string? configurationPath = null;
        string? configurationVersion = null;
        for (var index = 0; index < args.Length; index++)
        {
            switch (args[index])
            {
                case "--install-root" when index + 1 < args.Length:
                    installRoot = args[++index];
                    break;
                case "--data-root" when index + 1 < args.Length:
                    dataRoot = args[++index];
                    break;
                case "--package" when index + 1 < args.Length:
                    packageRoot = args[++index];
                    break;
                case "--trusted-certificate" when index + 1 < args.Length:
                    trustedCertificatePath = args[++index];
                    break;
                case "--current-trusted-certificate" when index + 1 < args.Length:
                    currentTrustedCertificatePath = args[++index];
                    break;
                case "--expected-product-id" when index + 1 < args.Length:
                    expectedProductId = args[++index];
                    break;
                case "--expected-current-release-id" when index + 1 < args.Length:
                    expectedCurrentReleaseId = args[++index];
                    break;
                case "--expected-target-release-id" when index + 1 < args.Length:
                    expectedTargetReleaseId = args[++index];
                    break;
                case "--expected-contract-version" when index + 1 < args.Length:
                    expectedContractVersion = args[++index];
                    break;
                case "--recovery-output" when index + 1 < args.Length:
                    recoveryOutput = args[++index];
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
                    Console.Error.WriteLine($"Invalid upgrade option '{args[index]}'.");
                    PrintUsage();
                    return null;
            }
        }

        if (new[]
            {
                installRoot,
                dataRoot,
                packageRoot,
                trustedCertificatePath,
                currentTrustedCertificatePath,
                expectedProductId,
                expectedCurrentReleaseId,
                expectedTargetReleaseId,
                expectedContractVersion,
                recoveryOutput,
                createdBy,
                configurationPath,
                configurationVersion,
            }.Any(string.IsNullOrWhiteSpace))
        {
            Console.Error.WriteLine("All documented upgrade options are required.");
            PrintUsage();
            return null;
        }

        return new UpgradeOptions(
            installRoot!,
            dataRoot!,
            packageRoot!,
            trustedCertificatePath!,
            currentTrustedCertificatePath!,
            expectedProductId!,
            expectedCurrentReleaseId!,
            expectedTargetReleaseId!,
            expectedContractVersion!,
            recoveryOutput!,
            createdBy!,
            configurationPath!,
            configurationVersion!);
    }

    private static RollbackOptions? ParseRollbackOptions(string[] args)
    {
        string? installRoot = null;
        string? dataRoot = null;
        string? trustedCertificatePath = null;
        string? currentTrustedCertificatePath = null;
        string? expectedCurrentReleaseId = null;
        string? safetyOutput = null;
        string? createdBy = null;
        string? configurationPath = null;
        string? configurationVersion = null;
        for (var index = 0; index < args.Length; index++)
        {
            switch (args[index])
            {
                case "--install-root" when index + 1 < args.Length:
                    installRoot = args[++index];
                    break;
                case "--data-root" when index + 1 < args.Length:
                    dataRoot = args[++index];
                    break;
                case "--trusted-certificate" when index + 1 < args.Length:
                    trustedCertificatePath = args[++index];
                    break;
                case "--current-trusted-certificate" when index + 1 < args.Length:
                    currentTrustedCertificatePath = args[++index];
                    break;
                case "--expected-current-release-id" when index + 1 < args.Length:
                    expectedCurrentReleaseId = args[++index];
                    break;
                case "--safety-output" when index + 1 < args.Length:
                    safetyOutput = args[++index];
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
                    Console.Error.WriteLine($"Invalid rollback option '{args[index]}'.");
                    PrintUsage();
                    return null;
            }
        }
        if (new[]
            {
                installRoot,
                dataRoot,
                trustedCertificatePath,
                currentTrustedCertificatePath,
                expectedCurrentReleaseId,
                safetyOutput,
                createdBy,
                configurationPath,
                configurationVersion,
            }.Any(string.IsNullOrWhiteSpace))
        {
            Console.Error.WriteLine("All documented rollback options are required.");
            PrintUsage();
            return null;
        }
        return new RollbackOptions(
            installRoot!,
            dataRoot!,
            trustedCertificatePath!,
            currentTrustedCertificatePath!,
            expectedCurrentReleaseId!,
            safetyOutput!,
            createdBy!,
            configurationPath!,
            configurationVersion!);
    }

    private static RecoverUpgradeOptions? ParseRecoverUpgradeOptions(string[] args)
    {
        if (args.Length == 2 && string.Equals(args[0], "--data-root", StringComparison.Ordinal) &&
            !string.IsNullOrWhiteSpace(args[1]))
        {
            return new RecoverUpgradeOptions(args[1]);
        }
        Console.Error.WriteLine("recover-upgrade requires exactly --data-root <path>.");
        PrintUsage();
        return null;
    }

    private static readonly JsonSerializerOptions UpgradeJsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
    };

    internal sealed record UpgradeOptions(
        string InstallRoot,
        string DataRoot,
        string PackageRoot,
        string TrustedCertificatePath,
        string CurrentTrustedCertificatePath,
        string ExpectedProductId,
        string ExpectedCurrentReleaseId,
        string ExpectedTargetReleaseId,
        string ExpectedContractVersion,
        string RecoveryOutput,
        string CreatedBy,
        string ConfigurationPath,
        string ConfigurationVersion,
        bool RequireAuthenticode = true);

    internal sealed record RecoverUpgradeOptions(string DataRoot);

    internal sealed record RollbackOptions(
        string InstallRoot,
        string DataRoot,
        string SourceTrustedCertificatePath,
        string CurrentTrustedCertificatePath,
        string ExpectedCurrentReleaseId,
        string SafetyOutput,
        string CreatedBy,
        string ConfigurationPath,
        string ConfigurationVersion,
        bool RequireAuthenticode = true);

    internal sealed record UpgradeResult(
        Guid OperationId,
        string SourceReleaseId,
        string TargetReleaseId,
        string RecoveryBackupDirectory);

    private sealed record InstalledReleaseMetadata(
        string ProductId,
        string ReleaseId,
        string ContractVersion);

    private sealed record UpgradeJournal(
        Guid OperationId,
        string Phase,
        string InstallRoot,
        string DataRoot,
        string PackageRoot,
        string StagingDirectory,
        string CurrentDirectory,
        string PreviousReleaseDirectory,
        string FailedTargetDirectory,
        string RecoveryBackupDirectory,
        string ConfigurationPath,
        string SourceReleaseId,
        string TargetReleaseId,
        string SourceContractVersion,
        string TargetContractVersion,
        string ProductId,
        string CreatedBy,
        string PriorUpgradeReceiptPath,
        DateTimeOffset StartedAt,
        DateTimeOffset RecoveryBackupEpoch);

    private sealed record UpgradeReceipt(
        Guid OperationId,
        string Operation,
        string Status,
        string ProductId,
        string SourceReleaseId,
        string TargetReleaseId,
        string SourceContractVersion,
        string TargetContractVersion,
        string SourceSignerCertificateSha256,
        string TargetSignerCertificateSha256,
        string PreviousReleaseDirectory,
        string RecoveryBackupDirectory,
        string ConfigurationPath,
        string ConfigurationVersion,
        string CreatedBy,
        DateTimeOffset StartedAt,
        DateTimeOffset CompletedAt,
        string Detail);

    private sealed class InstallRootExclusiveLock : IDisposable
    {
        private readonly FileStream _stream;

        private InstallRootExclusiveLock(FileStream stream) => _stream = stream;

        public static InstallRootExclusiveLock Acquire(string installRoot)
        {
            Directory.CreateDirectory(installRoot);
            var path = Path.Combine(installRoot, InstallLockFileName);
            try
            {
                var stream = new FileStream(
                    path,
                    FileMode.OpenOrCreate,
                    FileAccess.ReadWrite,
                    FileShare.None,
                    1,
                    FileOptions.WriteThrough);
                stream.SetLength(0);
                using var writer = new StreamWriter(
                    stream,
                    System.Text.Encoding.UTF8,
                    bufferSize: 1024,
                    leaveOpen: true);
                writer.Write($"pid={Environment.ProcessId}; acquiredAt={DateTimeOffset.UtcNow:O}");
                writer.Flush();
                stream.Flush(flushToDisk: true);
                return new InstallRootExclusiveLock(stream);
            }
            catch (IOException exception)
            {
                throw new InstallRootLockUnavailableException(
                    $"InstallRoot '{installRoot}' is already in use by another upgrade process.",
                    exception);
            }
        }

        public void Dispose() => _stream.Dispose();
    }

    private sealed class InstallRootLockUnavailableException(string message, Exception innerException)
        : InvalidOperationException(message, innerException);
}
