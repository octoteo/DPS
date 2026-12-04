#requires -Version 5.1
<#
.SYNOPSIS
    同步已验证的核心业务主数据（物料、托盘、配方、设备配置点表、工位标定、系统字典）至一体机运行环境。
.DESCRIPTION
    本脚本安全地从工程源码库中提取经过全链路验证的业务主数据，并在导入前为现有生产数据库创建时间戳快照备份。
    导入过程会自动清空历史动态测试流水（报警日志、指令流水等），保留合规的管理员凭据与角色目录，
    确保现场一体机获得干净且完备的初始生产基线。
.PARAMETER DataRoot
    生产数据库存储目录，默认 C:\ProgramData\Domec\DPS。
.PARAMETER SourceDataRoot
    源主数据库存储目录，默认仓库 backend\src\Domec.DPS.Server\data。
#>
[CmdletBinding()]
param(
    [string]$DataRoot = "",
    [string]$SourceDataRoot = ""
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

if ([string]::IsNullOrWhiteSpace($DataRoot)) {
    $cfgPath = "C:\Program Files\Domec\DPS\current\server\appsettings.Production.json"
    if (Test-Path -LiteralPath $cfgPath) {
        try {
            $cfg = Get-Content -LiteralPath $cfgPath -Raw -Encoding UTF8 | ConvertFrom-Json
            if ($cfg.Paths -and -not [string]::IsNullOrWhiteSpace($cfg.Paths.DataRoot)) { $DataRoot = $cfg.Paths.DataRoot }
        } catch { }
    }
    if ([string]::IsNullOrWhiteSpace($DataRoot)) {
        $DataRoot = if (Test-Path -LiteralPath "D:\Domec\DPS\production.db") { "D:\Domec\DPS" } else { "C:\ProgramData\Domec\DPS" }
    }
}

function Write-HostColor([string]$Text, [ConsoleColor]$Color) {
    Write-Host $Text -ForegroundColor $Color
}

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Definition
$repoRoot = [System.IO.Path]::GetFullPath((Join-Path $scriptDir "..\.."))

if ([string]::IsNullOrWhiteSpace($SourceDataRoot)) {
    $SourceDataRoot = Join-Path $repoRoot "backend\src\Domec.DPS.Server\data"
}

$srcProdDb = Join-Path $SourceDataRoot "production.db"
$srcIdentDb = Join-Path $SourceDataRoot "identity.db"
$destProdDb = Join-Path $DataRoot "production.db"
$destIdentDb = Join-Path $DataRoot "identity.db"

if (-not (Test-Path $srcProdDb)) {
    throw "未找到源主数据库: $srcProdDb"
}
if (-not (Test-Path $destProdDb)) {
    throw "未找到目标生产数据库: $destProdDb，请先执行 Install-DpsHost.ps1 初始化环境。"
}

Write-HostColor "==========================================================" Cyan
Write-HostColor "        DPS 工业一体机主数据同步工具 (Master Data Sync)    " Cyan
Write-HostColor "==========================================================" Cyan
Write-Host "源数据库目录: $SourceDataRoot"
Write-Host "目标数据目录: $DataRoot"
Write-Host ""

# 1. 检查并停止后台服务与前台触控浏览器
$serviceName = "Domec DPS Server"
$service = Get-Service -Name $serviceName -ErrorAction SilentlyContinue
$needRestart = $false
if ($service -and $service.Status -eq "Running") {
    Write-Host "正在暂停后台服务 '$serviceName' 以确保数据库文件句柄释放..."
    Stop-Service -Name $serviceName -Force
    $needRestart = $true
    Start-Sleep -Seconds 1
}

# 深度清理关联的 Kiosk 浏览器孤儿进程，确保完全释放数据库句柄
$kioskPath = Join-Path $DataRoot "Kiosk"
Get-CimInstance Win32_Process -ErrorAction SilentlyContinue | Where-Object {
    $_.CommandLine -and ($_.CommandLine -like "*$kioskPath*" -or $_.CommandLine -like "*EdgeProfile*")
} | ForEach-Object {
    Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue
}

# 2. 合规合并 WAL 检查点
$sqliteCmd = Get-Command "sqlite3" -ErrorAction SilentlyContinue
if ($sqliteCmd) {
    & sqlite3 $destProdDb "PRAGMA wal_checkpoint(TRUNCATE);" 2>$null
}

try {
    # 3. 调用 Node.js 同步引擎完成无损主数据迁移与历史清理
    $syncScript = Join-Path $scriptDir "internal-sync-masterdata.mjs"
    $nodeCmd = Get-Command "node" -ErrorAction SilentlyContinue
    if (-not $nodeCmd) {
        throw "系统未检测到 Node.js 运行环境，无法执行数据同步。"
    }

    Write-Host "正在执行数据同步引擎..."
    & node $syncScript "$SourceDataRoot" "$DataRoot"
    if ($LASTEXITCODE -ne 0) {
        throw "主数据同步脚本执行异常，退出码: $LASTEXITCODE"
    }
    Write-HostColor "✓ 业务主数据与系统角色权限已安全同步！" Green
}
finally {
    if ($needRestart) {
        Write-Host "正在重新拉起后台服务 '$serviceName'..."
        Start-Service -Name $serviceName
        Start-Sleep -Seconds 2
        $ready = Get-Service -Name $serviceName
        Write-HostColor "✓ 后台服务已恢复运行 (Status: $($ready.Status))" Green
    }
}
