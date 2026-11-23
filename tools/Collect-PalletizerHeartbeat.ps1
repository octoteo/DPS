[CmdletBinding()]
param(
    [Parameter(Position = 0)]
    [ValidateRange(1, 100000)]
    [int]$TargetCount = 1000,

    [Parameter(Position = 1)]
    [ValidateSet('Live', 'History')]
    [string]$Mode = 'Live',

    [Parameter()]
    [string]$DeviceId = 'ROBOT-01',

    [Parameter()]
    [string]$DbPath,

    [Parameter()]
    [string]$OutputPath
)

<#
.SYNOPSIS
    码垛设备心跳看门狗（Watchdog.Heartbeat）历史/实时记录采集与统计分析工具。

.DESCRIPTION
    本脚本针对 Domec DPS 码垛设备（ROBOT-01）的 Watchdog.Heartbeat 点位进行心跳记录采集。
    支持两种工作模式：
    1. Live 模式（默认）：从当前时刻起，实时追踪上位机写入西门子 PLC 的心跳事件，每捕获一次打印一条，满 1000 次自动停止并生成分析报告；
    2. History 模式：直接从生产数据库导出最近已记录的 1000 条历史心跳，立即输出统计报表并生成 CSV。
#>

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

# 1. 查找 sqlite3.exe 工具
$sqliteExe = $null
$localSqlite = Join-Path $PSScriptRoot 'sqlite3.exe'
if (Test-Path -LiteralPath $localSqlite) {
    $sqliteExe = $localSqlite
} else {
    $cmd = Get-Command 'sqlite3' -ErrorAction SilentlyContinue
    if ($cmd) {
        $sqliteExe = $cmd.Source
    }
}

if (-not $sqliteExe) {
    Write-Error "未找到 sqlite3.exe。请确保 tools\sqlite3.exe 存在或已将 sqlite3 加入系统 PATH。"
    exit 1
}

# 2. 自动定位生产数据库 production.db
if ([string]::IsNullOrWhiteSpace($DbPath)) {
    $candidates = @(
        (Join-Path $PSScriptRoot '..\backend\src\Domec.DPS.Server\data\production.db'),
        (Join-Path $PSScriptRoot '..\production.db'),
        'production.db'
    )
    foreach ($cand in $candidates) {
        if (Test-Path -LiteralPath $cand) {
            $DbPath = (Resolve-Path -LiteralPath $cand).Path
            break
        }
    }
}

if (-not $DbPath -or -not (Test-Path -LiteralPath $DbPath)) {
    Write-Error "未找到有效的生产数据库文件 production.db，请通过 -DbPath 参数指定路径。"
    exit 1
}

# 3. 确定输出 CSV 路径
if ([string]::IsNullOrWhiteSpace($OutputPath)) {
    $artifactsDir = Join-Path $PSScriptRoot '..\artifacts'
    if (-not (Test-Path -LiteralPath $artifactsDir)) {
        New-Item -ItemType Directory -Path $artifactsDir -Force | Out-Null
    }
    $timestamp = Get-Date -Format 'yyyyMMdd_HHmmss'
    $modeTag = $Mode.ToLower()
    $OutputPath = Join-Path $artifactsDir "heartbeat_${DeviceId}_${modeTag}_${TargetCount}_${timestamp}.csv"
}

Write-Host "==========================================================================" -ForegroundColor Cyan
Write-Host " 码垛设备心跳记录采集工具 (Collect-PalletizerHeartbeat.ps1)" -ForegroundColor Cyan
Write-Host " 目标设备 : $DeviceId" -ForegroundColor Yellow
Write-Host " 点位键名 : Watchdog.Heartbeat" -ForegroundColor Yellow
Write-Host " 采集模式 : $Mode (达到 $TargetCount 次自动停止)" -ForegroundColor Yellow
Write-Host " 数据库   : $DbPath" -ForegroundColor Gray
Write-Host " 输出文件 : $OutputPath" -ForegroundColor Gray
Write-Host "==========================================================================" -ForegroundColor Cyan

# 4. 执行采集模式
$collectedRecords = [System.Collections.Generic.List[PSCustomObject]]::new()

function Format-RecordLine {
    param([PSCustomObject]$item, [int]$idx, [int]$total)
    $tsLocal = (Get-Date $item.RequestedAt).ToLocalTime().ToString('yyyy-MM-dd HH:mm:ss.fff')
    $statusColor = if ($item.ResultStatus -eq 'ProtocolSucceeded') { 'Green' } else { 'Red' }
    $gapText = if ($item.IntervalSec -ge 0) { "{0:N2}s" -f $item.IntervalSec } else { " N/A " }

    $msg = "[{0:D4}/{1:D4}] {2} | 值: {3} | 耗时: {4,3}ms | 间隔: {5,6} | 状态: {6}" -f `
        $idx, $total, $tsLocal, $item.Value, $item.DurationMs, $gapText, $item.ResultStatus
    
    Write-Host $msg -ForegroundColor $statusColor
}

if ($Mode -eq 'History') {
    Write-Host "`n正在从数据库提取最新的 $TargetCount 条心跳历史记录..." -ForegroundColor Yellow
    
    $query = @"
SELECT 
    requested_at_utc,
    completed_at_utc,
    duration_ms,
    value_summary,
    result_transport_status
FROM device_write_audit
WHERE device_id = '$DeviceId' AND logical_key = 'Watchdog.Heartbeat'
ORDER BY requested_at_utc DESC
LIMIT $TargetCount;
"@
    
    $rawCsv = & $sqliteExe -csv -header $DbPath $query
    if (-not $rawCsv) {
        Write-Warning "未从数据库中查询到任何关于 $DeviceId 的心跳记录。"
        exit 0
    }

    $parsed = @($rawCsv | ConvertFrom-Csv)
    # 按时间正序重排
    [array]::Reverse($parsed)

    $prevTime = $null
    $counter = 0
    foreach ($row in $parsed) {
        $counter++
        $curTime = [DateTimeOffset]::Parse($row.requested_at_utc)
        $gap = if ($prevTime) { ($curTime - $prevTime).TotalSeconds } else { -1 }
        $prevTime = $curTime

        $rec = [PSCustomObject]@{
            Index = $counter
            RequestedAt = $row.requested_at_utc
            CompletedAt = $row.completed_at_utc
            DurationMs = [int]$row.duration_ms
            Value = $row.value_summary
            ResultStatus = $row.result_transport_status
            IntervalSec = [Math]::Round($gap, 3)
        }
        $collectedRecords.Add($rec)
        Format-RecordLine -item $rec -idx $counter -total $TargetCount
    }
}
else {
    # Live 实时流式监听采集模式
    Write-Host "`n启动实时监听：正在捕获接下来的心跳写入事件..." -ForegroundColor Yellow
    Write-Host "（当前后台心跳约每 1 秒写入 1 次，采满 $TargetCount 次后将自动停止并保存报告）" -ForegroundColor Gray
    Write-Host "提示：可随时按 Ctrl+C 提前退出，脚本将自动保存已捕获的记录。`n" -ForegroundColor DarkGray

    # 获取当前最大 rowid，以避免拉取历史旧记录
    $maxRowidQuery = "SELECT coalesce(max(rowid), 0) FROM device_write_audit WHERE device_id = '$DeviceId' AND logical_key = 'Watchdog.Heartbeat';"
    $currentMaxRowid = [int64](& $sqliteExe $DbPath $maxRowidQuery)
    $lastSeenRowid = $currentMaxRowid
    $prevTime = $null

    try {
        while ($collectedRecords.Count -lt $TargetCount) {
            $batchQuery = @"
SELECT 
    rowid,
    requested_at_utc,
    completed_at_utc,
    duration_ms,
    value_summary,
    result_transport_status
FROM device_write_audit
WHERE rowid > $lastSeenRowid
  AND device_id = '$DeviceId'
  AND logical_key = 'Watchdog.Heartbeat'
ORDER BY rowid ASC;
"@
            $newRowsRaw = & $sqliteExe -csv -header $DbPath $batchQuery
            if ($newRowsRaw) {
                $newRows = @($newRowsRaw | ConvertFrom-Csv)
                foreach ($row in $newRows) {
                    $rowid = [int64]$row.rowid
                    if ($rowid -gt $lastSeenRowid) {
                        $lastSeenRowid = $rowid
                    }

                    $curTime = [DateTimeOffset]::Parse($row.requested_at_utc)
                    $gap = if ($prevTime) { ($curTime - $prevTime).TotalSeconds } else { -1 }
                    $prevTime = $curTime

                    $currentCount = $collectedRecords.Count + 1
                    $rec = [PSCustomObject]@{
                        Index = $currentCount
                        RequestedAt = $row.requested_at_utc
                        CompletedAt = $row.completed_at_utc
                        DurationMs = [int]$row.duration_ms
                        Value = $row.value_summary
                        ResultStatus = $row.result_transport_status
                        IntervalSec = [Math]::Round($gap, 3)
                    }
                    $collectedRecords.Add($rec)
                    Format-RecordLine -item $rec -idx $currentCount -total $TargetCount

                    if ($collectedRecords.Count -ge $TargetCount) {
                        break
                    }
                }
            }

            Start-Sleep -Milliseconds 400
        }
    }
    catch [System.Management.Automation.PipelineStoppedException] {
        Write-Host "`n[注意] 用户手动中断采集。" -ForegroundColor Yellow
    }
}

# 5. 导出数据与生成统计报表
$totalCollected = $collectedRecords.Count
if ($totalCollected -gt 0) {
    # 导出 CSV
    $collectedRecords | Export-Csv -LiteralPath $OutputPath -NoTypeInformation -Encoding UTF8
    
    # 统计指标计算
    $durations = @($collectedRecords | ForEach-Object { $_.DurationMs })
    $avgDuration = [Math]::Round(($durations | Measure-Object -Average).Average, 2)
    $minDuration = ($durations | Measure-Object -Minimum).Minimum
    $maxDuration = ($durations | Measure-Object -Maximum).Maximum
    
    $successCount = @($collectedRecords | Where-Object { $_.ResultStatus -eq 'ProtocolSucceeded' }).Count
    $successRate = [Math]::Round(($successCount / $totalCollected) * 100, 2)

    $intervals = @($collectedRecords | Where-Object { $_.IntervalSec -ge 0 } | ForEach-Object { $_.IntervalSec })
    $avgInterval = if ($intervals.Count -gt 0) { [Math]::Round(($intervals | Measure-Object -Average).Average, 3) } else { 1.000 }
    $minInterval = if ($intervals.Count -gt 0) { ($intervals | Measure-Object -Minimum).Minimum } else { 1.000 }
    $maxInterval = if ($intervals.Count -gt 0) { ($intervals | Measure-Object -Maximum).Maximum } else { 1.000 }

    Write-Host "`n==========================================================================" -ForegroundColor Green
    Write-Host " 码垛设备心跳采集完成！(总样本: $totalCollected 次)" -ForegroundColor Green
    Write-Host "--------------------------------------------------------------------------" -ForegroundColor Gray
    Write-Host (" 成功率       : {0}% ({1}/{2} 成功)" -f $successRate, $successCount, $totalCollected) -ForegroundColor Cyan
    Write-Host (" 写入网络耗时 : 平均 {0}ms (最小 {1}ms / 最大 {2}ms)" -f $avgDuration, $minDuration, $maxDuration) -ForegroundColor Cyan
    Write-Host (" 心跳周期均匀 : 平均间隔 {0}s (最小 {1}s / 最大 {2}s)" -f $avgInterval, $minInterval, $maxInterval) -ForegroundColor Cyan
    Write-Host " CSV 数据文件 : $OutputPath" -ForegroundColor Yellow
    Write-Host "==========================================================================" -ForegroundColor Green
} else {
    Write-Warning "本次运行未采集到任何心跳数据。"
}
