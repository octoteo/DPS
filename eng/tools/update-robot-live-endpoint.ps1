# ==============================================================================
# DPS 生产环境真实 PLC 码垛机械手端点切换工具 (192.168.105.20:4840)
# ==============================================================================
[CmdletBinding()]
param(
    [string]$TargetDbPath = "C:\Program Files\Domec\DPS\current\data\production.db",
    [string]$PlcEndpoint = "opc.tcp://192.168.105.20:4840/",
    [string]$PlcHost = "192.168.105.20",
    [int]$PlcPort = 4840,
    [switch]$SkipServiceRestart
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2.0

# 1. 检查管理员权限
$currentPrincipal = [Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()
$isAdmin = $currentPrincipal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $isAdmin) {
    Write-Host "[INFO] 当前正在以非管理员权限运行，如需重启服务请以管理员身份运行。" -ForegroundColor Yellow
}

Write-Host "============================================================" -ForegroundColor Cyan
Write-Host "   DPS 生产环境真实 PLC 码垛机械手端点切换工具" -ForegroundColor Cyan
Write-Host "============================================================" -ForegroundColor Cyan

# 2. 检查数据库文件
if (-not (Test-Path -LiteralPath $TargetDbPath)) {
    Write-Error "未找到指定的生产数据库: $TargetDbPath"
    exit 1
}
Write-Host "[1/5] 锁定生产数据库: $TargetDbPath" -ForegroundColor Green

# 3. 服务状态检查与停止
$serviceName = "Domec DPS Server"
$service = Get-Service -Name $serviceName -ErrorAction SilentlyContinue
$wasRunning = $false
if ($service -and $service.Status -eq 'Running' -and -not $SkipServiceRestart) {
    $wasRunning = $true
    Write-Host "[2/5] 临时停止服务 '$serviceName' 以确保数据库写入安全..." -ForegroundColor Yellow
    Stop-Service -Name $serviceName -Force
    Start-Sleep -Seconds 2
} else {
    Write-Host "[2/5] 服务无需停止或已处于停止状态。" -ForegroundColor Gray
}

# 4. 创建带时间戳的安全备份
$timestamp = Get-Date -Format "yyyyMMdd_HHmmss"
$backupPath = "$TargetDbPath.bak_$timestamp"
Write-Host "[3/5] 正在创建数据库备份: $backupPath" -ForegroundColor Cyan
Copy-Item -LiteralPath $TargetDbPath -Destination $backupPath -Force

# 5. 执行 SQLite 事务更新
Write-Host "[4/5] 正在更新 ROBOT-01 与 ROBOT-02 端点至 $PlcEndpoint..." -ForegroundColor Cyan

$repoRoot = Resolve-Path (Join-Path $PSScriptRoot "..\..")
$sqliteCandidate = Join-Path $repoRoot "deploy\windows\sqlite3.exe"
if (Test-Path -LiteralPath $sqliteCandidate) {
    $sqliteExe = $sqliteCandidate
} else {
    $sqliteCmd = Get-Command sqlite3 -ErrorAction SilentlyContinue
    if ($sqliteCmd) {
        $sqliteExe = $sqliteCmd.Source
    } else {
        Write-Error "未找到 sqlite3.exe，请确认 deploy\windows\sqlite3.exe 存在或已将 sqlite3 加入系统 PATH"
        exit 1
    }
}

$connProfileJson = '{"protocol":"OpcUa","host":"' + $PlcHost + '","port":' + $PlcPort + ',"extraOptions":{"endpointUrl":"' + $PlcEndpoint + '","securityPolicyUri":"http://opcfoundation.org/UA/SecurityPolicy#None","allowNoneSecurityPolicy":"true","keepAliveIntervalMs":"5000","reconnectPeriodMs":"5000"}}'

$sqlStatements = @"
BEGIN TRANSACTION;

UPDATE device_ledger
SET
    enabled = 1,
    protocol = 'OpcUa',
    connection_profile = '$connProfileJson',
    updated_at_utc = strftime('%Y-%m-%dT%H:%M:%fZ', 'now')
WHERE device_id IN ('ROBOT-01', 'ROBOT-02');

UPDATE device_config_assets
SET content_json = (SELECT connection_profile FROM device_ledger WHERE device_id = 'ROBOT-01')
WHERE asset_key = 'ROBOT-01/connection';

UPDATE device_config_assets
SET content_json = (SELECT connection_profile FROM device_ledger WHERE device_id = 'ROBOT-02')
WHERE asset_key = 'ROBOT-02/connection';

COMMIT;
"@

& $sqliteExe $TargetDbPath $sqlStatements
if ($LASTEXITCODE -ne 0) {
    Write-Error "更新数据库失败，正在从备份还原..."
    Copy-Item -LiteralPath $backupPath -Destination $TargetDbPath -Force
    if ($wasRunning) { Start-Service -Name $serviceName }
    exit 1
}

Write-Host "      数据库端点配置更新成功！" -ForegroundColor Green

# 6. 重启服务
if ($wasRunning -and -not $SkipServiceRestart) {
    Write-Host "[5/5] 正在重新启动服务 '$serviceName'..." -ForegroundColor Cyan
    Start-Service -Name $serviceName
    Start-Sleep -Seconds 3

    $maxWait = 15
    $ready = $false
    for ($i = 0; $i -lt $maxWait; $i++) {
        try {
            $resp = Invoke-RestMethod -Uri "http://localhost:5180/api/v1/bootstrap" -Method Get -TimeoutSec 2 -ErrorAction Stop
            if ($resp -and $resp.serviceReady) {
                $ready = $true
                break
            }
        } catch {
            Start-Sleep -Seconds 1
        }
    }

    if ($ready) {
        Write-Host "      服务重新启动并就绪！(Runtime: $($resp.runtimeState), Ready: $($resp.serviceReady))" -ForegroundColor Green
    } else {
        Write-Host "      服务已启动，正在等待就绪..." -ForegroundColor Yellow
    }
} else {
    Write-Host "[5/5] 服务状态未变更。" -ForegroundColor Gray
}

Write-Host "============================================================" -ForegroundColor Cyan
Write-Host "   端点切换成功！ROBOT-01 与 ROBOT-02 已绑定生产端点 $PlcEndpoint" -ForegroundColor Green
Write-Host "============================================================" -ForegroundColor Cyan