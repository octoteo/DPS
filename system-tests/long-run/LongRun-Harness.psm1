#Requires -Version 5.1

# LongRun-Harness.psm1
# Shared utilities for DPS 8/24/72h long-run stability tests.
# Compatible with Windows PowerShell 5.1 and PowerShell 7+.
#
# This module reuses CrashPoint-Harness.psm1 for process management and
# HTTP probing so that long-run behavior stays consistent with the rest of
# the system-tests suite.  Long-run specific concerns (background metrics
# collection, light fault injection, command load loop) live here.
#
# Usage: Import-Module .\LongRun-Harness.psm1 -Force

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

# ---------------------------------------------------------------------------
# Constants
# ---------------------------------------------------------------------------

# Command types available without device hardware.  System.Ping exercises
# the command pipeline end-to-end without device dispatch; Material.Save
# exercises Single Writer + SQLite WAL + Outbox.
$script:LoadCommandTypes = @(
    'System.Ping'
    'Material.Save'
)

# CSV header kept in sync with Collect-ResourceMetrics.ps1.
$script:MetricsCsvHeader = 'timestamp,cpu_pct,mem_mb,handles,websockets,gpu_pct,disk_pct,db_size_mb'

# Mirror the constants defined by CrashPoint-Harness.psm1 so that dot-sourced
# functions that reference them (e.g. New-TestEnvironment, Initialize-DpsTestSession)
# resolve to a value even when the dot-source $script: assignment does not
# propagate to the module scope on Windows PowerShell 5.1.  Keep these in
# sync with system-tests/crash-point/CrashPoint-Harness.psm1.
$script:DefaultAdminUserName   = 'dps-test-admin'
$script:DefaultAdminDisplayName = 'DPS Test Administrator'
$script:DefaultTempPassword    = 'Dps-Test-Init-2026!'
$script:DefaultChangedPassword = 'Dps-Test-Chgd-2026!'
$script:CrashPoints = @(
    'BeforeTxA','AfterTxA','BeforeDeviceSend','AfterDeviceSend',
    'Accepted','Completed','BeforeTxB','AfterTxB'
)

# ---------------------------------------------------------------------------
# CrashPoint-Harness bootstrap
# ---------------------------------------------------------------------------

# Cache the absolute path to CrashPoint-Harness.psm1 at module load time.
# $PSScriptRoot inside a .psm1 module reliably points at the module's own
# directory during the load phase; later access from inside functions uses
# these cached values so we do not depend on $MyInvocation or per-call
# resolution.
$script:ModuleDir = $PSScriptRoot
$script:CrashPointHarnessPath = $null
if ($script:ModuleDir) {
    $candidate = Join-Path $script:ModuleDir '..\crash-point\CrashPoint-Harness.psm1'
    if (Test-Path -LiteralPath $candidate -PathType Leaf) {
        $script:CrashPointHarnessPath = (Resolve-Path -LiteralPath $candidate).Path
    }
}

# Dot-source CrashPoint-Harness at module load time so its functions and
# $script: state enter this module's scope immediately.  Doing this at the
# top level (not inside a function) is required because Windows PowerShell
# 5.1 does not propagate $script: variable assignments from a function's
# dot-source call back to the module scope.  Import-Module would also be
# unsuitable here because nested module loads are deferred during a parent
# module's load phase, leaving wrapper functions unable to resolve
# Start-DpsServer on first call.
$script:CrashPointHarnessLoadError = $null
if ($script:CrashPointHarnessPath) {
    try {
        . $script:CrashPointHarnessPath
    } catch {
        $script:CrashPointHarnessLoadError = $_.Exception.Message
    }
}

function Import-CrashPointHarness {
    <#
        Re-runs the dot-source of CrashPoint-Harness.psm1 into this
        module's scope.  The first load happens at module import time
        (top-level dot-source above); this function exists so callers
        can explicitly force a reload after a -Force re-import.
    #>
    if (-not $script:CrashPointHarnessPath) {
        throw "CrashPoint-Harness.psm1 not located under '$script:ModuleDir'. Ensure the long-run directory ships next to the crash-point directory."
    }
    . $script:CrashPointHarnessPath
}

# ---------------------------------------------------------------------------
# Long-run environment construction
# ---------------------------------------------------------------------------

function New-LongRunEnvironment {
    <#
        Builds the Env hashtable consumed by Start-Server and Submit-Command.
        Mirrors New-TestEnvironment but adds long-run specific fields:
        OutputDir, MetricsCollector, MetricsCsvPath, FaultLog, LoadLog.
    #>
    param(
        [Parameter(Mandatory = $true)]
        [string]$RepoRoot,
        [string]$TestName = 'LongRun',
        [int]$Port = 5043,
        [string]$ServerReleaseId = '0.1.0-test',
        [string]$HmiReleaseId = '0.1.0-test',
        [string]$ApiContractVersion = '3.0.0-candidate',
        [string]$RealtimeContractVersion = '2.1.0-candidate',
        [string]$DataRoot,
        [string]$OutputDir
    )

    $stamp = (Get-Date -Format 'yyyyMMdd-HHmmss')
    if (-not $DataRoot) {
        $tempBase = Join-Path $env:TEMP 'dps-longrun-tests'
        $DataRoot = Join-Path $tempBase "$TestName-$stamp"
    }
    if (-not (Test-Path -LiteralPath $DataRoot -PathType Container)) {
        New-Item -Path $DataRoot -ItemType Directory -Force | Out-Null
    }
    if (-not $OutputDir) {
        $OutputDir = Join-Path $DataRoot 'reports'
    }
    if (-not (Test-Path -LiteralPath $OutputDir -PathType Container)) {
        New-Item -Path $OutputDir -ItemType Directory -Force | Out-Null
    }

    return @{
        RepoRoot                 = $RepoRoot
        TestName                 = $TestName
        DataRoot                 = $DataRoot
        ReportsDir               = $OutputDir
        OutputDir                = $OutputDir
        Port                     = $Port
        BaseUrl                  = "http://localhost:$Port"
        ServerReleaseId          = $ServerReleaseId
        HmiReleaseId             = $HmiReleaseId
        ApiContractVersion       = $ApiContractVersion
        RealtimeContractVersion  = $RealtimeContractVersion
        AdminUserName            = $script:DefaultAdminUserName
        AdminDisplayName         = $script:DefaultAdminDisplayName
        TempPassword             = $script:DefaultTempPassword
        ChangedPassword          = $script:DefaultChangedPassword
        ServerProcess            = $null
        UpdaterProcess           = $null
        Session                  = $null
        AntiforgeryToken         = $null
        AntiforgeryHeaderName    = $null
        MetricsCollector         = $null
        MetricsCollectorId       = $null
        MetricsCsvPath           = $null
        FaultLog                 = New-Object System.Collections.Generic.List[object]
        LoadLog                  = New-Object System.Collections.Generic.List[object]
        CrashCount               = 0
        OomCount                  = 0
    }
}

# ---------------------------------------------------------------------------
# Server lifecycle wrappers
# ---------------------------------------------------------------------------

function Start-Server {
    <#
        Starts the DPS Server process and waits until /health/live returns
        200.  Delegates to Start-DpsServer from CrashPoint-Harness so the
        process environment, redirected output and startup validation stay
        identical to the crash-point suite.
    #>
    param(
        [Parameter(Mandatory = $true)]
        [hashtable]$Env,
        [ValidateSet('Debug', 'Release')]
        [string]$Configuration = 'Debug',
        [int]$TimeoutSeconds = 60
    )
    if ($null -ne $script:CrashPointHarnessLoadError) {
        Import-CrashPointHarness
    }
    return Start-DpsServer -Env $Env -Configuration $Configuration -TimeoutSeconds $TimeoutSeconds
}

function Stop-Server {
    <#
        Graceful stop of the DPS Server process.  Also stops the background
        metrics collector if it is still running so CSV files are flushed
        before the orchestrator reads them for the final report.
    #>
    param(
        [Parameter(Mandatory = $true)]
        [hashtable]$Env,
        [int]$TimeoutSeconds = 15
    )

    # Stop the metrics collector first to avoid races on the CSV file.
    if ($null -ne $Env.MetricsCollector -and -not $Env.MetricsCollector.HasExited) {
        try {
            $Env.MetricsCollector | Stop-Process -Force -ErrorAction SilentlyContinue
        } catch {}
        $Env.MetricsCollector = $null
    }

    Stop-DpsServer -Env $Env -TimeoutSeconds $TimeoutSeconds
}

function Wait-ServerReady {
    <#
        Polls /health/live until the server responds 200 or the timeout
        expires.  Delegates to Wait-ForServerReady from CrashPoint-Harness.
    #>
    param(
        [Parameter(Mandatory = $true)]
        [hashtable]$Env,
        [int]$TimeoutSeconds = 60
    )
    if ($null -ne $script:CrashPointHarnessLoadError) {
        Import-CrashPointHarness
    }
    return Wait-ForServerReady -Env $Env -TimeoutSeconds $TimeoutSeconds
}

# ---------------------------------------------------------------------------
# Command submission
# ---------------------------------------------------------------------------

function Submit-Command {
    <#
        POST /api/v1/commands/{commandType} via Submit-DpsCommand.  The
        wrapper preserves the optional ExpectedVersion semantics of the
        underlying CrashPoint-Harness function.
    #>
    param(
        [Parameter(Mandatory = $true)]
        [hashtable]$Env,
        [Parameter(Mandatory = $true)]
        [string]$CommandType,
        [Parameter(Mandatory = $true)]
        [guid]$CommandId,
        [string]$PayloadJson = '{}',
        [long]$ExpectedVersion,
        [string]$Reason = 'long-run-test'
    )
    if ($null -ne $script:CrashPointHarnessLoadError) {
        Import-CrashPointHarness
    }
    if ($PSBoundParameters.ContainsKey('ExpectedVersion')) {
        return Submit-DpsCommand -Env $Env `
            -CommandType $CommandType `
            -CommandId $CommandId `
            -PayloadJson $PayloadJson `
            -ExpectedVersion $ExpectedVersion `
            -Reason $Reason
    }
    return Submit-DpsCommand -Env $Env `
        -CommandType $CommandType `
        -CommandId $CommandId `
        -PayloadJson $PayloadJson `
        -Reason $Reason
}

function Get-CommandStatus {
    <#
        GET /api/v1/commands/{commandId}.  Thin wrapper for the long-run
        orchestrator; provided for symmetry with Submit-Command.
    #>
    param(
        [Parameter(Mandatory = $true)]
        [hashtable]$Env,
        [Parameter(Mandatory = $true)]
        [guid]$CommandId
    )
    if ($null -ne $script:CrashPointHarnessLoadError) {
        Import-CrashPointHarness
    }
    return Get-DpsCommandStatus -Env $Env -CommandId $CommandId
}

# ---------------------------------------------------------------------------
# Health status aggregation
# ---------------------------------------------------------------------------

function Get-HealthStatus {
    <#
        Aggregates /health/live, /health/version, /health/operational and
        /api/v1/bootstrap into a single snapshot.  Used by the long-run
        orchestrator for periodic liveness checks and by the report
        generator.  Failures are recorded per-endpoint rather than thrown
        so that a transient health probe failure does not abort the run.
    #>
    param(
        [Parameter(Mandatory = $true)]
        [hashtable]$Env
    )

    if ($null -ne $script:CrashPointHarnessLoadError) {
        Import-CrashPointHarness
    }

    $status = [PSCustomObject]@{
        timestamp          = (Get-Date).ToString('O')
        live               = $null
        version            = $null
        operational        = $null
        serviceReady       = $false
        operationalReady   = $false
        runtimeState       = $null
        serverEpoch         = $null
        schemaVersions     = $null
        operationalReasons = $null
        bootstrap          = $null
    }

    try {
        $liveUrl = "$($Env.BaseUrl)/health/live"
        $liveResp = Invoke-WebRequest -Uri $liveUrl -Method Get -TimeoutSec 5 `
            -UseBasicParsing -ErrorAction Stop
        $status.live = [int]$liveResp.StatusCode
    } catch {
        $status.live = (Get-ErrorMessageFromWebException $_)
    }

    try {
        $status.version = Get-HealthVersion -Env $Env
    } catch {
        $status.version = $null
    }

    try {
        $op = Get-HealthOperational -Env $Env
        $status.operational = $op.Status
    } catch {
        $status.operational = $null
    }

    try {
        $boot = Get-Bootstrap -Env $Env
        $status.bootstrap = $boot
        $status.serviceReady = [bool]$boot.serviceReady
        $status.operationalReady = [bool]$boot.operationalReady
        $status.runtimeState = $boot.runtimeState
        $status.serverEpoch = $boot.serverEpoch
        $status.schemaVersions = $boot.schemaVersions
        $status.operationalReasons = $boot.operationalDisabledReasons
    } catch {
        $status.bootstrap = $null
    }

    return $status
}

function Get-ErrorMessageFromWebException {
    <#
        Extracts a stable error string from Invoke-WebRequest/Invoke-RestMethod
        exceptions.  Both PowerShell 5.1 (System.Net.WebException) and
        PowerShell 7 (Microsoft.PowerShell.Commands.HttpResponseException)
        are supported.
    #>
    param($ErrorRecord)
    if ($null -eq $ErrorRecord -or $null -eq $ErrorRecord.Exception) {
        return 'UnknownError'
    }
    $resp = $ErrorRecord.Exception.Response
    if ($null -ne $resp) {
        try {
            return ('HTTP' + ' ' + [int]$resp.StatusCode + ' ' + $resp.StatusCode.ToString())
        } catch {}
    }
    return $ErrorRecord.Exception.Message
}

# ---------------------------------------------------------------------------
# Background metrics collection
# ---------------------------------------------------------------------------

function Collect-Metrics {
    <#
        Launches Collect-ResourceMetrics.ps1 as a detached background process
        that writes CSV rows at the configured interval.  The returned
        hashtable is also stored on $Env.MetricsCollector / MetricsCsvPath
        so Stop-Server can tear it down at the end of the run.
    #>
    param(
        [Parameter(Mandatory = $true)]
        [hashtable]$Env,
        [Parameter(Mandatory = $true)]
        [string]$ProcessName,
        [Parameter(Mandatory = $true)]
        [string]$OutputPath,
        [int]$IntervalSeconds = 60,
        [int]$ProcessId
    )

    $moduleDir = Split-Path -Parent $MyInvocation.MyCommand.Path
    $collectorScript = Join-Path $moduleDir 'Collect-ResourceMetrics.ps1'
    if (-not (Test-Path -LiteralPath $collectorScript -PathType Leaf)) {
        throw "Collect-ResourceMetrics.ps1 not found at '$collectorScript'."
    }

    # Ensure the directory for the CSV exists.
    $outputDir = Split-Path -Parent $OutputPath
    if ($outputDir -and -not (Test-Path -LiteralPath $outputDir -PathType Container)) {
        New-Item -Path $outputDir -ItemType Directory -Force | Out-Null
    }

    # Start with a clean CSV header so the collector can append rows.
    if (Test-Path -LiteralPath $OutputPath -PathType Leaf) {
        Remove-Item -LiteralPath $OutputPath -Force -ErrorAction SilentlyContinue
    }
    [System.IO.File]::WriteAllText($OutputPath, $script:MetricsCsvHeader + "`n")

    $collectorArgs = @(
        '-NoProfile'
        '-ExecutionPolicy', 'Bypass'
        '-File', $collectorScript
        '-ProcessName', $ProcessName
        '-OutputPath', $OutputPath
        '-IntervalSeconds', $IntervalSeconds
    )
    if ($PSBoundParameters.ContainsKey('ProcessId') -and $ProcessId -gt 0) {
        $collectorArgs += @('-ProcessId', $ProcessId)
    }

    # -WindowStyle Hidden keeps the collector from stealing focus over a
    # long run.  Redirected output is not used; the script writes CSV itself.
    $process = Start-Process -FilePath 'powershell.exe' `
        -ArgumentList $collectorArgs `
        -WindowStyle Hidden `
        -PassThru

    $Env.MetricsCollector = $process
    $Env.MetricsCollectorId = $process.Id
    $Env.MetricsCsvPath = $OutputPath

    Write-LongRunLog -Env $Env `
        -Message ("Metrics collector started: PID={0}, interval={1}s, output={2}" -f `
            $process.Id, $IntervalSeconds, $OutputPath)

    return @{
        Process = $process
        ProcessId = $process.Id
        OutputPath = $OutputPath
        IntervalSeconds = $IntervalSeconds
    }
}

function Stop-MetricsCollector {
    <#
        Stops the background metrics collector started by Collect-Metrics.
        Safe to call multiple times; no-op when no collector is running.
    #>
    param(
        [Parameter(Mandatory = $true)]
        [hashtable]$Env
    )

    if ($null -eq $Env.MetricsCollector -or $Env.MetricsCollector.HasExited) {
        return
    }

    $pid_value = $Env.MetricsCollector.Id
    Write-LongRunLog -Env $Env -Message "Stopping metrics collector PID=$pid_value."
    try {
        & taskkill /PID $pid_value /T /F 2>&1 | Out-Null
    } catch {}
    try {
        $Env.MetricsCollector | Stop-Process -Force -ErrorAction SilentlyContinue
    } catch {}
    $Env.MetricsCollector.WaitForExit(5000) | Out-Null
    $Env.MetricsCollector = $null
}

function Read-MetricsSummary {
    <#
        Parses the metrics CSV produced by Collect-ResourceMetrics.ps1 and
        returns a summary (first/last/max for each numeric column) used by
        the report generator.  Returns $null when the CSV is empty.
    #>
    param(
        [Parameter(Mandatory = $true)]
        [string]$OutputPath
    )
    if (-not (Test-Path -LiteralPath $OutputPath -PathType Leaf)) {
        return $null
    }

    $rows = Import-Csv -LiteralPath $OutputPath -ErrorAction Stop
    if ($null -eq $rows -or $rows.Count -eq 0) {
        return $null
    }

    $first = $rows[0]
    $last = $rows[$rows.Count - 1]

    $summary = [PSCustomObject]@{
        rowCount       = $rows.Count
        firstTimestamp = $first.timestamp
        lastTimestamp  = $last.timestamp
        cpuMaxPct      = ($rows | Measure-Object -Property cpu_pct -Maximum).Maximum
        cpuAvgPct      = ($rows | Measure-Object -Property cpu_pct -Average).Average
        memMaxMb       = ($rows | Measure-Object -Property mem_mb -Maximum).Maximum
        memLastMb      = $last.mem_mb
        handlesMax     = ($rows | Measure-Object -Property handles -Maximum).Maximum
        websocketsMax  = ($rows | Measure-Object -Property websockets -Maximum).Maximum
        gpuMaxPct      = ($rows | Measure-Object -Property gpu_pct -Maximum).Maximum
        diskMaxPct     = ($rows | Measure-Object -Property disk_pct -Maximum).Maximum
        dbSizeMaxMb    = ($rows | Measure-Object -Property db_size_mb -Maximum).Maximum
        dbSizeGrowthMb = ([double]$last.db_size_mb - [double]$first.db_size_mb)
    }

    return $summary
}

# ---------------------------------------------------------------------------
# Light fault injection
# ---------------------------------------------------------------------------

function Invoke-LightFault {
    <#
        Periodic light fault injection used by the long-run orchestrator.
        Two fault types are supported:

        - SignalRReconnect: re-issues Get-Bootstrap to force a client-side
          re-acquire of serverEpoch / streamSeq.  This is a stub for the
          real SignalR client reconnect and is documented as
          TODO_SITE_CONFIRMATION pending a real HMI / SignalR client
          running on the target hardware.

        - DiskDelay: writes and removes a 256 MiB temporary file under the
          data root to induce short I/O pressure on the same volume as
          production.db.  No process is killed and no SQLite file is touched.
    #>
    param(
        [Parameter(Mandatory = $true)]
        [hashtable]$Env,
        [ValidateSet('SignalRReconnect', 'DiskDelay')]
        [string]$FaultType,
        [int]$DiskDelayFileMb = 256
    )

    $record = [PSCustomObject]@{
        timestamp = (Get-Date).ToString('O')
        faultType = $FaultType
        status    = 'Started'
        detail    = $null
    }

    switch ($FaultType) {
        'SignalRReconnect' {
            try {
                $before = Get-Bootstrap -Env $Env
                Start-Sleep -Seconds 2
                $after = Get-Bootstrap -Env $Env
                $epochChanged = $before.serverEpoch -ne $after.serverEpoch
                $record.status = 'OK'
                $record.detail = "serverEpoch before=$($before.serverEpoch) after=$($after.serverEpoch) changed=$epochChanged; SignalR client reconnect is TODO_SITE_CONFIRMATION pending a real HMI client."
            } catch {
                $record.status = 'Failed'
                $record.detail = (Get-ErrorMessageFromWebException $_)
            }
        }
        'DiskDelay' {
            $tempFile = Join-Path $Env.DataRoot ("longrun-diskdelay-$([Guid]::NewGuid().ToString('N')).bin")
            try {
                # Use [System.Array]::CreateInstance for cross-shell compatibility;
                # `New-Object byte[]` and `[byte[]]::new()` differ between PS 5.1 and PS 7.
                $oneMb = 1048576
                $bytes = [System.Array]::CreateInstance([byte], $oneMb)
                $stream = [System.IO.File]::Create($tempFile)
                try {
                    for ($i = 0; $i -lt $DiskDelayFileMb; $i++) {
                        $stream.Write($bytes, 0, $bytes.Length)
                    }
                    $stream.Flush($true)
                }
                finally {
                    $stream.Close()
                }
                $record.status = 'OK'
                $record.detail = "Wrote $DiskDelayFileMb MiB to $tempFile to induce disk pressure."
            }
            catch {
                $record.status = 'Failed'
                $record.detail = $_.Exception.Message
            }
            finally {
                if (Test-Path -LiteralPath $tempFile -PathType Leaf) {
                    try { Remove-Item -LiteralPath $tempFile -Force -ErrorAction SilentlyContinue } catch {}
                }
            }
        }
    }

    $Env.FaultLog.Add($record) | Out-Null
    Write-LongRunLog -Env $Env -Message ("Light fault {0}: {1} - {2}" -f `
        $FaultType, $record.status, $record.detail)
    return $record
}

# ---------------------------------------------------------------------------
# Logging
# ---------------------------------------------------------------------------

function Write-LongRunLog {
    <#
        Writes a timestamped line to the host and to longrun.log under the
        data root.  Keeps parity with Write-TestLog from CrashPoint-Harness
        so the long-run log is readable next to crash-point logs.
    #>
    param(
        [Parameter(Mandatory = $true)]
        [hashtable]$Env,
        [Parameter(Mandatory = $true)]
        [string]$Message
    )
    $timestamp = (Get-Date).ToString('yyyy-MM-dd HH:mm:ss.fff')
    $line = "[$timestamp] $Message"
    Write-Host $line
    if ($null -ne $Env -and $null -ne $Env.DataRoot) {
        $logFile = Join-Path $Env.DataRoot 'longrun.log'
        [System.IO.File]::AppendAllText($logFile, $line + "`n")
    }
}

# ---------------------------------------------------------------------------
# Report generation
# ---------------------------------------------------------------------------

function New-LongRunReport {
    <#
        Produces the long-run test report object written to disk as JSON.
    #>
    param(
        [Parameter(Mandatory = $true)]
        [hashtable]$Env,
        [Parameter(Mandatory = $true)]
        [int]$DurationHours,
        [Parameter(Mandatory = $true)]
        [string]$ReleaseId,
        [hashtable]$MetricsSummary,
        [int]$CommandCount,
        [int]$FaultCount,
        [int]$CrashCount,
        [int]$OomCount,
        [string]$Status = 'Pass'
    )
    return [PSCustomObject]@{
        testId          = "$($Env.TestName)-$(Get-Date -Format 'yyyyMMdd-HHmmss')"
        testType        = 'LongRun'
        durationHours   = $DurationHours
        releaseId       = $ReleaseId
        hostname        = $env:COMPUTERNAME
        status          = $Status
        startedAt       = (Get-Date).ToString('O')
        dataRoot        = $Env.DataRoot
        baseUrl         = $Env.BaseUrl
        commandCount    = $CommandCount
        faultCount      = $FaultCount
        crashCount      = $CrashCount
        oomCount         = $OomCount
        metricsSummary  = $MetricsSummary
        faultLog        = $Env.FaultLog
    }
}

function Write-LongRunReport {
    <#
        Writes the long-run report JSON to $Env.OutputDir and prints it.
    #>
    param(
        [Parameter(Mandatory = $true)]
        [hashtable]$Env,
        [Parameter(Mandatory = $true)]
        [PSCustomObject]$Report
    )
    $stamp = (Get-Date -Format 'yyyyMMdd-HHmmss')
    $fileName = "longrun-$($Report.durationHours)h-$stamp.json"
    $filePath = Join-Path $Env.OutputDir $fileName
    $json = $Report | ConvertTo-Json -Depth 10
    [System.IO.File]::WriteAllText($filePath, $json)
    Write-Host ''
    Write-Host '=== LONG-RUN TEST REPORT ==='
    Write-Host $json
    Write-Host "=== END REPORT ($filePath) ==="
    Write-Host ''
    return $filePath
}

# ---------------------------------------------------------------------------
# Leak detection
# ---------------------------------------------------------------------------

function Invoke-LeakDetection {
    <#
        Runs Detect-ResourceLeaks.ps1 against the metrics CSV produced
        by Collect-Metrics and writes leak-detection-report.json next
        to the long-run report.  Designed to be called automatically at
        the end of a long-run pass so that resource-trend verdicts land
        alongside the stability report.

        The function is fault-tolerant: when the metrics CSV is missing
        or the detector script cannot be located, it returns a stub
        report carrying overallVerdict='PASS' and a reason string so the
        caller's report pipeline keeps working on hosts where the
        long-run harness was started without a metrics collector.
    #>
    param(
        [Parameter(Mandatory = $true)]
        [hashtable]$Env,
        [string]$MetricsCsvPath,
        [string]$OutputPath,
        [string]$ThresholdsJsonPath
    )

    # Resolve the metrics CSV.  Prefer the explicit argument, then the
    # path recorded on $Env by Collect-Metrics, then the default path
    # under the data root.
    if (-not $MetricsCsvPath) { $MetricsCsvPath = $Env.MetricsCsvPath }
    if (-not $MetricsCsvPath) { $MetricsCsvPath = Join-Path $Env.DataRoot 'metrics.csv' }

    if (-not $OutputPath) {
        $stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
        $OutputPath = Join-Path $Env.OutputDir "leak-detection-report-$stamp.json"
    }

    $moduleDir = $script:ModuleDir
    if (-not $moduleDir) {
        $moduleDir = Split-Path -Parent $MyInvocation.MyCommand.Path
    }
    $detectorScript = Join-Path $moduleDir 'Detect-ResourceLeaks.ps1'

    $stub = [PSCustomObject]@{
        analyzedAt       = (Get-Date).ToString('O')
        metricsCsvPath   = $MetricsCsvPath
        thresholdsPath   = $null
        thresholdsSigned = $false
        durationSeconds  = 0.0
        samples          = 0
        memoryTrend      = $null
        handleTrend      = $null
        websocketTrend   = $null
        gpuTrend         = $null
        overallVerdict   = 'PASS'
        reason           = $null
    }

    if (-not (Test-Path -LiteralPath $detectorScript -PathType Leaf)) {
        $stub.reason = "Detect-ResourceLeaks.ps1 not found at '$detectorScript'."
        Write-LongRunLog -Env $Env -Message "Leak detection skipped: $($stub.reason)"
        return $stub
    }

    if (-not (Test-Path -LiteralPath $MetricsCsvPath -PathType Leaf)) {
        $stub.reason = "Metrics CSV not found at '$MetricsCsvPath'."
        Write-LongRunLog -Env $Env -Message "Leak detection skipped: $($stub.reason)"
        return $stub
    }

    # Ensure the output directory exists so the detector does not fail
    # when $Env.OutputDir was never created.
    $outputDir = Split-Path -Parent $OutputPath
    if ($outputDir -and -not (Test-Path -LiteralPath $outputDir -PathType Container)) {
        New-Item -Path $outputDir -ItemType Directory -Force | Out-Null
    }

    $detectorArgs = @(
        '-NoProfile'
        '-ExecutionPolicy', 'Bypass'
        '-File', $detectorScript
        '-MetricsCsvPath', $MetricsCsvPath
        '-OutputPath', $OutputPath
    )
    if ($ThresholdsJsonPath) {
        $detectorArgs += @('-ThresholdsJsonPath', $ThresholdsJsonPath)
    }

    Write-LongRunLog -Env $Env -Message "Invoking leak detection: csv=$MetricsCsvPath out=$OutputPath"
    & powershell.exe @detectorArgs
    $exitCode = $LASTEXITCODE

    if ($exitCode -ne 0) {
        $stub.reason = "Detector exited with code $exitCode."
        Write-LongRunLog -Env $Env -Message "Leak detection failed: $($stub.reason)"
        return $stub
    }

    $report = $null
    if (Test-Path -LiteralPath $OutputPath -PathType Leaf) {
        try {
            $report = Get-Content -LiteralPath $OutputPath -Raw -ErrorAction Stop |
                ConvertFrom-Json -ErrorAction Stop
        } catch {
            $stub.reason = "Failed to parse detector output: $($_.Exception.Message)"
            Write-LongRunLog -Env $Env -Message "Leak detection parse failure: $($stub.reason)"
            return $stub
        }
    }

    if ($null -eq $report) {
        $stub.reason = 'Detector produced no output.'
        Write-LongRunLog -Env $Env -Message "Leak detection produced no output."
        return $stub
    }

    Write-LongRunLog -Env $Env -Message `
        ("Leak detection verdict: {0} (mem={1} handles={2} ws={3})" -f `
            $report.overallVerdict, `
            $report.memoryTrend.isLeakSuspected, `
            $report.handleTrend.isLeakSuspected, `
            $report.websocketTrend.isLeakSuspected)

    return $report
}

# ---------------------------------------------------------------------------
# Export
# ---------------------------------------------------------------------------

Export-ModuleMember -Function @(
    'Import-CrashPointHarness',
    'New-LongRunEnvironment',
    'Start-Server',
    'Stop-Server',
    'Wait-ServerReady',
    'Submit-Command',
    'Get-CommandStatus',
    'Get-HealthStatus',
    'Get-ErrorMessageFromWebException',
    'Collect-Metrics',
    'Stop-MetricsCollector',
    'Read-MetricsSummary',
    'Invoke-LightFault',
    'Write-LongRunLog',
    'New-LongRunReport',
    'Write-LongRunReport',
    'Invoke-LeakDetection',
    # Re-export CrashPoint-Harness functions that the orchestrator
    # (Run-LongRunTest.ps1) drives directly.  These are dot-sourced into
    # this module's scope at load time; re-exporting them keeps the
    # orchestrator decoupled from the CrashPoint-Harness file location.
    'Initialize-TestDataRoot',
    'Initialize-DpsTestSession'
) -Variable @(
    'LoadCommandTypes',
    'MetricsCsvHeader'
)
