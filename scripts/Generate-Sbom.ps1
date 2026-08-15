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
    [string]$ApplicationName = 'Domec.DPS',

    [Parameter()]
    [string]$ApplicationVersion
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

function Get-NugetPurl {
    param(
        [Parameter(Mandatory)][string]$Name,
        [Parameter(Mandatory)][string]$Version
    )
    $lowerName = $Name.ToLowerInvariant()
    return "pkg:nuget/$lowerName@$Version"
}

function Get-NpmPurl {
    param(
        [Parameter(Mandatory)][string]$Name,
        [Parameter(Mandatory)][string]$Version
    )
    if ($Name.StartsWith('@')) {
        $encoded = '@' + ($Name.Substring(1) -replace '/', '%2F')
    }
    else {
        $encoded = $Name -replace '/', '%2F'
    }
    return "pkg:npm/$encoded@$Version"
}

function Add-ComponentIfMissing {
    param(
        [Parameter()][System.Collections.Generic.List[object]]$Components,
        [Parameter(Mandatory)][string]$Name,
        [Parameter(Mandatory)][string]$Version,
        [Parameter(Mandatory)][string]$Purl,
        [Parameter()][string]$Scope
    )
    if ($null -eq $Components) { return }
    foreach ($existing in $Components) {
        if ($existing.purl -eq $Purl) { return }
    }
    $component = [ordered]@{
        type = 'library'
        'bom-ref' = $Purl
        name = $Name
        version = $Version
        purl = $Purl
    }
    if (-not [string]::IsNullOrWhiteSpace($Scope)) {
        $component['scope'] = $Scope
    }
    $Components.Add($component)
}

function Read-NugetDependencies {
    param(
        [Parameter(Mandatory)][string]$BackendRoot,
        [Parameter()][System.Collections.Generic.List[object]]$Components
    )
    if ($null -eq $Components) { return }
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
                $purl = Get-NugetPurl -Name $name -Version $version
                Add-ComponentIfMissing -Components $Components -Name $name -Version $version -Purl $purl
            }
        }
    }
}

function Read-PnpmDependencies {
    param(
        [Parameter(Mandatory)][string]$FrontendRoot,
        [Parameter()][System.Collections.Generic.List[object]]$Components
    )
    if ($null -eq $Components) { return }
    $lockPath = Join-Path $FrontendRoot 'pnpm-lock.yaml'
    if (-not [System.IO.File]::Exists($lockPath)) {
        Write-Warning "pnpm-lock.yaml not found: $lockPath"
        return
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
        $purl = Get-NpmPurl -Name $name -Version $version
        Add-ComponentIfMissing -Components $Components -Name $name -Version $version -Purl $purl
    }
}

function Invoke-CycloneDxCli {
    param(
        [Parameter(Mandatory)][string]$BackendRoot,
        [Parameter(Mandatory)][string]$FrontendRoot,
        [Parameter(Mandatory)][string]$OutputPath
    )
    $cycloneDxArgs = @()
    $used = $false
    $tmpOut = $OutputPath
    if (-not $tmpOut.EndsWith('.json', [System.StringComparison]::OrdinalIgnoreCase)) {
        $tmpOut = Join-Path $tmpOut 'sbom.cdx.json'
    }
    $tmpDir = [System.IO.Path]::GetDirectoryName($tmpOut)
    if (-not [System.IO.Directory]::Exists($tmpDir)) {
        New-Item -ItemType Directory -Force -Path $tmpDir | Out-Null
    }
    if (Test-CommandAvailable -Name 'dotnet') {
        $csprojFiles = @(Get-ChildItem -LiteralPath $BackendRoot -Filter '*.csproj' -Recurse -File -Force -ErrorAction SilentlyContinue)
        if ($csprojFiles.Count -gt 0) {
            $combinedJson = $null
            foreach ($csproj in $csprojFiles) {
                $intermediate = Join-Path $env:TEMP "dps-sbom-$(($csproj.BaseName))-$([System.Guid]::NewGuid().ToString('N')).json"
                $args = @('cyclonedx', $csproj.FullName, '--json', '--out', $intermediate, '--no-dev')
                & dotnet @args 2>&1 | Out-Null
                if ((-not $LASTEXITCODE) -and [System.IO.File]::Exists($intermediate)) {
                    $intermediateJson = [System.IO.File]::ReadAllText($intermediate) | ConvertFrom-Json
                    if ($null -ne $intermediateJson.components) {
                        if ($null -eq $combinedJson) {
                            $combinedJson = $intermediateJson
                        }
                        else {
                            $combinedJson.components += $intermediateJson.components
                        }
                    }
                    Remove-Item -LiteralPath $intermediate -Force -ErrorAction SilentlyContinue
                }
            }
            if ($null -ne $combinedJson) {
                [System.IO.File]::WriteAllText(
                    $tmpOut,
                    ($combinedJson | ConvertTo-Json -Depth 20) + [System.Environment]::NewLine,
                    [System.Text.UTF8Encoding]::new($false))
                $used = $true
            }
        }
    }
    return $used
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

# Resolve output path
$canonicalOutput = [System.IO.Path]::GetFullPath($OutputPath)
if (-not $canonicalOutput.EndsWith('.json', [System.StringComparison]::OrdinalIgnoreCase)) {
    $canonicalOutput = Join-Path $canonicalOutput 'sbom.cdx.json'
}
$outputDir = [System.IO.Path]::GetDirectoryName($canonicalOutput)
if (-not [System.IO.Directory]::Exists($outputDir)) {
    New-Item -ItemType Directory -Force -Path $outputDir | Out-Null
}

# Try external tools first
$externalToolUsed = $false
$externalToolName = $null
if (Test-CommandAvailable -Name 'syft') {
    $externalToolName = 'syft'
    try {
        $tmpJson = Join-Path $env:TEMP "dps-syft-sbom-$([System.Guid]::NewGuid().ToString('N')).json"
        & syft dir "$resolvedRepoRoot" --output "cyclonedx-json=$tmpJson" 2>&1 | Out-Null
        if ((-not $LASTEXITCODE) -and [System.IO.File]::Exists($tmpJson)) {
            Copy-Item -LiteralPath $tmpJson -Destination $canonicalOutput -Force
            Remove-Item -LiteralPath $tmpJson -Force -ErrorAction SilentlyContinue
            $externalToolUsed = $true
        }
        elseif ([System.IO.File]::Exists($tmpJson)) {
            Remove-Item -LiteralPath $tmpJson -Force -ErrorAction SilentlyContinue
        }
    }
    catch {
        Write-Warning "syft invocation failed: $($_.Exception.Message)"
    }
}

if (-not $externalToolUsed -and (Test-CommandAvailable -Name 'cyclonedx')) {
    $externalToolName = 'cyclonedx-cli'
    try {
        $externalToolUsed = Invoke-CycloneDxCli -BackendRoot $backendRoot -FrontendRoot $frontendRoot -OutputPath $canonicalOutput
    }
    catch {
        Write-Warning "cyclonedx-cli invocation failed: $($_.Exception.Message)"
    }
}

if (-not $externalToolUsed) {
    $components = New-Object System.Collections.Generic.List[object]
    Read-NugetDependencies -BackendRoot $backendRoot -Components $components
    Read-PnpmDependencies -FrontendRoot $frontendRoot -Components $components

    $appVersion = $ApplicationVersion
    if ([string]::IsNullOrWhiteSpace($appVersion)) {
        $releaseMetadataPath = Join-Path $canonicalReleaseRoot 'release-metadata.json'
        if ([System.IO.File]::Exists($releaseMetadataPath)) {
            try {
                $releaseMetadata = [System.IO.File]::ReadAllText($releaseMetadataPath) | ConvertFrom-Json
                if ($null -ne $releaseMetadata.releaseId) {
                    $appVersion = [string]$releaseMetadata.releaseId
                }
            }
            catch {
                # ignore
            }
        }
    }
    if ([string]::IsNullOrWhiteSpace($appVersion)) {
        $appVersion = 'unspecified'
    }

    $sbom = [ordered]@{
        bomFormat = 'CycloneDX'
        specVersion = '1.5'
        serialNumber = "urn:uuid:$([System.Guid]::NewGuid().ToString('D').ToLowerInvariant())"
        version = 1
        metadata = [ordered]@{
            timestamp = [System.DateTimeOffset]::UtcNow.ToString('o')
            tools = @(
                [ordered]@{
                    vendor = 'Domec'
                    name = 'Generate-Sbom.ps1'
                    version = '1.0.0'
                }
            )
            component = [ordered]@{
                type = 'application'
                'bom-ref' = "$ApplicationName@$appVersion"
                name = $ApplicationName
                version = $appVersion
            }
            properties = @(
                [ordered]@{
                    name = 'dps:releaseRoot'
                    value = $canonicalReleaseRoot
                }
            )
        }
        components = $components
    }

    $jsonText = $sbom | ConvertTo-Json -Depth 20
    [System.IO.File]::WriteAllText(
        $canonicalOutput,
        $jsonText + [System.Environment]::NewLine,
        [System.Text.UTF8Encoding]::new($false))
}

Write-Output "SBOM_OUTPUT=$canonicalOutput"
Write-Output "SBOM_TOOL=$($externalToolName)"
if (-not $externalToolUsed) {
    Write-Output "SBOM_COMPONENTS=$((Get-Content -LiteralPath $canonicalOutput -Raw | ConvertFrom-Json).components.Count)"
}
