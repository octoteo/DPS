#Requires -Version 5.1
<#
.SYNOPSIS
    将本地 Dev 开发环境的 SQLite 生产数据库设备台账一键切换为 EdgeLink 仿真配置。
.DESCRIPTION
    1. 自动执行数据库物理快照备份（保存至 artifacts/db-backups/）；
    2. 将 ROBOT-01、ROBOT-02、CONVEYOR-01 切回 EdgeLink OPC UA 4840 仿真端点；
    3. 将 SCALE-01、CAM-01、CAM-02 分别切回 EdgeLink 独立的 Modbus TCP 端口 (5021/5022/5023，CAM-02 保持禁用)；
    4. 同步更新 device_config_assets 资产快照；
    5. 验证 EdgeLink 端口活性并输出更新结果。
.PARAMETER DatabasePath
    SQLite 生产数据库路径，默认自动定位 backend/src/Domec.DPS.Server/data/production.db。
.PARAMETER EdgeLinkHost
    EdgeLink 仿真服务器地址，默认 127.0.0.1。
.PARAMETER EdgeLinkOpcUaPort
    EdgeLink OPC UA 端口，默认 4840。
.PARAMETER ScalePort
    称重机 SCALE-01 Modbus TCP 端口，默认 5021。
.PARAMETER Cam01Port
    前置读码器 CAM-01 Modbus TCP 端口，默认 5022。
.PARAMETER Cam02Port
    后置读码器 CAM-02 Modbus TCP 端口，默认 5023。
.PARAMETER EdgeLinkModbusPort
    通用 Modbus TCP 回退端口，默认 502。
.PARAMETER SkipBackup
    跳过自动备份。
#>
[CmdletBinding()]
param(
    [Parameter()]
    [string]$DatabasePath = "",

    [Parameter()]
    [string]$EdgeLinkHost = "127.0.0.1",

    [Parameter()]
    [int]$EdgeLinkOpcUaPort = 4840,

    [Parameter()]
    [int]$ScalePort = 5021,

    [Parameter()]
    [int]$Cam01Port = 5022,

    [Parameter()]
    [int]$Cam02Port = 5023,

    [Parameter()]
    [int]$EdgeLinkModbusPort = 502,

    [Parameter()]
    [switch]$SkipBackup
)

$ErrorActionPreference = "Stop"
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8

$RepoRoot = Split-Path -Parent $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($DatabasePath)) {
    $DatabasePath = Join-Path $RepoRoot "backend\src\Domec.DPS.Server\data\production.db"
}

if (-not (Test-Path -LiteralPath $DatabasePath)) {
    Write-Error "找不到目标数据库文件: $DatabasePath"
    exit 1
}

$SqliteExe = Join-Path $RepoRoot "tools\sqlite3.exe"
if (-not (Test-Path -LiteralPath $SqliteExe)) {
    $cmd = Get-Command sqlite3 -ErrorAction SilentlyContinue
    if ($cmd) {
        $SqliteExe = $cmd.Source
    }
    if ([string]::IsNullOrWhiteSpace($SqliteExe)) {
        Write-Error "未找到 sqlite3.exe 工具，请确保 tools/sqlite3.exe 存在。"
        exit 1
    }
}

Write-Host "==========================================================" -ForegroundColor Cyan
Write-Host "   DPS 本地 Dev 环境切换 EdgeLink 仿真设备工具" -ForegroundColor Cyan
Write-Host "==========================================================" -ForegroundColor Cyan
Write-Host "目标数据库        : $DatabasePath"
Write-Host "EdgeLink Host     : $EdgeLinkHost"
Write-Host "OPC UA 端口       : $EdgeLinkOpcUaPort"
Write-Host "称重机端口        : $ScalePort"
Write-Host "读码器1端口       : $Cam01Port"
Write-Host "读码器2端口       : $Cam02Port"

# 1. 物理备份数据库
if (-not $SkipBackup) {
    $BackupDir = Join-Path $RepoRoot "artifacts\db-backups"
    if (-not (Test-Path -LiteralPath $BackupDir)) {
        New-Item -ItemType Directory -Path $BackupDir -Force | Out-Null
    }
    $Timestamp = Get-Date -Format "yyyyMMdd_HHmmss"
    $BackupPath = Join-Path $BackupDir "production_before_edgelink_$Timestamp.db"
    Copy-Item -LiteralPath $DatabasePath -Destination $BackupPath -Force
    Write-Host "[1/3] 数据库已安全备份至: $BackupPath" -ForegroundColor Green
} else {
    Write-Host "[1/3] 已跳过数据库备份 (-SkipBackup)" -ForegroundColor Yellow
}

# 2. 构造 SQL 语句
$RobotConn = "{`"protocol`":`"OpcUa`",`"host`":`"$EdgeLinkHost`",`"port`":$EdgeLinkOpcUaPort,`"extraOptions`":{`"endpointUrl`":`"opc.tcp://$EdgeLinkHost`:$EdgeLinkOpcUaPort/EdgeLinkServer`",`"securityPolicyUri`":`"http://opcfoundation.org/UA/SecurityPolicy#None`",`"allowNoneSecurityPolicy`":`"true`",`"keepAliveIntervalMs`":`"5000`",`"reconnectPeriodMs`":`"5000`"}}"
$ConveyorConn = "{`"protocol`":`"OpcUa`",`"host`":`"$EdgeLinkHost`",`"port`":$EdgeLinkOpcUaPort,`"extraOptions`":{`"endpointUrl`":`"opc.tcp://$EdgeLinkHost`:$EdgeLinkOpcUaPort/EdgeLinkServer`",`"securityPolicyUri`":`"http://opcfoundation.org/UA/SecurityPolicy#None`",`"allowNoneSecurityPolicy`":`"true`"}}"
$ScaleConn = "{`"protocol`":`"ModbusTcp`",`"host`":`"$EdgeLinkHost`",`"port`":$ScalePort,`"extraOptions`":{`"unitId`":`"1`"}}"
$Cam01Conn = "{`"protocol`":`"ModbusTcp`",`"host`":`"$EdgeLinkHost`",`"port`":$Cam01Port,`"extraOptions`":{`"unitId`":`"1`"}}"
$Cam02Conn = "{`"protocol`":`"ModbusTcp`",`"host`":`"$EdgeLinkHost`",`"port`":$Cam02Port,`"extraOptions`":{`"unitId`":`"1`"}}"

$SqlStatements = @"
-- 1. 机械手 ROBOT-01 & ROBOT-02 切回 EdgeLink OPC UA
UPDATE device_ledger
SET
    connection_profile = '$RobotConn',
    updated_at_utc = strftime('%Y-%m-%dT%H:%M:%fZ', 'now')
WHERE device_id IN ('ROBOT-01', 'ROBOT-02');

-- 2. 输送线 CONVEYOR-01 切回 EdgeLink OPC UA
UPDATE device_ledger
SET
    connection_profile = '$ConveyorConn',
    updated_at_utc = strftime('%Y-%m-%dT%H:%M:%fZ', 'now')
WHERE device_id = 'CONVEYOR-01';

-- 3. 称重机 SCALE-01 切回 EdgeLink Modbus TCP
UPDATE device_ledger
SET
    connection_profile = '$ScaleConn',
    updated_at_utc = strftime('%Y-%m-%dT%H:%M:%fZ', 'now')
WHERE device_id = 'SCALE-01';

-- 4. 读码器 CAM-01 切回 EdgeLink Modbus TCP (本地直通模式)
UPDATE device_ledger
SET
    connection_profile = '$Cam01Conn',
    enabled = 1,
    updated_at_utc = strftime('%Y-%m-%dT%H:%M:%fZ', 'now')
WHERE device_id = 'CAM-01';

-- 5. 后置相机 CAM-02 保持禁用
UPDATE device_ledger
SET
    connection_profile = '$Cam02Conn',
    enabled = 0,
    updated_at_utc = strftime('%Y-%m-%dT%H:%M:%fZ', 'now')
WHERE device_id = 'CAM-02';

-- 6. 同步更新 device_config_assets 资产
UPDATE device_config_assets
SET content_json = (SELECT connection_profile FROM device_ledger WHERE device_id = 'ROBOT-01')
WHERE asset_key = 'ROBOT-01/connection';

UPDATE device_config_assets
SET content_json = (SELECT connection_profile FROM device_ledger WHERE device_id = 'ROBOT-02')
WHERE asset_key = 'ROBOT-02/connection';

UPDATE device_config_assets
SET content_json = (SELECT connection_profile FROM device_ledger WHERE device_id = 'CONVEYOR-01')
WHERE asset_key = 'CONVEYOR-01/connection';

UPDATE device_config_assets
SET content_json = (SELECT connection_profile FROM device_ledger WHERE device_id = 'SCALE-01')
WHERE asset_key = 'SCALE-01/connection';

UPDATE device_config_assets
SET content_json = (SELECT connection_profile FROM device_ledger WHERE device_id = 'CAM-01')
WHERE asset_key = 'CAM-01/connection';

UPDATE device_config_assets
SET content_json = (SELECT connection_profile FROM device_ledger WHERE device_id = 'CAM-02')
WHERE asset_key = 'CAM-02/connection';
"@

$TempSqlFile = [System.IO.Path]::GetTempFileName()
try {
    [System.IO.File]::WriteAllText($TempSqlFile, $SqlStatements, [System.Text.Encoding]::UTF8)
    Write-Host "[2/3] 正在执行 SQL 更新 device_ledger 与 device_config_assets..." -ForegroundColor Cyan
    & $SqliteExe $DatabasePath ".read `"$TempSqlFile`""
    if ($LASTEXITCODE -ne 0) {
        Write-Error "执行 SQLite 更新失败，错误码: $LASTEXITCODE"
        exit $LASTEXITCODE
    }
} finally {
    if (Test-Path -LiteralPath $TempSqlFile) {
        Remove-Item -LiteralPath $TempSqlFile -Force -ErrorAction SilentlyContinue
    }
}

# 3. 查询并展示最新台账状态
Write-Host "[3/3] 切换完成！当前设备连接台账生效状态:" -ForegroundColor Green
$VerifyQuery = "SELECT device_id, name, protocol, enabled, json_extract(connection_profile, '$.host') as host, json_extract(connection_profile, '$.port') as port FROM device_ledger;"
& $SqliteExe -header -column $DatabasePath $VerifyQuery

# 4. 端口连通性检查提醒
Write-Host "`n--- 本地仿真端口状态巡检 ---" -ForegroundColor Yellow
$PortsToCheck = @(
    [PSCustomObject]@{ Port = 5000; Name = "EdgeLink.Web 控制台" },
    [PSCustomObject]@{ Port = $EdgeLinkOpcUaPort; Name = "EdgeLink OPC UA (PLC/机械手)" },
    [PSCustomObject]@{ Port = $ScalePort; Name = "EdgeLink Modbus TCP (称重机 SCALE-01)" },
    [PSCustomObject]@{ Port = $Cam01Port; Name = "EdgeLink Modbus TCP (读码器1 CAM-01)" },
    [PSCustomObject]@{ Port = $Cam02Port; Name = "EdgeLink Modbus TCP (读码器2 CAM-02)" }
)
foreach ($item in $PortsToCheck) {
    $p = $item.Port
    $conn = Get-NetTCPConnection -LocalPort $p -State Listen -ErrorAction SilentlyContinue
    if ($conn) {
        Write-Host "  [OK] 端口 $p ($($item.Name)) 正在监听 (PID: $($conn[0].OwningProcess))" -ForegroundColor Green
    } else {
        Write-Host "  [提示] 端口 $p ($($item.Name)) 当前未在本地监听，请确保 EdgeLink 相应服务已启动。" -ForegroundColor Yellow
    }
}
Write-Host "`n设备台账已成功切回 EdgeLink 仿真！" -ForegroundColor Green
