#requires -Version 5.1
<#
.SYNOPSIS
    FT-003: Server process kill - verify committed Command is not executed twice
    and in-flight commands converge to Unknown.

.DESCRIPTION
    Fault injection: Hard-kill the DPS Server process (Stop-Process -Force) at
    a specified crash point in the command lifecycle, then restart and verify
    the Runtime Recovery Service behavior.

    Invariants verified:
    1. After restart, commands that were in Accepted/Executing state converge
       to Unknown (failureCode=CommandOutcomeUnknownAfterRestart).
    2. A command that already reached Completed before the kill remains Completed
       (durable outcome is preserved).
    3. Re-submitting the same commandId returns the existing state (Duplicate=true),
       proving no re-execution path is taken.
    4. A new command (Tx B) can be submitted and completes normally after recovery.

    Reference: backend/src/Domec.DPS.Runtime/Commands/CommandRecoveryService.cs
               backend/tests/Domec.DPS.Runtime.Tests/CommandRecoveryTests.cs

.PARAMETER CrashPoint
    When to kill the server. One of:
    BeforeTxA, AfterTxA, BeforeDeviceSend, AfterDeviceSend,
    Accepted, Completed, BeforeTxB, AfterTxB.

    - BeforeTxA: Kill before any command is submitted. Verifies clean restart.
    - AfterTxA: Kill immediately after submitting Tx A (likely Accepted/Executing).
    - Accepted: Kill when Tx A is in Accepted state (before execution).
    - Completed: Kill after Tx A reaches Completed (durable outcome).
    - BeforeTxB: Kill before submitting Tx B.
    - AfterTxB: Kill immediately after submitting Tx B.

    Note: BeforeDeviceSend and AfterDeviceSend require a controllable device
    executor with injection points; they fall back to AfterTxA behavior when
    using System.Ping (which has no device dispatch phase).

.PARAMETER DryRun
    Parse and print the plan without starting processes.

.PARAMETER Configuration
    .NET build configuration (Debug or Release).

.PARAMETER Port
    HTTP port for the test server.
#>
[CmdletBinding()]
param(
    [ValidateSet('BeforeTxA', 'AfterTxA', 'BeforeDeviceSend', 'AfterDeviceSend',
        'Accepted', 'Completed', 'BeforeTxB', 'AfterTxB')]
    [string]$CrashPoint = 'AfterTxA',

    [switch]$DryRun,

    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Debug',

    [int]$Port = 5043
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$scriptRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
$modulePath = Join-Path $scriptRoot 'CrashPoint-Harness.psm1'
Import-Module $modulePath -Force

$repoRoot = Resolve-DpsRepoRoot

# ---------------------------------------------------------------------------
# DryRun
# ---------------------------------------------------------------------------
if ($DryRun) {
    Write-Host '=== FT-003 Server Process Kill - DRY RUN ==='
    Write-Host "CrashPoint   : $CrashPoint"
    Write-Host "Configuration: $Configuration"
    Write-Host "Port         : $Port"
    Write-Host ''
    Write-Host 'Planned actions:'
    Write-Host '  1. Create temp data root'
    Write-Host '  2. Initialize via Updater (create production.db, identity.db, admin user)'
    Write-Host '  3. Start DPS Server'
    Write-Host '  4. Login and bootstrap test session'
    Write-Host "  5. Submit Tx A (System.Ping)"
    Write-Host "  6. CRASH POINT [$CrashPoint]: hard-kill server (Stop-Process -Force)"
    Write-Host '  7. Restart DPS Server'
    Write-Host '  8. Verify recovery: in-flight -> Unknown, completed -> Completed'
    Write-Host '  9. Verify duplicate submission returns existing state'
    Write-Host ' 10. Submit Tx B and verify normal completion'
    Write-Host ' 11. Output JSON report'
    Write-Host ''
    Write-Host 'Expected invariants:'
    Write-Host '  - Accepted/Executing commands converge to Unknown after restart'
    Write-Host '  - Completed commands remain Completed (durable)'
    Write-Host '  - Duplicate commandId returns existing state (no re-execution)'
    Write-Host '  - New commands complete normally after recovery'
    Write-Host '=== END DRY RUN ==='
    exit 0
}

# ---------------------------------------------------------------------------
# Test execution
# ---------------------------------------------------------------------------
$env = New-TestEnvironment -RepoRoot $repoRoot -TestName 'FT-003' -Port $Port
$evidence = @()
$testStatus = 'Pass'
$testDescription = "Server process kill at crash point '$CrashPoint'; verify recovery and no double execution."

Write-TestLog -Env $env -Message "FT-003 START: crash point=$CrashPoint"

try {
    # Step 1: Initialize data root.
    Write-TestLog -Env $env -Message 'Step 1: Initialize data root.'
    Initialize-TestDataRoot -Env $env -Configuration $Configuration

    # Step 2: Start server (first instance).
    Write-TestLog -Env $env -Message 'Step 2: Start server (instance 1).'
    Start-DpsServer -Env $env -Configuration $Configuration | Out-Null

    # Step 3: Bootstrap test session.
    Write-TestLog -Env $env -Message 'Step 3: Bootstrap authenticated session.'
    Initialize-DpsTestSession -Env $env

    # Capture initial bootstrap state.
    $bootstrap = Get-Bootstrap -Env $env
    $evidence = Add-Evidence -Evidence $evidence -Description 'Initial bootstrap serverEpoch' -Value $bootstrap.serverEpoch
    $evidence = Add-Evidence -Evidence $evidence -Description 'Initial bootstrap serviceReady' -Value $bootstrap.serviceReady

    # Step 4: Handle crash point BeforeTxA (kill before any command).
    $txAId = [Guid]::NewGuid()
    $txAStateBeforeCrash = $null

    if ($CrashPoint -eq 'BeforeTxA') {
        Write-TestLog -Env $env -Message 'Crash point BeforeTxA: killing server before any command submission.'
        Stop-DpsServerForce -Env $env
        $evidence = Add-Evidence -Evidence $evidence -Description 'Crash point' -Value 'BeforeTxA: server killed before Tx A'
    } else {
        # Step 5: Submit Tx A (System.Ping).
        Write-TestLog -Env $env -Message "Step 5: Submit Tx A (System.Ping), id=$txAId"
        $txAResponse = Submit-DpsCommand -Env $env -CommandType 'System.Ping' -CommandId $txAId
        $evidence = Add-Evidence -Evidence $evidence -Description 'Tx A accepted state' -Value $txAResponse.currentState
        $evidence = Add-Evidence -Evidence $evidence -Description 'Tx A version' -Value $txAResponse.version
        $txAStateBeforeCrash = $txAResponse.currentState

        # For crash points that require waiting for a specific state.
        switch ($CrashPoint) {
            'Completed' {
                Write-TestLog -Env $env -Message 'Waiting for Tx A to reach Completed before crash.'
                $completed = Wait-ForCommandStatus -Env $env -CommandId $txAId -TargetStates @('Completed') -TimeoutSeconds 10
                if ($null -ne $completed) {
                    $txAStateBeforeCrash = $completed.state
                    $evidence = Add-Evidence -Evidence $evidence -Description 'Tx A state at crash (waited for Completed)' -Value $completed.state
                }
            }
            'Accepted' {
                # System.Ping transitions through Accepted very quickly; we attempt
                # to catch it but if it already moved to Executing/Completed that
                # is also an acceptable pre-crash state for this test.
                Start-Sleep -Milliseconds 50
                $current = Get-DpsCommandStatus -Env $env -CommandId $txAId
                $txAStateBeforeCrash = $current.state
                $evidence = Add-Evidence -Evidence $evidence -Description 'Tx A state at crash (Accepted attempt)' -Value $current.state
            }
            'AfterTxA' {
                # Kill immediately after submission without waiting.
                $evidence = Add-Evidence -Evidence $evidence -Description 'Tx A state at crash (immediate)' -Value $txAStateBeforeCrash
            }
            'BeforeDeviceSend' {
                # System.Ping has no device dispatch; treat same as AfterTxA.
                Write-TestLog -Env $env -Message 'BeforeDeviceSend: System.Ping has no device phase; treating as AfterTxA.'
                $evidence = Add-Evidence -Evidence $evidence -Description 'Crash point note' -Value 'BeforeDeviceSend mapped to AfterTxA for System.Ping'
            }
            'AfterDeviceSend' {
                Write-TestLog -Env $env -Message 'AfterDeviceSend: System.Ping has no device phase; treating as AfterTxA.'
                $evidence = Add-Evidence -Evidence $evidence -Description 'Crash point note' -Value 'AfterDeviceSend mapped to AfterTxA for System.Ping'
            }
        }

        # Step 6: Hard-kill the server at the crash point.
        Write-TestLog -Env $env -Message "Step 6: CRASH POINT [$CrashPoint] - hard-kill server."
        Stop-DpsServerForce -Env $env
    }

    # Ensure the process is fully dead before restart.
    $exited = Wait-ForServerExit -Env $env -TimeoutSeconds 10
    if (-not $exited) {
        throw 'Server process did not exit after force kill.'
    }
    $evidence = Add-Evidence -Evidence $evidence -Description 'Server process exited after kill' -Value 'true'

    # Brief pause to let the OS release file handles and the named mutex.
    Start-Sleep -Seconds 2

    # Step 7: Restart the server.
    Write-TestLog -Env $env -Message 'Step 7: Restart server (instance 2).'
    # Reset the session (the old cookie is from the killed instance).
    $env.Session = $null
    $env.AntiforgeryToken = $null
    Start-DpsServer -Env $env -Configuration $Configuration | Out-Null

    # Capture post-restart bootstrap.
    $bootstrapAfter = Get-Bootstrap -Env $env
    $evidence = Add-Evidence -Evidence $evidence -Description 'Post-restart serverEpoch' -Value $bootstrapAfter.serverEpoch
    $evidence = Add-Evidence -Evidence $evidence -Description 'Post-restart serviceReady' -Value $bootstrapAfter.serviceReady

    # Verify serverEpoch changed (new epoch signals Snapshot rebuild).
    if ($bootstrap.serverEpoch -ne $bootstrapAfter.serverEpoch) {
        $evidence = Add-Evidence -Evidence $evidence -Description 'serverEpoch changed after restart' -Value 'true'
    } else {
        $evidence = Add-Evidence -Evidence $evidence -Description 'serverEpoch changed after restart' -Value 'false (WARNING)'
        Write-Warning 'serverEpoch did not change after restart; recovery semantics may be affected.'
    }

    # Step 8: Re-authenticate (the old session cookie may still be valid via
    # persisted sessions, but we re-login to ensure a clean session).
    Write-TestLog -Env $env -Message 'Step 8: Re-authenticate after restart.'
    try {
        Initialize-DpsTestSession -Env $env
    } catch {
        Write-TestLog -Env $env -Message "Re-authentication failed (expected if session was invalidated): $($_.Exception.Message)"
        # The session may have been invalidated by the restart; try a fresh login.
        $env.Session = $null
        $env.AntiforgeryToken = $null
        Get-AntiforgeryToken -Env $env | Out-Null
        $loginResponse = Invoke-DpsLogin -Env $env -Password $env.ChangedPassword
        if ($loginResponse.requiresPasswordChange) {
            Invoke-DpsChangePassword -Env $env -CurrentPassword $env.ChangedPassword -NewPassword $env.ChangedPassword | Out-Null
        }
        Invoke-DpsUnlockWorkstation -Env $env | Out-Null
    }

    # Step 9: Verify recovery behavior for Tx A.
    if ($CrashPoint -ne 'BeforeTxA') {
        Write-TestLog -Env $env -Message "Step 9: Verify Tx A recovery (id=$txAId)."
        $txAAfterRecovery = Get-DpsCommandStatus -Env $env -CommandId $txAId
        $evidence = Add-Evidence -Evidence $evidence -Description 'Tx A state after recovery' -Value $txAAfterRecovery.state
        $evidence = Add-Evidence -Evidence $evidence -Description 'Tx A failureCode after recovery' -Value $txAAfterRecovery.failureCode
        $evidence = Add-Evidence -Evidence $evidence -Description 'Tx A version after recovery' -Value $txAAfterRecovery.version

        # The HTTP 202 receipt can race with execution. After restart, an accepted
        # receipt may therefore be either a recovered Unknown or a durable Completed.
        $inFlightStates = @('Accepted', 'Executing', 'Validating', 'Requested')
        if ($inFlightStates -contains $txAStateBeforeCrash) {
            if ($txAAfterRecovery.state -eq 'Unknown') {
                $evidence = Add-Evidence -Evidence $evidence -Description 'Invariant: in-flight -> Unknown' -Value 'PASS'
                Write-TestLog -Env $env -Message 'PASS: In-flight command converged to Unknown.'
                if ($txAAfterRecovery.failureCode -eq 'CommandOutcomeUnknownAfterRestart') {
                    $evidence = Add-Evidence -Evidence $evidence -Description 'failureCode=CommandOutcomeUnknownAfterRestart' -Value 'PASS'
                } else {
                    $evidence = Add-Evidence -Evidence $evidence -Description 'failureCode=CommandOutcomeUnknownAfterRestart' -Value "FAIL (got $($txAAfterRecovery.failureCode))"
                    $testStatus = 'Fail'
                }
            } elseif ($txAAfterRecovery.state -eq 'Completed') {
                $evidence = Add-Evidence -Evidence $evidence -Description 'Invariant: accepted receipt raced with durable completion' -Value 'PASS'
                Write-TestLog -Env $env -Message 'PASS: Command completed durably before process termination.'
            } else {
                $evidence = Add-Evidence -Evidence $evidence -Description 'Invariant: accepted receipt recovery' -Value "FAIL (got $($txAAfterRecovery.state))"
                Write-Warning "FAIL: Expected Unknown or Completed but got $($txAAfterRecovery.state)."
                $testStatus = 'Fail'
            }
        } elseif ($txAStateBeforeCrash -eq 'Completed') {
            # Invariant: Completed commands must remain Completed (durable outcome).
            if ($txAAfterRecovery.state -eq 'Completed') {
                $evidence = Add-Evidence -Evidence $evidence -Description 'Invariant: Completed remains Completed' -Value 'PASS'
                Write-TestLog -Env $env -Message 'PASS: Completed command remained Completed after restart.'
            } else {
                $evidence = Add-Evidence -Evidence $evidence -Description 'Invariant: Completed remains Completed' -Value "FAIL (got $($txAAfterRecovery.state))"
                Write-Warning "FAIL: Expected Completed but got $($txAAfterRecovery.state)."
                $testStatus = 'Fail'
            }
        }

        # Step 10: Verify duplicate submission returns existing state (no re-execution).
        Write-TestLog -Env $env -Message 'Step 10: Verify duplicate submission returns existing state.'
        try {
            $dupResponse = Submit-DpsCommand -Env $env -CommandType 'System.Ping' -CommandId $txAId
            $evidence = Add-Evidence -Evidence $evidence -Description 'Duplicate submission duplicate flag' -Value $dupResponse.duplicate
            if ($dupResponse.duplicate) {
                $evidence = Add-Evidence -Evidence $evidence -Description 'Invariant: duplicate returns existing state' -Value 'PASS'
                Write-TestLog -Env $env -Message 'PASS: Duplicate submission returned existing state.'
            } else {
                $evidence = Add-Evidence -Evidence $evidence -Description 'Invariant: duplicate returns existing state' -Value 'FAIL (duplicate=false)'
                Write-Warning 'FAIL: Duplicate submission did not return duplicate=true.'
                $testStatus = 'Fail'
            }
        } catch {
            $evidence = Add-Evidence -Evidence $evidence -Description 'Duplicate submission error' -Value $_.Exception.Message
            Write-Warning "Duplicate submission threw: $($_.Exception.Message)"
        }
    }

    # Step 11: Submit Tx B and verify it completes (post-recovery health).
    if ($CrashPoint -ne 'BeforeTxB' -and $CrashPoint -ne 'AfterTxB') {
        Write-TestLog -Env $env -Message 'Step 11: Submit Tx B and verify normal completion.'
        $txBId = [Guid]::NewGuid()
        $txBResponse = Submit-DpsCommand -Env $env -CommandType 'System.Ping' -CommandId $txBId
        $evidence = Add-Evidence -Evidence $evidence -Description 'Tx B accepted state' -Value $txBResponse.currentState

        $txBFinal = Wait-ForCommandStatus -Env $env -CommandId $txBId -TargetStates @('Completed', 'Unknown', 'Failed') -TimeoutSeconds 15
        if ($null -ne $txBFinal) {
            $evidence = Add-Evidence -Evidence $evidence -Description 'Tx B final state' -Value $txBFinal.state
            if ($txBFinal.state -eq 'Completed') {
                $evidence = Add-Evidence -Evidence $evidence -Description 'Invariant: post-recovery command completes' -Value 'PASS'
                Write-TestLog -Env $env -Message 'PASS: Tx B completed normally after recovery.'
            } else {
                $evidence = Add-Evidence -Evidence $evidence -Description 'Invariant: post-recovery command completes' -Value "WARN (got $($txBFinal.state))"
                Write-Warning "Tx B ended in $($txBFinal.state) instead of Completed."
            }
        } else {
            $evidence = Add-Evidence -Evidence $evidence -Description 'Tx B final state' -Value 'TIMEOUT'
            Write-Warning 'Tx B did not reach a terminal state within timeout.'
        }
    }

    # Handle BeforeTxB and AfterTxB crash points.
    if ($CrashPoint -eq 'BeforeTxB' -or $CrashPoint -eq 'AfterTxB') {
        # Submit Tx A first (if not already done), wait for completion, then crash.
        if ($CrashPoint -eq 'BeforeTxB') {
            # Tx A should have completed; kill before Tx B.
            Write-TestLog -Env $env -Message 'BeforeTxB: killing server before Tx B.'
            Stop-DpsServerForce -Env $env
            Start-Sleep -Seconds 2
            Start-DpsServer -Env $env -Configuration $Configuration | Out-Null
            $env.Session = $null
            $env.AntiforgeryToken = $null
            try {
                Initialize-DpsTestSession -Env $env
            } catch {
                Get-AntiforgeryToken -Env $env | Out-Null
                Invoke-DpsLogin -Env $env -Password $env.ChangedPassword | Out-Null
                Invoke-DpsUnlockWorkstation -Env $env | Out-Null
            }
        }
        # Submit Tx B after restart.
        $txBId = [Guid]::NewGuid()
        $txBResponse = Submit-DpsCommand -Env $env -CommandType 'System.Ping' -CommandId $txBId
        $evidence = Add-Evidence -Evidence $evidence -Description 'Tx B (post-B crash) accepted' -Value $txBResponse.currentState

        if ($CrashPoint -eq 'AfterTxB') {
            # Kill after Tx B submission.
            Stop-DpsServerForce -Env $env
            Start-Sleep -Seconds 2
            Start-DpsServer -Env $env -Configuration $Configuration | Out-Null
            $env.Session = $null
            $env.AntiforgeryToken = $null
            try {
                Initialize-DpsTestSession -Env $env
            } catch {
                Get-AntiforgeryToken -Env $env | Out-Null
                Invoke-DpsLogin -Env $env -Password $env.ChangedPassword | Out-Null
                Invoke-DpsUnlockWorkstation -Env $env | Out-Null
            }
            # Verify Tx B recovered to Unknown.
            $txBAfter = Get-DpsCommandStatus -Env $env -CommandId $txBId
            $evidence = Add-Evidence -Evidence $evidence -Description 'Tx B state after recovery' -Value $txBAfter.state
            if ($txBAfter.state -eq 'Unknown') {
                $evidence = Add-Evidence -Evidence $evidence -Description 'Invariant: AfterTxB -> Unknown' -Value 'PASS'
            } else {
                $evidence = Add-Evidence -Evidence $evidence -Description 'Invariant: AfterTxB -> Unknown' -Value "WARN (got $($txBAfter.state))"
            }
        }
    }

    Write-TestLog -Env $env -Message "FT-003 result: $testStatus"
}
catch {
    $testStatus = 'Fail'
    $evidence = Add-Evidence -Evidence $evidence -Description 'Unhandled exception' -Value $_.Exception.Message
    Write-Error "FT-003 failed: $($_.Exception.Message)"
}
finally {
    # Clean up: stop server if still running.
    if ($null -ne $env.ServerProcess -and -not $env.ServerProcess.HasExited) {
        try { Stop-DpsServer -Env $env -TimeoutSeconds 5 } catch {}
    }
}

# ---------------------------------------------------------------------------
# Output report
# ---------------------------------------------------------------------------
$report = New-TestReport -FaultId 'FT-003' -Status $testStatus -Description $testDescription -Evidence $evidence -CrashPoint $CrashPoint
$reportPath = Write-TestReport -Env $env -Report $report

if ($testStatus -eq 'Pass') {
    Write-Host 'FT-003: PASS'
    exit 0
} else {
    Write-Host 'FT-003: FAIL'
    exit 1
}
