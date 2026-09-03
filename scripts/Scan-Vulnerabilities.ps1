#requires -Version 5.1

[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string]$ReleaseRoot,

    [Parameter(Mandatory)]
    [string]$SbomPath,

    [Parameter(Mandatory)]
    [string]$OutputPath,

    [Parameter()]
    [string]$RepositoryRoot,

    [Parameter()]
    [string]$NpmAuditRegistry = 'https://registry.npmjs.org',

    [Parameter()]
    [switch]$RequireAutomated,

    [Parameter()]
    [ValidateSet('None', 'Low', 'Medium', 'High', 'Critical')]
    [string]$FailOnSeverity = 'None'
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

function Get-JsonPropertyValue {
    param(
        [AllowNull()][object]$Object,
        [Parameter(Mandatory)][string]$Name
    )
    if ($null -eq $Object) { return $null }
    $property = $Object.PSObject.Properties[$Name]
    if ($null -eq $property) { return $null }
    return $property.Value
}

function Read-SbomComponents {
    param([Parameter(Mandatory)][string]$SbomPath)
    if (-not [System.IO.File]::Exists($SbomPath)) {
        throw "SBOM file does not exist: $SbomPath"
    }
    $sbomText = [System.IO.File]::ReadAllText($SbomPath)
    $sbom = $sbomText | ConvertFrom-Json
    if ((Get-JsonPropertyValue -Object $sbom -Name 'bomFormat') -ne 'CycloneDX') {
        throw 'SBOM must be a CycloneDX document.'
    }
    $sbomComponents = Get-JsonPropertyValue -Object $sbom -Name 'components'
    if ($null -eq $sbomComponents) {
        return @()
    }
    $components = @()
    foreach ($c in @($sbomComponents)) {
        $components += [ordered]@{
            name = [string](Get-JsonPropertyValue -Object $c -Name 'name')
            version = [string](Get-JsonPropertyValue -Object $c -Name 'version')
            purl = [string](Get-JsonPropertyValue -Object $c -Name 'purl')
        }
    }
    return $components
}

function Invoke-TrivyScan {
    param(
        [Parameter(Mandatory)][string]$SbomPath,
        [Parameter(Mandatory)][string]$OutputPath
    )
    $intermediate = Join-Path $env:TEMP "dps-trivy-vuln-$([System.Guid]::NewGuid().ToString('N')).json"
    try {
        & trivy sbom --quiet --format json --output $intermediate $SbomPath 2>&1 | Out-Null
        if ($LASTEXITCODE -eq 0 -and [System.IO.File]::Exists($intermediate)) {
            Copy-Item -LiteralPath $intermediate -Destination $OutputPath -Force
            return $true
        }
        return $false
    }
    finally {
        if ([System.IO.File]::Exists($intermediate)) {
            Remove-Item -LiteralPath $intermediate -Force -ErrorAction SilentlyContinue
        }
    }
}

function Invoke-GrypeScan {
    param(
        [Parameter(Mandatory)][string]$SbomPath,
        [Parameter(Mandatory)][string]$OutputPath
    )
    $intermediate = Join-Path $env:TEMP "dps-grype-vuln-$([System.Guid]::NewGuid().ToString('N')).json"
    try {
        & grype sbom --quiet --output json --file $intermediate $SbomPath 2>&1 | Out-Null
        if ($LASTEXITCODE -eq 0 -and [System.IO.File]::Exists($intermediate)) {
            Copy-Item -LiteralPath $intermediate -Destination $OutputPath -Force
            return $true
        }
        return $false
    }
    finally {
        if ([System.IO.File]::Exists($intermediate)) {
            Remove-Item -LiteralPath $intermediate -Force -ErrorAction SilentlyContinue
        }
    }
}

function Write-Report {
    param(
        [Parameter(Mandatory)][string]$OutputPath,
        [Parameter(Mandatory)][string]$ToolUsed,
        [Parameter(Mandatory)][bool]$ScannedAutomatically,
        [Parameter(Mandatory)][System.Collections.IList]$Components,
        [Parameter(Mandatory)][System.Collections.IList]$Vulnerabilities,
        [Parameter()][string]$Notes
    )
    $report = [ordered]@{
        scannedAt = [System.DateTimeOffset]::UtcNow.ToString('o')
        toolUsed = $ToolUsed
        scannedAutomatically = $ScannedAutomatically
        sbomPath = ''
        componentsScanned = $Components.Count
        components = $Components
        vulnerabilities = $Vulnerabilities
        vulnerabilityCount = $Vulnerabilities.Count
    }
    if (-not [string]::IsNullOrWhiteSpace($Notes)) {
        $report['notes'] = $Notes
    }
    $dir = [System.IO.Path]::GetDirectoryName($OutputPath)
    if (-not [System.IO.Directory]::Exists($dir)) {
        New-Item -ItemType Directory -Force -Path $dir | Out-Null
    }
    $jsonText = $report | ConvertTo-Json -Depth 20
    [System.IO.File]::WriteAllText(
        $OutputPath,
        $jsonText + [System.Environment]::NewLine,
        [System.Text.UTF8Encoding]::new($false))
}

function Convert-TrivyReport {
    param([Parameter(Mandatory)][object]$Report)
    $items = New-Object System.Collections.Generic.List[object]
    foreach ($result in @(Get-JsonPropertyValue -Object $Report -Name 'Results')) {
        foreach ($vulnerability in @(Get-JsonPropertyValue -Object $result -Name 'Vulnerabilities')) {
            if ($null -eq $vulnerability) { continue }
            $items.Add([ordered]@{
                id = [string](Get-JsonPropertyValue -Object $vulnerability -Name 'VulnerabilityID')
                severity = [string](Get-JsonPropertyValue -Object $vulnerability -Name 'Severity')
                package = [string](Get-JsonPropertyValue -Object $vulnerability -Name 'PkgName')
                installedVersion = [string](Get-JsonPropertyValue -Object $vulnerability -Name 'InstalledVersion')
                fixedVersion = [string](Get-JsonPropertyValue -Object $vulnerability -Name 'FixedVersion')
                title = [string](Get-JsonPropertyValue -Object $vulnerability -Name 'Title')
            })
        }
    }
    return $items.ToArray()
}

function Convert-GrypeReport {
    param([Parameter(Mandatory)][object]$Report)
    $items = New-Object System.Collections.Generic.List[object]
    foreach ($match in @(Get-JsonPropertyValue -Object $Report -Name 'matches')) {
        if ($null -eq $match) { continue }
        $vulnerability = Get-JsonPropertyValue -Object $match -Name 'vulnerability'
        $artifact = Get-JsonPropertyValue -Object $match -Name 'artifact'
        $fix = Get-JsonPropertyValue -Object $vulnerability -Name 'fix'
        $fixedVersions = @(Get-JsonPropertyValue -Object $fix -Name 'versions')
        $items.Add([ordered]@{
            id = [string](Get-JsonPropertyValue -Object $vulnerability -Name 'id')
            severity = [string](Get-JsonPropertyValue -Object $vulnerability -Name 'severity')
            package = [string](Get-JsonPropertyValue -Object $artifact -Name 'name')
            installedVersion = [string](Get-JsonPropertyValue -Object $artifact -Name 'version')
            fixedVersion = [string]($fixedVersions -join ',')
            title = [string](Get-JsonPropertyValue -Object $vulnerability -Name 'description')
        })
    }
    return $items.ToArray()
}

function Convert-NugetAuditReport {
    param([Parameter(Mandatory)][object]$Report)
    $items = New-Object System.Collections.Generic.List[object]
    foreach ($project in @(Get-JsonPropertyValue -Object $Report -Name 'projects')) {
        foreach ($framework in @(Get-JsonPropertyValue -Object $project -Name 'frameworks')) {
            foreach ($collectionName in @('topLevelPackages', 'transitivePackages')) {
                foreach ($package in @(Get-JsonPropertyValue -Object $framework -Name $collectionName)) {
                    if ($null -eq $package) { continue }
                    foreach ($vulnerability in @(Get-JsonPropertyValue -Object $package -Name 'vulnerabilities')) {
                        if ($null -eq $vulnerability) { continue }
                        $advisoryUrl = [string](Get-JsonPropertyValue -Object $vulnerability -Name 'advisoryurl')
                        if ([string]::IsNullOrWhiteSpace($advisoryUrl)) {
                            $advisoryUrl = [string](Get-JsonPropertyValue -Object $vulnerability -Name 'advisoryUrl')
                        }
                        $items.Add([ordered]@{
                            id = $advisoryUrl
                            severity = [string](Get-JsonPropertyValue -Object $vulnerability -Name 'severity')
                            package = [string](Get-JsonPropertyValue -Object $package -Name 'id')
                            installedVersion = [string](Get-JsonPropertyValue -Object $package -Name 'resolvedVersion')
                            fixedVersion = ''
                            title = $advisoryUrl
                        })
                    }
                }
            }
        }
    }
    return $items.ToArray()
}

function Convert-PnpmAuditReport {
    param([Parameter(Mandatory)][object]$Report)
    $items = New-Object System.Collections.Generic.List[object]
    $advisories = Get-JsonPropertyValue -Object $Report -Name 'advisories'
    if ($null -eq $advisories) { return @() }
    foreach ($property in $advisories.PSObject.Properties) {
        $advisory = $property.Value
        $items.Add([ordered]@{
            id = [string](Get-JsonPropertyValue -Object $advisory -Name 'github_advisory_id')
            severity = [string](Get-JsonPropertyValue -Object $advisory -Name 'severity')
            package = [string](Get-JsonPropertyValue -Object $advisory -Name 'module_name')
            installedVersion = [string](Get-JsonPropertyValue -Object $advisory -Name 'vulnerable_versions')
            fixedVersion = [string](Get-JsonPropertyValue -Object $advisory -Name 'patched_versions')
            title = [string](Get-JsonPropertyValue -Object $advisory -Name 'title')
        })
    }
    return $items.ToArray()
}

function ConvertFrom-JsonCommandOutput {
    param(
        [Parameter(Mandatory)][string]$Output,
        [Parameter(Mandatory)][string]$CommandName
    )
    $jsonStart = $Output.IndexOf('{')
    if ($jsonStart -lt 0) {
        throw "$CommandName did not return JSON output."
    }
    try {
        return $Output.Substring($jsonStart) | ConvertFrom-Json
    }
    catch {
        throw "$CommandName returned invalid JSON: $($_.Exception.Message)"
    }
}

function Assert-VulnerabilityPolicy {
    param(
        [Parameter(Mandatory)][bool]$ScannedAutomatically,
        [Parameter(Mandatory)][System.Collections.IList]$Vulnerabilities
    )
    if ($RequireAutomated -and -not $ScannedAutomatically) {
        throw 'BLOCKED_ENVIRONMENT: Production vulnerability gate requires a successful supported automated scan.'
    }
    if ($FailOnSeverity -eq 'None') { return }

    $rank = @{ Unknown = 0; Negligible = 1; Low = 2; Medium = 3; High = 4; Critical = 5 }
    $threshold = $rank[$FailOnSeverity]
    $blocking = @($Vulnerabilities | Where-Object {
        $severity = [string]$_.severity
        $severityName = if ([string]::IsNullOrWhiteSpace($severity)) {
            'Unknown'
        }
        else {
            $severity.Substring(0, 1).ToUpperInvariant() + $severity.Substring(1).ToLowerInvariant()
        }
        $severityRank = if ($rank.ContainsKey($severityName)) { $rank[$severityName] } else { 0 }
        $severityRank -ge $threshold
    })
    if ($blocking.Count -gt 0) {
        throw "Vulnerability policy rejected $($blocking.Count) finding(s) at or above $FailOnSeverity severity."
    }
}

# === Main ===

$canonicalReleaseRoot = Get-CanonicalDirectory -Path $ReleaseRoot
$canonicalSbomPath = [System.IO.Path]::GetFullPath($SbomPath)
if (-not [System.IO.File]::Exists($canonicalSbomPath)) {
    throw "SBOM file does not exist: $canonicalSbomPath"
}
$canonicalOutputPath = [System.IO.Path]::GetFullPath($OutputPath)
if (-not $canonicalOutputPath.EndsWith('.json', [System.StringComparison]::OrdinalIgnoreCase)) {
    $canonicalOutputPath = Join-Path $canonicalOutputPath 'vulnerability-report.json'
}
$outputDir = [System.IO.Path]::GetDirectoryName($canonicalOutputPath)
if (-not [System.IO.Directory]::Exists($outputDir)) {
    New-Item -ItemType Directory -Force -Path $outputDir | Out-Null
}

$components = Read-SbomComponents -SbomPath $canonicalSbomPath
$vulnerabilities = @()
$toolUsed = $null
$scannedAutomatically = $false
$notes = $null

if (Test-CommandAvailable -Name 'trivy') {
    $toolUsed = 'trivy'
    $scannedAutomatically = $true
    $invoked = Invoke-TrivyScan -SbomPath $canonicalSbomPath -OutputPath $canonicalOutputPath
    if (-not $invoked) {
        $scannedAutomatically = $false
        $notes = "trivy was detected but the scan did not complete successfully. Manual review required."
    }
    else {
        $rawReport = Get-Content -LiteralPath $canonicalOutputPath -Raw | ConvertFrom-Json
        $vulnerabilities = @(Convert-TrivyReport -Report $rawReport)
        Write-Report -OutputPath $canonicalOutputPath -ToolUsed $toolUsed -ScannedAutomatically $true -Components $components -Vulnerabilities $vulnerabilities
        Write-Output "VULNERABILITY_REPORT=$canonicalOutputPath"
        Write-Output "VULNERABILITY_TOOL=$toolUsed"
        Write-Output "VULNERABILITY_AUTO=$scannedAutomatically"
        Write-Output "VULNERABILITY_COUNT=$($vulnerabilities.Count)"
        Assert-VulnerabilityPolicy -ScannedAutomatically $true -Vulnerabilities $vulnerabilities
        return
    }
}
elseif (Test-CommandAvailable -Name 'grype') {
    $toolUsed = 'grype'
    $scannedAutomatically = $true
    $invoked = Invoke-GrypeScan -SbomPath $canonicalSbomPath -OutputPath $canonicalOutputPath
    if (-not $invoked) {
        $scannedAutomatically = $false
        $notes = "grype was detected but the scan did not complete successfully. Manual review required."
    }
    else {
        $rawReport = Get-Content -LiteralPath $canonicalOutputPath -Raw | ConvertFrom-Json
        $vulnerabilities = @(Convert-GrypeReport -Report $rawReport)
        Write-Report -OutputPath $canonicalOutputPath -ToolUsed $toolUsed -ScannedAutomatically $true -Components $components -Vulnerabilities $vulnerabilities
        Write-Output "VULNERABILITY_REPORT=$canonicalOutputPath"
        Write-Output "VULNERABILITY_TOOL=$toolUsed"
        Write-Output "VULNERABILITY_AUTO=$scannedAutomatically"
        Write-Output "VULNERABILITY_COUNT=$($vulnerabilities.Count)"
        Assert-VulnerabilityPolicy -ScannedAutomatically $true -Vulnerabilities $vulnerabilities
        return
    }
}

if (-not $scannedAutomatically -and
    -not [string]::IsNullOrWhiteSpace($RepositoryRoot) -and
    (Test-CommandAvailable -Name 'dotnet') -and
    (Test-CommandAvailable -Name 'corepack')) {
    try {
        $canonicalRepositoryRoot = Get-CanonicalDirectory -Path $RepositoryRoot
        $solutionPath = Join-Path $canonicalRepositoryRoot 'backend\DPS.slnx'
        $frontendRoot = Join-Path $canonicalRepositoryRoot 'frontend'
        if (-not [System.IO.File]::Exists($solutionPath) -or -not [System.IO.Directory]::Exists($frontendRoot)) {
            throw 'RepositoryRoot does not contain backend/DPS.slnx and frontend.'
        }

        $nugetOutput = (& dotnet list $solutionPath package --vulnerable --include-transitive --format json --output-version 1 2>&1 | Out-String)
        if ($LASTEXITCODE -ne 0) {
            throw "dotnet package vulnerability audit failed with exit code $LASTEXITCODE."
        }
        $nugetReport = ConvertFrom-JsonCommandOutput -Output $nugetOutput -CommandName 'dotnet package vulnerability audit'

        $pnpmOutput = (& corepack pnpm@10.26.1 --dir $frontendRoot audit --prod --json --registry $NpmAuditRegistry 2>&1 | Out-String)
        $pnpmReport = ConvertFrom-JsonCommandOutput -Output $pnpmOutput -CommandName 'pnpm audit'
        if ($null -ne (Get-JsonPropertyValue -Object $pnpmReport -Name 'error')) {
            $auditError = Get-JsonPropertyValue -Object $pnpmReport -Name 'error'
            throw "pnpm audit endpoint failed: $([string](Get-JsonPropertyValue -Object $auditError -Name 'message'))"
        }

        $vulnerabilityList = New-Object System.Collections.Generic.List[object]
        foreach ($finding in @(Convert-NugetAuditReport -Report $nugetReport)) { $vulnerabilityList.Add($finding) }
        foreach ($finding in @(Convert-PnpmAuditReport -Report $pnpmReport)) { $vulnerabilityList.Add($finding) }
        $vulnerabilities = $vulnerabilityList.ToArray()
        $toolUsed = 'dotnet-list+pnpm-audit'
        $scannedAutomatically = $true
        $notes = 'Fallback automated audit used NuGet advisory sources and the configured npm audit registry.'
        Write-Report -OutputPath $canonicalOutputPath -ToolUsed $toolUsed -ScannedAutomatically $true -Components $components -Vulnerabilities $vulnerabilities -Notes $notes
        Write-Output "VULNERABILITY_REPORT=$canonicalOutputPath"
        Write-Output "VULNERABILITY_TOOL=$toolUsed"
        Write-Output 'VULNERABILITY_AUTO=True'
        Write-Output "VULNERABILITY_COUNT=$($vulnerabilities.Count)"
        Assert-VulnerabilityPolicy -ScannedAutomatically $true -Vulnerabilities $vulnerabilities
        return
    }
    catch {
        $notes = "Package-manager vulnerability audit did not complete successfully: $($_.Exception.Message)"
        $scannedAutomatically = $false
    }
}

if (-not $scannedAutomatically) {
    $toolUsed = if ([string]::IsNullOrWhiteSpace($toolUsed)) { 'manual-review-required' } else { $toolUsed }
    if ([string]::IsNullOrWhiteSpace($notes)) {
        $notes = "No supported vulnerability scanner (trivy or grype) was detected on PATH. The SBOM has been recorded; perform an external vulnerability scan against the SBOM and replace this file with the tool output."
    }
    Write-Report `
        -OutputPath $canonicalOutputPath `
        -ToolUsed $toolUsed `
        -ScannedAutomatically $false `
        -Components $components `
        -Vulnerabilities $vulnerabilities `
        -Notes $notes
}

Write-Output "VULNERABILITY_REPORT=$canonicalOutputPath"
Write-Output "VULNERABILITY_TOOL=$toolUsed"
Write-Output "VULNERABILITY_AUTO=$scannedAutomatically"
Write-Output "VULNERABILITY_COUNT=$($vulnerabilities.Count)"
Assert-VulnerabilityPolicy -ScannedAutomatically $scannedAutomatically -Vulnerabilities $vulnerabilities
