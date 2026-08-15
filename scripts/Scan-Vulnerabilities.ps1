#requires -Version 5.1

[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string]$ReleaseRoot,

    [Parameter(Mandatory)]
    [string]$SbomPath,

    [Parameter(Mandatory)]
    [string]$OutputPath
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

function Read-SbomComponents {
    param([Parameter(Mandatory)][string]$SbomPath)
    if (-not [System.IO.File]::Exists($SbomPath)) {
        throw "SBOM file does not exist: $SbomPath"
    }
    $sbomText = [System.IO.File]::ReadAllText($SbomPath)
    $sbom = $sbomText | ConvertFrom-Json
    if ($null -eq $sbom.components) {
        return @()
    }
    $components = @()
    foreach ($c in $sbom.components) {
        $components += [ordered]@{
            name = $c.name
            version = $c.version
            purl = $c.purl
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
        Write-Output "VULNERABILITY_REPORT=$canonicalOutputPath"
        Write-Output "VULNERABILITY_TOOL=$toolUsed"
        Write-Output "VULNERABILITY_AUTO=$scannedAutomatically"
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
        Write-Output "VULNERABILITY_REPORT=$canonicalOutputPath"
        Write-Output "VULNERABILITY_TOOL=$toolUsed"
        Write-Output "VULNERABILITY_AUTO=$scannedAutomatically"
        return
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
