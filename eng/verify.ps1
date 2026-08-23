#requires -Version 5.1

[CmdletBinding()]
param(
    [ValidateSet('Build', 'Full', 'Release')]
    [string]$Profile = 'Build',
    [string]$ReleaseId = '0.1.0-engineering-build',
    [string]$ContractVersion = '2.1.0-candidate',
    [string]$SummaryPath
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2.0
. (Join-Path $PSScriptRoot 'common.ps1')

$repositoryRoot = Get-DpsRepositoryRoot
if ([string]::IsNullOrWhiteSpace($SummaryPath)) {
    $stamp = [DateTime]::UtcNow.ToString('yyyyMMddTHHmmssZ')
    $SummaryPath = Join-Path $repositoryRoot "artifacts/evidence/verify-$stamp/summary.json"
}

$results = New-Object System.Collections.Generic.List[object]

function Write-VerifySummary {
    param([string]$OverallStatus)

    $summary = [ordered]@{
        schemaVersion = '1.0.0'
        profile = $Profile
        overallStatus = $OverallStatus
        testedCommit = (& git -C $repositoryRoot rev-parse HEAD).Trim()
        capturedAtUtc = [DateTime]::UtcNow.ToString('O')
        results = $results
    }
    Write-DpsJson -Value $summary -Path $SummaryPath -Depth 12
}

function Invoke-VerifyLane {
    param(
        [Parameter(Mandatory = $true)][string]$Name,
        [Parameter(Mandatory = $true)][string]$Script,
        [string[]]$Arguments = @()
    )

    $startedAt = [DateTime]::UtcNow
    $command = "$Script $($Arguments -join ' ')".Trim()
    Write-Host "=== $Name ===" -ForegroundColor Cyan
    try {
        & $Script @Arguments
        $results.Add([ordered]@{
            lane = $Name
            status = 'PASS'
            command = $command
            exitCode = 0
            durationSeconds = [Math]::Round(([DateTime]::UtcNow - $startedAt).TotalSeconds, 3)
        })
    }
    catch {
        $status = if ($_.Exception.Message -match 'BLOCKED_TBC') {
            'BLOCKED_TBC'
        }
        elseif ($_.Exception.Message -match 'BLOCKED_ENVIRONMENT') {
            'BLOCKED_ENVIRONMENT'
        }
        elseif ($_.Exception.Message -match 'SPEC_CONFLICT') {
            'SPEC_CONFLICT'
        }
        else {
            'FAIL'
        }
        $results.Add([ordered]@{
            lane = $Name
            status = $status
            command = $command
            exitCode = 1
            durationSeconds = [Math]::Round(([DateTime]::UtcNow - $startedAt).TotalSeconds, 3)
            summary = $_.Exception.Message
        })
        Write-VerifySummary -OverallStatus $status
        throw
    }
}

Push-Location $repositoryRoot
try {
    Invoke-VerifyLane 'bootstrap' (Join-Path $PSScriptRoot 'bootstrap.ps1')

    $buildMode = if ($Profile -eq 'Build') { 'Build' } else { 'Full' }
    Invoke-VerifyLane 'backend' (Join-Path $PSScriptRoot 'verify-backend.ps1') @($buildMode)
    Invoke-VerifyLane 'frontend' (Join-Path $PSScriptRoot 'verify-frontend.ps1') @(
        $buildMode,
        $ReleaseId,
        $ContractVersion
    )

    if ($Profile -ne 'Build') {
        Invoke-VerifyLane 'documents' (Join-Path $PSScriptRoot 'check-docs.ps1')
        Invoke-VerifyLane 'contracts' (Join-Path $PSScriptRoot 'verify-contracts.ps1')
        Invoke-VerifyLane 'architecture' 'dotnet' @(
            'test', 'backend/tests/Domec.DPS.Architecture.Tests/Domec.DPS.Architecture.Tests.csproj',
            '--configuration', 'Release', '--no-build', '--no-restore'
        )
        Invoke-VerifyLane 'migration' 'dotnet' @(
            'test', 'backend/tests/Domec.DPS.Persistence.IntegrationTests/Domec.DPS.Persistence.IntegrationTests.csproj',
            '--configuration', 'Release', '--no-build', '--no-restore'
        )
        Invoke-VerifyLane 'system' (Join-Path $PSScriptRoot 'verify-system.ps1')
        Invoke-VerifyLane 'secrets' (Join-Path $PSScriptRoot 'check-secrets.ps1')
        Invoke-VerifyLane 'tbc-engineering' (Join-Path $PSScriptRoot 'check-tbc.ps1')
    }

    if ($Profile -eq 'Release') {
        Invoke-VerifyLane 'tbc-production' (Join-Path $PSScriptRoot 'check-tbc.ps1') @($true)
        Invoke-VerifyLane 'package' (Join-Path $PSScriptRoot 'package.ps1') @(
            $ReleaseId,
            $ContractVersion
        )
    }

    Write-VerifySummary -OverallStatus 'PASS'
    Write-Host "VERIFY_PROFILE=$Profile"
    Write-Host 'VERIFY_STATUS=PASS'
    Write-Host "VERIFY_SUMMARY=$SummaryPath"
}
finally {
    Pop-Location
}
