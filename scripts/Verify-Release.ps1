#requires -Version 5.1

[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string]$ReleaseRoot,

    [Parameter(Mandatory)]
    [ValidatePattern('^[0-9A-Za-z][0-9A-Za-z._-]{2,63}$')]
    [string]$ExpectedReleaseId,

    [Parameter(Mandatory)]
    [ValidatePattern('^\d+\.\d+\.\d+(?:[-+][0-9A-Za-z.-]+)?$')]
    [string]$ExpectedContractVersion,

    [Parameter()]
    [string]$FrontendDist,

    [Parameter()]
    [string]$ExpectedProductId = 'Domec.DPS',

    [Parameter()]
    [string]$TrustedCertificatePath,

    [Parameter()]
    [switch]$EngineeringSmoke
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

if ($EngineeringSmoke) {
    if ($ExpectedReleaseId -notmatch '(?i)(?:^|[-._])(engineering|smoke)(?:$|[-._])') {
        throw 'Engineering smoke verification requires a ReleaseId containing an engineering or smoke token.'
    }
    if ($ExpectedContractVersion -notmatch '(?i)(draft|candidate)') {
        # 仓库的草稿契约规范命名为 2.1.0-candidate（contract-manifest.json status=draft）。
        throw 'Engineering smoke verification must preserve the draft ContractVersion (draft/candidate token).'
    }

    $expectedArtifactClass = 'Development'
    $expectedProductionCandidate = $false
}
else {
    if ($ExpectedReleaseId -notmatch '^\d+\.\d+\.\d+(?:-(?:rc|candidate)\.\d+)?(?:\+[0-9A-Za-z.-]+)?$') {
        throw 'Production Candidate verification requires a SemVer release or explicit rc/candidate sequence.'
    }
    if ($ExpectedContractVersion -match '(?i)draft') {
        throw 'Production Candidate verification rejects a draft ContractVersion.'
    }

    $expectedArtifactClass = 'ProductionCandidate'
    $expectedProductionCandidate = $true
    if ([string]::IsNullOrWhiteSpace($TrustedCertificatePath)) {
        throw 'Production Candidate verification requires -TrustedCertificatePath.'
    }
}

function Resolve-ExistingDirectory {
    param(
        [Parameter(Mandatory)]
        [string]$Path
    )

    if (-not [System.IO.Directory]::Exists($Path)) {
        throw "Required directory does not exist: $Path"
    }

    return [System.IO.Path]::GetFullPath((Resolve-Path -LiteralPath $Path).Path).TrimEnd([char[]]'\/')
}

function Assert-RequiredFile {
    param(
        [Parameter(Mandatory)]
        [string]$Path
    )

    if (-not [System.IO.File]::Exists($Path)) {
        throw "Required release file does not exist: $Path"
    }
}

function Get-SafeChildPath {
    param(
        [Parameter(Mandatory)]
        [string]$Root,

        [Parameter(Mandatory)]
        [string]$RelativePath
    )

    if ([System.IO.Path]::IsPathRooted($RelativePath)) {
        throw "Manifest path must be relative: $RelativePath"
    }

    $canonicalRoot = [System.IO.Path]::GetFullPath($Root).TrimEnd([char[]]'\/')
    $rootPrefix = $canonicalRoot + [System.IO.Path]::DirectorySeparatorChar
    $nativeRelativePath = $RelativePath.Replace(
        [System.IO.Path]::AltDirectorySeparatorChar,
        [System.IO.Path]::DirectorySeparatorChar)
    $candidate = [System.IO.Path]::GetFullPath((Join-Path $canonicalRoot $nativeRelativePath))

    if (-not $candidate.StartsWith($rootPrefix, [System.StringComparison]::OrdinalIgnoreCase)) {
        throw "Manifest path escapes the release root: $RelativePath"
    }

    return $candidate
}

function Get-Sha256 {
    param(
        [Parameter(Mandatory)]
        [string]$Path
    )

    $stream = [System.IO.File]::OpenRead($Path)
    $sha = [System.Security.Cryptography.SHA256]::Create()
    try {
        return ([System.BitConverter]::ToString($sha.ComputeHash($stream))).Replace('-', '').ToLowerInvariant()
    }
    finally {
        $sha.Dispose()
        $stream.Dispose()
    }
}

function Get-RelativeChildPath {
    param(
        [Parameter(Mandatory)][string]$Root,
        [Parameter(Mandatory)][string]$Path
    )
    $canonicalRoot = [System.IO.Path]::GetFullPath($Root).TrimEnd([char[]]'\/')
    $rootPrefix = $canonicalRoot + [System.IO.Path]::DirectorySeparatorChar
    $canonicalPath = [System.IO.Path]::GetFullPath($Path)
    if (-not $canonicalPath.StartsWith($rootPrefix, [System.StringComparison]::OrdinalIgnoreCase)) {
        throw "Path is outside the expected root: $canonicalPath"
    }
    return $canonicalPath.Substring($rootPrefix.Length).Replace('\', '/')
}

function Get-RequiredJsonValue {
    param(
        [Parameter(Mandatory)]
        [object]$Object,

        [Parameter(Mandatory)]
        [string]$PropertyName,

        [Parameter(Mandatory)]
        [string]$Context
    )

    $property = $Object.PSObject.Properties[$PropertyName]
    if ($null -eq $property -or $null -eq $property.Value) {
        throw "$Context is missing required property '$PropertyName'."
    }

    return $property.Value
}

function Assert-EqualValue {
    param(
        [Parameter(Mandatory)]
        [string]$Name,

        [AllowNull()]
        [object]$Actual,

        [AllowNull()]
        [object]$Expected
    )

    if (-not [object]::Equals([string]$Actual, [string]$Expected)) {
        throw "$Name mismatch. Expected '$Expected', found '$Actual'."
    }
}

$canonicalReleaseRoot = Resolve-ExistingDirectory -Path $ReleaseRoot
$reparsePoints = @(
    Get-ChildItem -LiteralPath $canonicalReleaseRoot -Force -Recurse |
        Where-Object { ($_.Attributes -band [System.IO.FileAttributes]::ReparsePoint) -ne 0 }
)
if ($reparsePoints.Count -gt 0) {
    throw "Release contains forbidden reparse point(s): $($reparsePoints.FullName -join ', ')"
}
$canonicalTrustedCertificatePath = $null
if (-not $EngineeringSmoke) {
    $canonicalTrustedCertificatePath = [System.IO.Path]::GetFullPath($TrustedCertificatePath)
    $releaseRootPrefix = $canonicalReleaseRoot + [System.IO.Path]::DirectorySeparatorChar
    if ($canonicalTrustedCertificatePath.StartsWith(
            $releaseRootPrefix,
            [System.StringComparison]::OrdinalIgnoreCase)) {
        throw 'Trusted release signing certificate must be provisioned outside the untrusted Release root.'
    }
}
$serverRoot = Join-Path $canonicalReleaseRoot 'server'
$wwwroot = Join-Path $serverRoot 'wwwroot'
$serverSettingsPath = Join-Path $serverRoot 'appsettings.json'
$hmiManifestPath = Join-Path $wwwroot 'release-manifest.json'
$releaseMetadataPath = Join-Path $canonicalReleaseRoot 'release-metadata.json'
$releaseManifestPath = Join-Path $canonicalReleaseRoot 'release-manifest.sha256'
$releaseSignaturePath = Join-Path $canonicalReleaseRoot 'release-manifest.p7s'

$requiredFiles = @(
    (Join-Path $serverRoot 'Domec.DPS.Server.dll'),
    (Join-Path $wwwroot 'index.html'),
    $hmiManifestPath,
    $serverSettingsPath,
    (Join-Path $canonicalReleaseRoot 'tools\updater\Domec.DPS.Updater.dll'),
    (Join-Path $canonicalReleaseRoot 'tools\kiosk-launcher\Domec.DPS.KioskLauncher.dll'),
    $releaseMetadataPath,
    $releaseManifestPath
)
if (-not $EngineeringSmoke) {
    $requiredFiles += @(
        (Join-Path $canonicalReleaseRoot 'sbom.cdx.json'),
        (Join-Path $canonicalReleaseRoot 'vulnerability-report.json'),
        (Join-Path $canonicalReleaseRoot 'license-inventory.json'),
        $releaseSignaturePath,
        $canonicalTrustedCertificatePath
    )
}
foreach ($requiredFile in $requiredFiles) {
    Assert-RequiredFile -Path $requiredFile
}

$hmiManifest = Get-Content -LiteralPath $hmiManifestPath -Raw | ConvertFrom-Json
Assert-EqualValue `
    -Name 'HMI ReleaseId' `
    -Actual (Get-RequiredJsonValue -Object $hmiManifest -PropertyName 'releaseId' -Context 'HMI release manifest') `
    -Expected $ExpectedReleaseId
Assert-EqualValue `
    -Name 'HMI ContractVersion' `
    -Actual (Get-RequiredJsonValue -Object $hmiManifest -PropertyName 'contractVersion' -Context 'HMI release manifest') `
    -Expected $ExpectedContractVersion
Assert-EqualValue `
    -Name 'HMI ArtifactClass' `
    -Actual (Get-RequiredJsonValue -Object $hmiManifest -PropertyName 'artifactClass' -Context 'HMI release manifest') `
    -Expected $expectedArtifactClass

$serverSettings = Get-Content -LiteralPath $serverSettingsPath -Raw | ConvertFrom-Json
$serverRelease = Get-RequiredJsonValue -Object $serverSettings -PropertyName 'Release' -Context 'Server settings'
Assert-EqualValue `
    -Name 'Server ReleaseId' `
    -Actual (Get-RequiredJsonValue -Object $serverRelease -PropertyName 'ServerReleaseId' -Context 'Server Release settings') `
    -Expected $ExpectedReleaseId
Assert-EqualValue `
    -Name 'Server HMI ReleaseId' `
    -Actual (Get-RequiredJsonValue -Object $serverRelease -PropertyName 'HmiReleaseId' -Context 'Server Release settings') `
    -Expected $ExpectedReleaseId
Assert-EqualValue `
    -Name 'Server API ContractVersion' `
    -Actual (Get-RequiredJsonValue -Object $serverRelease -PropertyName 'ApiContractVersion' -Context 'Server Release settings') `
    -Expected $ExpectedContractVersion
Assert-EqualValue `
    -Name 'Server Realtime ContractVersion' `
    -Actual (Get-RequiredJsonValue -Object $serverRelease -PropertyName 'RealtimeContractVersion' -Context 'Server Release settings') `
    -Expected $ExpectedContractVersion

$releaseMetadata = Get-Content -LiteralPath $releaseMetadataPath -Raw | ConvertFrom-Json
Assert-EqualValue `
    -Name 'Release metadata SchemaVersion' `
    -Actual (Get-RequiredJsonValue -Object $releaseMetadata -PropertyName 'schemaVersion' -Context 'Release metadata') `
    -Expected '2.0.0'
Assert-EqualValue `
    -Name 'Release metadata ProductId' `
    -Actual (Get-RequiredJsonValue -Object $releaseMetadata -PropertyName 'productId' -Context 'Release metadata') `
    -Expected $ExpectedProductId
Assert-EqualValue `
    -Name 'Release metadata ReleaseId' `
    -Actual (Get-RequiredJsonValue -Object $releaseMetadata -PropertyName 'releaseId' -Context 'Release metadata') `
    -Expected $ExpectedReleaseId
Assert-EqualValue `
    -Name 'Release metadata ContractVersion' `
    -Actual (Get-RequiredJsonValue -Object $releaseMetadata -PropertyName 'contractVersion' -Context 'Release metadata') `
    -Expected $ExpectedContractVersion
Assert-EqualValue `
    -Name 'Release metadata ArtifactClass' `
    -Actual (Get-RequiredJsonValue -Object $releaseMetadata -PropertyName 'artifactClass' -Context 'Release metadata') `
    -Expected $expectedArtifactClass
Assert-EqualValue `
    -Name 'Release metadata ProductionCandidate' `
    -Actual (Get-RequiredJsonValue -Object $releaseMetadata -PropertyName 'productionCandidate' -Context 'Release metadata') `
    -Expected $expectedProductionCandidate

$sourceCommit = [string](Get-RequiredJsonValue -Object $releaseMetadata -PropertyName 'sourceCommit' -Context 'Release metadata')
if ($sourceCommit -notmatch '^[0-9a-f]{40}$') {
    throw "Release metadata sourceCommit must be a full Git commit, found '$sourceCommit'."
}
$compatibleSourceReleaseIds = @(
    Get-RequiredJsonValue -Object $releaseMetadata -PropertyName 'compatibleSourceReleaseIds' -Context 'Release metadata')
if (-not $EngineeringSmoke -and $compatibleSourceReleaseIds.Count -eq 0) {
    throw 'Production Candidate release metadata requires at least one compatibleSourceReleaseIds value.'
}
if (@($compatibleSourceReleaseIds | Sort-Object -Unique).Count -ne $compatibleSourceReleaseIds.Count) {
    throw 'Release metadata compatibleSourceReleaseIds values must be unique.'
}

if (-not $EngineeringSmoke) {
    $vulnerabilityReportPath = Join-Path $canonicalReleaseRoot 'vulnerability-report.json'
    $vulnerabilityReport = Get-Content -LiteralPath $vulnerabilityReportPath -Raw | ConvertFrom-Json
    $scannedAutomatically = Get-RequiredJsonValue -Object $vulnerabilityReport -PropertyName 'scannedAutomatically' -Context 'Vulnerability report'
    if ($scannedAutomatically -ne $true) {
        throw 'Production Candidate vulnerability report must come from an automated scanner.'
    }
    $vulnerabilities = @(Get-RequiredJsonValue -Object $vulnerabilityReport -PropertyName 'vulnerabilities' -Context 'Vulnerability report')
    $blockingVulnerabilities = @($vulnerabilities | Where-Object {
        [string]$_.severity -match '^(?i:high|critical)$'
    })
    if ($blockingVulnerabilities.Count -gt 0) {
        throw "Production Candidate contains $($blockingVulnerabilities.Count) High/Critical known vulnerability finding(s)."
    }

    $licenseInventoryPath = Join-Path $canonicalReleaseRoot 'license-inventory.json'
    $licenseInventory = Get-Content -LiteralPath $licenseInventoryPath -Raw | ConvertFrom-Json
    $unknownLicenseCount = [int](Get-RequiredJsonValue -Object $licenseInventory -PropertyName 'unknownLicenseCount' -Context 'License inventory')
    if ($unknownLicenseCount -ne 0) {
        throw "Production Candidate contains $unknownLicenseCount package(s) with UNKNOWN license metadata."
    }

    $serverAssemblyBytes = [System.IO.File]::ReadAllBytes((Join-Path $serverRoot 'Domec.DPS.Server.dll'))
    $serverAssemblyText = [System.Text.Encoding]::UTF8.GetString($serverAssemblyBytes)
    if ($serverAssemblyText.Contains('SimulationLedgerBootstrapper')) {
        throw 'Production Candidate Server assembly contains Simulator bootstrap code.'
    }
    $updaterAssemblyBytes = [System.IO.File]::ReadAllBytes(
        (Join-Path $canonicalReleaseRoot 'tools\updater\Domec.DPS.Updater.dll'))
    $updaterAssemblyText = [System.Text.Encoding]::UTF8.GetString($updaterAssemblyBytes)
    if ($updaterAssemblyText.Contains('DPS_FT_UPGRADE_PAUSE_MARKER') -or
        $updaterAssemblyText.Contains('DPS_FT_ROLLBACK_PAUSE_MARKER') -or
        $updaterAssemblyText.Contains('DPS_FT_FAIL_MIGRATION') -or
        $updaterAssemblyText.Contains('upgrade-ft') -or
        $updaterAssemblyText.Contains('rollback-ft')) {
        throw 'Production Candidate Updater assembly contains FT fault-injection code.'
    }
}

$manifestEntries = @{}
foreach ($line in [System.IO.File]::ReadAllLines($releaseManifestPath)) {
    if ([string]::IsNullOrWhiteSpace($line)) {
        continue
    }

    $match = [System.Text.RegularExpressions.Regex]::Match(
        $line,
        '^(?<hash>[0-9a-f]{64})  (?<path>.+)$')
    if (-not $match.Success) {
        throw "Invalid release manifest line: $line"
    }

    $relativePath = $match.Groups['path'].Value
    if ($relativePath.Contains('\')) {
        throw "Release manifest paths must use forward slashes: $relativePath"
    }
    if ($relativePath.Equals('release-manifest.sha256', [System.StringComparison]::OrdinalIgnoreCase)) {
        throw 'release-manifest.sha256 must not contain an entry for itself.'
    }
    if ($relativePath.Equals('release-manifest.p7s', [System.StringComparison]::OrdinalIgnoreCase)) {
        throw 'release-manifest.p7s must not be included in its signed manifest.'
    }
    if ($manifestEntries.ContainsKey($relativePath)) {
        throw "Duplicate release manifest path: $relativePath"
    }

    $manifestEntries[$relativePath] = $match.Groups['hash'].Value
}

$actualEntries = @{}
$actualFiles = @(
    Get-ChildItem -LiteralPath $canonicalReleaseRoot -File -Recurse -Force |
        Where-Object {
            -not $_.FullName.Equals($releaseManifestPath, [System.StringComparison]::OrdinalIgnoreCase) -and
            -not $_.FullName.Equals($releaseSignaturePath, [System.StringComparison]::OrdinalIgnoreCase)
        } |
        Sort-Object FullName
)
foreach ($file in $actualFiles) {
    $relativePath = Get-RelativeChildPath -Root $canonicalReleaseRoot -Path $file.FullName
    if ($actualEntries.ContainsKey($relativePath)) {
        throw "Duplicate release path after normalization: $relativePath"
    }
    $actualEntries[$relativePath] = Get-Sha256 -Path $file.FullName
}

if ($manifestEntries.Count -ne $actualEntries.Count) {
    throw "Release manifest contains $($manifestEntries.Count) entries, but the release contains $($actualEntries.Count) files excluding the manifest."
}

foreach ($entry in $manifestEntries.GetEnumerator()) {
    $resolvedPath = Get-SafeChildPath -Root $canonicalReleaseRoot -RelativePath $entry.Key
    if (-not [System.IO.File]::Exists($resolvedPath)) {
        throw "Release manifest file is missing: $($entry.Key)"
    }
    if (-not $actualEntries.ContainsKey($entry.Key)) {
        throw "Release manifest contains an unexpected path: $($entry.Key)"
    }
    if ($actualEntries[$entry.Key] -ne $entry.Value) {
        throw "Release manifest SHA256 mismatch: $($entry.Key)"
    }
}
foreach ($relativePath in $actualEntries.Keys) {
    if (-not $manifestEntries.ContainsKey($relativePath)) {
        throw "Release file is not covered by the SHA256 manifest: $relativePath"
    }
}

if (-not $EngineeringSmoke) {
    try {
        Add-Type -AssemblyName System.Security.Cryptography.Pkcs
    }
    catch {
        throw "System.Security.Cryptography.Pkcs is required to verify the detached manifest signature: $($_.Exception.Message)"
    }

    $trustedCertificate = [System.Security.Cryptography.X509Certificates.X509Certificate2]::new(
        $canonicalTrustedCertificatePath)
    $now = [DateTime]::UtcNow
    if ($now -lt $trustedCertificate.NotBefore.ToUniversalTime() -or
        $now -gt $trustedCertificate.NotAfter.ToUniversalTime()) {
        throw 'Trusted release signing certificate is not currently valid.'
    }
    $hasCodeSigningEku = $false
    foreach ($extension in $trustedCertificate.Extensions) {
        if ($extension -is [System.Security.Cryptography.X509Certificates.X509EnhancedKeyUsageExtension]) {
            foreach ($oid in $extension.EnhancedKeyUsages) {
                if ($oid.Value -eq '1.3.6.1.5.5.7.3.3') { $hasCodeSigningEku = $true }
            }
        }
    }
    if (-not $hasCodeSigningEku) {
        throw 'Trusted release signing certificate lacks the Code Signing EKU.'
    }
    $keyUsageExtension = @(
        $trustedCertificate.Extensions |
            Where-Object { $_ -is [System.Security.Cryptography.X509Certificates.X509KeyUsageExtension] }
    ) | Select-Object -First 1
    if ($null -ne $keyUsageExtension -and
        ($keyUsageExtension.KeyUsages -band [System.Security.Cryptography.X509Certificates.X509KeyUsageFlags]::DigitalSignature) -eq 0) {
        throw 'Trusted release signing certificate does not permit digital signatures.'
    }
    $rsaPublicKey = [System.Security.Cryptography.X509Certificates.RSACertificateExtensions]::GetRSAPublicKey(
        $trustedCertificate)
    $ecdsaPublicKey = [System.Security.Cryptography.X509Certificates.ECDsaCertificateExtensions]::GetECDsaPublicKey(
        $trustedCertificate)
    try {
        $strongKey = ($null -ne $rsaPublicKey -and $rsaPublicKey.KeySize -ge 3072) -or
            ($null -ne $ecdsaPublicKey -and $ecdsaPublicKey.KeySize -ge 256)
    }
    finally {
        if ($null -ne $rsaPublicKey) { $rsaPublicKey.Dispose() }
        if ($null -ne $ecdsaPublicKey) { $ecdsaPublicKey.Dispose() }
    }
    if (-not $strongKey) {
        throw 'Trusted release signing certificate must use RSA-3072 or ECDSA P-256 (or stronger).'
    }

    $manifestBytes = [System.IO.File]::ReadAllBytes($releaseManifestPath)
    $signatureBytes = [System.IO.File]::ReadAllBytes($releaseSignaturePath)
    $signedCms = [System.Security.Cryptography.Pkcs.SignedCms]::new(
        [System.Security.Cryptography.Pkcs.ContentInfo]::new($manifestBytes),
        $true)
    try {
        $signedCms.Decode($signatureBytes)
        $signedCms.CheckSignature($true)
    }
    catch {
        throw "Detached release manifest signature is invalid: $($_.Exception.Message)"
    }
    if ($signedCms.SignerInfos.Count -ne 1 -or $null -eq $signedCms.SignerInfos[0].Certificate) {
        throw 'Release manifest must contain exactly one identifiable signer.'
    }
    if ($signedCms.SignerInfos[0].DigestAlgorithm.Value -ne '2.16.840.1.101.3.4.2.1') {
        throw 'Release manifest signature must use SHA-256.'
    }

    $sha256 = [System.Security.Cryptography.SHA256]::Create()
    try {
        $trustedCertificateSha256 = ([BitConverter]::ToString(
            $sha256.ComputeHash($trustedCertificate.RawData))).Replace('-', '').ToLowerInvariant()
        $signerCertificateSha256 = ([BitConverter]::ToString(
            $sha256.ComputeHash($signedCms.SignerInfos[0].Certificate.RawData))).Replace('-', '').ToLowerInvariant()
    }
    finally {
        $sha256.Dispose()
    }
    if ($trustedCertificateSha256 -ne $signerCertificateSha256) {
        throw "Release manifest signer mismatch: trusted '$trustedCertificateSha256', signer '$signerCertificateSha256'."
    }

    foreach ($relativePath in @(
        'server/Domec.DPS.Server.exe',
        'server/Domec.DPS.Server.dll',
        'tools/updater/Domec.DPS.Updater.exe',
        'tools/kiosk-launcher/Domec.DPS.KioskLauncher.exe')) {
        $target = Get-SafeChildPath -Root $canonicalReleaseRoot -RelativePath $relativePath
        Assert-RequiredFile -Path $target
        $authenticode = Get-AuthenticodeSignature -LiteralPath $target
        if ($authenticode.Status -ne 'Valid' -or $null -eq $authenticode.SignerCertificate) {
            throw "Authenticode verification failed: $relativePath [$($authenticode.Status)]"
        }
        if ($null -eq $authenticode.TimeStamperCertificate) {
            throw "Authenticode signature is missing a trusted timestamp: $relativePath"
        }
        $assetSha = [System.Security.Cryptography.SHA256]::Create()
        try {
            $assetSignerSha256 = ([BitConverter]::ToString(
                $assetSha.ComputeHash($authenticode.SignerCertificate.RawData))).Replace('-', '').ToLowerInvariant()
        }
        finally {
            $assetSha.Dispose()
        }
        if ($assetSignerSha256 -ne $trustedCertificateSha256) {
            throw "Authenticode signer mismatch: $relativePath [$assetSignerSha256]"
        }
    }
}

$frontendComparison = 'SKIPPED'
if (-not [string]::IsNullOrWhiteSpace($FrontendDist)) {
    $canonicalFrontendDist = Resolve-ExistingDirectory -Path $FrontendDist
    $frontendFiles = @(Get-ChildItem -LiteralPath $canonicalFrontendDist -File -Recurse -Force | Sort-Object FullName)
    $publishedHmiFiles = @(Get-ChildItem -LiteralPath $wwwroot -File -Recurse -Force | Sort-Object FullName)

    $frontendEntries = @{}
    foreach ($file in $frontendFiles) {
        $relativePath = Get-RelativeChildPath -Root $canonicalFrontendDist -Path $file.FullName
        $frontendEntries[$relativePath] = Get-Sha256 -Path $file.FullName

        $publishedPath = Get-SafeChildPath -Root $wwwroot -RelativePath $relativePath
        Assert-RequiredFile -Path $publishedPath
        if ((Get-Sha256 -Path $publishedPath) -ne $frontendEntries[$relativePath]) {
            throw "Published HMI file differs from frontend dist: $relativePath"
        }
    }

    foreach ($file in $publishedHmiFiles) {
        $relativePath = Get-RelativeChildPath -Root $wwwroot -Path $file.FullName
        if ($frontendEntries.ContainsKey($relativePath)) {
            continue
        }

        $uncompressedPath = if ($relativePath.EndsWith('.gz', [System.StringComparison]::OrdinalIgnoreCase)) {
            $relativePath.Substring(0, $relativePath.Length - 3)
        }
        elseif ($relativePath.EndsWith('.br', [System.StringComparison]::OrdinalIgnoreCase)) {
            $relativePath.Substring(0, $relativePath.Length - 3)
        }
        else {
            $null
        }
        if ($null -eq $uncompressedPath -or -not $frontendEntries.ContainsKey($uncompressedPath)) {
            throw "Published wwwroot contains a non-generated file absent from frontend dist: $relativePath"
        }
        if ($file.Length -le 0) {
            throw "Published precompressed HMI file is empty: $relativePath"
        }
    }

    $frontendComparison = 'PASS'
}

$releaseBytes = [long](($actualFiles | Measure-Object -Property Length -Sum).Sum)
Write-Output 'RELEASE_VERIFICATION=PASS'
Write-Output "RELEASE_ID=$ExpectedReleaseId"
Write-Output "CONTRACT_VERSION=$ExpectedContractVersion"
Write-Output "PRODUCTION_CANDIDATE=$($expectedProductionCandidate.ToString().ToLowerInvariant())"
Write-Output "SOURCE_COMMIT=$sourceCommit"
Write-Output "PRODUCT_ID=$ExpectedProductId"
if (-not $EngineeringSmoke) { Write-Output "SIGNER_CERTIFICATE_SHA256=$trustedCertificateSha256" }
Write-Output "MANIFEST_ENTRIES=$($manifestEntries.Count)"
Write-Output "RELEASE_BYTES_EXCLUDING_MANIFEST=$releaseBytes"
Write-Output "FRONTEND_DIST_COMPARISON=$frontendComparison"
