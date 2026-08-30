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
$serverRoot = Join-Path $canonicalReleaseRoot 'server'
$wwwroot = Join-Path $serverRoot 'wwwroot'
$serverSettingsPath = Join-Path $serverRoot 'appsettings.json'
$hmiManifestPath = Join-Path $wwwroot 'release-manifest.json'
$releaseMetadataPath = Join-Path $canonicalReleaseRoot 'release-metadata.json'
$releaseManifestPath = Join-Path $canonicalReleaseRoot 'release-manifest.sha256'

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
    if ($manifestEntries.ContainsKey($relativePath)) {
        throw "Duplicate release manifest path: $relativePath"
    }

    $manifestEntries[$relativePath] = $match.Groups['hash'].Value
}

$actualEntries = @{}
$actualFiles = @(
    Get-ChildItem -LiteralPath $canonicalReleaseRoot -File -Recurse -Force |
        Where-Object {
            -not $_.FullName.Equals($releaseManifestPath, [System.StringComparison]::OrdinalIgnoreCase)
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
Write-Output "MANIFEST_ENTRIES=$($manifestEntries.Count)"
Write-Output "RELEASE_BYTES_EXCLUDING_MANIFEST=$releaseBytes"
Write-Output "FRONTEND_DIST_COMPARISON=$frontendComparison"
