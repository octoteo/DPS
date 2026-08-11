[CmdletBinding()]
param(
    [Parameter()]
    [string]$ReferenceRoot,

    [Parameter()]
    [string]$SourceRoot,

    [Parameter()]
    [string]$IndependentManifestPath,

    [Parameter()]
    [ValidateRange(1, 100000)]
    [int]$ExpectedFileCount = 69,

    [Parameter()]
    [ValidateRange(1, [long]::MaxValue)]
    [long]$ExpectedTotalBytes = 11084672,

    [Parameter()]
    [ValidatePattern('^[0-9a-fA-F]{64}$')]
    [string]$ExpectedOriginalManifestSha256 = '14621653f83fed32c000092d2e36b2cffd58a913cb8b8aa3ad0685671e4321a2'
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

if ([string]::IsNullOrWhiteSpace($ReferenceRoot)) {
    $ReferenceRoot = Split-Path -Parent $PSScriptRoot
}

function Get-CanonicalDirectory {
    param(
        [Parameter(Mandatory)]
        [string]$Path
    )

    if (-not [System.IO.Directory]::Exists($Path)) {
        throw "Directory does not exist: $Path"
    }

    return [System.IO.Path]::GetFullPath($Path).TrimEnd([char[]]'\/')
}

function Get-Sha256 {
    param(
        [Parameter(Mandatory)]
        [string]$Path
    )

    $sha256 = [System.Security.Cryptography.SHA256]::Create()
    try {
        $stream = [System.IO.File]::Open(
            $Path,
            [System.IO.FileMode]::Open,
            [System.IO.FileAccess]::Read,
            [System.IO.FileShare]::Read
        )
        try {
            return ([System.BitConverter]::ToString($sha256.ComputeHash($stream))).Replace('-', '').ToLowerInvariant()
        }
        finally {
            $stream.Dispose()
        }
    }
    finally {
        $sha256.Dispose()
    }
}

function Get-RelativeChildPath {
    param(
        [Parameter(Mandatory)]
        [string]$Root,

        [Parameter(Mandatory)]
        [string]$Path
    )

    $canonicalRoot = [System.IO.Path]::GetFullPath($Root).TrimEnd([char[]]'\/')
    $rootPrefix = $canonicalRoot + [System.IO.Path]::DirectorySeparatorChar
    $canonicalPath = [System.IO.Path]::GetFullPath($Path)

    if (-not $canonicalPath.StartsWith($rootPrefix, [System.StringComparison]::OrdinalIgnoreCase)) {
        throw "Path is outside the expected root: $canonicalPath"
    }

    return $canonicalPath.Substring($rootPrefix.Length)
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
    $nativeRelativePath = $RelativePath.Replace('/', [System.IO.Path]::DirectorySeparatorChar)
    $candidate = [System.IO.Path]::GetFullPath((Join-Path $canonicalRoot $nativeRelativePath))

    if (-not $candidate.StartsWith($rootPrefix, [System.StringComparison]::OrdinalIgnoreCase)) {
        throw "Manifest path escapes the expected root: $RelativePath"
    }

    return $candidate
}

function Add-ManifestEntry {
    param(
        [Parameter(Mandatory)]
        [hashtable]$Entries,

        [Parameter(Mandatory)]
        [string]$Path,

        [Parameter(Mandatory)]
        [string]$Hash,

        [Parameter(Mandatory)]
        [string]$ManifestName
    )

    if ($Entries.ContainsKey($Path)) {
        throw "Duplicate path in ${ManifestName}: $Path"
    }

    $Entries[$Path] = $Hash.ToLowerInvariant()
}

$canonicalReferenceRoot = Get-CanonicalDirectory -Path $ReferenceRoot
$prototypeRoot = Get-CanonicalDirectory -Path (Join-Path $canonicalReferenceRoot 'prototype\rc3')

if ([string]::IsNullOrWhiteSpace($IndependentManifestPath)) {
    $IndependentManifestPath = Join-Path $canonicalReferenceRoot 'manifests\rc3-reference.sha256'
}
$IndependentManifestPath = [System.IO.Path]::GetFullPath($IndependentManifestPath)

if (-not [System.IO.File]::Exists($IndependentManifestPath)) {
    throw "Independent manifest does not exist: $IndependentManifestPath"
}

$actualFiles = @(Get-ChildItem -LiteralPath $prototypeRoot -File -Recurse -Force | Sort-Object FullName)
$actualTotalBytes = [long](($actualFiles | Measure-Object -Property Length -Sum).Sum)

if ($actualFiles.Count -ne $ExpectedFileCount) {
    throw "Expected $ExpectedFileCount RC3 files, found $($actualFiles.Count)."
}
if ($actualTotalBytes -ne $ExpectedTotalBytes) {
    throw "Expected $ExpectedTotalBytes RC3 bytes, found $actualTotalBytes."
}

$actualEntries = @{}
foreach ($file in $actualFiles) {
    $relativePath = (Get-RelativeChildPath -Root $prototypeRoot -Path $file.FullName).Replace('\', '/')
    $manifestPath = "prototype/rc3/$relativePath"
    Add-ManifestEntry -Entries $actualEntries -Path $manifestPath -Hash (Get-Sha256 -Path $file.FullName) -ManifestName 'target file set'
}

$independentEntries = @{}
foreach ($line in [System.IO.File]::ReadAllLines($IndependentManifestPath)) {
    if ([string]::IsNullOrWhiteSpace($line)) {
        continue
    }

    $match = [System.Text.RegularExpressions.Regex]::Match(
        $line,
        '^(?<hash>[0-9a-fA-F]{64})  (?<path>prototype/rc3/.+)$'
    )
    if (-not $match.Success) {
        throw "Invalid independent manifest line: $line"
    }

    Add-ManifestEntry `
        -Entries $independentEntries `
        -Path $match.Groups['path'].Value `
        -Hash $match.Groups['hash'].Value `
        -ManifestName $IndependentManifestPath
}

if ($independentEntries.Count -ne $ExpectedFileCount) {
    throw "Expected $ExpectedFileCount independent manifest entries, found $($independentEntries.Count)."
}

foreach ($entry in $independentEntries.GetEnumerator()) {
    $resolvedPath = Get-SafeChildPath -Root $canonicalReferenceRoot -RelativePath $entry.Key
    if (-not [System.IO.File]::Exists($resolvedPath)) {
        throw "Independent manifest file is missing: $($entry.Key)"
    }
    if (-not $actualEntries.ContainsKey($entry.Key)) {
        throw "Independent manifest contains an unexpected path: $($entry.Key)"
    }
    if ($actualEntries[$entry.Key] -ne $entry.Value) {
        throw "Independent manifest hash mismatch: $($entry.Key)"
    }
}
foreach ($path in $actualEntries.Keys) {
    if (-not $independentEntries.ContainsKey($path)) {
        throw "Target file is not covered by the independent manifest: $path"
    }
}

$originalManifestPath = Join-Path $prototypeRoot 'FILE_MANIFEST.sha256'
$originalManifestHash = Get-Sha256 -Path $originalManifestPath
if ($originalManifestHash -ne $ExpectedOriginalManifestSha256.ToLowerInvariant()) {
    throw "Original manifest SHA256 mismatch. Expected $ExpectedOriginalManifestSha256, found $originalManifestHash."
}

$originalEntries = @{}
foreach ($line in [System.IO.File]::ReadAllLines($originalManifestPath)) {
    if ([string]::IsNullOrWhiteSpace($line)) {
        continue
    }

    $match = [System.Text.RegularExpressions.Regex]::Match(
        $line,
        '^(?<hash>[0-9a-fA-F]{64})\s+\./(?<path>.+)$'
    )
    if (-not $match.Success) {
        throw "Invalid original manifest line: $line"
    }

    Add-ManifestEntry `
        -Entries $originalEntries `
        -Path $match.Groups['path'].Value `
        -Hash $match.Groups['hash'].Value `
        -ManifestName $originalManifestPath
}

$expectedOriginalEntryCount = $ExpectedFileCount - 1
if ($originalEntries.Count -ne $expectedOriginalEntryCount) {
    throw "Expected $expectedOriginalEntryCount original manifest entries, found $($originalEntries.Count)."
}

foreach ($entry in $originalEntries.GetEnumerator()) {
    $resolvedPath = Get-SafeChildPath -Root $prototypeRoot -RelativePath $entry.Key
    if (-not [System.IO.File]::Exists($resolvedPath)) {
        throw "Original manifest file is missing: $($entry.Key)"
    }
    if ((Get-Sha256 -Path $resolvedPath) -ne $entry.Value) {
        throw "Original manifest hash mismatch: $($entry.Key)"
    }

    $independentPath = "prototype/rc3/$($entry.Key.Replace('\', '/'))"
    if (-not $actualEntries.ContainsKey($independentPath)) {
        throw "Original manifest path is absent from the target set: $($entry.Key)"
    }
}

$sourceComparison = 'SKIPPED'
if (-not [string]::IsNullOrWhiteSpace($SourceRoot)) {
    $canonicalSourceRoot = Get-CanonicalDirectory -Path $SourceRoot
    $sourceFiles = @(Get-ChildItem -LiteralPath $canonicalSourceRoot -File -Recurse -Force | Sort-Object FullName)
    $sourceTotalBytes = [long](($sourceFiles | Measure-Object -Property Length -Sum).Sum)

    if ($sourceFiles.Count -ne $ExpectedFileCount) {
        throw "Expected $ExpectedFileCount source files, found $($sourceFiles.Count)."
    }
    if ($sourceTotalBytes -ne $ExpectedTotalBytes) {
        throw "Expected $ExpectedTotalBytes source bytes, found $sourceTotalBytes."
    }

    $sourcePaths = @{}
    foreach ($file in $sourceFiles) {
        $relativePath = (Get-RelativeChildPath -Root $canonicalSourceRoot -Path $file.FullName).Replace('\', '/')
        if ($sourcePaths.ContainsKey($relativePath)) {
            throw "Duplicate source relative path: $relativePath"
        }
        $sourcePaths[$relativePath] = $true

        $targetPath = "prototype/rc3/$relativePath"
        if (-not $actualEntries.ContainsKey($targetPath)) {
            throw "Source path is missing from target: $relativePath"
        }
        if ((Get-Sha256 -Path $file.FullName) -ne $actualEntries[$targetPath]) {
            throw "Source and target SHA256 differ: $relativePath"
        }
    }

    foreach ($targetPath in $actualEntries.Keys) {
        $relativePath = $targetPath.Substring('prototype/rc3/'.Length)
        if (-not $sourcePaths.ContainsKey($relativePath)) {
            throw "Target path is missing from source: $relativePath"
        }
    }

    $sourceComparison = 'PASS'
}

Write-Output 'RC3_REFERENCE_VERIFICATION=PASS'
Write-Output "REFERENCE_FILES=$($actualFiles.Count)"
Write-Output "REFERENCE_BYTES=$actualTotalBytes"
Write-Output "INDEPENDENT_MANIFEST_ENTRIES=$($independentEntries.Count)"
Write-Output "ORIGINAL_MANIFEST_ENTRIES=$($originalEntries.Count)"
Write-Output "ORIGINAL_MANIFEST_SHA256=$originalManifestHash"
Write-Output "SOURCE_COMPARISON=$sourceComparison"
