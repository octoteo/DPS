extern alias DpsUpdater;

using System.Globalization;
using System.Security.Cryptography;
using System.Security.Cryptography.Pkcs;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using Domec.DPS.Persistence.SqlSugar;
using Domec.DPS.Persistence.SqlSugar.Backup;
using Microsoft.Data.Sqlite;
using UpdaterProgram = DpsUpdater::Domec.DPS.Updater.UpdaterProgram;
using UpgradePackageVerifier = DpsUpdater::Domec.DPS.Updater.UpgradePackageVerifier;

namespace Domec.DPS.Server.IntegrationTests;

[CollectionDefinition(CollectionName, DisableParallelization = true)]
public sealed class UpdaterConsoleTestGroup
{
    public const string CollectionName = "UpdaterConsole";
}

[Collection(UpdaterConsoleTestGroup.CollectionName)]
public sealed class UpdaterInitializationTests : IDisposable
{
    private static readonly SemaphoreSlim ConsoleGate = new(1, 1);
    private readonly string _directory = Path.Combine(
        Path.GetTempPath(),
        "Domec.DPS.Updater.Tests",
        Guid.NewGuid().ToString("N"));

    public UpdaterInitializationTests()
    {
        Directory.CreateDirectory(_directory);
    }

    [Fact]
    public async Task InitializeCreatesBothCurrentDatabasesForAnEmptyDataRoot()
    {
        var dataRoot = Path.Combine(_directory, "new-site");

        var result = await RunInitializeAsync(dataRoot);

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("must change the temporary password", result.StandardOutput);
        var dpsDatabase = Path.Combine(dataRoot, "production.db");
        var identityDatabase = Path.Combine(dataRoot, "identity.db");
        Assert.True(File.Exists(dpsDatabase));
        Assert.True(File.Exists(identityDatabase));
        Assert.Equal("0027", await ScalarAsync(
            dpsDatabase,
            "SELECT MAX(version) FROM schema_history;"));
        Assert.Equal("1", await ScalarAsync(
            identityDatabase,
            "SELECT COUNT(*) FROM users;"));
        Assert.Equal("wal", await ScalarAsync(identityDatabase, "PRAGMA journal_mode;"));
    }

    [Fact]
    public async Task ExistingSiteEvidenceIsRejectedBeforeAnySchemaMutation()
    {
        var dataRoot = Path.Combine(_directory, "existing-site");
        Directory.CreateDirectory(dataRoot);
        var dpsDatabase = Path.Combine(dataRoot, "dps.db");
        await using (var connection = new SqliteConnection($"Data Source={dpsDatabase}"))
        {
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = "CREATE TABLE existing_site_marker(value TEXT NOT NULL);";
            await command.ExecuteNonQueryAsync();
        }

        SqliteConnection.ClearAllPools();
        var hashBefore = await Sha256Async(dpsDatabase);
        var result = await RunInitializeAsync(dataRoot);

        Assert.Equal(3, result.ExitCode);
        Assert.Contains("already contains site data", result.StandardError);
        Assert.Equal(hashBefore, await Sha256Async(dpsDatabase));
        Assert.Equal("0", await ScalarAsync(
            dpsDatabase,
            "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'schema_history';"));
        Assert.False(File.Exists(Path.Combine(dataRoot, "identity.db")));
    }

    [Fact]
    public async Task CompetingDataRootLockRefusesInitializationWithoutCreatingDatabases()
    {
        var dataRoot = Path.Combine(_directory, "locked-site");
        using var heldLock = DataRootExclusiveLock.Acquire(dataRoot);

        var result = await RunInitializeAsync(dataRoot);

        Assert.Equal(3, result.ExitCode);
        Assert.Contains("already in use by another process", result.StandardError);
        Assert.False(File.Exists(Path.Combine(dataRoot, "production.db")));
        Assert.False(File.Exists(Path.Combine(dataRoot, "identity.db")));
    }

    [Fact]
    public async Task BackupCreatesVerifiedDualDatabaseSnapshotAndManifest()
    {
        var dataRoot = Path.Combine(_directory, "backup-site");
        Assert.Equal(0, (await RunInitializeAsync(dataRoot)).ExitCode);
        SqliteConnection.ClearAllPools();

        var configuration = Path.Combine(_directory, "site-configuration.json");
        await File.WriteAllTextAsync(configuration, "{\"site\":\"test-line\"}");
        var output = Path.Combine(_directory, "manual-backup");
        var result = await RunUpdaterAsync(
        [
            "backup",
            "--data-root",
            dataRoot,
            "--output",
            output,
            "--release-id",
            "test-release",
            "--created-by",
            "test-operator",
            "--configuration",
            configuration,
            "--configuration-version",
            "site-test-v1",
        ]);

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("DPS backup created", result.StandardOutput);
        var productionSnapshot = Path.Combine(output, "production.db");
        var identitySnapshot = Path.Combine(output, "identity.db");
        var configurationSnapshot = Path.Combine(output, "configuration", "site-configuration.json");
        Assert.True(File.Exists(productionSnapshot));
        Assert.True(File.Exists(identitySnapshot));
        Assert.True(File.Exists(configurationSnapshot));
        Assert.Equal("ok", await ScalarAsync(productionSnapshot, "PRAGMA integrity_check;"));
        Assert.Equal("ok", await ScalarAsync(identitySnapshot, "PRAGMA integrity_check;"));
        Assert.Equal("wal", await ScalarAsync(productionSnapshot, "PRAGMA journal_mode;"));
        Assert.Equal("wal", await ScalarAsync(identitySnapshot, "PRAGMA journal_mode;"));

        var manifest = BackupManifest.FromJson(await File.ReadAllTextAsync(
            Path.Combine(output, "backup-manifest.json")));
        Assert.Equal("test-release", manifest.ReleaseId);
        Assert.Equal("test-operator", manifest.CreatedBy);
        Assert.Equal("0027", manifest.DpsDbSchemaVersion);
        Assert.Equal("site-test-v1", manifest.ConfigurationVersion);
        Assert.Equal(await Sha256LowerAsync(productionSnapshot), manifest.DpsDbSha256);
        Assert.Equal(await Sha256LowerAsync(identitySnapshot), manifest.IdentityDbSha256);
        Assert.Equal(await Sha256LowerAsync(configurationSnapshot), manifest.ConfigurationSha256);

        var verification = await RunUpdaterAsync(
        [
            "verify-backup",
            "--backup",
            output,
            "--expected-release-id",
            "test-release",
        ]);
        Assert.Equal(0, verification.ExitCode);
        Assert.Contains("Backup verification passed", verification.StandardOutput);
    }

    [Fact]
    public async Task VerifyBackupRejectsReleaseMismatchAndTamperedDatabase()
    {
        var dataRoot = Path.Combine(_directory, "verify-backup-site");
        Assert.Equal(0, (await RunInitializeAsync(dataRoot)).ExitCode);
        SqliteConnection.ClearAllPools();
        var output = Path.Combine(_directory, "verify-backup");
        Assert.Equal(0, (await RunUpdaterAsync(
        [
            "backup",
            "--data-root",
            dataRoot,
            "--output",
            output,
            "--release-id",
            "test-release",
            "--created-by",
            "test-operator",
        ])).ExitCode);

        var wrongRelease = await RunUpdaterAsync(
        [
            "verify-backup",
            "--backup",
            output,
            "--expected-release-id",
            "different-release",
        ]);
        Assert.Equal(4, wrongRelease.ExitCode);
        Assert.Contains("ReleaseId mismatch", wrongRelease.StandardError);

        await using (var stream = new FileStream(
            Path.Combine(output, "production.db"),
            FileMode.Append,
            FileAccess.Write,
            FileShare.None))
        {
            await stream.WriteAsync(new byte[] { 0x44, 0x50, 0x53 });
        }

        var tampered = await RunUpdaterAsync(
        [
            "verify-backup",
            "--backup",
            output,
            "--expected-release-id",
            "test-release",
        ]);
        Assert.Equal(4, tampered.ExitCode);
        Assert.Contains("SHA256 mismatch", tampered.StandardError);
    }

    [Fact]
    public async Task BackupRefusesWhenServerOwnsTheDataRootLock()
    {
        var dataRoot = Path.Combine(_directory, "locked-backup-site");
        Assert.Equal(0, (await RunInitializeAsync(dataRoot)).ExitCode);
        SqliteConnection.ClearAllPools();
        var output = Path.Combine(_directory, "locked-backup");

        using var heldLock = DataRootExclusiveLock.Acquire(dataRoot);
        var result = await RunUpdaterAsync(
        [
            "backup",
            "--data-root",
            dataRoot,
            "--output",
            output,
            "--release-id",
            "test-release",
            "--created-by",
            "test-operator",
        ]);

        Assert.Equal(3, result.ExitCode);
        Assert.Contains("already in use by another process", result.StandardError);
        Assert.False(Directory.Exists(output));
    }

    [Fact]
    public async Task BackupNeverOverwritesAnExistingOutputDirectory()
    {
        var dataRoot = Path.Combine(_directory, "existing-output-site");
        Assert.Equal(0, (await RunInitializeAsync(dataRoot)).ExitCode);
        var output = Path.Combine(_directory, "existing-output");
        Directory.CreateDirectory(output);
        var marker = Path.Combine(output, "operator-owned.txt");
        await File.WriteAllTextAsync(marker, "preserve-me");

        var result = await RunUpdaterAsync(
        [
            "backup",
            "--data-root",
            dataRoot,
            "--output",
            output,
            "--release-id",
            "test-release",
            "--created-by",
            "test-operator",
        ]);

        Assert.Equal(3, result.ExitCode);
        Assert.Contains("already exists", result.StandardError);
        Assert.Equal("preserve-me", await File.ReadAllTextAsync(marker));
    }

    [Fact]
    public async Task RestoreReplacesBothDatabasesAndConfigurationAfterCreatingRecoveryBackup()
    {
        var dataRoot = Path.Combine(_directory, "restore-site");
        Assert.Equal(0, (await RunInitializeAsync(dataRoot)).ExitCode);
        SqliteConnection.ClearAllPools();
        var configuration = Path.Combine(_directory, "restore-site-configuration.json");
        await File.WriteAllTextAsync(configuration, "{\"revision\":1}");
        var backup = Path.Combine(_directory, "restore-source");
        Assert.Equal(0, (await RunUpdaterAsync(
        [
            "backup",
            "--data-root",
            dataRoot,
            "--output",
            backup,
            "--release-id",
            "test-release",
            "--created-by",
            "test-operator",
            "--configuration",
            configuration,
            "--configuration-version",
            "site-v1",
        ])).ExitCode);

        await ExecuteAsync(
            Path.Combine(dataRoot, "identity.db"),
            "UPDATE users SET DisplayName = 'Mutated Administrator';");
        await File.WriteAllTextAsync(configuration, "{\"revision\":2}");
        Assert.Equal(
            "Mutated Administrator",
            await ScalarAsync(Path.Combine(dataRoot, "identity.db"), "SELECT DisplayName FROM users LIMIT 1;"));

        var recovery = Path.Combine(_directory, "restore-recovery");
        var result = await RunUpdaterAsync(
        [
            "restore",
            "--data-root",
            dataRoot,
            "--backup",
            backup,
            "--expected-release-id",
            "test-release",
            "--recovery-output",
            recovery,
            "--created-by",
            "test-operator",
            "--configuration-target",
            configuration,
            "--current-configuration-version",
            "site-v2",
        ]);

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("DPS restore completed", result.StandardOutput);
        Assert.Contains("ServiceReady=True; OperationalReady=False", result.StandardOutput);
        Assert.Equal(
            "Site Administrator",
            await ScalarAsync(Path.Combine(dataRoot, "identity.db"), "SELECT DisplayName FROM users LIMIT 1;"));
        Assert.Equal("{\"revision\":1}", await File.ReadAllTextAsync(configuration));
        Assert.True(File.Exists(Path.Combine(recovery, "backup-manifest.json")));
        Assert.True(Directory.EnumerateFiles(recovery, "restore-*.json").Any());
        Assert.False(File.Exists(DataRootRecoveryGuard.GetRestoreJournalPath(dataRoot)));
    }

    [Fact]
    public void IncompleteRestoreJournalBlocksRuntimeStartupGuard()
    {
        var dataRoot = Path.Combine(_directory, "restore-journal-site");
        Directory.CreateDirectory(dataRoot);
        File.WriteAllText(DataRootRecoveryGuard.GetRestoreJournalPath(dataRoot), "{}");

        var exception = Assert.Throws<InvalidOperationException>(
            () => DataRootRecoveryGuard.ThrowIfRestoreIncomplete(dataRoot));

        Assert.Contains("incomplete restore journal", exception.Message);
        Assert.Contains("recover-restore", exception.Message);

        File.Delete(DataRootRecoveryGuard.GetRestoreJournalPath(dataRoot));
        File.WriteAllText(DataRootRecoveryGuard.GetUpgradeJournalPath(dataRoot), "{}");
        exception = Assert.Throws<InvalidOperationException>(
            () => DataRootRecoveryGuard.ThrowIfRestoreIncomplete(dataRoot));
        Assert.Contains("incomplete upgrade journal", exception.Message);
        Assert.Contains("recover-upgrade", exception.Message);
    }

    [Fact]
    public async Task RecoverRestoreUsesJournaledRecoveryBackupAfterInterruption()
    {
        var dataRoot = Path.Combine(_directory, "recover-restore-site");
        Assert.Equal(0, (await RunInitializeAsync(dataRoot)).ExitCode);
        SqliteConnection.ClearAllPools();
        var configuration = Path.Combine(_directory, "recover-restore-configuration.json");
        await File.WriteAllTextAsync(configuration, "{\"revision\":1}");
        var recovery = Path.Combine(_directory, "journaled-recovery");
        Assert.Equal(0, (await RunUpdaterAsync(
        [
            "backup",
            "--data-root",
            dataRoot,
            "--output",
            recovery,
            "--release-id",
            "test-release",
            "--created-by",
            "test-operator",
            "--configuration",
            configuration,
            "--configuration-version",
            "site-v1",
        ])).ExitCode);

        await ExecuteAsync(
            Path.Combine(dataRoot, "identity.db"),
            "UPDATE users SET DisplayName = 'Interrupted Restore';");
        await File.WriteAllTextAsync(configuration, "{\"revision\":999}");
        var now = DateTimeOffset.UtcNow;
        var journal = new
        {
            operationId = Guid.NewGuid(),
            phase = "IdentityDatabaseReplaced",
            dataRoot,
            backupDirectory = Path.Combine(_directory, "interrupted-source"),
            recoveryDirectory = recovery,
            expectedReleaseId = "test-release",
            configurationTarget = configuration,
            createdBy = "test-operator",
            startedAt = now,
            sourceBackupEpoch = now,
            recoveryBackupEpoch = now,
        };
        await File.WriteAllTextAsync(
            DataRootRecoveryGuard.GetRestoreJournalPath(dataRoot),
            JsonSerializer.Serialize(journal));

        var result = await RunUpdaterAsync(
        [
            "recover-restore",
            "--data-root",
            dataRoot,
        ]);

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("Interrupted restore recovered", result.StandardOutput);
        Assert.Contains("ServiceReady=True; OperationalReady=False", result.StandardOutput);
        Assert.Equal(
            "Site Administrator",
            await ScalarAsync(Path.Combine(dataRoot, "identity.db"), "SELECT DisplayName FROM users LIMIT 1;"));
        Assert.Equal("{\"revision\":1}", await File.ReadAllTextAsync(configuration));
        Assert.False(File.Exists(DataRootRecoveryGuard.GetRestoreJournalPath(dataRoot)));
    }

    [Fact]
    public async Task UpgradePackageVerificationAuthenticatesManifestIdentityAndCompatibility()
    {
        var package = Path.Combine(_directory, "signed-upgrade");
        using var certificate = CreateCodeSigningCertificate();
        var certificatePath = await CreateSignedUpgradePackageAsync(
            package,
            certificate,
            productId: "Domec.DPS",
            sourceReleaseId: "1.2.3",
            targetReleaseId: "1.3.0");

        var verification = await UpgradePackageVerifier.VerifyAsync(
            package,
            certificatePath,
            "Domec.DPS",
            "1.2.3",
            "1.3.0",
            "2.1.0",
            requireAuthenticode: false);

        Assert.Equal("Domec.DPS", verification.ProductId);
        Assert.Equal("1.2.3", verification.SourceReleaseId);
        Assert.Equal("1.3.0", verification.TargetReleaseId);
        Assert.True(verification.ManifestEntryCount >= 4);

        var embeddedTrustAnchor = Path.Combine(package, "untrusted-signer.cer");
        File.Copy(certificatePath, embeddedTrustAnchor);
        var embeddedTrust = await Assert.ThrowsAsync<InvalidDataException>(() =>
            UpgradePackageVerifier.VerifyAsync(
                package,
                embeddedTrustAnchor,
                "Domec.DPS",
                "1.2.3",
                "1.3.0",
                "2.1.0",
                requireAuthenticode: false));
        Assert.Contains("outside the untrusted package root", embeddedTrust.Message);
    }

    [Fact]
    public async Task UpgradePackageVerificationRejectsWrongProductIncompatibleSourceAndTampering()
    {
        using var certificate = CreateCodeSigningCertificate();
        var wrongProductPackage = Path.Combine(_directory, "wrong-product-upgrade");
        var certificatePath = await CreateSignedUpgradePackageAsync(
            wrongProductPackage,
            certificate,
            productId: "Different.Product",
            sourceReleaseId: "1.2.3",
            targetReleaseId: "1.3.0");

        var wrongProduct = await Assert.ThrowsAsync<InvalidDataException>(() =>
            UpgradePackageVerifier.VerifyAsync(
                wrongProductPackage,
                certificatePath,
                "Domec.DPS",
                "1.2.3",
                "1.3.0",
                "2.1.0",
                requireAuthenticode: false));
        Assert.Contains("productId mismatch", wrongProduct.Message);

        var incompatiblePackage = Path.Combine(_directory, "incompatible-upgrade");
        certificatePath = await CreateSignedUpgradePackageAsync(
            incompatiblePackage,
            certificate,
            productId: "Domec.DPS",
            sourceReleaseId: "1.2.3",
            targetReleaseId: "1.3.0");
        var incompatible = await Assert.ThrowsAsync<InvalidDataException>(() =>
            UpgradePackageVerifier.VerifyAsync(
                incompatiblePackage,
                certificatePath,
                "Domec.DPS",
                "1.2.2",
                "1.3.0",
                "2.1.0",
                requireAuthenticode: false));
        Assert.Contains("is not compatible", incompatible.Message);

        await File.AppendAllTextAsync(
            Path.Combine(incompatiblePackage, "server", "wwwroot", "index.html"),
            "tampered");
        var tampered = await Assert.ThrowsAsync<InvalidDataException>(() =>
            UpgradePackageVerifier.VerifyAsync(
                incompatiblePackage,
                certificatePath,
                "Domec.DPS",
                "1.2.3",
                "1.3.0",
                "2.1.0",
                requireAuthenticode: false));
        Assert.Contains("SHA256 mismatch", tampered.Message);
    }

    [Fact]
    public async Task UpgradePackageVerificationRejectsRewrittenManifestWithoutTrustedSignature()
    {
        var package = Path.Combine(_directory, "rewritten-manifest-upgrade");
        using var certificate = CreateCodeSigningCertificate();
        var certificatePath = await CreateSignedUpgradePackageAsync(
            package,
            certificate,
            productId: "Domec.DPS",
            sourceReleaseId: "1.2.3",
            targetReleaseId: "1.3.0");
        var metadata = Path.Combine(package, "release-metadata.json");
        await File.AppendAllTextAsync(metadata, " ");
        await WriteReleaseManifestAsync(package);

        var exception = await Assert.ThrowsAsync<InvalidDataException>(() =>
            UpgradePackageVerifier.VerifyAsync(
                package,
                certificatePath,
                "Domec.DPS",
                "1.2.3",
                "1.3.0",
                "2.1.0",
                requireAuthenticode: false));

        Assert.Contains("signature is invalid", exception.Message);
    }

    [Fact]
    public async Task ProgramUpgradeAtomicallySwitchesReleaseAfterBackupQuiescenceAndMigration()
    {
        var dataRoot = Path.Combine(_directory, "upgrade-site");
        Assert.Equal(0, (await RunInitializeAsync(dataRoot)).ExitCode);
        SqliteConnection.ClearAllPools();
        var configuration = Path.Combine(_directory, "upgrade-site-configuration.json");
        await File.WriteAllTextAsync(configuration, "{\"revision\":1}");

        using var certificate = CreateCodeSigningCertificate();
        var currentPackage = Path.Combine(_directory, "current-release-package");
        _ = await CreateSignedUpgradePackageAsync(
            currentPackage,
            certificate,
            "Domec.DPS",
            "1.1.0",
            "1.2.3");
        var targetPackage = Path.Combine(_directory, "target-release-package");
        var trustedCertificate = await CreateSignedUpgradePackageAsync(
            targetPackage,
            certificate,
            "Domec.DPS",
            "1.2.3",
            "1.3.0");
        var installRoot = Path.Combine(_directory, "program-install");
        CopyTestDirectory(currentPackage, Path.Combine(installRoot, "current"));
        var recovery = Path.Combine(_directory, "pre-upgrade-recovery");

        var result = await UpdaterProgram.ExecuteUpgradeAsync(new UpdaterProgram.UpgradeOptions(
            installRoot,
            dataRoot,
            targetPackage,
            trustedCertificate,
            trustedCertificate,
            "Domec.DPS",
            "1.2.3",
            "1.3.0",
            "2.1.0",
            recovery,
            "upgrade-test-operator",
            configuration,
            "site-v1",
            RequireAuthenticode: false));

        Assert.Equal("1.2.3", result.SourceReleaseId);
        Assert.Equal("1.3.0", result.TargetReleaseId);
        using var installedMetadata = JsonDocument.Parse(await File.ReadAllTextAsync(
            Path.Combine(installRoot, "current", "release-metadata.json")));
        Assert.Equal("1.3.0", installedMetadata.RootElement.GetProperty("releaseId").GetString());
        Assert.True(File.Exists(Path.Combine(recovery, "production.db")));
        Assert.True(File.Exists(Path.Combine(recovery, "identity.db")));
        Assert.True(File.Exists(Path.Combine(installRoot, "last-upgrade.json")));
        Assert.False(File.Exists(DataRootRecoveryGuard.GetUpgradeJournalPath(dataRoot)));
        var previousMetadataPath = Directory.EnumerateFiles(
                Path.Combine(installRoot, "rollback"),
                "release-metadata.json",
                SearchOption.AllDirectories)
            .Single();
        using var previousMetadata = JsonDocument.Parse(await File.ReadAllTextAsync(previousMetadataPath));
        Assert.Equal("1.2.3", previousMetadata.RootElement.GetProperty("releaseId").GetString());
        Assert.Equal("{\"revision\":1}", await File.ReadAllTextAsync(configuration));

        await ExecuteAsync(
            Path.Combine(dataRoot, "identity.db"),
            "UPDATE users SET DisplayName = 'Post Upgrade Mutation';");
        await File.WriteAllTextAsync(configuration, "{\"revision\":2}");
        var safetyBackup = Path.Combine(_directory, "pre-rollback-safety");
        var rollback = await UpdaterProgram.ExecuteRollbackAsync(new UpdaterProgram.RollbackOptions(
            installRoot,
            dataRoot,
            trustedCertificate,
            trustedCertificate,
            "1.3.0",
            safetyBackup,
            "rollback-test-operator",
            configuration,
            "site-v2",
            RequireAuthenticode: false));

        Assert.Equal("1.3.0", rollback.SourceReleaseId);
        Assert.Equal("1.2.3", rollback.TargetReleaseId);
        using var rolledBackMetadata = JsonDocument.Parse(await File.ReadAllTextAsync(
            Path.Combine(installRoot, "current", "release-metadata.json")));
        Assert.Equal("1.2.3", rolledBackMetadata.RootElement.GetProperty("releaseId").GetString());
        Assert.Equal(
            "Site Administrator",
            await ScalarAsync(Path.Combine(dataRoot, "identity.db"), "SELECT DisplayName FROM users LIMIT 1;"));
        Assert.Equal("{\"revision\":1}", await File.ReadAllTextAsync(configuration));
        Assert.Equal(
            "Post Upgrade Mutation",
            await ScalarAsync(Path.Combine(safetyBackup, "identity.db"), "SELECT DisplayName FROM users LIMIT 1;"));
        Assert.False(File.Exists(Path.Combine(installRoot, "last-upgrade.json")));
        Assert.False(File.Exists(DataRootRecoveryGuard.GetUpgradeJournalPath(dataRoot)));
    }

    [Fact]
    public async Task ProgramUpgradeRefusesUndrainedRuntimeWorkBeforeBackupOrProgramMutation()
    {
        var dataRoot = Path.Combine(_directory, "upgrade-busy-site");
        Assert.Equal(0, (await RunInitializeAsync(dataRoot)).ExitCode);
        SqliteConnection.ClearAllPools();
        await ExecuteAsync(
            Path.Combine(dataRoot, "production.db"),
            """
            INSERT INTO command_records (
                command_id, command_type, payload_json, payload_hash, actor_user_id,
                correlation_id, reason, expected_version, status, version, created_at, updated_at)
            VALUES (
                '11111111-1111-1111-1111-111111111111', 'Test.Active', '{}', 'hash',
                'actor', 'correlation', NULL, NULL, 'Accepted', 1,
                '2026-09-02T00:00:00Z', '2026-09-02T00:00:00Z');
            """);
        var configuration = Path.Combine(_directory, "upgrade-busy-configuration.json");
        await File.WriteAllTextAsync(configuration, "{}");
        using var certificate = CreateCodeSigningCertificate();
        var currentPackage = Path.Combine(_directory, "busy-current-package");
        _ = await CreateSignedUpgradePackageAsync(
            currentPackage,
            certificate,
            "Domec.DPS",
            "1.1.0",
            "1.2.3");
        var targetPackage = Path.Combine(_directory, "busy-target-package");
        var trustedCertificate = await CreateSignedUpgradePackageAsync(
            targetPackage,
            certificate,
            "Domec.DPS",
            "1.2.3",
            "1.3.0");
        var installRoot = Path.Combine(_directory, "busy-program-install");
        CopyTestDirectory(currentPackage, Path.Combine(installRoot, "current"));
        var recovery = Path.Combine(_directory, "busy-pre-upgrade-recovery");

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            UpdaterProgram.ExecuteUpgradeAsync(new UpdaterProgram.UpgradeOptions(
                installRoot,
                dataRoot,
                targetPackage,
                trustedCertificate,
                trustedCertificate,
                "Domec.DPS",
                "1.2.3",
                "1.3.0",
                "2.1.0",
                recovery,
                "upgrade-test-operator",
                configuration,
                "site-v1",
                RequireAuthenticode: false)));

        Assert.Contains("active commands=1", exception.Message);
        Assert.False(Directory.Exists(recovery));
        using var metadata = JsonDocument.Parse(await File.ReadAllTextAsync(
            Path.Combine(installRoot, "current", "release-metadata.json")));
        Assert.Equal("1.2.3", metadata.RootElement.GetProperty("releaseId").GetString());
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    private static async Task<UpdaterResult> RunInitializeAsync(string dataRoot)
        => await RunUpdaterAsync(
        [
            "initialize",
            "--data-root",
            dataRoot,
            "--user",
            "site-admin",
            "--display-name",
            "Site Administrator",
            "--password-stdin",
        ], "Temporary-Admin-Passw0rd!" + Environment.NewLine);

    private static async Task<UpdaterResult> RunUpdaterAsync(string[] args, string standardInput = "")
    {
        await ConsoleGate.WaitAsync();
        var originalIn = Console.In;
        var originalOut = Console.Out;
        var originalError = Console.Error;
        using var output = new StringWriter(CultureInfo.InvariantCulture);
        using var error = new StringWriter(CultureInfo.InvariantCulture);
        try
        {
            Console.SetIn(new StringReader(standardInput));
            Console.SetOut(output);
            Console.SetError(error);
            var exitCode = await UpdaterProgram.RunAsync(args);
            return new UpdaterResult(exitCode, output.ToString(), error.ToString());
        }
        finally
        {
            Console.SetIn(originalIn);
            Console.SetOut(originalOut);
            Console.SetError(originalError);
            ConsoleGate.Release();
        }
    }

    private static X509Certificate2 CreateCodeSigningCertificate()
    {
        using var rsa = RSA.Create(3072);
        var request = new CertificateRequest(
            "CN=DPS Upgrade Package Test",
            rsa,
            HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1);
        var usages = new OidCollection
        {
            new("1.3.6.1.5.5.7.3.3"),
        };
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(usages, critical: true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(
            X509KeyUsageFlags.DigitalSignature,
            critical: true));
        return request.CreateSelfSigned(
            DateTimeOffset.UtcNow.AddMinutes(-1),
            DateTimeOffset.UtcNow.AddDays(1));
    }

    private static async Task<string> CreateSignedUpgradePackageAsync(
        string package,
        X509Certificate2 certificate,
        string productId,
        string sourceReleaseId,
        string targetReleaseId)
    {
        var wwwroot = Path.Combine(package, "server", "wwwroot");
        Directory.CreateDirectory(wwwroot);
        await File.WriteAllTextAsync(Path.Combine(wwwroot, "index.html"), "<!doctype html>");
        await File.WriteAllTextAsync(
            Path.Combine(wwwroot, "release-manifest.json"),
            JsonSerializer.Serialize(new
            {
                releaseId = targetReleaseId,
                contractVersion = "2.1.0",
                artifactClass = "ProductionCandidate",
            }));
        await File.WriteAllTextAsync(
            Path.Combine(package, "server", "appsettings.json"),
            JsonSerializer.Serialize(new
            {
                Release = new
                {
                    ServerReleaseId = targetReleaseId,
                    HmiReleaseId = targetReleaseId,
                    ApiContractVersion = "2.1.0",
                    RealtimeContractVersion = "2.1.0",
                },
            }));
        await File.WriteAllTextAsync(
            Path.Combine(package, "release-metadata.json"),
            JsonSerializer.Serialize(new
            {
                schemaVersion = "2.0.0",
                productId,
                releaseId = targetReleaseId,
                contractVersion = "2.1.0",
                productionCandidate = true,
                artifactClass = "ProductionCandidate",
                sourceCommit = new string('a', 40),
                compatibleSourceReleaseIds = new[] { sourceReleaseId },
            }));
        await WriteReleaseManifestAsync(package);

        var manifestPath = Path.Combine(package, "release-manifest.sha256");
        var signedCms = new SignedCms(
            new ContentInfo(await File.ReadAllBytesAsync(manifestPath)),
            detached: true);
        signedCms.ComputeSignature(new CmsSigner(certificate)
        {
            IncludeOption = X509IncludeOption.EndCertOnly,
        });
        await File.WriteAllBytesAsync(Path.Combine(package, "release-manifest.p7s"), signedCms.Encode());

        var certificatePath = Path.Combine(package + "-trust", "release-signer.cer");
        Directory.CreateDirectory(Path.GetDirectoryName(certificatePath)!);
        await File.WriteAllBytesAsync(certificatePath, certificate.Export(X509ContentType.Cert));
        return certificatePath;
    }

    private static async Task WriteReleaseManifestAsync(string package)
    {
        var manifest = Path.Combine(package, "release-manifest.sha256");
        var signature = Path.Combine(package, "release-manifest.p7s");
        var lines = new List<string>();
        foreach (var file in Directory.EnumerateFiles(package, "*", SearchOption.AllDirectories)
                     .Where(path => !string.Equals(path, manifest, StringComparison.OrdinalIgnoreCase) &&
                         !string.Equals(path, signature, StringComparison.OrdinalIgnoreCase))
                     .OrderBy(path => path, StringComparer.OrdinalIgnoreCase))
        {
            var relative = Path.GetRelativePath(package, file).Replace('\\', '/');
            lines.Add($"{await Sha256LowerAsync(file)}  {relative}");
        }

        await File.WriteAllLinesAsync(manifest, lines, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

    private static void CopyTestDirectory(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (var directory in Directory.EnumerateDirectories(source, "*", SearchOption.AllDirectories))
        {
            Directory.CreateDirectory(Path.Combine(destination, Path.GetRelativePath(source, directory)));
        }
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(destination, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }
    }

    private static async Task<string?> ScalarAsync(string databasePath, string sql)
    {
        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Pooling = false,
        }.ToString();
        await using var connection = new SqliteConnection(connectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToString(await command.ExecuteScalarAsync(), CultureInfo.InvariantCulture);
    }

    private static async Task ExecuteAsync(string databasePath, string sql)
    {
        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Pooling = false,
        }.ToString();
        await using var connection = new SqliteConnection(connectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<string> Sha256Async(string path) =>
        Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(path)));

    private static async Task<string> Sha256LowerAsync(string path) =>
        (await Sha256Async(path)).ToLowerInvariant();

    private sealed record UpdaterResult(int ExitCode, string StandardOutput, string StandardError);
}
