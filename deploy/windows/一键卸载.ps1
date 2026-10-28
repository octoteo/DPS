#requires -Version 5.1
<#
.SYNOPSIS
    Domec DPS 工业一体机一键安全卸载入口脚本 (PowerShell 原生支持)
.DESCRIPTION
    自动检查并申请管理员权限，安全注销 Windows 守护服务、关闭残余前后台进程、清理快捷方式并合规归档生产数据。
#>
[CmdletBinding()]
param(
    [string]$InstallRoot = (Join-Path $env:ProgramFiles "Domec\DPS"),
    [string]$DataRoot = (Join-Path $env:ProgramData "Domec\DPS"),
    [switch]$PurgeAllData
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

# 1. 检查并自动提升管理员权限 (UAC)
$currentPrincipal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $currentPrincipal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    Write-Host "正在申请 Windows 系统管理员权限，请在弹窗中选择“是”..." -ForegroundColor Yellow
    $argList = "-NoProfile -ExecutionPolicy Bypass -File `"$PSCommandPath`""
    if ($PurgeAllData) { $argList += " -PurgeAllData" }
    $workDir = Split-Path -Parent $PSCommandPath
    Start-Process -FilePath "powershell.exe" -ArgumentList $argList -WorkingDirectory $workDir -Verb RunAs
    exit
}

# 2. 定位卸载核心脚本 Uninstall-DpsHost.ps1
$scriptDir = if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Definition }
$uninstallScript = Join-Path $scriptDir "deploy\windows\Uninstall-DpsHost.ps1"
if (-not (Test-Path $uninstallScript)) {
    $uninstallScript = Join-Path $scriptDir "Uninstall-DpsHost.ps1"
}
if (-not (Test-Path $uninstallScript)) {
    Write-Error "【错误】未找到 Uninstall-DpsHost.ps1 卸载脚本！请确保发布包目录结构完整。"
    Read-Host "按回车键退出..."
    exit 1
}

# 3. 执行卸载
Write-Host "============================================================" -ForegroundColor Yellow
Write-Host "           Domec DPS 工业一体机一键卸载向导                 " -ForegroundColor Yellow
Write-Host "============================================================" -ForegroundColor Yellow
Write-Host "卸载入口: $uninstallScript"
Write-Host ""

$splat = @{
    InstallRoot = $InstallRoot
    DataRoot = $DataRoot
}
if ($PurgeAllData) { $splat['PurgeAllData'] = $true }

try {
    & $uninstallScript @splat
} catch {
    Write-Host ""
    Write-Host "【卸载异常中断】$($_.Exception.Message)" -ForegroundColor Red
    Read-Host "按回车键退出..."
    exit 1
}

if ($LASTEXITCODE -and $LASTEXITCODE -ne 0) {
    Write-Host ""
    Write-Host "【卸载中断】退出码: $LASTEXITCODE" -ForegroundColor Red
    Read-Host "按回车键退出..."
    exit $LASTEXITCODE
}

Write-Host ""
Write-Host "============================================================" -ForegroundColor Green
Write-Host "卸载脚本执行圆满结束，请按回车键退出窗口..." -ForegroundColor Green
Write-Host "============================================================" -ForegroundColor Green
Read-Host
