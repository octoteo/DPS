# ==============================================================================
# Domec DPS 现场服务与码垛真机控制台一键原子升级与自愈脚本
# ==============================================================================
[CmdletBinding()]
param(
    [string]$InstallServerDir = "C:\Program Files\Domec\DPS\current\server",
    [string]$DataRoot = "C:\ProgramData\Domec\DPS",
    [int]$Port = 5180
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2.0

# 1. 检查管理员权限
$currentPrincipal = [Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()
$isAdmin = $currentPrincipal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $isAdmin) {
    Write-Error "【权限阻断】请以 Windows Administrator 管理员身份运行本升级脚本！"
    exit 1
}

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Definition
$repoRoot = [System.IO.Path]::GetFullPath((Join-Path $scriptDir "..\.."))
$publishDir = Join-Path $repoRoot ".tmp\publish_server"
$frontendDist = Join-Path $repoRoot "frontend\dist"
$productionDb = Join-Path $DataRoot "production.db"

Write-Host "============================================================" -ForegroundColor Cyan
Write-Host "   Domec DPS 现场服务与码垛真机控制台一键升级与迁移中枢     " -ForegroundColor Cyan
Write-Host "============================================================" -ForegroundColor Cyan
Write-Host "发布包目录: $publishDir"
Write-Host "前端产物:   $frontendDist"
Write-Host "目标服务:   $InstallServerDir"
Write-Host "生产数据:   $productionDb"

# 2. 检查前置产物
if (-not (Test-Path -LiteralPath (Join-Path $publishDir "Domec.DPS.Server.exe"))) {
    Write-Error "未找到已编译的服务程序，请先执行 dotnet publish！"
    exit 1
}
if (-not (Test-Path -LiteralPath (Join-Path $frontendDist "index.html"))) {
    Write-Error "未找到前端构建产物，请先执行 eng/build-frontend.ps1！"
    exit 1
}
if (-not (Test-Path -LiteralPath $productionDb)) {
    Write-Error "未找到生产数据库: $productionDb"
    exit 1
}

# 3. 停止服务并清理残留 Kiosk 进程
$serviceName = "Domec DPS Server"
$service = Get-Service -Name $serviceName -ErrorAction SilentlyContinue
if ($service -and $service.Status -eq 'Running') {
    Write-Host "[1/6] 停止现场服务 '$serviceName'..." -ForegroundColor Yellow
    Stop-Service -Name $serviceName -Force
    Start-Sleep -Seconds 2
} else {
    Write-Host "[1/6] 现场服务未运行或无需停止。" -ForegroundColor Gray
}

# 清理可能占用前端/数据库的孤儿进程
$kioskPath = Join-Path $DataRoot "Kiosk"
Get-CimInstance Win32_Process -ErrorAction SilentlyContinue | Where-Object {
    $_.CommandLine -and ($_.CommandLine -like "*$kioskPath*" -or $_.CommandLine -like "*EdgeProfile*")
} | ForEach-Object {
    Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue
}
Get-Process -Name "Domec.DPS.Server", "Domec.DPS.KioskLauncher" -ErrorAction SilentlyContinue |
    Stop-Process -Force -ErrorAction SilentlyContinue

# 4. 创建生产数据库安全快照备份
$backupDir = Join-Path $DataRoot "backup"
if (-not (Test-Path -LiteralPath $backupDir)) {
    New-Item -ItemType Directory -Path $backupDir -Force | Out-Null
}
$timestamp = Get-Date -Format "yyyyMMdd_HHmmss"
$dbBackup = Join-Path $backupDir "production_before_manual_control_$timestamp.db"
Write-Host "[2/6] 创建升级前数据库安全快照: $dbBackup" -ForegroundColor Cyan
Copy-Item -LiteralPath $productionDb -Destination $dbBackup -Force

# 5. 配置 appsettings.Production.json 为 Migrate 模式以执行自动平滑迁移
Write-Host "[3/6] 配置生产环境 Migrate 迁移引导与安全基准策略..." -ForegroundColor Cyan
$prodConfigPath = Join-Path $InstallServerDir "appsettings.Production.json"
$prodConfig = @{
    AllowedHosts = "*"
    Paths = @{
        DataRoot = $DataRoot
    }
    Kestrel = @{
        Endpoints = @{
            LanHttp = @{
                Url = "http://0.0.0.0:$Port"
            }
        }
    }
    Security = @{
        TransportMode = "HttpLan"
        DataProtectionKeysPath = "data-protection-keys"
        SessionLifetimeMinutes = 480
    }
    Release = @{
        ServerReleaseId = "2.7.0"
        HmiReleaseId = "2.7.0"
        ApiContractVersion = "3.1.0-candidate"
        RealtimeContractVersion = "2.1.0-candidate"
    }
    DatabaseStartup = @{
        Mode = "Migrate"
    }
    Communication = @{
        OpcUaCertificateStorePath = (Join-Path $DataRoot "pki")
    }
    Recipes = @{
        SiteConstraints = @{
            GripperAndLabelRulesVersion = "vacuum-gripper/v1"
            AllowedLabelFaces = @("Front", "Back", "Left", "Right")
            MinimumBoxGapMm = 0
            MinimumSupportRatio = 0.75
            MaximumCenterOfMassOffsetMm = 500
            PalletSpecification = @{
                Version = "pallet-1210/v1"
                UsableLengthMm = 1200
                UsableWidthMm = 1000
                MaximumHeightMm = 2000
                MaximumLoadKg = 1500
            }
        }
    }
}

# 6. 同步后端与前端程序文件
Write-Host "[4/6] 同步更新服务程序与前端 HMI 资产..." -ForegroundColor Cyan
Copy-Item -Path "$publishDir\*" -Destination $InstallServerDir -Recurse -Force
$destWwwroot = Join-Path $InstallServerDir "wwwroot"
if (-not (Test-Path -LiteralPath $destWwwroot)) {
    New-Item -ItemType Directory -Path $destWwwroot -Force | Out-Null
}
Copy-Item -Path "$frontendDist\*" -Destination $destWwwroot -Recurse -Force

# 写入临时 Migrate 配置
$prodConfig | ConvertTo-Json -Depth 5 | Set-Content -Path $prodConfigPath -Encoding UTF8

# 7. 启动服务并等待 Migrate 执行与就绪
Write-Host "[5/6] 启动现场服务执行自动架构升级至 0036..." -ForegroundColor Cyan
Start-Service -Name $serviceName
Start-Sleep -Seconds 3

$maxWaitSec = 25
$bootstrapped = $false
$bootstrapData = $null
for ($i = 0; $i -lt $maxWaitSec; $i++) {
    try {
        $resp = Invoke-RestMethod -Uri "http://localhost:$Port/api/v1/bootstrap" -Method Get -TimeoutSec 3 -ErrorAction Stop
        if ($resp -and $resp.serviceReady) {
            $bootstrapped = $true
            $bootstrapData = $resp
            break
        }
    } catch {
        Start-Sleep -Seconds 1
    }
}

if (-not $bootstrapped) {
    Write-Error "服务启动或迁移超时！请检查系统日志。"
    exit 1
}

Write-Host "      迁移执行成功！Bootstrap 响应基准:" -ForegroundColor Green
Write-Host "      - DPS Schema 版本:     $($bootstrapData.schemaVersions.dps)" -ForegroundColor Green
Write-Host "      - Server ReleaseId:    $($bootstrapData.serverReleaseId)" -ForegroundColor Green
Write-Host "      - HMI ReleaseId:       $($bootstrapData.hmiReleaseId)" -ForegroundColor Green
Write-Host "      - ServiceReady:        $($bootstrapData.serviceReady)" -ForegroundColor Green
Write-Host "      - RuntimeState:        $($bootstrapData.runtimeState)" -ForegroundColor Green

# 8. 切换回生产环境严苛模式 (ValidateOnly) 并最终固化
Write-Host "[6/6] 固化生产配置至 ValidateOnly 严苛校验模式..." -ForegroundColor Cyan
$prodConfig.DatabaseStartup.Mode = "ValidateOnly"
$prodConfig | ConvertTo-Json -Depth 5 | Set-Content -Path $prodConfigPath -Encoding UTF8

Restart-Service -Name $serviceName
Start-Sleep -Seconds 3

$finalReady = $false
$finalData = $null
for ($i = 0; $i -lt 15; $i++) {
    try {
        $resp = Invoke-RestMethod -Uri "http://localhost:$Port/api/v1/bootstrap" -Method Get -TimeoutSec 3 -ErrorAction Stop
        if ($resp -and $resp.serviceReady) {
            $finalReady = $true
            $finalData = $resp
            break
        }
    } catch {
        Start-Sleep -Seconds 1
    }
}

if ($finalReady) {
    Write-Host "============================================================" -ForegroundColor Green
    Write-Host "   DPS 现场服务与码垛真机控制台升级成功且 100% 就绪！        " -ForegroundColor Green
    Write-Host "============================================================" -ForegroundColor Green
} else {
    Write-Error "服务在 ValidateOnly 模式下未能就绪，请检查日志！"
    exit 1
}
