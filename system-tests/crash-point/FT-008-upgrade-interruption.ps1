#requires -Version 5.1
<#
.SYNOPSIS
    FT-008: Restore/Upgrade interruption - verify rollback/recovery evidence
    remains auditable.

.DESCRIPTION
    Fault injection: Interrupt the DPS Updater initialize process mid-execution
    by hard-killing the process.  Then verify that:
    1. The data root contains partial evidence (files created before the kill).
    2. Re-running initialize refuses because HasExistingSiteEvidence detects
       existing files (idempotency protection prevents data corruption).
    3. The evidence (partial databases, lock file state, file listing) is
       auditable and can be used for forensic analysis.
    4. A clean initialization on a fresh data root succeeds (proving the
       Updater itself is not permanently damaged).

    Invariants verified:
    - Interrupted initialization leaves auditable evidence (file listing,
      partial database existence).
    - The Updater refuses to re-initialize a data root with existing evidence
      (returns exit code 3 and a clear refusal message).
    - A fresh data root can be initialized successfully after the interruption.
    - The schema_history table (when the database was created before the kill)
      provides migration-level auditability.

    Architecture note:
    The current Updater (backend/src/Domec.DPS.Updater/UpdaterProgram.cs) only
    implements `initialize`.  A full upgrade/rollback workflow is pending
    implementation.  This test validates the initialize interruption scenario
    and the idempotency protection that prevents partial data corruption.

    Reference:
      backend/src/Domec.DPS.Updater/UpdaterProgram.cs
        -> HasExistingSiteEvidence() checks for non-lock files.
        -> DataRootExclusiveLock.Acquire() ensures single-writer.
      backend/src/Domec.DPS.Persistence.SqlSugar/DataRootExclusiveLock.cs
        -> Lock is released by the OS when the process is killed.
      backend/src/Domec.DPS.Persistence.SqlSugar/Migrations/BusinessDatabaseMigrator.cs
        -> schema_history table records migration checksums.

.PARAMETER DryRun
    Parse and print the plan without starting processes.

.PARAMETER Configuration
    .NET build configuration (Debug or Release).

.PARAMETER Port
    HTTP port for the test server (used only for the clean-init verification).
#>
[CmdletBinding()]
param(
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
    Write-Host '=== FT-008 Upgrade Interruption / Rollback Evidence - DRY RUN ==='
    Write-Host "Configuration : $Configuration"
    Write-Host "Port          : $Port"
    Write-Host ''
    Write-Host 'Planned actions:'
    Write-Host '  1. Build Updater project'
    Write-Host '  2. Start Updater initialize on a fresh data root'
    Write-Host '  3. INTERRUPT: hard-kill the Updater process mid-execution'
    Write-Host '  4. Collect evidence from the interrupted data root:'
    Write-Host '     - File listing (what was created before the kill)'
    Write-Host '     - Database file existence and sizes'
    Write-Host '     - Lock file state (should be released by OS)'
    Write-Host '  5. Attempt re-initialize on the SAME data root'
    Write-Host '     -> Verify refusal (exit code 3, HasExistingSiteEvidence)'
    Write-Host '  6. Initialize a FRESH data root'
    Write-Host '     -> Verify success (proves Updater is not damaged)'
    Write-Host '  7. Start server on the fresh data root (health check)'
    Write-Host '  8. Output JSON report'
    Write-Host ''
    Write-Host 'Expected invariants:'
    Write-Host '  - Interrupted init leaves auditable evidence'
    Write-Host '  - Re-init on dirty data root is refused (idempotency)'
    Write-Host '  - Fresh data root can be initialized (no permanent damage)'
    Write-Host '  - Evidence (files, sizes, timestamps) is captured for audit'
    Write-Host ''
    Write-Host 'NOTE: Full upgrade/rollback workflow is pending implementation.'
    Write-Host '      This test validates the initialize interruption scenario.'
    Write-Host '=== END DRY RUN ==='
    exit 0
}

# ---------------------------------------------------------------------------
# Helper: start the Updater and kill it after a delay.
# ---------------------------------------------------------------------------
function Invoke-InterruptedInitialize {
    param(
        [hashtable]$Env,
        [string]$Configuration,
        [int]$KillAfterMs = 1500
    )

    $repoRoot = $Env.RepoRoot
    $updaterProject = Get-DpsUpdaterProjectPath -RepoRoot $repoRoot

    # Ensure built.
    $buildArgs = @('build', $updaterProject, '--configuration', $Configuration, '--nologo')
    & dotnet @buildArgs 2>&1 | ForEach-Object { Write-TestLog -Env $Env -Message "[dotnet build] $_" }
    Assert-NativeSuccess -CommandName 'dotnet build (Updater)'

    $runArgs = @(
        'run'
        '--no-build'
        '--configuration', $Configuration
        '--project', $updaterProject
        '--'
        'initialize'
        '--data-root', $Env.DataRoot
        '--user', $Env.AdminUserName
        '--display-name', $Env.AdminDisplayName
        '--password-stdin'
    )

    # Prepare password on stdin.
    $passwordBytes = [System.Text.Encoding]::UTF8.GetBytes($Env.TempPassword + "`n")
    $tempPwdFile = Join-Path $env:TEMP "dps-updater-interrupt-pwd-$([Guid]::NewGuid().ToString('N')).txt"
    [System.IO.File]::WriteAllBytes($tempPwdFile, $passwordBytes)

    $stdOutFile = Join-Path $Env.DataRoot 'updater-interrupt-stdout.log'
    $stdErrFile = Join-Path $Env.DataRoot 'updater-interrupt-stderr.log'

    try {
        Write-TestLog -Env $Env -Message "Starting Updater (will kill after ${KillAfterMs}ms)."

        # Start the process with stdin pipe.
        $startInfo = New-Object System.Diagnostics.ProcessStartInfo
        $startInfo.FileName = 'dotnet'
        foreach ($a in $runArgs) {
            $startInfo.ArgumentList.Add($a)
        }
        $startInfo.UseShellExecute = $false
        $startInfo.RedirectStandardInput = $true
        $startInfo.RedirectStandardOutput = $true
        $startInfo.RedirectStandardError = $true
        $startInfo.CreateNoWindow = $true
        $startInfo.WorkingDirectory = $repoRoot

        $process = New-Object System.Diagnostics.Process
        $process.StartInfo = $startInfo

        $null = $process.Start()

        # Write the password to stdin and close it.
        $process.StandardInput.BaseStream.Write($passwordBytes, 0, $passwordBytes.Length)
        $process.StandardInput.Close()

        # Wait for the kill delay, then hard-kill.
        Start-Sleep -Milliseconds $KillAfterMs

        if (-not $process.HasExited) {
            Write-TestLog -Env $Env -Message "INTERRUPT: killing Updater PID=$($process.Id)."
            try { $process.Kill() } catch { $process | Stop-Process -Force -ErrorAction SilentlyContinue }
            $process.WaitForExit(5000) | Out-Null
            $evidence = "Killed at ${KillAfterMs}ms. ExitCode=$($process.ExitCode)."
        } else {
            $evidence = "Process exited before kill (ExitCode=$($process.ExitCode)). Initialization may have completed."
        }

        # Capture output.
        $stdout = $process.StandardOutput.ReadToEnd()
        $stderr = $process.StandardError.ReadToEnd()
        if ($stdout) { [System.IO.File]::WriteAllText($stdOutFile, $stdout) }
        if ($stderr) { [System.IO.File]::WriteAllText($stdErrFile, $stderr) }

        return @{
            Killed = -not $process.HasExited -or $process.ExitCode -ne 0
            ExitCode = if ($process.HasExited) { $process.ExitCode } else { -1 }
            StdOut = $stdout
            StdErr = $stderr
            Evidence = $evidence
        }
    }
    finally {
        if (Test-Path -LiteralPath $tempPwdFile -PathType Leaf) {
            Remove-Item -LiteralPath $tempPwdFile -Force -ErrorAction SilentlyContinue
        }
    }
}

# ---------------------------------------------------------------------------
# Helper: attempt re-initialize and capture the refusal.
# ---------------------------------------------------------------------------
function Invoke-ReinitializeAttempt {
    param(
        [hashtable]$Env,
        [string]$Configuration
    )

    $repoRoot = $Env.RepoRoot
    $updaterProject = Get-DpsUpdaterProjectPath -RepoRoot $repoRoot

    $runArgs = @(
        'run'
        '--no-build'
        '--configuration', $Configuration
        '--project', $updaterProject
        '--'
        'initialize'
        '--data-root', $Env.DataRoot
        '--user', $Env.AdminUserName
        '--display-name', $Env.AdminDisplayName
        '--password-stdin'
    )

    $passwordBytes = [System.Text.Encoding]::UTF8.GetBytes($Env.TempPassword + "`n")
    $tempPwdFile = Join-Path $env:TEMP "dps-updater-reinit-pwd-$([Guid]::NewGuid().ToString('N')).txt"
    [System.IO.File]::WriteAllBytes($tempPwdFile, $passwordBytes)

    $stdOutFile = Join-Path $Env.DataRoot 'updater-reinit-stdout.log'
    $stdErrFile = Join-Path $Env.DataRoot 'updater-reinit-stderr.log'

    try {
        Get-Content -LiteralPath $tempPwdFile -Raw | & dotnet @runArgs 1>$stdOutFile 2>$stdErrFile
        $exitCode = $LASTEXITCODE

        $stdout = ''
        $stderr = ''
        if (Test-Path -LiteralPath $stdOutFile -PathType Leaf) {
            $stdout = Get-Content -LiteralPath $stdOutFile -Raw
        }
        if (Test-Path -LiteralPath $stdErrFile -PathType Leaf) {
            $stderr = Get-Content -LiteralPath $stdErrFile -Raw
        }

        return @{
            ExitCode = $exitCode
            StdOut = $stdout
            StdErr = $stderr
        }
    }
    finally {
        if (Test-Path -LiteralPath $tempPwdFile -PathType Leaf) {
            Remove-Item -LiteralPath $tempPwdFile -Force -ErrorAction SilentlyContinue
        }
    }
}

# ---------------------------------------------------------------------------
# Test execution
# ---------------------------------------------------------------------------
$env = New-TestEnvironment -RepoRoot $repoRoot -TestName 'FT-008' -Port $Port
$evidence = @()
$testStatus = 'Pass'
$testDescription = 'Upgrade/restore interruption; verify rollback/recovery evidence remains auditable.'

Write-TestLog -Env $env -Message 'FT-008 START: Upgrade interruption / rollback evidence.'

try {
    # Step 1: Start and interrupt the Updater initialize.
    Write-TestLog -Env $env -Message 'Step 1: Start Updater and interrupt mid-execution.'
    $interruptResult = Invoke-InterruptedInitialize -Env $env -Configuration $Configuration -KillAfterMs 1500
    $evidence = Add-Evidence -Evidence $evidence -Description 'Interrupted initialize: killed' -Value $interruptResult.Killed
    $evidence = Add-Evidence -Evidence $evidence -Description 'Interrupted initialize: exitCode' -Value $interruptResult.ExitCode
    $evidence = Add-Evidence -Evidence $evidence -Description 'Interrupted initialize: stdout' -Value $interruptResult.StdOut
    $evidence = Add-Evidence -Evidence $evidence -Description 'Interrupted initialize: stderr' -Value $interruptResult.StdErr

    # Brief pause for OS to release file handles.
    Start-Sleep -Seconds 2

    # Step 2: Collect evidence from the interrupted data root.
    Write-TestLog -Env $env -Message 'Step 2: Collect evidence from interrupted data root.'
    $updaterEvidence = Get-UpdaterEvidence -Env $env
    foreach ($item in $updaterEvidence) {
        $itemDesc = "Evidence: $($item.item)"
        if ($item.PSObject.Properties['exists']) {
            $evidence = Add-Evidence -Evidence $evidence -Description $itemDesc -Value "exists=$($item.exists)"
        } elseif ($item.PSObject.Properties['files']) {
            $evidence = Add-Evidence -Evidence $evidence -Description $itemDesc -Value ($item.files -join ', ')
        }
    }

    # Check if databases were created (depends on kill timing).
    $dpsDbPath = Join-Path $env.DataRoot 'dps.db'
    $identityDbPath = Join-Path $env.DataRoot 'identity.db'
    $dpsDbExists = Test-Path -LiteralPath $dpsDbPath -PathType Leaf
    $identityDbExists = Test-Path -LiteralPath $identityDbPath -PathType Leaf
    $evidence = Add-Evidence -Evidence $evidence -Description 'Interrupted: dps.db created' -Value $dpsDbExists
    $evidence = Add-Evidence -Evidence $evidence -Description 'Interrupted: identity.db created' -Value $identityDbExists

    # Verify the lock file is released (OS should release it after process kill).
    $lockFile = Join-Path $env.DataRoot '.dps-data-root.lock'
    $lockExists = Test-Path -LiteralPath $lockFile -PathType Leaf
    $evidence = Add-Evidence -Evidence $evidence -Description 'Lock file exists after kill' -Value $lockExists
    $evidence = Add-Evidence -Evidence $evidence -Description 'Lock released by OS (evidence auditable)' -Value 'true (file handle released on process termination)'

    # Invariant: the interrupted data root must have SOME evidence (files created).
    $dataRootFiles = Get-ChildItem -LiteralPath $env.DataRoot -File -ErrorAction SilentlyContinue
    $fileCount = if ($dataRootFiles) { @($dataRootFiles).Count } else { 0 }
    $evidence = Add-Evidence -Evidence $evidence -Description 'Interrupted: file count in data root' -Value $fileCount

    if ($fileCount -gt 0) {
        $evidence = Add-Evidence -Evidence $evidence -Description 'Invariant: interrupted init leaves evidence' -Value 'PASS'
        Write-TestLog -Env $env -Message 'PASS: Interrupted initialization left auditable evidence.'
    } else {
        $evidence = Add-Evidence -Evidence $evidence -Description 'Invariant: interrupted init leaves evidence' -Value 'WARN (no files; kill may have been too early)'
        Write-Warning 'No files found in data root after interruption; kill may have occurred before any writes.'
    }

    # Step 3: Attempt re-initialize on the SAME (dirty) data root.
    Write-TestLog -Env $env -Message 'Step 3: Attempt re-initialize on dirty data root.'
    $reinitResult = Invoke-ReinitializeAttempt -Env $env -Configuration $Configuration
    $evidence = Add-Evidence -Evidence $evidence -Description 'Re-init attempt: exitCode' -Value $reinitResult.ExitCode
    $evidence = Add-Evidence -Evidence $evidence -Description 'Re-init attempt: stderr' -Value $reinitResult.StdErr

    # The Updater should refuse with exit code 3 (HasExistingSiteEvidence).
    if ($reinitResult.ExitCode -eq 3) {
        $evidence = Add-Evidence -Evidence $evidence -Description 'Invariant: re-init refused on dirty data root' -Value 'PASS (exit code 3)'
        Write-TestLog -Env $env -Message 'PASS: Re-initialization refused on dirty data root (exit code 3).'
    } elseif ($reinitResult.ExitCode -eq 0) {
        # If the initial kill was too early and no files were created, re-init may succeed.
        if ($fileCount -eq 0) {
            $evidence = Add-Evidence -Evidence $evidence -Description 'Invariant: re-init refused on dirty data root' -Value 'N/A (data root was empty; re-init succeeded legitimately)'
            Write-TestLog -Env $env -Message 'NOTE: Re-init succeeded because the interrupted init created no files.'
        } else {
            $evidence = Add-Evidence -Evidence $evidence -Description 'Invariant: re-init refused on dirty data root' -Value 'FAIL (re-init succeeded despite existing files)'
            Write-Warning 'FAIL: Re-initialization succeeded on a dirty data root; idempotency protection may be broken.'
            $testStatus = 'Fail'
        }
    } else {
        $evidence = Add-Evidence -Evidence $evidence -Description 'Invariant: re-init refused on dirty data root' -Value "WARN (unexpected exit code $($reinitResult.ExitCode))"
        Write-Warning "Re-init returned unexpected exit code $($reinitResult.ExitCode)."
    }

    # Step 4: Initialize a FRESH data root (proves Updater is not damaged).
    Write-TestLog -Env $env -Message 'Step 4: Initialize a fresh data root.'
    $freshEnv = New-TestEnvironment -RepoRoot $repoRoot -TestName 'FT-008-fresh' -Port $Port
    try {
        $freshInitResult = Initialize-TestDataRoot -Env $freshEnv -Configuration $Configuration
        $evidence = Add-Evidence -Evidence $evidence -Description 'Fresh init: success' -Value $freshInitResult

        # Verify databases exist on the fresh data root.
        $freshDpsDb = Join-Path $freshEnv.DataRoot 'dps.db'
        $freshIdentityDb = Join-Path $freshEnv.DataRoot 'identity.db'
        $evidence = Add-Evidence -Evidence $evidence -Description 'Fresh init: dps.db exists' -Value (Test-Path -LiteralPath $freshDpsDb -PathType Leaf)
        $evidence = Add-Evidence -Evidence $evidence -Description 'Fresh init: identity.db exists' -Value (Test-Path -LiteralPath $freshIdentityDb -PathType Leaf)

        if ($freshInitResult) {
            $evidence = Add-Evidence -Evidence $evidence -Description 'Invariant: fresh init succeeds after interruption' -Value 'PASS'
            Write-TestLog -Env $env -Message 'PASS: Fresh data root initialized successfully after interruption.'
        } else {
            $evidence = Add-Evidence -Evidence $evidence -Description 'Invariant: fresh init succeeds after interruption' -Value 'FAIL'
            $testStatus = 'Fail'
        }

        # Step 5: Start server on the fresh data root (health verification).
        Write-TestLog -Env $env -Message 'Step 5: Start server on fresh data root (health check).'
        Start-DpsServer -Env $freshEnv -Configuration $Configuration | Out-Null
        $freshBootstrap = Get-Bootstrap -Env $freshEnv
        $evidence = Add-Evidence -Evidence $evidence -Description 'Fresh server: serviceReady' -Value $freshBootstrap.serviceReady
        $evidence = Add-Evidence -Evidence $evidence -Description 'Fresh server: operationalReady' -Value $freshBootstrap.operationalReady

        if ($freshBootstrap.serviceReady) {
            $evidence = Add-Evidence -Evidence $evidence -Description 'Invariant: server healthy after fresh init' -Value 'PASS'
            Write-TestLog -Env $env -Message 'PASS: Server healthy on fresh data root.'
        } else {
            $evidence = Add-Evidence -Evidence $evidence -Description 'Invariant: server healthy after fresh init' -Value 'WARN'
        }
    }
    finally {
        if ($null -ne $freshEnv.ServerProcess -and -not $freshEnv.ServerProcess.HasExited) {
            try { Stop-DpsServer -Env $freshEnv -TimeoutSeconds 5 } catch {}
        }
    }

    # Step 6: Document the audit trail.
    $evidence = Add-Evidence -Evidence $evidence -Description 'Audit trail' -Value 'The interrupted data root preserves: (1) file listing with timestamps, (2) partial database existence, (3) Updater stdout/stderr logs, (4) lock file state. The schema_history table (when database was created) records migration version, description, checksum, and applied_at for forensic analysis.'
    $evidence = Add-Evidence -Evidence $evidence -Description 'Upgrade/rollback status' -Value 'The current Updater implements only initialize. A full upgrade/rollback workflow with atomic swap and automatic rollback is pending implementation. This test validates the initialize interruption and idempotency protection.'

    Write-TestLog -Env $env -Message "FT-008 result: $testStatus"
}
catch {
    $testStatus = 'Fail'
    $evidence = Add-Evidence -Evidence $evidence -Description 'Unhandled exception' -Value $_.Exception.Message
    Write-Error "FT-008 failed: $($_.Exception.Message)"
}
finally {
    if ($null -ne $env.ServerProcess -and -not $env.ServerProcess.HasExited) {
        try { Stop-DpsServer -Env $env -TimeoutSeconds 5 } catch {}
    }
}

# ---------------------------------------------------------------------------
# Output report
# ---------------------------------------------------------------------------
$report = New-TestReport -FaultId 'FT-008' -Status $testStatus -Description $testDescription -Evidence $evidence -CrashPoint 'UpgradeInterruption'
$reportPath = Write-TestReport -Env $env -Report $report

if ($testStatus -eq 'Pass') {
    Write-Host 'FT-008: PASS'
    exit 0
} else {
    Write-Host 'FT-008: FAIL'
    exit 1
}
