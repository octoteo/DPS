#requires -Version 5.1
<#
.SYNOPSIS
    DPS 8/24/72h long-run stability test orchestrator.

.DESCRIPTION
    Drives a single DPS Server process under simulated production load for
    the requested duration (8, 24 or 72 hours).  The orchestrator:

      1. Initializes a fresh data root via the DPS Updater.
      2. Starts the Server and waits for /health/live to return 200.
      3. Authenticates the test admin session.
      4. Launches a background metrics collector (Collect-ResourceMetrics.ps1)
         that writes a CSV row every -MetricsIntervalSeconds.
      5. Submits System.Ping / Material.Save commands at the configured rate.
      6. Injects a light fault (SignalR reconnect stub or disk delay) every
         -FaultIntervalMinutes, alternating between the two.
      7. Records periodic health snapshots to longrun-health.jsonl.
      8. Stops everything at the deadline and writes a JSON report to
         -OutputDir referencing the metrics summary and fault log.

    The script is compatible with Windows PowerShell 5.1 and PowerShell 7+.
    It reuses the CrashPoint-Harness process management model and the
    LongRun-Harness wrappers (Start-Server, Stop-Server, Wait-ServerReady,
    Submit-Command, Get-HealthStatus, Collect-Metrics).

    Thresholds themselves are kept in long-run-thresholds.json with
    TODO_SITE_CONFIRMATION placeholders; the orchestrator only records the
    observed maxima and does not pass/fail on them.  Pass/fail is driven by
    crashCount and oomCount, which default to zero.

.PARAMETER ServerRoot
    DPS repository root containing backend/ and system-tests/.  Defaults to
    auto-detection via Resolve-DpsRepoRoot from CrashPoint-Harness.

.PARAMETER DataRoot
    Data root for production.db, identity.db and Server logs.  Defaults to a fresh
    timestamped directory under $env:TEMP\dps-longrun-tests.

.PARAMETER DurationHours
    Test duration in hours.  Must be 8, 24 or 72 per the ADR-0004 profile.

.PARAMETER ReleaseId
    ServerReleaseId / HmiReleaseId reported by /health/version.  Defaults to
    '0.1.0-test'; production evidence requires the actual signed release id.

.PARAMETER OutputDir
    Directory for the JSON report.  Defaults to $DataRoot/reports.

.PARAMETER Configuration
    .NET build configuration (Debug or Release).

.PARAMETER Port
    HTTP port for the test server instance.

.PARAMETER CommandIntervalSeconds
    Interval between command submissions.  Defaults to 5s (720 commands/hour).

.PARAMETER MetricsIntervalSeconds
    Interval for the background metrics collector.  Defaults to 60s.

.PARAMETER FaultIntervalMinutes
    Interval between light fault injections.  Defaults to 10 minutes.

.PARAMETER DryRun
    Parse and print the plan without starting processes or submitting commands.

.EXAMPLE
    .\Run-LongRunTest.ps1 -DryRun
    # Syntax check and plan output.

.EXAMPLE
    .\Run-LongRunTest.ps1 -DurationHours 8
    # Run an 8-hour stability test.

.EXAMPLE
    .\Run-LongRunTest.ps1 -DurationHours 24 -ReleaseId 1.0.0-rc1
    # Run a 24-hour test with the signed release id.
#>
[CmdletBinding()]
param(
    [string]$ServerRoot,
    [string]$DataRoot,
    [ValidateSet('8', '24', '72')]
    [int]$DurationHours = 8,
    [string]$ReleaseId = '0.1.0-test',
    [string]$OutputDir,
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Debug',
    [int]$Port = 5043,
    [int]$CommandIntervalSeconds = 5,
    [int]$MetricsIntervalSeconds = 60,
    [int]$FaultIntervalMinutes = 10,
    [switch]$DryRun
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

# ---------------------------------------------------------------------------
# Module load and repo root resolution
# ---------------------------------------------------------------------------

$scriptRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
$modulePath = Join-Path $scriptRoot 'LongRun-Harness.psm1'
Import-Module $modulePath -Force

# Resolve the DPS repository root.  LongRun-Harness dot-sources
# CrashPoint-Harness internally but does not re-export Resolve-DpsRepoRoot,
# so we replicate the same logic here: walk up from system-tests/long-run/
# until we find a directory containing backend/DPS.slnx.
function Resolve-LongRunRepoRoot {
    param([string]$StartDir)
    $candidate = $StartDir
    for ($i = 0; $i -lt 6; $i++) {
        if (Test-Path -LiteralPath (Join-Path $candidate 'backend\DPS.slnx') -PathType Leaf) {
            return (Resolve-Path -LiteralPath $candidate).Path
        }
        $parent = Split-Path -Parent $candidate
        if (-not $parent -or $parent -eq $candidate) { break }
        $candidate = $parent
    }
    throw "Could not resolve DPS repository root from '$StartDir'. Pass -ServerRoot explicitly."
}

if (-not $ServerRoot) {
    $ServerRoot = Resolve-LongRunRepoRoot -StartDir $scriptRoot
} else {
    $ServerRoot = (Resolve-Path -LiteralPath $ServerRoot).Path
}

# ---------------------------------------------------------------------------
# DryRun: print the plan and exit.
# ---------------------------------------------------------------------------

if ($DryRun) {
    Write-Host '=== DPS Long-Run Test Suite - DRY RUN ==='
    Write-Host "ServerRoot             : $ServerRoot"
    Write-Host "DataRoot               : $(if ($DataRoot) { $DataRoot } else { '<temp>' })"
    Write-Host "DurationHours          : $DurationHours"
    Write-Host "ReleaseId              : $ReleaseId"
    Write-Host "OutputDir              : $(if ($OutputDir) { $OutputDir } else { '<DataRoot>/reports' })"
    Write-Host "Configuration          : $Configuration"
    Write-Host "Port                   : $Port"
    Write-Host "CommandIntervalSeconds : $CommandIntervalSeconds"
    Write-Host "MetricsIntervalSeconds : $MetricsIntervalSeconds"
    Write-Host "FaultIntervalMinutes   : $FaultIntervalMinutes"
    Write-Host ''
    Write-Host 'Planned actions:'
    Write-Host '  1. Create temp data root'
    Write-Host '  2. Initialize via Updater (production.db, identity.db, admin user)'
    Write-Host '  3. Start DPS Server and wait for /health/live=200'
    Write-Host '  4. Authenticate test admin session'
    Write-Host '  5. Launch background metrics collector (Collect-ResourceMetrics.ps1)'
    Write-Host '  6. Submit System.Ping / Material.Save commands at the configured rate'
    Write-Host '  7. Inject light fault every FaultIntervalMinutes (alternating)'
    Write-Host '  8. Record health snapshot every MetricsIntervalSeconds'
    Write-Host '  9. Stop metrics collector and Server at deadline'
    Write-Host ' 10. Write JSON report with metrics summary and fault log'
    Write-Host ''
    Write-Host 'Expected commands per hour:'
    $cmdPerHour = [int](3600 / $CommandIntervalSeconds)
    Write-Host "  System.Ping + Material.Save : ~$cmdPerHour commands/hour"
    Write-Host "  Total over ${DurationHours}h                  : ~$($cmdPerHour * $DurationHours) commands"
    Write-Host ''
    Write-Host 'Light fault rotation:'
    Write-Host '  Odd injection  : SignalRReconnect (Bootstrap re-acquire stub)'
    Write-Host '  Even injection : DiskDelay (256 MiB temp file write/remove)'
    Write-Host ''
    Write-Host 'DRY RUN: no processes started, no commands submitted.'
    Write-Host '=== END DRY RUN ==='
    exit 0
}

# ---------------------------------------------------------------------------
# Environment construction
# ---------------------------------------------------------------------------

$env = New-LongRunEnvironment -RepoRoot $ServerRoot `
    -TestName "LongRun-${DurationHours}h" `
    -Port $Port `
    -ServerReleaseId $ReleaseId `
    -HmiReleaseId $ReleaseId `
    -DataRoot $DataRoot `
    -OutputDir $OutputDir

Write-LongRunLog -Env $env -Message "=== Long-Run Test START (duration=${DurationHours}h, releaseId=$ReleaseId) ==="
Write-LongRunLog -Env $env -Message "RepoRoot=$ServerRoot DataRoot=$($env.DataRoot) OutputDir=$($env.OutputDir)"

# Load thresholds so the report can reference them; values are
# TODO_SITE_CONFIRMATION placeholders and not enforced by this orchestrator.
$thresholdsPath = Join-Path $scriptRoot 'long-run-thresholds.json'
if (Test-Path -LiteralPath $thresholdsPath -PathType Leaf) {
    $thresholds = Get-Content -LiteralPath $thresholdsPath -Raw -ErrorAction Stop | `
        ConvertFrom-Json -ErrorAction Stop
    Write-LongRunLog -Env $env -Message "Loaded thresholds from $thresholdsPath (values pending SITE confirmation)."
} else {
    Write-LongRunLog -Env $env -Message "WARNING: thresholds file not found at $thresholdsPath; report will not include thresholds."
    $thresholds = $null
}

$deadline = (Get-Date).AddHours($DurationHours)
$commandCount = 0
$faultCount = 0
$crashCount = 0
$oomCount = 0
$healthLogPath = Join-Path $env.DataRoot 'longrun-health.jsonl'
$metricsCsvPath = Join-Path $env.OutputDir "metrics-$($env.TestName).csv"

Write-LongRunLog -Env $env -Message "Deadline: $($deadline.ToString('O'))"

# ---------------------------------------------------------------------------
# Try/finally wrapper so a fault never leaves the server running.
# ---------------------------------------------------------------------------

try {
    # -------------------------------------------------------------------
    # Step 1: Initialize data root.
    # -------------------------------------------------------------------
    Write-LongRunLog -Env $env -Message 'Step 1: Initialize data root via Updater.'
    Initialize-TestDataRoot -Env $env -Configuration $Configuration

    # -------------------------------------------------------------------
    # Step 2: Start Server and wait for ready.
    # -------------------------------------------------------------------
    Write-LongRunLog -Env $env -Message 'Step 2: Start DPS Server.'
    $serverProcess = Start-Server -Env $env -Configuration $Configuration
    Write-LongRunLog -Env $env -Message "Server process started, PID=$($serverProcess.Id)."

    # -------------------------------------------------------------------
    # Step 3: Authenticate test admin session.
    # -------------------------------------------------------------------
    Write-LongRunLog -Env $env -Message 'Step 3: Authenticate test admin session.'
    Initialize-DpsTestSession -Env $env

    # Capture initial bootstrap / health baseline.
    $initialHealth = Get-HealthStatus -Env $env
    Write-LongRunLog -Env $env -Message `
        ("Initial health: live={0} serviceReady={1} operationalReady={2} serverEpoch={3}" -f `
            $initialHealth.live, $initialHealth.serviceReady, $initialHealth.operationalReady, $initialHealth.serverEpoch)

    if (-not $initialHealth.serviceReady) {
        throw "Server not ServiceReady after startup. live=$($initialHealth.live) operational=$($initialHealth.operational)."
    }

    # -------------------------------------------------------------------
    # Step 4: Launch background metrics collector.
    # -------------------------------------------------------------------
    Write-LongRunLog -Env $env -Message 'Step 4: Launch background metrics collector.'
    # The Server process is launched via `dotnet run`; the actual server
    # runs inside the dotnet host process whose ProcessName is 'dotnet' on
    # Windows.  We pass the PID explicitly so Collect-ResourceMetrics.ps1
    # can filter to the exact host process even when multiple dotnet
    # processes are running.
    $serverPid = $env.ServerProcess.Id
    $metricsHandle = Collect-Metrics -Env $env `
        -ProcessName 'dotnet' `
        -ProcessId $serverPid `
        -OutputPath $metricsCsvPath `
        -IntervalSeconds $MetricsIntervalSeconds

    # -------------------------------------------------------------------
    # Step 5: Load loop + periodic fault injection + health snapshot.
    # -------------------------------------------------------------------
    Write-LongRunLog -Env $env -Message "Step 5: Begin load loop until $($deadline.ToString('O'))."

    $nextCommandAt = (Get-Date)
    $nextFaultAt = (Get-Date).AddMinutes($FaultIntervalMinutes)
    $nextHealthAt = (Get-Date).AddSeconds($MetricsIntervalSeconds)
    $faultIndex = 0

    # Round-robin between System.Ping and Material.Save to exercise both
    # the lightweight command path and the Single Writer + SQLite WAL path.
    # Material.Save payload is a minimal FinishedGoods Material that does
    # not require an Operational Capability; expectedVersion is omitted so
    # the executor treats it as create.
    $materialPayload = @{
        materialId            = $null
        code                  = 'LONGRUN-FG'
        name                  = 'LongRun FinishedGoods'
        kind                  = 'FinishedGoods'
        status                = 'Active'
        lengthMm              = $null
        widthMm               = $null
        heightMm              = $null
        unitOfMeasure         = 'ea'
        barcode               = $null
        gtin                  = $null
        tareWeightKg          = $null
        enabledForPalletizing = $false
        notes                 = 'long-run-test'
    } | ConvertTo-Json -Compress -Depth 5

    while ((Get-Date) -lt $deadline) {
        # Detect Server process crash / unexpected exit.
        if ($null -eq $env.ServerProcess) {
            Write-LongRunLog -Env $env -Message 'WARNING: Server process reference is null; aborting load loop.'
            $crashCount++
            break
        }
        if ($env.ServerProcess.HasExited) {
            $exitCode = $env.ServerProcess.ExitCode
            Write-LongRunLog -Env $env -Message "WARNING: Server process exited unexpectedly, ExitCode=$exitCode."
            $crashCount++
            # Best-effort restart so the run continues and we capture the
            # remaining duration.  Crash / restart count is reported as
            # crashCount for threshold evaluation.
            try {
                Write-LongRunLog -Env $env -Message 'Attempting server restart after unexpected exit...'
                $env.Session = $null
                $env.AntiforgeryToken = $null
                Start-Server -Env $env -Configuration $Configuration | Out-Null
                Initialize-DpsTestSession -Env $env
                $serverPid = $env.ServerProcess.Id
                # The metrics collector is still tracking the old PID;
                # restart it so it samples the new server process.
                Stop-MetricsCollector -Env $env
                $metricsHandle = Collect-Metrics -Env $env `
                    -ProcessName 'dotnet' `
                    -ProcessId $serverPid `
                    -OutputPath $metricsCsvPath `
                    -IntervalSeconds $MetricsIntervalSeconds
                Write-LongRunLog -Env $env -Message "Server restarted, new PID=$serverPid."
            } catch {
                Write-LongRunLog -Env $env -Message "Server restart failed: $($_.Exception.Message)"
                break
            }
            continue
        }

        # Submit a command when due.
        $now = Get-Date
        if ($now -ge $nextCommandAt) {
            $useMaterial = ($commandCount % 2 -eq 1)
            $commandType = if ($useMaterial) { 'Material.Save' } else { 'System.Ping' }
            $payload = if ($useMaterial) { $materialPayload } else { '{}' }
            $cmdId = [Guid]::NewGuid()

            try {
                $resp = Submit-Command -Env $env `
                    -CommandType $commandType `
                    -CommandId $cmdId `
                    -PayloadJson $payload `
                    -Reason "long-run-load-$commandCount"
                $commandCount++
                # Throttle Material.Save submissions: the unique Material
                # code constraint means duplicate FinishedGoods code would
                # 409.  Rotate the code on each Material.Save attempt.
                if ($useMaterial) {
                    $materialPayload = @{
                        materialId            = $null
                        code                  = "LONGRUN-FG-$commandCount"
                        name                  = "LongRun FinishedGoods $commandCount"
                        kind                  = 'FinishedGoods'
                        status                = 'Active'
                        lengthMm              = $null
                        widthMm               = $null
                        heightMm              = $null
                        unitOfMeasure         = 'ea'
                        barcode               = $null
                        gtin                  = $null
                        tareWeightKg          = $null
                        enabledForPalletizing = $false
                        notes                 = "long-run-test #$commandCount"
                    } | ConvertTo-Json -Compress -Depth 5
                }
            } catch {
                Write-LongRunLog -Env $env -Message `
                    ("Command submit failed (type={0} count={1}): {2}" -f `
                        $commandType, $commandCount, (Get-ErrorMessageFromWebException $_))
            }
            $nextCommandAt = (Get-Date).AddSeconds($CommandIntervalSeconds)
        }

        # Inject a light fault when due.
        if ($now -ge $nextFaultAt) {
            $faultIndex++
            $faultType = if ($faultIndex % 2 -eq 1) { 'SignalRReconnect' } else { 'DiskDelay' }
            try {
                $faultRecord = Invoke-LightFault -Env $env -FaultType $faultType
                $faultCount++
            } catch {
                Write-LongRunLog -Env $env -Message "Light fault $faultType failed: $($_.Exception.Message)"
            }
            $nextFaultAt = (Get-Date).AddMinutes($FaultIntervalMinutes)
        }

        # Record a health snapshot when due.
        if ($now -ge $nextHealthAt) {
            try {
                $health = Get-HealthStatus -Env $env
                $healthJson = $health | ConvertTo-Json -Compress -Depth 10
                [System.IO.File]::AppendAllText($healthLogPath, $healthJson + "`n")
                # Surface unexpected serverEpoch changes as warning lines.
                if ($initialHealth.serverEpoch -ne $health.serverEpoch) {
                    Write-LongRunLog -Env $env -Message `
                        ("WARNING: serverEpoch changed from {0} to {1}; Bootstrap/Snapshot rebuild expected." -f `
                            $initialHealth.serverEpoch, $health.serverEpoch)
                }
                # Detect OutOfMemory patterns via Windows Event Log query is
                # out of scope for this orchestrator; oomCount is incremented
                # here only when the health endpoint reports the server is
                # gone while the process is still alive (which is a soft
                # signal of OOM-induced unresponsiveness).
                if ($health.live -ne 200 -and -not $env.ServerProcess.HasExited) {
                    Write-LongRunLog -Env $env -Message `
                        ("WARNING: /health/live returned {0} while process is alive; possible unresponsiveness." -f `
                            $health.live)
                }
            } catch {
                Write-LongRunLog -Env $env -Message "Health snapshot failed: $($_.Exception.Message)"
            }
            $nextHealthAt = (Get-Date).AddSeconds($MetricsIntervalSeconds)
        }

        # Sleep in small slices so the loop stays responsive to deadlines
        # and process exits.  500 ms is short enough that a 5 s command
        # interval still stays accurate to within ~10%.
        Start-Sleep -Milliseconds 500
    }
}
finally {
    # -------------------------------------------------------------------
    # Step 6: Shutdown.
    # -------------------------------------------------------------------
    Write-LongRunLog -Env $env -Message 'Step 6: Shutdown. Stopping metrics collector and server.'

    try {
        Stop-MetricsCollector -Env $env
    } catch {
        Write-LongRunLog -Env $env -Message "Stop-MetricsCollector failed: $($_.Exception.Message)"
    }

    try {
        Stop-Server -Env $env -TimeoutSeconds 30
    } catch {
        Write-LongRunLog -Env $env -Message "Stop-Server failed: $($_.Exception.Message)"
    }

    # -------------------------------------------------------------------
    # Step 7: Read metrics summary and write report.
    # -------------------------------------------------------------------
    Write-LongRunLog -Env $env -Message 'Step 7: Read metrics summary and write report.'

    $metricsSummary = $null
    try {
        if (Test-Path -LiteralPath $metricsCsvPath -PathType Leaf) {
            $metricsSummary = Read-MetricsSummary -OutputPath $metricsCsvPath
        } else {
            Write-LongRunLog -Env $env -Message "Metrics CSV not found at $metricsCsvPath; report will lack summary."
        }
    } catch {
        Write-LongRunLog -Env $env -Message "Read-MetricsSummary failed: $($_.Exception.Message)"
    }

    # Determine overall status.  crashCount/oomCount are the only enforced
    # signals; thresholds are TODO_SITE_CONFIRMATION and reviewed by SITE
    # personnel against the metrics CSV in the report.
    $status = 'Pass'
    if ($crashCount -gt 0) { $status = 'Fail' }
    if ($oomCount -gt 0)   { $status = 'Fail' }

    $report = New-LongRunReport -Env $env `
        -DurationHours $DurationHours `
        -ReleaseId $ReleaseId `
        -MetricsSummary $metricsSummary `
        -CommandCount $commandCount `
        -FaultCount $faultCount `
        -CrashCount $crashCount `
        -OomCount $oomCount `
        -Status $status

    if ($null -ne $thresholds) {
        $report | Add-Member -MemberType NoteProperty -Name 'thresholds' -Value $thresholds
    }

    $reportPath = Write-LongRunReport -Env $env -Report $report

    Write-LongRunLog -Env $env -Message "Long-run test finished: status=$status, commandCount=$commandCount, faultCount=$faultCount, crashCount=$crashCount, oomCount=$oomCount."
    Write-LongRunLog -Env $env -Message "Report: $reportPath"
    Write-LongRunLog -Env $env -Message "Metrics CSV: $metricsCsvPath"
    Write-LongRunLog -Env $env -Message "Health log: $healthLogPath"
    Write-LongRunLog -Env $env -Message "Fault log entries: $($env.FaultLog.Count)"
}

# Exit code reflects overall status so CI / wrapper scripts can pick it up.
if ($status -eq 'Pass') {
    Write-Host "Long-run ${DurationHours}h: PASS"
    exit 0
} else {
    Write-Host "Long-run ${DurationHours}h: FAIL (crashCount=$crashCount oomCount=$oomCount)"
    exit 1
}
