#requires -Version 5.1
<#
.SYNOPSIS
    退出 DPS 工业触控一体机全屏保护外壳与浏览器
#>
Set-StrictMode -Version Latest
$ErrorActionPreference = "SilentlyContinue"

Write-Host "正在安全退出 DPS 触控屏全屏体验与守护进程..." -ForegroundColor Cyan

# 1. 深度扫描并优先精准终止带有 DPS Kiosk 目录的浏览器主进程与子进程树
$programData = [Environment]::GetFolderPath([Environment+SpecialFolder]::CommonApplicationData)
$kioskPath = Join-Path $programData "Domec\DPS\Kiosk"

Get-CimInstance Win32_Process -ErrorAction SilentlyContinue | Where-Object {
    $_.CommandLine -and ($_.CommandLine -like "*$kioskPath*" -or $_.CommandLine -like "*EdgeProfile*")
} | ForEach-Object {
    Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue
}

# 2. 终止 Kiosk 守护启动器
Stop-Process -Name "Domec.DPS.KioskLauncher" -Force -ErrorAction SilentlyContinue

# 3. 针对工业专用一体机做通用触控前台浏览器兜底
Stop-Process -Name "msedge", "chrome", "brave", "firefox" -Force -ErrorAction SilentlyContinue

Write-Host "✓ 触控全屏已安全退出。后台生产服务（Domec DPS Server）继续保持正常运行。" -ForegroundColor Green
Start-Sleep -Seconds 2
