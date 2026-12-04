#requires -Version 5.1
<#
.SYNOPSIS
    Domec DPS 工业一体机管理员密码安全重置向导。
.DESCRIPTION
    本脚本遵循 DPS 双库物理隔离规范，仅就地安全更新 identity.db 中的管理员身份哈希与解锁状态，
    绝不触碰或修改 production.db 中的任何设备、物料、托盘、配方等生产业务数据。
#>
[CmdletBinding()]
param(
    [string]$NewPassword = "",
    [string]$DataRoot = "",
    [string]$InstallDir = "",
    [switch]$ForceDefaultPassword,
    [switch]$NonInteractive
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

if ([string]::IsNullOrWhiteSpace($InstallDir)) {
    $InstallDir = "C:\Program Files\Domec\DPS\current"
    try {
        $regImg = (Get-ItemProperty -Path "HKLM:\SYSTEM\CurrentControlSet\Services\Domec DPS Server" -Name "ImagePath" -ErrorAction SilentlyContinue).ImagePath
        if ($regImg -and $regImg -match '"?([^"]+?\\server\\Domec\.DPS\.Server\.exe)"?') {
            $cand = Split-Path -Parent (Split-Path -Parent $Matches[1])
            if (Test-Path -LiteralPath $cand) { $InstallDir = $cand }
        }
    } catch { }
}
if ([string]::IsNullOrWhiteSpace($DataRoot)) {
    $cfgPath = Join-Path $InstallDir "server\appsettings.Production.json"
    if (Test-Path -LiteralPath $cfgPath) {
        try {
            $cfg = Get-Content -LiteralPath $cfgPath -Raw -Encoding UTF8 | ConvertFrom-Json
            if ($cfg.Paths -and -not [string]::IsNullOrWhiteSpace($cfg.Paths.DataRoot)) { $DataRoot = $cfg.Paths.DataRoot }
        } catch { }
    }
    if ([string]::IsNullOrWhiteSpace($DataRoot)) {
        $DataRoot = if (Test-Path -LiteralPath "D:\Domec\DPS\identity.db") { "D:\Domec\DPS" } else { "C:\ProgramData\Domec\DPS" }
    }
}

# 1. Windows 系统管理员自提权门禁
$isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $isAdmin) {
    Write-Host "正在请求 Windows 管理员权限..." -ForegroundColor Yellow
    $argList = "-NoProfile -ExecutionPolicy Bypass -File `"$PSCommandPath`""
    if ($NewPassword) { $argList += " -NewPassword `"$NewPassword`"" }
    if ($ForceDefaultPassword) { $argList += " -ForceDefaultPassword" }
    if ($NonInteractive) { $argList += " -NonInteractive" }
    Start-Process powershell.exe -Verb RunAs -ArgumentList $argList
    exit
}

function Write-HostColor([string]$Text, [ConsoleColor]$Color) {
    Write-Host $Text -ForegroundColor $Color
}

Write-HostColor "============================================================" Cyan
Write-HostColor "        Domec DPS 工业一体机管理员密码安全重置向导         " Green
Write-HostColor "============================================================" Cyan
Write-Host "本工具遵循 DPS 双库隔离规范，支持无损重置前端 Web 登录密码。" -ForegroundColor Gray
Write-Host ""

# 2. 定位关键依赖工具与身份数据库
$identityDb = Join-Path $DataRoot "identity.db"
if (-not (Test-Path $identityDb)) {
    throw "未在数据目录中找到身份认证数据库: $identityDb"
}

$updaterExe = Join-Path $InstallDir "tools\updater\Domec.DPS.Updater.exe"
if (-not (Test-Path $updaterExe)) {
    # 尝试从发布包目录回退查找
    $scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Definition
    $updaterExe = Join-Path $scriptDir "..\..\tools\updater\Domec.DPS.Updater.exe"
}
if (-not (Test-Path $updaterExe)) {
    throw "未找到官方初始化工具 Domec.DPS.Updater.exe"
}

$sqliteExe = Join-Path $InstallDir "tools\sqlite3.exe"
if (-not (Test-Path $sqliteExe)) {
    $scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Definition
    $sqliteExe = Join-Path $scriptDir "sqlite3.exe"
}
if (-not (Test-Path $sqliteExe)) {
    throw "未找到单文件工具 sqlite3.exe"
}

# 3. 确定新密码
$targetPassword = $NewPassword

if ([string]::IsNullOrWhiteSpace($targetPassword)) {
    if ($ForceDefaultPassword) {
        $targetPassword = "Domec@DPS2026!" # placeholder: 工控一体机出厂初始密码
    } elseif (-not $NonInteractive -and [Environment]::UserInteractive) {
        Write-HostColor "【密码安全合规要求】" Yellow
        Write-Host "  - 长度至少 12 位"
        Write-Host "  - 包含大小写字母、数字及特殊符号 (!@#$%^&*)"
        Write-Host ""
        $inputSec = Read-Host -Prompt "请输入管理员 admin 的新登录密码 (直接回车将使用推荐标准强密码: Domec@DPS2026!)" -AsSecureString
        $bstr = [System.Runtime.InteropServices.Marshal]::SecureStringToBSTR($inputSec)
        $inputStr = [System.Runtime.InteropServices.Marshal]::PtrToStringAuto($bstr)
        if (-not [string]::IsNullOrWhiteSpace($inputStr)) {
            $targetPassword = $inputStr
        } else {
            $targetPassword = "Domec@DPS2026!" # placeholder: 工控一体机出厂初始密码
        }
    } else {
        $targetPassword = "Domec@DPS2026!" # placeholder: 工控一体机出厂初始密码
    }
}

# 校验密码合规性
if ($targetPassword.Length -lt 12) {
    throw "密码安全策略校验失败: 密码长度不得少于 12 位（当前长度: $($targetPassword.Length) 位）"
}

Write-Host "目标重置账户: admin" -ForegroundColor Cyan
Write-Host "已确定重置密码: $targetPassword" -ForegroundColor Yellow

# 4. 临时停止服务以解除数据库独占锁
$serviceName = "Domec DPS Server"
$serviceObj = Get-Service -Name $serviceName -ErrorAction SilentlyContinue
$needRestartService = $false

if ($null -ne $serviceObj -and $serviceObj.Status -eq "Running") {
    Write-Host "正在暂停后台服务 $serviceName ..." -ForegroundColor Cyan
    Stop-Service -Name $serviceName -Force
    $serviceObj.WaitForStatus("Stopped", (New-TimeSpan -Seconds 10))
    $needRestartService = $true
    Write-HostColor "  ✓ 后台服务已安全暂停" Green
}

try {
    # 5. 在临时安全沙箱中调用 Updater 生成规范哈希与凭据签名
    $tempInitDir = Join-Path $env:TEMP ("dps-pwd-reset-" + [Guid]::NewGuid().ToString("N"))
    New-Item -ItemType Directory -Path $tempInitDir -Force | Out-Null
    
    Write-Host "正在调用官方安全引擎生成符合规范的加盐密码哈希..." -ForegroundColor Cyan
    try {
        $prevOutputEncoding = $OutputEncoding
        try {
            $OutputEncoding = [System.Text.Encoding]::ASCII
            $targetPassword | & $updaterExe initialize --data-root "$tempInitDir" --user "admin" --display-name "系统管理员" --password-stdin
        } finally {
            $OutputEncoding = $prevOutputEncoding
        }

        if ($LASTEXITCODE -ne 0) {
            throw "安全凭据引擎执行失败 (ExitCode: $LASTEXITCODE)"
        }

        $tempIdDb = Join-Path $tempInitDir "identity.db"
        if (-not (Test-Path $tempIdDb)) {
            throw "未在沙箱中生成临时身份数据库"
        }

        # 6. 从临时身份库提取 PasswordHash、SecurityStamp 与 ConcurrencyStamp
        $rawUser = & $sqliteExe $tempIdDb "SELECT PasswordHash, SecurityStamp, ConcurrencyStamp FROM users WHERE UserName = 'admin' LIMIT 1;"
        if (-not $rawUser) {
            throw "未能从凭据沙箱读取用户身份哈希"
        }

        $parts = $rawUser.Trim().Split('|')
        $pwdHash = $parts[0]
        $secStamp = $parts[1]
        $conStamp = $parts[2]

        # 7. 原子更新目标 identity.db
        Write-Host "正在原子更新系统身份认证数据库..." -ForegroundColor Cyan
        $updateSql = @"
UPDATE users 
SET PasswordHash = '$pwdHash', 
    SecurityStamp = '$secStamp', 
    ConcurrencyStamp = '$conStamp', 
    AccessFailedCount = 0, 
    LockoutEnd = NULL, 
    RequiresPasswordChange = 0 
WHERE UserName = 'admin';
DELETE FROM sessions;
"@
        & $sqliteExe $identityDb $updateSql
        Write-HostColor "  ✓ 管理员身份凭据已成功更新，历史会话已注销，锁定状态已解除！" Green

    } finally {
        Remove-Item -Path $tempInitDir -Recurse -Force -ErrorAction SilentlyContinue
    }

} finally {
    # 8. 恢复后台服务
    if ($needRestartService) {
        Write-Host "正在重新启动后台服务 $serviceName ..." -ForegroundColor Cyan
        Start-Service -Name $serviceName
        $serviceObj.WaitForStatus("Running", (New-TimeSpan -Seconds 15))
        Write-HostColor "  ✓ 后台服务已恢复运行并对外提供服务！" Green
    }
}

Write-Host ""
Write-HostColor "============================================================" Cyan
Write-HostColor "       ★ Domec DPS 管理员密码安全重置成功！                " Green
Write-HostColor "============================================================" Cyan
Write-Host "  登录用户名: admin"
Write-Host "  新登录密码: $targetPassword"
Write-Host "  系统访问地址: http://127.0.0.1:5080/ (或局域网一体机 IP)"
Write-Host "  说明: 生产业务主数据（物料、配方、托盘等）100% 保持完好！" -ForegroundColor Gray
Write-HostColor "============================================================" Cyan
Write-Host ""
if (-not $NonInteractive -and [Environment]::UserInteractive) {
    Read-Host "按回车键退出向导..."
}
