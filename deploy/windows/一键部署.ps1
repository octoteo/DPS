#requires -Version 5.1
<#
.SYNOPSIS
    Domec DPS 工业一体机一键智能部署入口脚本 (全新部署 / 平滑升级 自适应支持)
.DESCRIPTION
    自动检查并申请管理员权限，定位并调用 Install-DpsHost.ps1 完成全自动一键部署。
    支持全新一体机全套初始化，亦支持既有老版本一体机自动备份与无损增量升级（100%保留现有业务数据）。
    支持直接在 PowerShell 终端中执行或右键“使用 PowerShell 运行”。
#>
[CmdletBinding()]
param(
    [string]$InstallRoot = (Join-Path $env:ProgramFiles "Domec\DPS"),
    [string]$DataRoot = (Join-Path $env:ProgramData "Domec\DPS"),
    [int]$Port = 5180,
    [string]$AdminUser = "admin",
    [string]$AdminDisplayName = "系统管理员",
    [string]$AdminPassword = "",
    [switch]$SkipKioskAutoStart,
    [switch]$NoLaunchBrowser
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

# 1. 检查并自动提升管理员权限 (UAC)
$currentPrincipal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $currentPrincipal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    Write-Host "正在申请 Windows 系统管理员权限，请在弹窗中选择“是”..." -ForegroundColor Yellow
    $argList = "-NoProfile -ExecutionPolicy Bypass -File `"$PSCommandPath`""
    if ($PSBoundParameters.Count -gt 0) {
        foreach ($key in $PSBoundParameters.Keys) {
            $val = $PSBoundParameters[$key]
            if ($val -is [System.Management.Automation.SwitchParameter]) {
                if ($val.IsPresent) { $argList += " -$key" }
            } else {
                $argList += " -$key `"$val`""
            }
        }
    }
    $workDir = Split-Path -Parent $PSCommandPath
    Start-Process -FilePath "powershell.exe" -ArgumentList $argList -WorkingDirectory $workDir -Verb RunAs
    exit
}

# 2. 定位部署核心脚本 Install-DpsHost.ps1
$scriptDir = if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Definition }
$installScript = Join-Path $scriptDir "deploy\windows\Install-DpsHost.ps1"
if (-not (Test-Path $installScript)) {
    $installScript = Join-Path $scriptDir "Install-DpsHost.ps1"
}
if (-not (Test-Path $installScript)) {
    Write-Error "【错误】未找到 Install-DpsHost.ps1 部署脚本！请确保发布包目录结构完整。"
    Read-Host "按回车键退出..."
    exit 1
}

# 3. 执行部署向导
Write-Host "============================================================" -ForegroundColor Cyan
Write-Host "           Domec DPS 工业一体机一键智能部署                 " -ForegroundColor Green
Write-Host "============================================================" -ForegroundColor Cyan
Write-Host "部署入口: $installScript"
Write-Host ""

$splat = @{
    InstallRoot = $InstallRoot
    DataRoot = $DataRoot
    Port = $Port
    AdminUser = $AdminUser
    AdminDisplayName = $AdminDisplayName
}
if ($AdminPassword) { $splat['AdminPassword'] = $AdminPassword }
if ($SkipKioskAutoStart) { $splat['SkipKioskAutoStart'] = $true }
if ($NoLaunchBrowser) { $splat['NoLaunchBrowser'] = $true }

# 探测并显式指定发布包根目录 (避免跨两级目录时找不到 server/tools)
$packageSource = $scriptDir
if (-not ((Test-Path (Join-Path $packageSource "server")) -and (Test-Path (Join-Path $packageSource "tools\updater")))) {
    $parent = Split-Path -Parent $scriptDir
    if ((Test-Path (Join-Path $parent "server")) -and (Test-Path (Join-Path $parent "tools\updater"))) {
        $packageSource = $parent
    } else {
        $grandParent = if ($parent) { Split-Path -Parent $parent } else { $null }
        if ($grandParent -and (Test-Path (Join-Path $grandParent "server")) -and (Test-Path (Join-Path $grandParent "tools\updater"))) {
            $packageSource = $grandParent
        }
    }
}
if ((Test-Path (Join-Path $packageSource "server")) -and (Test-Path (Join-Path $packageSource "tools\updater"))) {
    $splat['PackageSource'] = $packageSource
}

try {
    & $installScript @splat
} catch {
    Write-Host ""
    Write-Host "【部署异常中断】$($_.Exception.Message)" -ForegroundColor Red
    Read-Host "按回车键退出..."
    exit 1
}

if ($LASTEXITCODE -and $LASTEXITCODE -ne 0) {
    Write-Host ""
    Write-Host "【部署中断】退出码: $LASTEXITCODE" -ForegroundColor Red
    Read-Host "按回车键退出..."
    exit $LASTEXITCODE
}

Write-Host ""
Write-Host "============================================================" -ForegroundColor Green
Write-Host "部署脚本执行圆满结束，请按回车键退出窗口..." -ForegroundColor Green
Write-Host "============================================================" -ForegroundColor Green
Read-Host
