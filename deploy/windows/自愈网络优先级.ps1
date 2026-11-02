#requires -Version 5.1
<#
.SYNOPSIS
    一键自愈工控双网卡网络优先级（恢复公网 WiFi / VPN 优先）
.DESCRIPTION
    面向车间现场实施工程师与操作员的极简自愈工具。
    自动将 WiFi 跃点锁定为高优先级 (10)，车间有线工控网卡锁定为低优先级 (80)，
    彻底根治车间有线内网抢占公网出口导致的 VPN 掉线、代理假死与断网问题。
#>
[CmdletBinding()]
param()

# 原生系统管理员自提权
$currentIdentity = [Security.Principal.WindowsIdentity]::GetCurrent()
$principal = [Security.Principal.WindowsPrincipal]$currentIdentity
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    Write-Host "检测到需要 Windows 系统管理员权限，正在唤起 UAC 自提权..." -ForegroundColor Yellow
    Start-Process powershell.exe -Verb RunAs -ArgumentList "-NoProfile -ExecutionPolicy Bypass -File `"$PSCommandPath`""
    exit 0
}

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Definition
$modulePath = Join-Path $scriptDir "modules\Dps.Network.psm1"

if (Test-Path $modulePath) {
    Import-Module $modulePath -Force -DisableNameChecking
} else {
    Write-Host "错误: 未找到 Dps.Network.psm1 核心模块！" -ForegroundColor Red
    pause
    exit 1
}

Write-Host "正在诊断当前网络拓扑与网卡跃点..." -ForegroundColor Cyan
Get-DpsNetworkStatus

Write-Host ""
Write-Host "正在执行网络优先级一键自愈..." -ForegroundColor Cyan
$res = Repair-DpsNetworkPriority -WifiMetric 10 -EthernetMetric 80

if ($res.Success) {
    Write-Host ""
    Write-Host "============================================================" -ForegroundColor Green
    Write-Host "  [OK] 网络优先级自愈成功！" -ForegroundColor Green
    Write-Host "  公网 WiFi 已恢复为绝对主出口 (Metric: 10)" -ForegroundColor Green
    Write-Host "  车间有线网卡已降级为内网从出口 (Metric: 80)" -ForegroundColor Green
    Write-Host "  VPN / 代理通道与车间设备通信均已稳定就绪。" -ForegroundColor Green
    Write-Host "============================================================" -ForegroundColor Green
} else {
    Write-Host "自愈执行失败: $($res.Error)" -ForegroundColor Red
}

Write-Host ""
Write-Host "按任意键退出..." -ForegroundColor Gray
$null = $Host.UI.RawUI.ReadKey("NoEcho,IncludeKeyDown")