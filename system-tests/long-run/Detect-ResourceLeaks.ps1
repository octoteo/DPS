#requires -Version 5.1
<#
.SYNOPSIS
    DPS long-run resource leak detector.

.DESCRIPTION
    Reads the metrics CSV produced by Collect-ResourceMetrics.ps1 and
    analyses monotonic-growth trends across memory, handles, WebSocket
    counts and (optionally) GPU memory in order to flag suspected
    resource leaks.  Designed to run as a post-run analyser invoked by
    LongRun-Harness's Invoke-LeakDetection function or standalone.

    The detector computes a least-squares linear regression against the
    sample index for each resource series and derives slope / r2 / total
    growth.  A series is flagged as a suspected leak when:

      - slope > 0 (resource is growing rather than oscillating), AND
      - r2 >= LeaksR2Floor (default 0.6, configurable via thresholds),
        so noise does not produce false positives, AND
      - the absolute growth between first and last sample clears the
        per-resource heuristic floor (e.g. memoryGrowthMinMb).

    Thresholds are read from long-run-thresholds.json when the file
    contains signed numeric values; otherwise heuristic defaults are
    used so the detector still produces a verdict for unsigned sites
    (rule 7: unsigned configuration stays TODO_SITE_CONFIRMATION).

    Compatible with Windows PowerShell 5.1 and PowerShell 7+.  Output
    is JSON written to -OutputPath (leak-detection-report.json).

.PARAMETER MetricsCsvPath
    Path to the CSV produced by Collect-ResourceMetrics.ps1.

.PARAMETER OutputPath
    Path of the leak-detection-report.json to write.

.PARAMETER ThresholdsJsonPath
    Optional path to long-run-thresholds.json.  When omitted the script
    looks for the file next to itself; when that is missing too the
    detector falls back to heuristic thresholds.

.OUTPUTS
    Writes a leak-detection-report.json with the schema documented in
    the long-run runbook and returns the report object on the pipeline.

.EXAMPLE
    .\Detect-ResourceLeaks.ps1 -MetricsCsvPath .\metrics.csv `
        -OutputPath .\leak-detection-report.json
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$MetricsCsvPath,
    [Parameter(Mandatory = $true)]
    [string]$OutputPath,
    [string]$ThresholdsJsonPath
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

# ---------------------------------------------------------------------------
# Constants
# ---------------------------------------------------------------------------

# Sentinels emitted by Collect-ResourceMetrics.ps1 for missing samples.
$script:NaSentinel   = 'N/A'
$script:TodoSentinel = 'TODO_SITE_CONFIRMATION'

# Heuristic defaults used when thresholds.json is missing or contains
# TODO_SITE_CONFIRMATION.  These are intentionally conservative so the
# detector errs on the side of false negatives for unsigned sites; the
# long-run runbook records the rationale.
$script:DefaultThresholds = @{
    memoryGrowthMinMb       = 50       # >50 MiB sustained growth is suspicious.
    memorySlopeMinMbPerSample = 0.25   # Monotonic climb, not noise.
    handleGrowthMinCount     = 100     # Handle creep threshold.
    handleSlopeMinPerSample  = 0.5
    websocketGrowthMinCount  = 5       # WebSocket accumulation is rare.
    websocketSlopeMinPerSample = 0.05
    leaksR2Floor             = 0.6     # Linear-fit quality gate.
    minSamplesForTrend       = 5       # Below this we cannot trust a trend.
}

# Cache the script directory at top-level load time.  $PSScriptRoot is
# reliable inside the script body but not inside nested functions on
# Windows PowerShell 5.1, so we capture it once and reuse via $script:.
$script:ScriptDir = $PSScriptRoot

# ---------------------------------------------------------------------------
# Threshold loading
# ---------------------------------------------------------------------------

function Resolve-ThresholdsJsonPath {
    param([string]$Explicit)
    if ($Explicit) { return $Explicit }
    if (-not $script:ScriptDir) { return $null }
    $candidate = Join-Path $script:ScriptDir 'long-run-thresholds.json'
    if (Test-Path -LiteralPath $candidate -PathType Leaf) { return $candidate }
    return $null
}

function Convert-ThresholdValue {
    <#
        Returns $null when the threshold entry is missing or carries the
        TODO_SITE_CONFIRMATION sentinel; the caller then falls back to
        the heuristic default.  This keeps the detector honest about
        which thresholds were actually signed by SITE personnel.
    #>
    param($Value)
    if ($null -eq $Value) { return $null }
    if ($Value -is [string]) {
        if ($Value -eq $script:TodoSentinel) { return $null }
        $trimmed = $Value.Trim()
        if ([string]::IsNullOrWhiteSpace($trimmed)) { return $null }
        $parsed = 0.0
        if ([double]::TryParse($trimmed, [ref]$parsed)) { return $parsed }
        return $null
    }
    try { return [double]$Value } catch { return $null }
}

function Get-EffectiveThreshold {
    param(
        $Signed,
        [string]$Key,
        [double]$Default
    )
    if ($null -eq $Signed) { return $Default }
    # Support both IDictionary (hashtable) and PSCustomObject so the
    # detector works whether the caller passes ConvertFrom-Json output
    # or a manually built hashtable.
    if ($Signed -is [System.Collections.IDictionary]) {
        if ($Signed.Contains($Key)) {
            $value = Convert-ThresholdValue -Value $Signed[$Key]
            if ($null -ne $value) { return $value }
        }
    } else {
        $prop = $Signed.PSObject.Properties[$Key]
        if ($null -ne $prop) {
            $value = Convert-ThresholdValue -Value $prop.Value
            if ($null -ne $value) { return $value }
        }
    }
    return $Default
}

function Import-Thresholds {
    param([string]$Path)
    if (-not $Path) { return $null }
    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) { return $null }
    try {
        $json = Get-Content -LiteralPath $Path -Raw -ErrorAction Stop
        if ([string]::IsNullOrWhiteSpace($json)) { return $null }
        return $json | ConvertFrom-Json -ErrorAction Stop
    } catch {
        Write-Warning "Failed to parse thresholds JSON at '$Path': $($_.Exception.Message)"
        return $null
    }
}

# Maps internal threshold keys (keys of $script:DefaultThresholds) to the
# corresponding field names in long-run-thresholds.json.  Keys absent from
# this map have no signed counterpart and always fall back to the
# heuristic default.  The signed file uses "Max" semantics (the value
# above which a resource is considered leaked); the detector treats these
# as the growth floor, which is the same threshold expressed as a delta.
$script:SignedThresholdKeyMap = @{
    memoryGrowthMinMb         = 'memoryGrowthMaxMb'
    handleGrowthMinCount      = 'handleCountMax'
    websocketGrowthMinCount   = 'websocketAccumulationMax'
}

function Build-ThresholdSet {
    <#
        Produces a flat hashtable of effective numeric thresholds by
        overlaying signed values on top of the heuristic defaults.
        Signed values are looked up via $script:SignedThresholdKeyMap so
        the detector honours the field names exported by
        long-run-thresholds.json.
    #>
    param($Signed)
    $set = @{}
    foreach ($key in $script:DefaultThresholds.Keys) {
        $signedKey = $key
        if ($script:SignedThresholdKeyMap.ContainsKey($key)) {
            $signedKey = $script:SignedThresholdKeyMap[$key]
        }
        $set[$key] = Get-EffectiveThreshold `
            -Signed $Signed `
            -Key $signedKey `
            -Default ([double]$script:DefaultThresholds[$key])
    }
    return $set
}

# ---------------------------------------------------------------------------
# CSV ingestion
# ---------------------------------------------------------------------------

function Read-MetricsCsv {
    param([string]$Path)
    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) {
        throw "Metrics CSV not found at '$Path'."
    }
    $rows = Import-Csv -LiteralPath $Path -ErrorAction Stop
    if ($null -eq $rows) { return @() }
    # Import-Csv returns a single object when the CSV has one data row;
    # normalise to an array so indexing and .Count behave identically on
    # both PowerShell 5.1 and PowerShell 7.
    if ($rows -isnot [array]) { $rows = @($rows) }
    return ,$rows
}

function Convert-NumericSeries {
    <#
        Extracts a numeric double[] from a CSV column, skipping rows
        whose value is N/A or TODO_SITE_CONFIRMATION.  Returns $null
        when fewer than minSamples numeric values are available so the
        caller can skip trend analysis for that series.
    #>
    param(
        [object[]]$Rows,
        [string]$Property,
        [int]$MinSamples
    )
    $values = New-Object System.Collections.Generic.List[double]
    foreach ($row in $Rows) {
        $raw = $row.$Property
        if ($null -eq $raw) { continue }
        $str = [string]$raw
        if ($str -eq $script:NaSentinel -or $str -eq $script:TodoSentinel) { continue }
        if ([string]::IsNullOrWhiteSpace($str)) { continue }
        $parsed = 0.0
        if ([double]::TryParse($str, [ref]$parsed)) { $values.Add($parsed) }
    }
    if ($values.Count -lt $MinSamples) { return $null }
    return ,$values.ToArray()
}

# ---------------------------------------------------------------------------
# Linear regression
# ---------------------------------------------------------------------------

function Get-LinearRegression {
    <#
        Ordinary least squares fit of y against an implicit x = 0..n-1
        index.  Returns @{ slope; intercept; r2 } where slope is the
        delta in y per sample and r2 is the coefficient of determination
        (1.0 = perfect fit, 0.0 = no linear relationship).  r2 is set to
        0 when the series is constant (denominator is zero).
    #>
    param([double[]]$Values)
    $n = $Values.Length
    if ($n -lt 2) { return @{ slope = 0.0; intercept = 0.0; r2 = 0.0 } }
    $sumX = 0.0
    $sumY = 0.0
    $sumXY = 0.0
    $sumX2 = 0.0
    $sumY2 = 0.0
    for ($i = 0; $i -lt $n; $i++) {
        $x = [double]$i
        $y = $Values[$i]
        $sumX  += $x
        $sumY  += $y
        $sumXY += $x * $y
        $sumX2 += $x * $x
        $sumY2 += $y * $y
    }
    $denom = ($n * $sumX2) - ($sumX * $sumX)
    if ([Math]::Abs($denom) -lt [double]::Epsilon) {
        # Degenerate x series (should not happen with sequential indices).
        return @{ slope = 0.0; intercept = $sumY / $n; r2 = 0.0 }
    }
    $slope = (($n * $sumXY) - ($sumX * $sumY)) / $denom
    $intercept = ($sumY - ($slope * $sumX)) / $n
    $r2Denom = (($n * $sumX2) - ($sumX * $sumX)) * (($n * $sumY2) - ($sumY * $sumY))
    $r2 = 0.0
    if ([Math]::Abs($r2Denom) -gt [double]::Epsilon) {
        $r2 = (($n * $sumXY) - ($sumX * $sumY))
        $r2 = ($r2 * $r2) / $r2Denom
        if ($r2 -lt 0) { $r2 = 0 }
        if ($r2 -gt 1) { $r2 = 1 }
    }
    return @{ slope = $slope; intercept = $intercept; r2 = $r2 }
}

function Get-SeriesStatistics {
    <#
        Returns min/max/first/last/growth for a numeric series so the
        report can carry absolute deltas alongside the regression slope.
        growth = last - first (matches the runbook definition).
    #>
    param([double[]]$Values)
    if ($null -eq $Values -or $Values.Length -eq 0) {
        return @{ min = 0.0; max = 0.0; first = 0.0; last = 0.0; growth = 0.0 }
    }
    $min = [double]::MaxValue
    $max = [double]::MinValue
    foreach ($v in $Values) {
        if ($v -lt $min) { $min = $v }
        if ($v -gt $max) { $max = $v }
    }
    $first = $Values[0]
    $last = $Values[$Values.Length - 1]
    return @{
        min    = $min
        max    = $max
        first  = $first
        last   = $last
        growth = ($last - $first)
    }
}

# ---------------------------------------------------------------------------
# Per-resource analysis
# ---------------------------------------------------------------------------

function New-TrendReport {
    <#
        Combines regression + statistics + threshold gating into a single
        trend object.  isLeakSuspected is true only when slope, r2 and
        absolute growth all clear their respective bars.
    #>
    param(
        [double[]]$Values,
        [double]$SlopeFloor,
        [double]$GrowthFloor,
        [double]$R2Floor,
        [int]$MinSamples,
        [string]$Unit
    )
    if ($null -eq $Values -or $Values.Length -lt $MinSamples) {
        return [PSCustomObject]@{
            slope           = 0.0
            r2              = 0.0
            isLeakSuspected = $false
            reason          = "insufficient_samples (have=$(if ($null -ne $Values) { $Values.Length } else { 0 }), need=$MinSamples)"
            min             = 0.0
            max             = 0.0
            growth          = 0.0
            samples         = if ($null -ne $Values) { $Values.Length } else { 0 }
            unit            = $Unit
        }
    }
    $reg = Get-LinearRegression -Values $Values
    $stats = Get-SeriesStatistics -Values $Values
    $slopeOk = $reg.slope -gt $SlopeFloor
    $growthOk = $stats.growth -gt $GrowthFloor
    $r2Ok = $reg.r2 -ge $R2Floor
    $suspected = ($slopeOk -and $growthOk -and $r2Ok)
    $reasons = New-Object System.Collections.Generic.List[string]
    if (-not $slopeOk)  { $reasons.Add("slope_below_floor (slope=$([Math]::Round($reg.slope,4)) floor=$SlopeFloor)") }
    if (-not $growthOk) { $reasons.Add("growth_below_floor (growth=$([Math]::Round($stats.growth,4)) floor=$GrowthFloor)") }
    if (-not $r2Ok)     { $reasons.Add("r2_below_floor (r2=$([Math]::Round($reg.r2,4)) floor=$R2Floor)") }
    $reason = if ($suspected) { 'leak_signature_matched' } else { ($reasons -join '; ') }
    return [PSCustomObject]@{
        slope           = [Math]::Round($reg.slope, 6)
        r2              = [Math]::Round($reg.r2, 6)
        isLeakSuspected = $suspected
        reason          = $reason
        min             = [Math]::Round($stats.min, 4)
        max             = [Math]::Round($stats.max, 4)
        growth          = [Math]::Round($stats.growth, 4)
        samples         = $Values.Length
        unit            = $Unit
    }
}

# ---------------------------------------------------------------------------
# Verdict aggregation
# ---------------------------------------------------------------------------

function Get-OverallVerdict {
    <#
        PASS              - no resource flagged.
        SUSPECTED_LEAK    - exactly one resource flagged.
        CONFIRMED_LEAK    - two or more resources flagged; multiple
                            independent growing resources strongly
                            suggests a systemic leak.
    #>
    param([bool[]]$Flags)
    $count = 0
    foreach ($f in $Flags) { if ($f) { $count++ } }
    if ($count -eq 0) { return 'PASS' }
    if ($count -eq 1) { return 'SUSPECTED_LEAK' }
    return 'CONFIRMED_LEAK'
}

# ---------------------------------------------------------------------------
# Main
# ---------------------------------------------------------------------------

$thresholdsPath = Resolve-ThresholdsJsonPath -Explicit $ThresholdsJsonPath
$signedThresholds = Import-Thresholds -Path $thresholdsPath
$thresholds = Build-ThresholdSet -Signed $signedThresholds

$rows = Read-MetricsCsv -Path $MetricsCsvPath
$sampleCount = if ($null -ne $rows) { @($rows).Count } else { 0 }

$analyzedAt = (Get-Date).ToString('O')
$durationSeconds = 0.0
if ($sampleCount -ge 2) {
    try {
        $first = [DateTimeOffset]::Parse([string]$rows[0].timestamp)
        $last  = [DateTimeOffset]::Parse([string]$rows[$rows.Count - 1].timestamp)
        $durationSeconds = [Math]::Round(($last - $first).TotalSeconds, 3)
    } catch {
        $durationSeconds = 0.0
    }
}

$minSamples = [int][Math]::Max(1, [int]$thresholds.minSamplesForTrend)

# Memory (MiB) - working set.
$memSeries   = Convert-NumericSeries -Rows $rows -Property 'mem_mb'   -MinSamples $minSamples
$memReport   = New-TrendReport `
    -Values $memSeries `
    -SlopeFloor $thresholds.memorySlopeMinMbPerSample `
    -GrowthFloor $thresholds.memoryGrowthMinMb `
    -R2Floor $thresholds.leaksR2Floor `
    -MinSamples $minSamples `
    -Unit 'MiB'

# Handle count.
$handleSeries = Convert-NumericSeries -Rows $rows -Property 'handles' -MinSamples $minSamples
$handleReport = New-TrendReport `
    -Values $handleSeries `
    -SlopeFloor $thresholds.handleSlopeMinPerSample `
    -GrowthFloor $thresholds.handleGrowthMinCount `
    -R2Floor $thresholds.leaksR2Floor `
    -MinSamples $minSamples `
    -Unit 'count'

# WebSocket count - often TODO_SITE_CONFIRMATION; the report still emits
# a structural entry so downstream consumers see a stable schema.
$wsSeries = Convert-NumericSeries -Rows $rows -Property 'websockets' -MinSamples $minSamples
$wsReport = New-TrendReport `
    -Values $wsSeries `
    -SlopeFloor $thresholds.websocketSlopeMinPerSample `
    -GrowthFloor $thresholds.websocketGrowthMinCount `
    -R2Floor $thresholds.leaksR2Floor `
    -MinSamples $minSamples `
    -Unit 'count'

# GPU memory - optional.  Collect-ResourceMetrics.ps1 currently records
# gpu_pct (utilisation), not GPU memory; the field is analysed for
# monotonic climb anyway so the report stays forward-compatible when a
# future collector adds a dedicated gpu_mem_mb column.
$gpuSeries = Convert-NumericSeries -Rows $rows -Property 'gpu_pct' -MinSamples $minSamples
$gpuReport = if ($null -ne $gpuSeries) {
    New-TrendReport `
        -Values $gpuSeries `
        -SlopeFloor 0.5 `
        -GrowthFloor 10 `
        -R2Floor $thresholds.leaksR2Floor `
        -MinSamples $minSamples `
        -Unit 'percent'
} else {
    [PSCustomObject]@{
        slope           = 0.0
        r2              = 0.0
        isLeakSuspected = $false
        reason          = 'gpu_metrics_unavailable'
        min             = 0.0
        max             = 0.0
        growth          = 0.0
        samples         = 0
        unit            = 'percent'
    }
}

$verdict = Get-OverallVerdict -Flags @(
    $memReport.isLeakSuspected,
    $handleReport.isLeakSuspected,
    $wsReport.isLeakSuspected
)

$report = [PSCustomObject]@{
    analyzedAt       = $analyzedAt
    metricsCsvPath   = (Resolve-Path -LiteralPath $MetricsCsvPath -ErrorAction SilentlyContinue).Path
    thresholdsPath   = if ($thresholdsPath) { (Resolve-Path -LiteralPath $thresholdsPath -ErrorAction SilentlyContinue).Path } else { $null }
    thresholdsSigned = ($null -ne $signedThresholds)
    durationSeconds  = $durationSeconds
    samples          = $sampleCount
    memoryTrend      = $memReport
    handleTrend      = $handleReport
    websocketTrend   = $wsReport
    gpuTrend         = $gpuReport
    overallVerdict   = $verdict
}

# Ensure output directory exists, then write JSON with depth 10 so
# nested trend objects stay intact on PowerShell 5.1.
$outputDir = Split-Path -Parent $OutputPath
if ($outputDir -and -not (Test-Path -LiteralPath $outputDir -PathType Container)) {
    New-Item -Path $outputDir -ItemType Directory -Force | Out-Null
}
$json = $report | ConvertTo-Json -Depth 10
[System.IO.File]::WriteAllText($OutputPath, $json)

Write-Verbose "Leak detection report written to $OutputPath"
return $report
