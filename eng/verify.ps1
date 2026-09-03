#requires -Version 5.1

[CmdletBinding()]
param(
    [ValidateSet('Build', 'Full', 'Release')]
    [string]$Profile = 'Build',
    [string]$ReleaseId = '0.1.0-engineering-build',
    [string]$ContractVersion = '2.1.0-candidate',
    [string[]]$CompatibleSourceReleaseIds = @(),
    [string]$SigningCertificateThumbprint,
    [string]$TimestampServer,
    [string]$TrustedCertificatePath,
    [string]$SignToolPath,
    [string]$SummaryPath
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2.0
. (Join-Path $PSScriptRoot 'common.ps1')

$repositoryRoot = Get-DpsRepositoryRoot
$testedCommit = (& git -C $repositoryRoot rev-parse HEAD).Trim()
if ($LASTEXITCODE -ne 0 -or $testedCommit -notmatch '^[0-9a-f]{40}$') {
    throw 'Verification could not resolve the full source commit.'
}
$sourceChanges = @(& git -C $repositoryRoot status --porcelain --untracked-files=all)
if ($LASTEXITCODE -ne 0) {
    throw 'Verification could not inspect source worktree state.'
}
$cleanWorktree = $sourceChanges.Count -eq 0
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
        testedCommit = $testedCommit
        cleanWorktree = $cleanWorktree
        capturedAtUtc = [DateTime]::UtcNow.ToString('O')
        results = $results
    }
    Write-DpsJson -Value $summary -Path $SummaryPath -Depth 12
}

function Test-FrameworkFlakeEvidence {
    # Known flaky pattern under parallel load: vstest/xUnit framework-level
    # cancellation (not an assertion failure). Only this evidence class allows
    # a single lane retry; assertion failures and gate rejections never retry.
    param(
        [Parameter(Mandatory = $true)][string]$Lane,
        [Parameter(Mandatory = $true)][DateTime]$StartedAtUtc,
        [Parameter(Mandatory = $true)][string]$Message
    )

    $markers = @(
        'TaskCanceledException',
        'A task was canceled',
        'test host process crashed',
        'MSB4166',
        'The active test run was aborted'
    )
    foreach ($marker in $markers) {
        if ($Message -like "*$marker*") { return $true }
    }
    if ($Lane -eq 'backend') {
        $trxRoot = Join-Path $repositoryRoot 'artifacts/test-results/backend'
        if ([System.IO.Directory]::Exists($trxRoot)) {
            $recentFiles = @(Get-ChildItem $trxRoot -Filter '*.trx' |
                Where-Object { $_.LastWriteTimeUtc -ge $StartedAtUtc.AddMinutes(-1) })
            foreach ($file in $recentFiles) {
                $content = [System.IO.File]::ReadAllText($file.FullName)
                if ($content -match 'outcome="Failed"' -and $content -match 'TaskCanceledException') {
                    return $true
                }
            }
        }
    }
    return $false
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

    $firstFailureMessage = $null
    try {
        & $Script @Arguments
        $results.Add([ordered]@{
            lane = $Name
            status = 'PASS'
            command = $command
            exitCode = 0
            durationSeconds = [Math]::Round(([DateTime]::UtcNow - $startedAt).TotalSeconds, 3)
        })
        return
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
        if ($status -ne 'FAIL') {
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

        $firstFailureMessage = $_.Exception.Message
        $isFrameworkFlake = Test-FrameworkFlakeEvidence -Lane $Name -StartedAtUtc $startedAt -Message $firstFailureMessage
        if (-not $isFrameworkFlake) {
            $results.Add([ordered]@{
                lane = $Name
                status = 'FAIL'
                command = $command
                exitCode = 1
                durationSeconds = [Math]::Round(([DateTime]::UtcNow - $startedAt).TotalSeconds, 3)
                summary = $firstFailureMessage
            })
            Write-VerifySummary -OverallStatus 'FAIL'
            throw
        }
        Write-Host "=== $Name === framework-level flake detected (TaskCanceled/test-host class); retrying once." -ForegroundColor Yellow
    }

    $retryStartedAt = [DateTime]::UtcNow
    try {
        & $Script @Arguments
        $results.Add([ordered]@{
            lane = $Name
            status = 'PASS'
            command = $command
            exitCode = 0
            durationSeconds = [Math]::Round(([DateTime]::UtcNow - $retryStartedAt).TotalSeconds, 3)
            retriedAfterFrameworkFlake = $true
            firstFailureSummary = $firstFailureMessage.Substring(0, [Math]::Min(240, $firstFailureMessage.Length))
        })
    }
    catch {
        $results.Add([ordered]@{
            lane = $Name
            status = 'FAIL'
            command = $command
            exitCode = 1
            durationSeconds = [Math]::Round(([DateTime]::UtcNow - $retryStartedAt).TotalSeconds, 3)
            retriedAfterFrameworkFlake = $true
            firstFailureSummary = $firstFailureMessage.Substring(0, [Math]::Min(240, $firstFailureMessage.Length))
            summary = $_.Exception.Message
        })
        Write-VerifySummary -OverallStatus 'FAIL'
        throw
    }
}

Push-Location $repositoryRoot
try {
    if ($Profile -eq 'Release' -and -not $cleanWorktree) {
        $results.Add([ordered]@{
            lane = 'source-provenance'
            status = 'FAIL'
            command = 'git status --porcelain --untracked-files=all'
            exitCode = 1
            durationSeconds = 0
            summary = 'Release verification requires a clean source worktree.'
        })
        Write-VerifySummary -OverallStatus 'FAIL'
        throw 'Release verification requires a clean source worktree.'
    }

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
        Invoke-VerifyLane 'production-capabilities' (Join-Path $PSScriptRoot 'check-production-capabilities.ps1')
        Invoke-VerifyLane 'tbc-production' (Join-Path $PSScriptRoot 'check-tbc.ps1') @($true)
        Invoke-VerifyLane 'package' (Join-Path $PSScriptRoot 'package.ps1') @(
            '-ReleaseId', $ReleaseId,
            '-ContractVersion', $ContractVersion,
            '-CompatibleSourceReleaseIds', $CompatibleSourceReleaseIds,
            '-SigningCertificateThumbprint', $SigningCertificateThumbprint,
            '-TimestampServer', $TimestampServer,
            '-TrustedCertificatePath', $TrustedCertificatePath,
            '-SignToolPath', $SignToolPath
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
