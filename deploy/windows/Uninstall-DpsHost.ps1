#requires -Version 5.1
<#
.SYNOPSIS
    DPS 工业触控一体机一键安全卸载与清理脚本。

.DESCRIPTION
    本脚本安全卸载已部署的 DPS 一体机系统：
      1. 停止并删除 Windows 后台服务 "Domec DPS Server"；
      2. 终止 KioskLauncher 守护进程；
      3. 清理开机自启动快捷方式；
      4. 清理 InstallRoot\current 程序文件；
      5. 安全归档与处理 DataRoot（默认保留生产数据库或做冷备份）。

.PARAMETER InstallRoot
    DPS 程序根目录。默认为 "$env:ProgramFiles\Domec\DPS"。

.PARAMETER DataRoot
    DPS 数据根目录。默认为 "$env:ProgramData\Domec\DPS"。

.PARAMETER PurgeAllData
    若显式指定，将在备份后彻底清除 DataRoot 中的数据库与配置（高风险慎用）。
#>

[CmdletBinding(SupportsShouldProcess = $true)]
param(
    [string]$InstallRoot = (Join-Path $env:ProgramFiles "Domec\DPS"),
    [string]$DataRoot = (Join-Path $env:ProgramData "Domec\DPS"),
    [switch]$PurgeAllData
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

function Write-HostColor {
    param([string]$Text, [ConsoleColor]$Color = [ConsoleColor]::White)
    Write-Host $Text -ForegroundColor $Color
}

function Assert-Administrator {
    $currentPrincipal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
    if (-not $currentPrincipal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
        throw "【权限阻断】请以 Administrator 管理员身份运行本卸载脚本！"
    }
}

try {
    Write-HostColor "============================================================" Yellow
    Write-HostColor "           Domec DPS 工业一体机卸载与环境清理向导           " Yellow
    Write-HostColor "============================================================" Yellow

    Assert-Administrator
    Write-HostColor "  ✓ 已获得 Windows 系统管理员权限" Green

    $serviceName = "Domec DPS Server"

    # 1. 停止并注销 Windows 服务
    Write-Host "正在检查后台服务 $serviceName..."
    $service = Get-Service -Name $serviceName -ErrorAction SilentlyContinue
    if ($service) {
        if ($service.Status -eq 'Running') {
            Write-Host "  正在停止后台服务..."
            Stop-Service -Name $serviceName -Force -ErrorAction SilentlyContinue
            Start-Sleep -Seconds 2
        }
        Write-Host "  正在删除 Windows 服务注册..."
        & sc.exe delete "$serviceName" | Out-Null
        Write-HostColor "  ✓ 后台服务 $serviceName 已成功停止并删除" Green
    } else {
        Write-Host "  未发现运行中的 $serviceName 服务。"
    }

    # 2. 终止残留进程
    Write-Host "正在检查运行中的后台与 Kiosk 进程..."
    Get-Process -Name "Domec.DPS.Server" -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
    Get-Process -Name "Domec.DPS.KioskLauncher" -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue

    # 3. 移除开机自启动项
    $commonStartup = [Environment]::GetFolderPath([Environment+SpecialFolder]::CommonStartup)
    $shortcutPath = Join-Path $commonStartup "DPS-KioskLauncher.lnk"
    if (Test-Path $shortcutPath) {
        Remove-Item -Path $shortcutPath -Force -ErrorAction SilentlyContinue
        Write-HostColor "  ✓ 已删除开机自启动快捷方式" Green
    }

    # 4. 清理程序目录
    $currentInstallDir = Join-Path $InstallRoot "current"
    if (Test-Path $currentInstallDir) {
        Write-Host "正在清理程序文件: $currentInstallDir..."
        Remove-Item -Path $currentInstallDir -Recurse -Force -ErrorAction SilentlyContinue
        Write-HostColor "  ✓ 程序文件已安全移除" Green
    }

    # 5. 安全处理数据目录
    if (Test-Path $DataRoot) {
        $timestamp = (Get-Date).ToString("yyyyMMdd-HHmmss")
        $backupDir = Join-Path (Split-Path -Parent $DataRoot) "DPS-Backup-Uninstall-$timestamp"
        Write-Host "正在为数据目录创建离线安全备份: $backupDir..."
        Copy-Item -Path $DataRoot -Destination $backupDir -Recurse -Force
        Write-HostColor "  ✓ 生产数据已自动归档至: $backupDir" Green

        if ($PurgeAllData) {
            Write-HostColor "  ⚠ 正在清除数据目录 $DataRoot..." Red
            Remove-Item -Path $DataRoot -Recurse -Force -ErrorAction SilentlyContinue
            Write-HostColor "  ✓ 数据目录已清空" Yellow
        } else {
            Write-HostColor "  ✓ 生产数据目录保留未删: $DataRoot (如需彻底清除请使用 -PurgeAllData)" Cyan
        }
    }

    Write-Host ""
    Write-HostColor "============================================================" Green
    Write-HostColor "           ★ DPS 工业一体机卸载与清理完成！                 " Green
    Write-HostColor "============================================================" Green
} catch {
    Write-Host ""
    Write-HostColor "【卸载中断】发生错误: $($_.Exception.Message)" Red
    exit 1
}
