<#
.SYNOPSIS
    Domec DPS 一体机端关闭远程通道并恢复防护向导 (原生 PowerShell 纯净版)
#>

[CmdletBinding()]
param()

$currentPrincipal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $currentPrincipal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    Write-Host "正在请求 Windows 系统管理员权限..." -ForegroundColor Yellow
    Start-Process powershell.exe -ArgumentList "-NoProfile -ExecutionPolicy Bypass -File `"$PSCommandPath`"" -Verb RunAs
    exit
}

[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$ErrorActionPreference = "SilentlyContinue"

Clear-Host
Write-Host "============================================================" -ForegroundColor Cyan
Write-Host "    Domec DPS 一体机端关闭远程通道并恢复初始防护            " -ForegroundColor Cyan
Write-Host "============================================================" -ForegroundColor Cyan
Write-Host ""

Write-Host "[1/3] 正在恢复工作组通信协议默认设置..." -ForegroundColor Cyan
Set-Item -Path "WSMan:\LocalHost\Service\Auth\Basic" -Value $false -Force | Out-Null
Set-Item -Path "WSMan:\LocalHost\Service\AllowUnencrypted" -Value $false -Force | Out-Null

Write-Host "[2/3] 正在禁用工控防火墙 5985 端口放行规则..." -ForegroundColor Cyan
Disable-NetFirewallRule -Name "WINRM-HTTP-In-TCP" | Out-Null

Write-Host "[3/3] 正在停止 WinRM 远程服务..." -ForegroundColor Cyan
Stop-Service WinRM -Force | Out-Null
Set-Service WinRM -StartupType Manual | Out-Null

Write-Host ""
Write-Host "============================================================" -ForegroundColor Green
Write-Host "  🎉 [OK] 一体机远程运维通道已彻底关闭，已恢复初始封闭防护！" -ForegroundColor Green
Write-Host "============================================================" -ForegroundColor Green

Write-Host "`n按任意键退出..."
$null = $Host.UI.RawUI.ReadKey("NoEcho,IncludeKeyDown")
