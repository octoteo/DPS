#requires -Version 5.1
<#
.SYNOPSIS
    DPS Crash-Point System Test Orchestrator.

.DESCRIPTION
    Orchestrates cross-process crash-point system tests for the DPS platform.
    Supports injecting a hard kill at each phase of the command lifecycle:
      - BeforeTxA, AfterTxA
      - BeforeDeviceSend, AfterDeviceSend
      - Accepted, Completed
      - BeforeTxB, AfterTxB

    Each crash point verifies that the Runtime Recovery Service converges
    in-flight commands to Unknown and that committed commands are never
    executed twice after restart.

    This script is the entry point for the system-tests/crash-point suite.
    Individual FT-00x scripts can also be invoked standalone.

.PARAMETER CrashPoint
    The crash injection point. One of:
    BeforeTxA, AfterTxA, BeforeDeviceSend, AfterDeviceSend,
    Accepted, Completed, BeforeTxB, AfterTxB, All.

.PARAMETER DryRun
    If set, parse and print the plan without starting processes or killing
    anything.  Used for syntax validation:
    powershell -NoProfile -ExecutionPolicy Bypass -File Run-CrashPointTests.ps1 -DryRun

.PARAMETER Configuration
    .NET build configuration (Debug or Release).

.PARAMETER Port
    HTTP port for the test server instance.

.PARAMETER FaultId
    Specific fault ID to run (FT-003, FT-004, FT-006, FT-007, FT-008).
    If omitted with -RunAll, runs the full suite.

.PARAMETER RunAll
    Run all implemented fault tests sequentially.

.EXAMPLE
    .\Run-CrashPointTests.ps1 -DryRun
    # Syntax check and plan output.

.EXAMPLE
    .\Run-CrashPointTests.ps1 -FaultId FT-003 -CrashPoint AfterTxA
    # Run FT-003 with crash after Transaction A submission.
#>
[CmdletBinding()]
param(
    [ValidateSet('BeforeTxA', 'AfterTxA', 'BeforeDeviceSend', 'AfterDeviceSend',
        'Accepted', 'Completed', 'BeforeTxB', 'AfterTxB', 'All')]
    [string]$CrashPoint = 'AfterTxA',

    [switch]$DryRun,

    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Debug',

    [int]$Port = 5043,

    [string]$FaultId,

    [switch]$RunAll
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$scriptRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
$modulePath = Join-Path $scriptRoot 'CrashPoint-Harness.psm1'
Import-Module $modulePath -Force

$repoRoot = Resolve-DpsRepoRoot
$childPowerShell = (Get-Process -Id $PID).Path
if ([string]::IsNullOrWhiteSpace($childPowerShell) -or -not (Test-Path -LiteralPath $childPowerShell -PathType Leaf)) {
    throw 'BLOCKED_ENVIRONMENT: cannot resolve the current PowerShell host for crash-point child processes.'
}

# ---------------------------------------------------------------------------
# DryRun: print the plan and exit.
# ---------------------------------------------------------------------------
if ($DryRun) {
    Write-Host '=== DPS Crash-Point Test Suite - DRY RUN ==='
    Write-Host "RepoRoot      : $repoRoot"
    Write-Host "Configuration : $Configuration"
    Write-Host "Port          : $Port"
    Write-Host "CrashPoint    : $CrashPoint"
    if ($FaultId) { Write-Host "FaultId       : $FaultId" }
    if ($RunAll) { Write-Host 'RunAll        : true' }

    Write-Host ''
    Write-Host 'Available fault tests:'
    $faultScripts = @(
        @{ Id = 'FT-003'; Script = 'FT-003-server-kill.ps1';        Description = 'Server process kill - committed command not executed twice' }
        @{ Id = 'FT-004'; Script = 'FT-004-sqlite-readonly.ps1';     Description = 'SQLite read-only / disk full - OperationalReady=false' }
        @{ Id = 'FT-006'; Script = 'FT-006-device-timeout.ps1';      Description = 'Device timeout / connection loss - TimedOut/Unknown' }
        @{ Id = 'FT-007'; Script = 'FT-007-release-id-mismatch.ps1'; Description = 'ReleaseId mismatch - VersionMismatch blocks high-risk' }
        @{ Id = 'FT-008'; Script = 'FT-008-upgrade-interruption.ps1';Description = 'Upgrade interruption - rollback evidence remains auditable' }
    )
    foreach ($ft in $faultScripts) {
        $scriptPath = Join-Path $scriptRoot $ft.Script
        $exists = Test-Path -LiteralPath $scriptPath -PathType Leaf
        $status = if ($exists) { 'ready' } else { 'missing' }
        Write-Host ("  {0}  [{1}]  {2}" -f $ft.Id, $status, $ft.Description)
    }

    Write-Host ''
    Write-Host 'Crash-point lifecycle mapping:'
    Write-Host '  BeforeTxA         - Kill before submitting Transaction A'
    Write-Host '  AfterTxA          - Kill immediately after Tx A submission (Accepted/Executing)'
    Write-Host '  BeforeDeviceSend  - Kill after Accepted, before device dispatch'
    Write-Host '  AfterDeviceSend   - Kill after device dispatch, before outcome'
    Write-Host '  Accepted          - Kill when command is in Accepted state'
    Write-Host '  Completed         - Kill after command reaches Completed'
    Write-Host '  BeforeTxB         - Kill before submitting Transaction B'
    Write-Host '  AfterTxB          - Kill immediately after Tx B submission'
    Write-Host ''
    Write-Host 'DRY RUN: no processes started, no kills performed.'
    Write-Host '=== END DRY RUN ==='
    exit 0
}

# ---------------------------------------------------------------------------
# Helper: invoke a single FT script.
# ---------------------------------------------------------------------------
function Invoke-FaultTest {
    param(
        [string]$Id,
        [string]$Script,
        [string]$CrashPointParam,
        [switch]$SupportsCrashPoint,
        [string]$ConfigParam,
        [string]$PortParam
    )
    $scriptPath = Join-Path $scriptRoot $Script
    if (-not (Test-Path -LiteralPath $scriptPath -PathType Leaf)) {
        Write-Warning "${Id}: script not found at '$scriptPath'. Skipping."
        return @{ FaultId = $Id; Status = 'Skipped'; Reason = 'ScriptNotFound' }
    }

    Write-Host ''
    Write-Host "========================================"
    Write-Host "  Running $Id ($Script)"
    Write-Host "========================================"
    Write-Host ''

    $testArgs = @(
        '-NoProfile'
        '-ExecutionPolicy', 'Bypass'
        '-File', $scriptPath
        '-Configuration', $ConfigParam
        '-Port', $PortParam
    )
    if ($SupportsCrashPoint -and $CrashPointParam -and $CrashPointParam -ne 'All') {
        $testArgs += @('-CrashPoint', $CrashPointParam)
    }

    $previousErrorActionPreference = $ErrorActionPreference
    try {
        $ErrorActionPreference = 'Continue'
        & $childPowerShell @testArgs 2>&1 | Out-Host
        $exitCode = $LASTEXITCODE
    }
    finally {
        $ErrorActionPreference = $previousErrorActionPreference
    }

    $status = if ($exitCode -eq 0) { 'Pass' } else { "Fail(exit=$exitCode)" }
    return @{ FaultId = $Id; Status = $status; Script = $Script }
}

# ---------------------------------------------------------------------------
# Main: determine which tests to run.
# ---------------------------------------------------------------------------
$results = @()

if ($RunAll -or (-not $FaultId)) {
    # Run all implemented fault tests.
    $allTests = @(
        @{ Id = 'FT-003'; Script = 'FT-003-server-kill.ps1' }
        @{ Id = 'FT-004'; Script = 'FT-004-sqlite-readonly.ps1' }
        @{ Id = 'FT-006'; Script = 'FT-006-device-timeout.ps1' }
        @{ Id = 'FT-007'; Script = 'FT-007-release-id-mismatch.ps1' }
        @{ Id = 'FT-008'; Script = 'FT-008-upgrade-interruption.ps1' }
    )
    foreach ($test in $allTests) {
        $result = Invoke-FaultTest -Id $test.Id -Script $test.Script `
            -CrashPointParam $CrashPoint -SupportsCrashPoint:($test.Id -eq 'FT-003') `
            -ConfigParam $Configuration -PortParam $Port
        $results += $result
    }
} else {
    # Run a single fault test.
    $scriptMap = @{
        'FT-003' = 'FT-003-server-kill.ps1'
        'FT-004' = 'FT-004-sqlite-readonly.ps1'
        'FT-006' = 'FT-006-device-timeout.ps1'
        'FT-007' = 'FT-007-release-id-mismatch.ps1'
        'FT-008' = 'FT-008-upgrade-interruption.ps1'
    }
    if (-not $scriptMap.ContainsKey($FaultId)) {
        throw "Unknown FaultId '$FaultId'. Valid: FT-003, FT-004, FT-006, FT-007, FT-008."
    }
    $result = Invoke-FaultTest -Id $FaultId -Script $scriptMap[$FaultId] `
        -CrashPointParam $CrashPoint -SupportsCrashPoint:($FaultId -eq 'FT-003') `
        -ConfigParam $Configuration -PortParam $Port
    $results += $result
}

# ---------------------------------------------------------------------------
# Summary
# ---------------------------------------------------------------------------
Write-Host ''
Write-Host '========================================'
Write-Host '  CRASH-POINT TEST SUITE SUMMARY'
Write-Host '========================================'
$allPass = $true
foreach ($r in $results) {
    $icon = if ($r.Status -eq 'Pass') { '[PASS]' } else { '[FAIL]' }
    Write-Host ("  {0} {1}: {2}" -f $icon, $r.FaultId, $r.Status)
    if ($r.Status -ne 'Pass') { $allPass = $false }
}
Write-Host '========================================'
Write-Host ''

if (-not $allPass) {
    Write-Error 'One or more crash-point tests failed.'
    exit 1
}

Write-Host 'All crash-point tests passed.'
exit 0
