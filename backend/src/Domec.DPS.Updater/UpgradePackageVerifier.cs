using System.Diagnostics;
using System.Security.Cryptography;
using System.Security.Cryptography.Pkcs;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;

namespace Domec.DPS.Updater;

public sealed record UpgradePackageVerification(
    string ProductId,
    string SourceReleaseId,
    string TargetReleaseId,
    string ContractVersion,
    string SignerCertificateSha256,
    int ManifestEntryCount);

public static class UpgradePackageVerifier
{
    public const string MetadataFileName = "release-metadata.json";
    public const string ManifestFileName = "release-manifest.sha256";
    public const string ManifestSignatureFileName = "release-manifest.p7s";
    public const string MetadataSchemaVersion = "2.0.0";

    private static readonly string[] AuthenticodeTargets =
    [
        "server/Domec.DPS.Server.exe",
        "server/Domec.DPS.Server.dll",
        "tools/updater/Domec.DPS.Updater.exe",
        "tools/kiosk-launcher/Domec.DPS.KioskLauncher.exe",
    ];

    public static async Task<UpgradePackageVerification> VerifyAsync(
        string packageRoot,
        string trustedCertificatePath,
        string expectedProductId,
        string currentReleaseId,
        string expectedTargetReleaseId,
        string expectedContractVersion,
        bool requireAuthenticode = true,
        bool requireSourceCompatibility = true,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(packageRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(trustedCertificatePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(expectedProductId);
        ArgumentException.ThrowIfNullOrWhiteSpace(currentReleaseId);
        ArgumentException.ThrowIfNullOrWhiteSpace(expectedTargetReleaseId);
        ArgumentException.ThrowIfNullOrWhiteSpace(expectedContractVersion);

        var canonicalRoot = Path.GetFullPath(packageRoot).TrimEnd(
            Path.DirectorySeparatorChar,
            Path.AltDirectorySeparatorChar);
        if (!Directory.Exists(canonicalRoot))
        {
            throw new DirectoryNotFoundException($"Upgrade package '{canonicalRoot}' does not exist.");
        }

        var canonicalTrustedCertificatePath = Path.GetFullPath(trustedCertificatePath);
        if (canonicalTrustedCertificatePath.StartsWith(
                canonicalRoot + Path.DirectorySeparatorChar,
                StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException(
                "Trusted package signing certificate must be provisioned outside the untrusted package root.");
        }

        foreach (var path in Directory.EnumerateFileSystemEntries(
                     canonicalRoot,
                     "*",
                     SearchOption.AllDirectories))
        {
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            {
                throw new InvalidDataException($"Upgrade package contains a forbidden reparse point: {path}");
            }
        }

        var metadataPath = Path.Combine(canonicalRoot, MetadataFileName);
        var manifestPath = Path.Combine(canonicalRoot, ManifestFileName);
        var signaturePath = Path.Combine(canonicalRoot, ManifestSignatureFileName);
        RequireFile(metadataPath, MetadataFileName);
        RequireFile(manifestPath, ManifestFileName);
        RequireFile(signaturePath, ManifestSignatureFileName);
        RequireFile(canonicalTrustedCertificatePath, "trusted manifest signing certificate");

        var trustedCertificate = X509CertificateLoader.LoadCertificateFromFile(
            canonicalTrustedCertificatePath);
        using (trustedCertificate)
        {
            ValidateCodeSigningCertificate(trustedCertificate);
            var signerCertificateSha256 = await VerifyDetachedManifestSignatureAsync(
                manifestPath,
                signaturePath,
                trustedCertificate,
                cancellationToken).ConfigureAwait(false);
            var manifestEntries = await VerifyManifestInventoryAsync(
                canonicalRoot,
                manifestPath,
                cancellationToken).ConfigureAwait(false);
            var metadata = await ReadAndValidateMetadataAsync(
                metadataPath,
                expectedProductId,
                currentReleaseId,
                expectedTargetReleaseId,
                expectedContractVersion,
                requireSourceCompatibility,
                cancellationToken).ConfigureAwait(false);

            await VerifyReleaseIdentityAsync(
                canonicalRoot,
                metadata.TargetReleaseId,
                metadata.ContractVersion,
                cancellationToken).ConfigureAwait(false);

            if (requireAuthenticode)
            {
                if (!OperatingSystem.IsWindows())
                {
                    throw new PlatformNotSupportedException(
                        "Production upgrade package Authenticode verification requires Windows.");
                }

                foreach (var relativePath in AuthenticodeTargets)
                {
                    var target = ResolveSafeChildPath(canonicalRoot, relativePath);
                    RequireFile(target, relativePath);
                    await VerifyAuthenticodeAsync(
                        target,
                        signerCertificateSha256,
                        cancellationToken).ConfigureAwait(false);
                }
            }

            return new UpgradePackageVerification(
                metadata.ProductId,
                currentReleaseId,
                metadata.TargetReleaseId,
                metadata.ContractVersion,
                signerCertificateSha256,
                manifestEntries);
        }
    }

    private static async Task<string> VerifyDetachedManifestSignatureAsync(
        string manifestPath,
        string signaturePath,
        X509Certificate2 trustedCertificate,
        CancellationToken cancellationToken)
    {
        var manifest = await File.ReadAllBytesAsync(manifestPath, cancellationToken).ConfigureAwait(false);
        var signature = await File.ReadAllBytesAsync(signaturePath, cancellationToken).ConfigureAwait(false);
        var signedCms = new SignedCms(new ContentInfo(manifest), detached: true);
        try
        {
            signedCms.Decode(signature);
            signedCms.CheckSignature(verifySignatureOnly: true);
        }
        catch (CryptographicException exception)
        {
            throw new InvalidDataException("Detached release manifest signature is invalid.", exception);
        }

        if (signedCms.SignerInfos.Count != 1)
        {
            throw new InvalidDataException("Release manifest must contain exactly one identifiable signer.");
        }

        if (!string.Equals(
                signedCms.SignerInfos[0].DigestAlgorithm.Value,
                "2.16.840.1.101.3.4.2.1",
                StringComparison.Ordinal))
        {
            throw new InvalidDataException("Release manifest signature must use SHA-256.");
        }

        using var signerCertificate = signedCms.SignerInfos[0].Certificate;
        if (signerCertificate is null)
        {
            throw new InvalidDataException("Release manifest signer certificate is missing.");
        }
        var trustedSha256 = CertificateSha256(trustedCertificate);
        var signerSha256 = CertificateSha256(signerCertificate);
        if (!string.Equals(trustedSha256, signerSha256, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException(
                $"Release manifest signer mismatch: trusted SHA256 '{trustedSha256}', signer '{signerSha256}'.");
        }

        return signerSha256;
    }

    private static async Task<int> VerifyManifestInventoryAsync(
        string root,
        string manifestPath,
        CancellationToken cancellationToken)
    {
        var entries = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in await File.ReadAllLinesAsync(manifestPath, cancellationToken).ConfigureAwait(false))
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            if (line.Length < 67 || line[64] != ' ' || line[65] != ' ')
            {
                throw new InvalidDataException($"Invalid release manifest line: {line}");
            }

            var hash = line[..64];
            if (hash.Any(character => !Uri.IsHexDigit(character)) ||
                !string.Equals(hash, hash.ToLowerInvariant(), StringComparison.Ordinal))
            {
                throw new InvalidDataException($"Invalid release manifest SHA256: {hash}");
            }

            var relativePath = line[66..];
            if (relativePath.Contains('\\', StringComparison.Ordinal) ||
                IsManifestControlFile(relativePath))
            {
                throw new InvalidDataException($"Invalid release manifest path: {relativePath}");
            }

            _ = ResolveSafeChildPath(root, relativePath);
            if (!entries.TryAdd(relativePath, hash))
            {
                throw new InvalidDataException($"Duplicate release manifest path: {relativePath}");
            }
        }

        var actualFiles = Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .Where(path => !IsManifestControlFile(Path.GetRelativePath(root, path).Replace('\\', '/')))
            .ToArray();
        if (entries.Count != actualFiles.Length)
        {
            throw new InvalidDataException(
                $"Release manifest contains {entries.Count} entries, but package contains " +
                $"{actualFiles.Length} payload files.");
        }

        foreach (var path in actualFiles)
        {
            var relativePath = Path.GetRelativePath(root, path).Replace('\\', '/');
            if (!entries.TryGetValue(relativePath, out var expectedHash))
            {
                throw new InvalidDataException($"Release file is not covered by manifest: {relativePath}");
            }

            var observedHash = await ComputeSha256Async(path, cancellationToken).ConfigureAwait(false);
            if (!string.Equals(expectedHash, observedHash, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException($"Release manifest SHA256 mismatch: {relativePath}");
            }
        }

        return entries.Count;
    }

    private static async Task<ReleaseMetadata> ReadAndValidateMetadataAsync(
        string metadataPath,
        string expectedProductId,
        string currentReleaseId,
        string expectedTargetReleaseId,
        string expectedContractVersion,
        bool requireSourceCompatibility,
        CancellationToken cancellationToken)
    {
        await using var stream = File.OpenRead(metadataPath);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        var root = document.RootElement;
        RequireJsonString(root, "schemaVersion", MetadataSchemaVersion);
        var productId = RequireJsonString(root, "productId", expectedProductId);
        var targetReleaseId = RequireJsonString(root, "releaseId", expectedTargetReleaseId);
        var contractVersion = RequireJsonString(root, "contractVersion", expectedContractVersion);
        RequireJsonString(root, "artifactClass", "ProductionCandidate");
        if (!root.TryGetProperty("productionCandidate", out var productionCandidate) ||
            productionCandidate.ValueKind is not JsonValueKind.True)
        {
            throw new InvalidDataException("Upgrade package must be a ProductionCandidate artifact.");
        }

        var sourceCommit = RequireJsonString(root, "sourceCommit");
        if (sourceCommit.Length != 40 || sourceCommit.Any(character =>
                character is not (>= '0' and <= '9') and not (>= 'a' and <= 'f')))
        {
            throw new InvalidDataException("Release metadata sourceCommit must be a lowercase full Git SHA.");
        }

        if (requireSourceCompatibility &&
            string.Equals(currentReleaseId, targetReleaseId, StringComparison.Ordinal))
        {
            throw new InvalidDataException("Target ReleaseId must differ from the installed ReleaseId.");
        }

        if (!root.TryGetProperty("compatibleSourceReleaseIds", out var compatibleSources) ||
            compatibleSources.ValueKind is not JsonValueKind.Array)
        {
            throw new InvalidDataException("Release metadata is missing compatibleSourceReleaseIds.");
        }

        var sourceIds = compatibleSources.EnumerateArray()
            .Select(item => item.ValueKind is JsonValueKind.String ? item.GetString() : null)
            .ToArray();
        if (sourceIds.Length == 0 || sourceIds.Any(string.IsNullOrWhiteSpace) ||
            sourceIds.Distinct(StringComparer.Ordinal).Count() != sourceIds.Length)
        {
            throw new InvalidDataException(
                "compatibleSourceReleaseIds must be a non-empty array of unique ReleaseId values.");
        }

        if (requireSourceCompatibility &&
            !sourceIds.Contains(currentReleaseId, StringComparer.Ordinal))
        {
            throw new InvalidDataException(
                $"Installed ReleaseId '{currentReleaseId}' is not compatible with target '{targetReleaseId}'.");
        }

        return new ReleaseMetadata(productId, targetReleaseId, contractVersion);
    }

    private static async Task VerifyReleaseIdentityAsync(
        string root,
        string releaseId,
        string contractVersion,
        CancellationToken cancellationToken)
    {
        var hmiManifestPath = Path.Combine(root, "server", "wwwroot", "release-manifest.json");
        var settingsPath = Path.Combine(root, "server", "appsettings.json");
        RequireFile(hmiManifestPath, "HMI release-manifest.json");
        RequireFile(settingsPath, "Server appsettings.json");

        await using (var stream = File.OpenRead(hmiManifestPath))
        using (var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken)
            .ConfigureAwait(false))
        {
            RequireJsonString(document.RootElement, "releaseId", releaseId);
            RequireJsonString(document.RootElement, "contractVersion", contractVersion);
            RequireJsonString(document.RootElement, "artifactClass", "ProductionCandidate");
        }

        await using (var stream = File.OpenRead(settingsPath))
        using (var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken)
            .ConfigureAwait(false))
        {
            if (!document.RootElement.TryGetProperty("Release", out var release))
            {
                throw new InvalidDataException("Server appsettings.json is missing Release settings.");
            }

            RequireJsonString(release, "ServerReleaseId", releaseId);
            RequireJsonString(release, "HmiReleaseId", releaseId);
            RequireJsonString(release, "ApiContractVersion", contractVersion);
            RequireJsonString(release, "RealtimeContractVersion", contractVersion);
        }
    }

    private static async Task VerifyAuthenticodeAsync(
        string path,
        string expectedCertificateSha256,
        CancellationToken cancellationToken)
    {
        const string verificationScript = "& { param($Path,$Expected) " +
            "$s=Get-AuthenticodeSignature -LiteralPath $Path; " +
            "if($s.Status -ne 'Valid'){ throw ('Authenticode status is '+$s.Status) }; " +
            "$sha=[System.Security.Cryptography.SHA256]::Create(); " +
            "try{$actual=([BitConverter]::ToString($sha.ComputeHash($s.SignerCertificate.RawData))).Replace('-','').ToLowerInvariant()}finally{$sha.Dispose()}; " +
            "if($actual -ne $Expected){throw ('Authenticode signer SHA256 mismatch: '+$actual)} }";
        var startInfo = new ProcessStartInfo
        {
            FileName = "powershell.exe",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        startInfo.ArgumentList.Add("-NoLogo");
        startInfo.ArgumentList.Add("-NoProfile");
        startInfo.ArgumentList.Add("-NonInteractive");
        startInfo.ArgumentList.Add("-Command");
        startInfo.ArgumentList.Add(verificationScript);
        startInfo.ArgumentList.Add(path);
        startInfo.ArgumentList.Add(expectedCertificateSha256.ToLowerInvariant());

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Unable to start Authenticode verification process.");
        var standardError = process.StandardError.ReadToEndAsync(cancellationToken);
        await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        var error = await standardError.ConfigureAwait(false);
        if (process.ExitCode != 0)
        {
            throw new InvalidDataException(
                $"Authenticode verification failed for '{path}': {error.Trim()}");
        }
    }

    private static void ValidateCodeSigningCertificate(X509Certificate2 certificate)
    {
        var now = DateTimeOffset.UtcNow;
        if (now < certificate.NotBefore || now > certificate.NotAfter)
        {
            throw new InvalidDataException("Trusted package signing certificate is not currently valid.");
        }

        var hasCodeSigningEku = certificate.Extensions
            .OfType<X509EnhancedKeyUsageExtension>()
            .SelectMany(extension => extension.EnhancedKeyUsages.Cast<Oid>())
            .Any(oid => string.Equals(oid.Value, "1.3.6.1.5.5.7.3.3", StringComparison.Ordinal));
        if (!hasCodeSigningEku)
        {
            throw new InvalidDataException("Trusted package signing certificate lacks the Code Signing EKU.");
        }

        using var rsa = certificate.GetRSAPublicKey();
        using var ecdsa = certificate.GetECDsaPublicKey();
        if ((rsa is null || rsa.KeySize < 3072) && (ecdsa is null || ecdsa.KeySize < 256))
        {
            throw new InvalidDataException(
                "Trusted package signing certificate must use RSA-3072 or ECDSA P-256 (or stronger)."
            );
        }

        var keyUsage = certificate.Extensions.OfType<X509KeyUsageExtension>().SingleOrDefault();
        if (keyUsage is not null &&
            (keyUsage.KeyUsages & X509KeyUsageFlags.DigitalSignature) == 0)
        {
            throw new InvalidDataException(
                "Trusted package signing certificate does not permit digital signatures.");
        }
    }

    private static string RequireJsonString(JsonElement parent, string propertyName, string? expected = null)
    {
        if (!parent.TryGetProperty(propertyName, out var property) ||
            property.ValueKind is not JsonValueKind.String ||
            string.IsNullOrWhiteSpace(property.GetString()))
        {
            throw new InvalidDataException($"Release metadata is missing string property '{propertyName}'.");
        }

        var actual = property.GetString()!;
        if (expected is not null && !string.Equals(actual, expected, StringComparison.Ordinal))
        {
            throw new InvalidDataException(
                $"{propertyName} mismatch: expected '{expected}', found '{actual}'.");
        }

        return actual;
    }

    private static string ResolveSafeChildPath(string root, string relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath) || Path.IsPathRooted(relativePath))
        {
            throw new InvalidDataException($"Manifest path must be relative: {relativePath}");
        }

        var rootPrefix = root + Path.DirectorySeparatorChar;
        var candidate = Path.GetFullPath(Path.Combine(
            root,
            relativePath.Replace('/', Path.DirectorySeparatorChar)));
        if (!candidate.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException($"Manifest path escapes package root: {relativePath}");
        }

        return candidate;
    }

    private static bool IsManifestControlFile(string relativePath) =>
        string.Equals(relativePath, ManifestFileName, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(relativePath, ManifestSignatureFileName, StringComparison.OrdinalIgnoreCase);

    private static void RequireFile(string path, string description)
    {
        if (!File.Exists(path))
        {
            throw new FileNotFoundException($"Required {description} is missing.", path);
        }
    }

    private static string CertificateSha256(X509Certificate2 certificate) =>
        Convert.ToHexString(SHA256.HashData(certificate.RawData)).ToLowerInvariant();

    private static async Task<string> ComputeSha256Async(
        string path,
        CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            81920,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        return Convert.ToHexString(await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false))
            .ToLowerInvariant();
    }

    private sealed record ReleaseMetadata(string ProductId, string TargetReleaseId, string ContractVersion);
}
