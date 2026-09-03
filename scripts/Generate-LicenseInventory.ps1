#requires -Version 5.1

[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string]$ReleaseRoot,

    [Parameter(Mandatory)]
    [string]$OutputPath,

    [Parameter()]
    [string]$RepositoryRoot,

    [Parameter()]
    [switch]$FailOnUnknown
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Test-CommandAvailable {
    param([Parameter(Mandatory)][string]$Name)
    return $null -ne (Get-Command $Name -ErrorAction SilentlyContinue)
}

function Get-CanonicalDirectory {
    param([Parameter(Mandatory)][string]$Path)
    if (-not [System.IO.Directory]::Exists($Path)) {
        throw "Directory does not exist: $Path"
    }
    return [System.IO.Path]::GetFullPath((Resolve-Path -LiteralPath $Path).Path).TrimEnd([char[]]'\/')
}

function Resolve-RepositoryRootPath {
    param(
        [Parameter(Mandatory)][string]$ReleaseRoot,
        [Parameter()][string]$RepositoryRoot
    )
    if (-not [string]::IsNullOrWhiteSpace($RepositoryRoot)) {
        return Get-CanonicalDirectory -Path $RepositoryRoot
    }
    $candidate = [System.IO.Path]::GetFullPath($ReleaseRoot)
    while (-not [string]::IsNullOrWhiteSpace($candidate)) {
        $backend = Join-Path $candidate 'backend'
        $frontend = Join-Path $candidate 'frontend'
        if ((Test-Path -LiteralPath $backend) -and (Test-Path -LiteralPath $frontend)) {
            return $candidate.TrimEnd([char[]]'\/')
        }
        $parent = [System.IO.Path]::GetDirectoryName($candidate)
        if ($null -eq $parent -or $parent -eq $candidate) { break }
        $candidate = $parent
    }
    throw "RepositoryRoot not found from ReleaseRoot '$ReleaseRoot'. Pass -RepositoryRoot explicitly."
}

function Get-NugetLicenseFromLock {
    param(
        [Parameter(Mandatory)][object]$Info
    )
    # packages.lock.json v2 schema does not include a license field. We only surface
    # a license when NuGet explicitly records one (rare). Otherwise mark UNKNOWN
    # rather than fabricating SPDX identifiers from the package name.
    if ($null -ne $info) {
        $licenseProp = $info.PSObject.Properties['license']
        if ($null -ne $licenseProp -and $null -ne $licenseProp.Value) {
            return [string]$licenseProp.Value
        }
        $licenseExpressionProp = $info.PSObject.Properties['licenseExpression']
        if ($null -ne $licenseExpressionProp -and $null -ne $licenseExpressionProp.Value) {
            return [string]$licenseExpressionProp.Value
        }
        $licenseUrlProp = $info.PSObject.Properties['licenseUrl']
        if ($null -ne $licenseUrlProp -and $null -ne $licenseUrlProp.Value) {
            return [string]$licenseUrlProp.Value
        }
    }
    return 'UNKNOWN'
}

function Get-NugetLicenseFromCache {
    param(
        [Parameter(Mandatory)][string]$Name,
        [Parameter(Mandatory)][string]$Version
    )
    $packagesRoot = [System.Environment]::GetEnvironmentVariable('NUGET_PACKAGES', 'Process')
    if ([string]::IsNullOrWhiteSpace($packagesRoot)) {
        $packagesRoot = Join-Path ([System.Environment]::GetFolderPath('UserProfile')) '.nuget\packages'
    }
    $packageRoot = Join-Path (Join-Path $packagesRoot $Name.ToLowerInvariant()) $Version.ToLowerInvariant()
    if (-not [System.IO.Directory]::Exists($packageRoot)) { return $null }
    $nuspec = Get-ChildItem -LiteralPath $packageRoot -Filter '*.nuspec' -File -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($null -eq $nuspec) { return $null }

    try {
        [xml]$document = [System.IO.File]::ReadAllText($nuspec.FullName)
        $licenseNode = $document.SelectSingleNode("//*[local-name()='metadata']/*[local-name()='license']")
        $licenseUrlNode = $document.SelectSingleNode("//*[local-name()='metadata']/*[local-name()='licenseUrl']")
        $license = $null
        if ($null -ne $licenseNode -and -not [string]::IsNullOrWhiteSpace($licenseNode.InnerText)) {
            $type = $licenseNode.Attributes['type']
            $license = if ($null -ne $type -and $type.Value -eq 'file') {
                "FILE:$($licenseNode.InnerText.Trim())"
            }
            else {
                $licenseNode.InnerText.Trim()
            }
        }
        $licenseUrl = if ($null -ne $licenseUrlNode -and -not [string]::IsNullOrWhiteSpace($licenseUrlNode.InnerText)) {
            $licenseUrlNode.InnerText.Trim()
        }
        else { $null }
        if ([string]::IsNullOrWhiteSpace($license) -and -not [string]::IsNullOrWhiteSpace($licenseUrl)) {
            $license = 'URL'
        }
        if ([string]::IsNullOrWhiteSpace($license)) { return $null }
        return [ordered]@{
            license = $license
            licenseUrl = $licenseUrl
            source = $nuspec.FullName
        }
    }
    catch {
        return $null
    }
}

function Read-NugetLicenses {
    param(
        [Parameter(Mandatory)][string]$BackendRoot,
        [Parameter()][System.Collections.Generic.List[object]]$Packages
    )
    if ($null -eq $Packages) { return }
    $seen = @{}
    $lockFiles = @(Get-ChildItem -LiteralPath $BackendRoot -Filter 'packages.lock.json' -Recurse -File -Force)
    if ($lockFiles.Count -eq 0) {
        Write-Warning "No packages.lock.json files found under $BackendRoot"
        return
    }
    foreach ($lockFile in $lockFiles) {
        try {
            $jsonText = [System.IO.File]::ReadAllText($lockFile.FullName)
            $lockJson = $jsonText | ConvertFrom-Json
        }
        catch {
            Write-Warning "Failed to parse $($lockFile.FullName): $($_.Exception.Message)"
            continue
        }
        $deps = $lockJson.dependencies
        if ($null -eq $deps) { continue }
        foreach ($tfProp in $deps.PSObject.Properties) {
            $tfDeps = $tfProp.Value
            if ($null -eq $tfDeps) { continue }
            foreach ($depProp in $tfDeps.PSObject.Properties) {
                $name = $depProp.Name
                $info = $depProp.Value
                if ($null -eq $info) { continue }
                $resolvedProp = $info.PSObject.Properties['resolved']
                if ($null -eq $resolvedProp) { continue }
                $version = [string]$resolvedProp.Value
                if ([string]::IsNullOrWhiteSpace($version)) { continue }
                $key = "$name|$version"
                if ($seen.ContainsKey($key)) { continue }
                $seen[$key] = $true
                $license = Get-NugetLicenseFromLock -Info $info
                $licenseUrl = $null
                $source = "$($lockFile.FullName)"
                $licenseUrlProp = $info.PSObject.Properties['licenseUrl']
                if ($null -ne $licenseUrlProp -and $null -ne $licenseUrlProp.Value) {
                    $licenseUrl = [string]$licenseUrlProp.Value
                    if ($license -eq 'UNKNOWN') {
                        $license = 'UNKNOWN-LICENSE-URL-ONLY'
                    }
                }
                if ($license -like 'UNKNOWN*') {
                    $cachedLicense = Get-NugetLicenseFromCache -Name $name -Version $version
                    if ($null -ne $cachedLicense) {
                        $license = [string]$cachedLicense.license
                        $licenseUrl = [string]$cachedLicense.licenseUrl
                        $source = [string]$cachedLicense.source
                    }
                }
                $entry = [ordered]@{
                    name = $name
                    version = $version
                    ecosystem = 'nuget'
                    license = $license
                    licenseUrl = $licenseUrl
                    source = $source
                }
                $Packages.Add($entry)
            }
        }
    }
}

function Get-PnpmPackageDirectory {
    param(
        [Parameter(Mandatory)][string]$PnpmRoot,
        [Parameter(Mandatory)][string]$Name,
        [Parameter(Mandatory)][string]$Version
    )
    # pnpm stores packages under node_modules/.pnpm/<spec>/node_modules/<name>/package.json
    # where <spec> may include peer-dep annotations like "vue@3.5.41(typescript@5.9.3)".
    # Try both the full spec and the simplified "<name>@<version>" form.
    $candidates = @()
    $candidates += "$Name@$Version"
    $strippedVersion = $Version -replace '\(.+$', ''
    if ($strippedVersion -ne $Version) {
        $candidates += "$Name@$strippedVersion"
    }
    foreach ($spec in $candidates) {
        $illegal = [System.IO.Path]::GetInvalidFileNameChars() -join ''
        # pnpm uses literal parens in directory names, so only strip characters that are illegal on Windows.
        $safeSpec = $spec
        foreach ($c in [System.IO.Path]::GetInvalidFileNameChars()) {
            $safeSpec = $safeSpec.Replace([string]$c, '_')
        }
        $pkgJsonPath = Join-Path $PnpmRoot "$safeSpec\node_modules\$Name\package.json"
        if ([System.IO.File]::Exists($pkgJsonPath)) {
            return $pkgJsonPath
        }
    }
    return $null
}

function Read-PnpmLicenses {
    param(
        [Parameter(Mandatory)][string]$FrontendRoot,
        [Parameter()][System.Collections.Generic.List[object]]$Packages
    )
    if ($null -eq $Packages) { return }
    $lockPath = Join-Path $FrontendRoot 'pnpm-lock.yaml'
    if (-not [System.IO.File]::Exists($lockPath)) {
        Write-Warning "pnpm-lock.yaml not found: $lockPath"
        return
    }
    $pnpmRoot = Join-Path $FrontendRoot 'node_modules\.pnpm'
    if (-not [System.IO.Directory]::Exists($pnpmRoot)) {
        Write-Warning "pnpm store not found: $pnpmRoot (run 'pnpm install' before license extraction)."
    }

    $installedPackages = @{}
    if ([System.IO.Directory]::Exists($pnpmRoot)) {
        foreach ($packageJsonFile in @(Get-ChildItem -LiteralPath $pnpmRoot -Filter 'package.json' -File -Recurse -ErrorAction SilentlyContinue)) {
            try {
                $packageJson = [System.IO.File]::ReadAllText($packageJsonFile.FullName) | ConvertFrom-Json
                $packageName = [string]$packageJson.name
                $packageVersion = [string]$packageJson.version
                if (-not [string]::IsNullOrWhiteSpace($packageName) -and -not [string]::IsNullOrWhiteSpace($packageVersion)) {
                    $installedPackages["$packageName|$packageVersion"] = $packageJsonFile.FullName
                }
            }
            catch {
                # An unreadable package manifest is handled as missing below.
            }
        }
    }

    $lockText = [System.IO.File]::ReadAllText($lockPath)
    $packagesSection = [System.Text.RegularExpressions.Regex]::Match(
        $lockText,
        "(?ms)^packages:\s*\r?\n(?<body>.*?)(?=^[a-zA-Z]+:|\Z)"
    )
    if (-not $packagesSection.Success) {
        Write-Warning "Could not locate 'packages:' section in $lockPath"
        return
    }
    $body = $packagesSection.Groups['body'].Value
    $entryRegex = [System.Text.RegularExpressions.Regex]::new(
        "(?m)^\s{2}(?<spec>[^:\r\n]+):\s*\r?\n"
    )
    $matches = $entryRegex.Matches($body)
    $seen = @{}
    foreach ($m in $matches) {
        $spec = $m.Groups['spec'].Value.Trim().Trim("'").Trim('"')
        if ([string]::IsNullOrWhiteSpace($spec)) { continue }
        $atIndex = -1
        if ($spec.StartsWith('@')) {
            $atIndex = $spec.IndexOf('@', 1)
        }
        else {
            $atIndex = $spec.IndexOf('@')
        }
        if ($atIndex -le 0 -or $atIndex -ge ($spec.Length - 1)) {
            continue
        }
        $name = $spec.Substring(0, $atIndex)
        $version = $spec.Substring($atIndex + 1)
        $version = $version -replace '\(.+$', ''
        if ([string]::IsNullOrWhiteSpace($name) -or [string]::IsNullOrWhiteSpace($version)) {
            continue
        }
        $key = "$name|$version"
        if ($seen.ContainsKey($key)) { continue }
        $seen[$key] = $true

        if (-not $installedPackages.ContainsKey($key)) {
            # Platform-specific optional packages absent from this build are not part of the release input.
            continue
        }

        $license = 'UNKNOWN'
        $licenseUrl = $null
        $source = 'pnpm-lock.yaml'
        if ([System.IO.Directory]::Exists($pnpmRoot)) {
            $pkgJsonPath = [string]$installedPackages[$key]
            if ($null -ne $pkgJsonPath -and [System.IO.File]::Exists($pkgJsonPath)) {
                try {
                    $pkgJson = [System.IO.File]::ReadAllText($pkgJsonPath) | ConvertFrom-Json
                    $licenseProp = $pkgJson.PSObject.Properties['license']
                    if ($null -ne $licenseProp -and $null -ne $licenseProp.Value) {
                        $licenseValue = $licenseProp.Value
                        if ($licenseValue -is [string]) {
                            $license = [string]$licenseValue
                        }
                        elseif ($null -ne $licenseValue.type) {
                            $license = [string]$licenseValue.type
                        }
                        elseif ($null -ne $licenseValue.name) {
                            $license = [string]$licenseValue.name
                        }
                    }
                    elseif ($null -ne $pkgJson.PSObject.Properties['licenses']) {
                        $legacyLicenses = @($pkgJson.PSObject.Properties['licenses'].Value)
                        if ($legacyLicenses.Count -gt 0) {
                            $legacyLicense = $legacyLicenses[0]
                            if ($legacyLicense -is [string]) {
                                $license = [string]$legacyLicense
                            }
                            elseif ($null -ne $legacyLicense.PSObject.Properties['type']) {
                                $license = [string]$legacyLicense.PSObject.Properties['type'].Value
                            }
                            elseif ($null -ne $legacyLicense.PSObject.Properties['name']) {
                                $license = [string]$legacyLicense.PSObject.Properties['name'].Value
                            }
                        }
                    }
                    $licenseUrlProp = $pkgJson.PSObject.Properties['licenseUrl']
                    if ($null -ne $licenseUrlProp -and $null -ne $licenseUrlProp.Value) {
                        $licenseUrl = [string]$licenseUrlProp.Value
                    }
                    $source = $pkgJsonPath
                }
                catch {
                    # leave UNKNOWN
                }
            }
        }
        $entry = [ordered]@{
            name = $name
            version = $version
            ecosystem = 'npm'
            license = $license
            licenseUrl = $licenseUrl
            source = $source
        }
        $Packages.Add($entry)
    }
}

# === Main ===

$canonicalReleaseRoot = Get-CanonicalDirectory -Path $ReleaseRoot
$resolvedRepoRoot = Resolve-RepositoryRootPath -ReleaseRoot $canonicalReleaseRoot -RepositoryRoot $RepositoryRoot
$backendRoot = Join-Path $resolvedRepoRoot 'backend'
$frontendRoot = Join-Path $resolvedRepoRoot 'frontend'

if (-not [System.IO.Directory]::Exists($backendRoot)) {
    throw "Backend directory not found: $backendRoot"
}
if (-not [System.IO.Directory]::Exists($frontendRoot)) {
    throw "Frontend directory not found: $frontendRoot"
}

$canonicalOutputPath = [System.IO.Path]::GetFullPath($OutputPath)
if (-not $canonicalOutputPath.EndsWith('.json', [System.StringComparison]::OrdinalIgnoreCase)) {
    $canonicalOutputPath = Join-Path $canonicalOutputPath 'license-inventory.json'
}
$outputDir = [System.IO.Path]::GetDirectoryName($canonicalOutputPath)
if (-not [System.IO.Directory]::Exists($outputDir)) {
    New-Item -ItemType Directory -Force -Path $outputDir | Out-Null
}

$packages = New-Object System.Collections.Generic.List[object]
Read-NugetLicenses -BackendRoot $backendRoot -Packages $packages
Read-PnpmLicenses -FrontendRoot $frontendRoot -Packages $packages

$unknownCount = 0
foreach ($p in $packages) {
    if ($p.license -eq 'UNKNOWN' -or $p.license -like 'UNKNOWN-*') {
        $unknownCount++
    }
}

$inventory = [ordered]@{
    generatedAt = [System.DateTimeOffset]::UtcNow.ToString('o')
    packages = $packages
    packageCount = $packages.Count
    unknownLicenseCount = $unknownCount
    notes = @(
        "NuGet licenses are extracted from packages.lock.json when NuGet records one; the v2 lock schema typically does not store license fields, so entries are marked UNKNOWN and require manual review via the upstream NuGet package metadata.",
        "npm licenses are extracted from the package.json 'license' field of each installed package under node_modules/.pnpm. Packages absent from the pnpm store are marked UNKNOWN and require manual review."
    )
}

$jsonText = $inventory | ConvertTo-Json -Depth 20
[System.IO.File]::WriteAllText(
    $canonicalOutputPath,
    $jsonText + [System.Environment]::NewLine,
    [System.Text.UTF8Encoding]::new($false))

Write-Output "LICENSE_INVENTORY=$canonicalOutputPath"
Write-Output "LICENSE_PACKAGES=$($packages.Count)"
Write-Output "LICENSE_UNKNOWN=$unknownCount"

if ($FailOnUnknown -and $unknownCount -gt 0) {
    throw "License inventory contains $unknownCount package(s) with UNKNOWN license metadata."
}
