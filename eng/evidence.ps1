#requires -Version 5.1

[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [ValidatePattern('^[a-z0-9][a-z0-9-]+$')]
    [string]$WorkItemId,

    [ValidateSet('Build', 'Full', 'Release')]
    [string]$Profile = 'Full',

    [string]$TestedCommit
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2.0
. (Join-Path $PSScriptRoot 'common.ps1')

$repositoryRoot = Get-DpsRepositoryRoot
$workItemRoot = Join-Path $repositoryRoot "docs/work-items/$WorkItemId"
$specPath = Join-Path $workItemRoot 'spec.md'
if (-not (Test-Path -LiteralPath $specPath -PathType Leaf)) {
    throw "Work Item spec does not exist: $specPath"
}

Push-Location $repositoryRoot
try {
    $head = (& git rev-parse HEAD).Trim()
    if ([string]::IsNullOrWhiteSpace($TestedCommit)) { $TestedCommit = $head }
    if ($TestedCommit -ne $head -or $TestedCommit -notmatch '^[0-9a-f]{40}$') {
        throw "testedCommit must equal the current full HEAD: $head"
    }
    $dirty = @(& git status --porcelain --untracked-files=all)
    if ($dirty.Count -gt 0) {
        throw 'Evidence capture requires a clean worktree before verification.'
    }

    $runId = "$WorkItemId-$([DateTime]::UtcNow.ToString('yyyyMMddTHHmmssZ'))"
    $runRoot = Join-Path $repositoryRoot "artifacts/evidence/$runId"
    $summaryPath = Join-Path $runRoot 'verify-summary.json'
    $logPath = Join-Path $runRoot 'verify.log'
    [System.IO.Directory]::CreateDirectory($runRoot) | Out-Null

    $verifySucceeded = $false
    try {
        & (Join-Path $PSScriptRoot 'verify.ps1') -Profile $Profile -SummaryPath $summaryPath *>&1 |
            Tee-Object -FilePath $logPath
        $verifySucceeded = $true
    }
    catch {
        $_ | Out-String | Add-Content -LiteralPath $logPath
    }

    if (-not (Test-Path -LiteralPath $summaryPath -PathType Leaf)) {
        throw "Verification did not create summary: $summaryPath"
    }
    $summary = Get-Content -LiteralPath $summaryPath -Raw | ConvertFrom-Json
    $relativeLogPath = "artifacts/evidence/$runId/verify.log"
    $evidenceResults = @($summary.results | ForEach-Object {
        [ordered]@{
            lane = $_.lane
            status = $_.status
            command = $_.command
            exitCode = $_.exitCode
            summary = if ($_.PSObject.Properties.Name -contains 'summary') { $_.summary } else { 'Lane completed.' }
            logPath = $relativeLogPath
        }
    })
    $evidence = [ordered]@{
        '$schema' = '../../../contracts/schemas/evidence.schema.json'
        schemaVersion = '1.0.0'
        workItemId = $WorkItemId
        testedCommit = $TestedCommit
        capturedAtUtc = [DateTime]::UtcNow.ToString('O')
        cleanWorktree = $true
        profile = $Profile
        overallStatus = $summary.overallStatus
        results = $evidenceResults
    }
    $evidencePath = Join-Path $workItemRoot 'evidence.json'
    Write-DpsJson -Value $evidence -Path $evidencePath -Depth 12
    Write-Host "EVIDENCE_PATH=$evidencePath"
    Write-Host "EVIDENCE_STATUS=$($summary.overallStatus)"

    if (-not $verifySucceeded -or $summary.overallStatus -ne 'PASS') {
        throw "Evidence captured a non-PASS result: $($summary.overallStatus)"
    }
}
finally {
    Pop-Location
}
