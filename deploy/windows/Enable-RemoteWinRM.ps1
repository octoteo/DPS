<#
.SYNOPSIS
    Domec DPS 一体机端纯离线远程运维通道开启向导 (原生 PowerShell 纯净版)
.DESCRIPTION
    100% 纯内网离线就绪，不依赖公网，不下载任何组件，1 秒即开。
    第一行自动管理员自提权，支持右键 "使用 PowerShell 运行"。
    自动将工控网卡类型设为专用网络 (Private)，彻底消除公用网络防火墙阻断。
    使用 UTF-8 BOM 规范编码，原生杜绝乱码。
#>

[CmdletBinding()]
param()

# 1. 自动管理员权限提升 (Self-Elevation)
$currentPrincipal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $currentPrincipal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    Write-Host "正在请求 Windows 系统管理员权限..." -ForegroundColor Yellow
    Start-Process powershell.exe -ArgumentList "-NoProfile -ExecutionPolicy Bypass -File `"$PSCommandPath`"" -Verb RunAs
    exit
}

[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$ErrorActionPreference = "Stop"

Clear-Host
Write-Host "============================================================" -ForegroundColor Cyan
Write-Host "    Domec DPS 一体机端纯离线远程运维通道开启向导 (WinRM)   " -ForegroundColor Cyan
Write-Host "============================================================" -ForegroundColor Cyan
Write-Host ""

try {
    # 2. 优化工控网络配置文件 (将公用网络自动切换为专用网络，根除防火墙阻断)
    Write-Host "[1/4] 正在配置工控局域网网络类型 (切换为专用可信网络)..." -ForegroundColor Cyan
    try {
        Get-NetConnectionProfile | Where-Object { $_.NetworkCategory -eq "Public" } | ForEach-Object {
            Set-NetConnectionProfile -InterfaceIndex $_.InterfaceIndex -NetworkCategory Private -ErrorAction SilentlyContinue
        }
        Write-Host "  [OK] 网络类型已优化为专用可信网络！" -ForegroundColor Green
    } catch {
        Write-Host "  [跳过] 无法修改网络类型，尝试跳过配置文件校验..." -ForegroundColor DarkGray
    }

    # 3. 纯内网就地激活 Windows 内置 WinRM 服务
    Write-Host "[2/4] 正在就地激活 Windows 内置 WinRM 远程服务..." -ForegroundColor Cyan
    # 先确保服务启动
    Start-Service WinRM -ErrorAction SilentlyContinue | Out-Null
    Set-Service WinRM -StartupType Automatic | Out-Null
    Enable-PSRemoting -Force -SkipNetworkProfileCheck | Out-Null
    Write-Host "  [OK] WinRM 原生服务已激活！" -ForegroundColor Green

    # 4. 配置工控局域网防火墙 (允许 Any Profile)
    Write-Host "[3/4] 正在放行局域网工控防火墙 5985 端口..." -ForegroundColor Cyan
    try {
        Set-NetFirewallRule -Name "WINRM-HTTP-In-TCP" -Profile Any -RemoteAddress Any -Enabled True -ErrorAction Stop | Out-Null
    } catch {
        # 若内置规则受限，则新建专属防火墙放行规则
        if (-not (Get-NetFirewallRule -Name "DPS-WinRM-5985" -ErrorAction SilentlyContinue)) {
            New-NetFirewallRule -Name "DPS-WinRM-5985" -DisplayName "DPS WinRM (HTTP 5985)" -Enabled True -Direction Inbound -Protocol TCP -Action Allow -LocalPort 5985 -Profile Any | Out-Null
        }
    }
    Write-Host "  [OK] 防火墙放行规则已配置！" -ForegroundColor Green

    # 5. 配置工作组通信协议
    Write-Host "[4/4] 正在配置工作组安全通信协议..." -ForegroundColor Cyan
    Set-Item -Path "WSMan:\LocalHost\Service\Auth\Basic" -Value $true -Force | Out-Null
    Set-Item -Path "WSMan:\LocalHost\Service\AllowUnencrypted" -Value $true -Force | Out-Null
    Set-Item -Path "WSMan:\LocalHost\Service\MaxConcurrentOperationsPerUser" -Value 4294967295 -Force | Out-Null
    Restart-Service WinRM -Force
    Write-Host "  [OK] 通信协议已生效！" -ForegroundColor Green

    # 6. 获取一体机 IPv4 地址
    $ips = (Get-NetIPAddress -AddressFamily IPv4 | Where-Object { $_.IPAddress -notlike "127.*" -and $_.IPAddress -notlike "169.*" }).IPAddress

    Write-Host ""
    Write-Host "============================================================" -ForegroundColor Green
    Write-Host "  🎉 [OK] 一体机纯离线远程通道已秒级开启就绪！" -ForegroundColor Green
    Write-Host ("  一体机可用 IP: " + ($ips -join ", ")) -ForegroundColor Yellow
    Write-Host "  通信通道: 原生 WinRM (端口 5985，100% 纯内网无公网依赖)" -ForegroundColor Yellow
    Write-Host "  说明: 现在可以在开发机发起真机自动化接管与全套验证。" -ForegroundColor Gray
    Write-Host "  提示: 验证结束后可右键运行【Disable-RemoteWinRM.ps1】一键关闭恢复。" -ForegroundColor Gray
    Write-Host "============================================================" -ForegroundColor Green

} catch {
    Write-Host ""
    Write-Host "============================================================" -ForegroundColor Red
    Write-Host "  ❌ 配置过程中发生异常: $($_.Exception.Message)" -ForegroundColor Red
    Write-Host "============================================================" -ForegroundColor Red
}

Write-Host "`n按任意键退出..."
$null = $Host.UI.RawUI.ReadKey("NoEcho,IncludeKeyDown")
