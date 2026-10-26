#requires -Version 5.1
<#
.SYNOPSIS
    退出 DPS 工业触控一体机全屏保护外壳与浏览器
#>
Set-StrictMode -Version Latest
$ErrorActionPreference = "SilentlyContinue"

Write-Host "正在退出 DPS 触控屏全屏体验与守护进程..." -ForegroundColor Cyan
Stop-Process -Name "Domec.DPS.KioskLauncher" -Force -ErrorAction SilentlyContinue
Stop-Process -Name "msedge", "chrome", "brave", "firefox" -Force -ErrorAction SilentlyContinue
Write-Host "退出完成。后台生产服务（Domec DPS Server）继续保持正常运行。" -ForegroundColor Green
Start-Sleep -Seconds 2
