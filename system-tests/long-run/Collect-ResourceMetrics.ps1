#requires -Version 5.1
<#
.SYNOPSIS
    DPS long-run resource metrics collector.

.DESCRIPTION
    Periodically samples resource utilization of the DPS Server process
    and appends a single CSV row per sample to -OutputPath.  Designed to
    run as a detached background process started by LongRun-Harness's
    Collect-Metrics function.  The script loops until Ctrl+C / SIGINT or
    until the parent process kills it (Stop-Process / taskkill /F /T).

    Compatible with Windows PowerShell 5.1 and PowerShell 7+.  All
    counters degrade gracefully when the platform does not support them;
    missing values are recorded as TODO_SITE_CONFIRMATION or N/A so the
    CSV stays schema-stable for downstream consumers.

    Sampled metrics (CSV columns):
      timestamp     : ISO 8601 UTC sample time.
      cpu_pct       : % Processor Time for the target process.  Falls back
                       to a delta-based calculation when Get-Counter is
                       unavailable.  N/A when the process is gone.
      mem_mb        : Working Set in MiB.  Falls back to PrivateMemorySize64.
      handles       : HandleCount from Get-Process.
      websockets    : WebSocket connection count.  DPS Server does not
                       expose a public API for this metric yet; recorded as
                       'TODO_SITE_CONFIRMATION' until the contract is added.
      gpu_pct       : GPU utilization from nvidia-smi if the binary is on
                       PATH and a GPU is present; otherwise N/A.
      disk_pct     : % Disk Time on the logical disk that hosts the data
                       root, queried via Get-Counter.  N/A when the counter
                       is unavailable.
      db_size_mb   : Size of production.db + identity.db + WAL/SHM sidecars in MiB.

.PARAMETER ProcessName
    Process name (without .exe) of the DPS Server host process.  When
    -ProcessId is omitted, the first matching process is sampled.  When
    both -ProcessName and -ProcessId are provided, -ProcessId wins.

.PARAMETER OutputPath
    CSV file path.  A header is written if the file is empty or does not
    exist; otherwise rows are appended.

.PARAMETER IntervalSeconds
    Sampling interval in seconds.  Must be >= 1.  Default 60.

.PARAMETER ProcessId
    Optional explicit process id.  Recommended when multiple dotnet
    processes coexist on the host so the sampler targets the exact
    Server instance.

.PARAMETER DataRoot
    Data root containing production.db and identity.db.  Used to compute
    db_size_mb.  Defaults to $env:TEMP\dps-longrun-tests when not
    provided so the script can still run standalone.

.PARAMETER Once
    Run a single sample and exit.  Useful for ad-hoc inspection.

.EXAMPLE
    .\Collect-ResourceMetrics.ps1 -ProcessName dotnet -ProcessId 12345 `
        -OutputPath .\metrics.csv -IntervalSeconds 60
    # Sample every 60 seconds until killed.

.EXAMPLE
    .\Collect-ResourceMetrics.ps1 -ProcessName dotnet -OutputPath m.csv -Once
    # Write one row and exit.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$ProcessName,
    [Parameter(Mandatory = $true)]
    [string]$OutputPath,
    [ValidateRange(1, [int]::MaxValue)]
    [int]$IntervalSeconds = 60,
    [int]$ProcessId,
    [string]$DataRoot,
    [switch]$Once
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

# ---------------------------------------------------------------------------
# CSV header - kept in sync with LongRun-Harness.psm1 ($MetricsCsvHeader).
# ---------------------------------------------------------------------------
$script:CsvHeader = 'timestamp,cpu_pct,mem_mb,handles,websockets,gpu_pct,disk_pct,db_size_mb'

# ---------------------------------------------------------------------------
# Constants for missing-value sentinels.
# ---------------------------------------------------------------------------
$script:NaSentinel       = 'N/A'
$script:TodoSentinel     = 'TODO_SITE_CONFIRMATION'

# ---------------------------------------------------------------------------
# Path / output setup
# ---------------------------------------------------------------------------

function Initialize-OutputFile {
    param([string]$Path)
    $dir = Split-Path -Parent $Path
    if ($dir -and -not (Test-Path -LiteralPath $dir -PathType Container)) {
        New-Item -Path $dir -ItemType Directory -Force | Out-Null
    }
    # Append if the file already has the right header; otherwise (re)write
    # the header so Import-Csv downstream is schema-stable.
    $needsHeader = $true
    if (Test-Path -LiteralPath $Path -PathType Leaf) {
        $firstLine = Get-Content -LiteralPath $Path -TotalCount 1 -ErrorAction SilentlyContinue
        if ($firstLine -eq $script:CsvHeader) {
            $needsHeader = $false
        }
    }
    if ($needsHeader) {
        [System.IO.File]::WriteAllText($Path, $script:CsvHeader + "`n")
    }
}

Initialize-OutputFile -Path $OutputPath

# ---------------------------------------------------------------------------
# Process resolution
# ---------------------------------------------------------------------------

function Resolve-TargetProcess {
    <#
        Returns the most recently started process that matches -ProcessName
        or -ProcessId.  Returns $null when no match is found so the caller
        can record a row of N/A values rather than crashing the collector.
    #>
    param(
        [string]$Name,
        [int]$Id
    )
    if ($Id -gt 0) {
        try {
            return (Get-Process -Id $Id -ErrorAction Stop)
        } catch {
            return $null
        }
    }
    $procs = Get-Process -Name $Name -ErrorAction SilentlyContinue
    if ($null -eq $procs) { return $null }
    if ($procs -is [array]) {
        # Pick the most recently started process; tie-break by highest PID.
        return ($procs | Sort-Object -Property StartTime -Descending | Select-Object -First 1)
    }
    return $procs
}

# ---------------------------------------------------------------------------
# Counter cache - Get-Counter's category/instance lookup is slow on first
# call, so cache paths after the first sample.
# ---------------------------------------------------------------------------

$script:cpuCounterPath = $null
$script:diskCounterPath = $null

function Get-CpuCounterPath {
    <#
        Returns the Get-Counter path for the target process instance.
        Windows exposes % Processor Time under \Process(<instance>)\% Processor Time
        where <instance> is the process name plus an optional #N suffix
        when multiple instances share the same name.  When -ProcessId is
        provided we still rely on the instance name because Get-Counter
        cannot filter by PID directly; the caller is expected to pass a
        unique process name or rely on the fallback delta calculation.
    #>
    param([System.Diagnostics.Process]$Process)
    if ($null -ne $script:cpuCounterPath) { return $script:cpuCounterPath }
    try {
        $category = New-Object System.Diagnostics.PerformanceCounterCategory('Process')
        $instances = $category.GetInstanceNames()
        $baseName = $Process.ProcessName
        # Match either the bare name or name#N; prefer exact match.
        $exact = $instances | Where-Object { $_ -eq $baseName }
        $instance = if ($exact) { $exact | Select-Object -First 1 } `
                    else { $instances | Where-Object { $_ -like "$baseName*" } | Select-Object -First 1 }
        if (-not $instance) { return $null }
        $script:cpuCounterPath = "\Process($instance)\% Processor Time"
        return $script:cpuCounterPath
    } catch {
        return $null
    }
}

function Get-DiskCounterPath {
    <#
        Returns the Get-Counter path for the logical disk that hosts the
        data root.  We default to the _Total instance when the volume
        cannot be determined (e.g. when -DataRoot is empty).
    #>
    param([string]$Root)
    if ($null -ne $script:diskCounterPath) { return $script:diskCounterPath }
    try {
        $category = New-Object System.Diagnostics.PerformanceCounterCategory('LogicalDisk')
        $instances = $category.GetInstanceNames()
        $target = '_Total'
        if ($Root) {
            try {
                $full = (Resolve-Path -LiteralPath $Root -ErrorAction Stop).Path
                $drive = $full.Substring(0, 2)  # e.g. "C:"
                $candidate = $drive.Replace(':', '')
                if ($instances -contains $candidate) { $target = $candidate }
            } catch {}
        }
        $script:diskCounterPath = "\LogicalDisk($target)\% Disk Time"
        return $script:diskCounterPath
    } catch {
        return $null
    }
}

# ---------------------------------------------------------------------------
# Individual metric samplers
# ---------------------------------------------------------------------------

function Get-CpuPct {
    param(
        [System.Diagnostics.Process]$Process,
        [hashtable]$Previous  # contains cpuTime and wallTime for delta calc
    )
    # Primary path: Windows performance counter.
    $counterPath = Get-CpuCounterPath -Process $Process
    if ($counterPath) {
        try {
            $sample = (Get-Counter -Counter $counterPath -SampleInterval 1 -MaxSamples 1 -ErrorAction Stop).CounterSamples
            if ($null -ne $sample -and $sample.Count -gt 0) {
                $val = $sample[0].CookedValue
                # % Processor Time is averaged across all logical cores; the
                # counter returns the per-process value already normalized
                # to a 0-100 range per core.  Cap to 0-100 for stability.
                if ($val -lt 0) { $val = 0 }
                if ($val -gt 100) { $val = 100 }
                return @{ value = [Math]::Round($val, 2); cpuTime = $Process.TotalProcessorTime.TotalSeconds; wallTime = (Get-Date) }
            }
        } catch {
            # fall through to delta-based calculation
        }
    }

    # Fallback: delta of TotalProcessorTime / wall clock / cores.
    if ($null -ne $Previous -and $null -ne $Previous.cpuTime -and $null -ne $Previous.wallTime) {
        try {
            $cpuNow = $Process.TotalProcessorTime.TotalSeconds
            $wallNow = (Get-Date)
            $cpuDelta = $cpuNow - $Previous.cpuTime
            $wallDelta = ($wallNow - $Previous.wallTime).TotalSeconds
            $cores = [Environment]::ProcessorCount
            if (-not $cores -or $cores -lt 1) { $cores = 1 }
            if ($wallDelta -gt 0) {
                $pct = ($cpuDelta / $wallDelta / $cores) * 100
                if ($pct -lt 0) { $pct = 0 }
                if ($pct -gt 100) { $pct = 100 }
                return @{ value = [Math]::Round($pct, 2); cpuTime = $cpuNow; wallTime = $wallNow }
            }
        } catch {}
    }

    # No previous sample and no counter - return N/A but seed the previous
    # state so the next sample can use the delta fallback.
    return @{ value = $script:NaSentinel; cpuTime = $Process.TotalProcessorTime.TotalSeconds; wallTime = (Get-Date) }
}

function Get-MemoryMb {
    param([System.Diagnostics.Process]$Process)
    try {
        $ws = $Process.WorkingSet64
        if ($ws -gt 0) { return [Math]::Round($ws / 1MB, 2) }
    } catch {}
    try {
        $pm = $Process.PrivateMemorySize64
        if ($pm -gt 0) { return [Math]::Round($pm / 1MB, 2) }
    } catch {}
    return $script:NaSentinel
}

function Get-HandleCount {
    param([System.Diagnostics.Process]$Process)
    try {
        $h = $Process.HandleCount
        if ($null -ne $h) { return [int]$h }
    } catch {}
    return $script:NaSentinel
}

function Get-WebSocketCount {
    <#
        DPS Server does not expose a public WebSocket count endpoint.
        Until a contract is added, this metric is recorded as
        TODO_SITE_CONFIRMATION so the column stays schema-stable and SITE
        personnel can review the gap against the runbook.
    #>
    return $script:TodoSentinel
}

function Get-GpuPct {
    <#
        Uses nvidia-smi when available.  Returns N/A when the binary is
        missing, when no GPU is present, or when the query format changes
        upstream.  This intentionally only samples the first GPU; multi-GPU
        sampling is out of scope for the long-run profile.
    #>
    $smi = Get-Command nvidia-smi -ErrorAction SilentlyContinue
    if ($null -eq $smi) { return $script:NaSentinel }
    try {
        # Query GPU utilization as a percentage for GPU index 0.
        # The format string yields e.g. "0, 5, %  " for a 5 % utilization.
        $out = & nvidia-smi --query-gpu=utilization.gpu --format=csv,noheader,nounits 2>$null
        if ($LASTEXITCODE -ne 0) { return $script:NaSentinel }
        $first = ($out -split "`n")[0]
        $first = $first.Trim()
        if ([string]::IsNullOrWhiteSpace($first)) { return $script:NaSentinel }
        $val = 0
        if ([int]::TryParse($first, [ref]$val)) {
            if ($val -lt 0) { $val = 0 }
            if ($val -gt 100) { $val = 100 }
            return [int]$val
        }
    } catch {}
    return $script:NaSentinel
}

function Get-DiskPct {
    param([string]$Root)
    $counterPath = Get-DiskCounterPath -Root $Root
    if (-not $counterPath) { return $script:NaSentinel }
    try {
        $sample = (Get-Counter -Counter $counterPath -SampleInterval 1 -MaxSamples 1 -ErrorAction Stop).CounterSamples
        if ($null -ne $sample -and $sample.Count -gt 0) {
            $val = $sample[0].CookedValue
            if ($val -lt 0) { $val = 0 }
            if ($val -gt 100) { $val = 100 }
            return [Math]::Round($val, 2)
        }
    } catch {}
    return $script:NaSentinel
}

function Get-DatabaseSizeMb {
    <#
        Sums the canonical production database (or legacy dps.db), identity.db,
        and their WAL/SHM sidecars under $DataRoot.
        Returns 0 when $DataRoot is not provided or files are missing so
        the column stays numeric and Import-Csv can compute growth deltas.
    #>
    param([string]$Root)
    if (-not $Root) { return 0 }
    if (-not (Test-Path -LiteralPath $Root -PathType Container)) { return 0 }
    $totalBytes = [long]0
    $productionBaseName = if (Test-Path -LiteralPath (Join-Path $Root 'production.db') -PathType Leaf) {
        'production.db'
    } else {
        'dps.db'
    }
    $files = @(
        $productionBaseName, "$productionBaseName-wal", "$productionBaseName-shm",
        'identity.db', 'identity.db-wal', 'identity.db-shm'
    )
    foreach ($name in $files) {
        $path = Join-Path $Root $name
        if (Test-Path -LiteralPath $path -PathType Leaf) {
            try {
                $info = Get-Item -LiteralPath $path
                $totalBytes += $info.Length
            } catch {}
        }
    }
    return [Math]::Round($totalBytes / 1MB, 3)
}

# ---------------------------------------------------------------------------
# Sample loop
# ---------------------------------------------------------------------------

$previous = $null
$iteration = 0

while ($true) {
    $iteration++
    $timestamp = (Get-Date).ToString('O')

    $proc = Resolve-TargetProcess -Name $ProcessName -Id $ProcessId

    if ($null -eq $proc) {
        # Process not found; record a row of N/A so the CSV is continuous
        # and downstream tools can spot the gap.
        $row = '{0},{1},{2},{3},{4},{5},{6},{7}' -f `
            $timestamp, $script:NaSentinel, $script:NaSentinel, $script:NaSentinel, `
            (Get-WebSocketCount), $script:NaSentinel, $script:NaSentinel, 0
        [System.IO.File]::AppendAllText($OutputPath, $row + "`n")
        Write-Verbose "[$timestamp] process not found; row=$row"
        if ($Once) { break }
        Start-Sleep -Seconds $IntervalSeconds
        continue
    }

    $cpu = Get-CpuPct -Process $proc -Previous $previous
    $previous = @{ cpuTime = $cpu.cpuTime; wallTime = $cpu.wallTime }
    $mem = Get-MemoryMb -Process $proc
    $handles = Get-HandleCount -Process $proc
    $websockets = Get-WebSocketCount
    $gpu = Get-GpuPct
    $disk = Get-DiskPct -Root $DataRoot
    $db = Get-DatabaseSizeMb -Root $DataRoot

    $row = '{0},{1},{2},{3},{4},{5},{6},{7}' -f `
        $timestamp, $cpu.value, $mem, $handles, $websockets, $gpu, $disk, $db
    [System.IO.File]::AppendAllText($OutputPath, $row + "`n")
    Write-Verbose "[$timestamp] row=$row"

    if ($Once) { break }
    Start-Sleep -Seconds $IntervalSeconds
}

exit 0
