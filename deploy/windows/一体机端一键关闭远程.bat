@echo off
setlocal enabledelayedexpansion

:: ============================================================
:: Domec DPS 一体机远程接管通道一键关闭向导
:: ============================================================

title Domec DPS 一体机关闭远程接管

net session >nul 2>&1
if %errorlevel% neq 0 (
    echo [INFO] 正在请求 Windows 系统管理员权限...
    powershell.exe -NoProfile -Command "Start-Process -FilePath '%~f0' -Verb RunAs"
    exit /b
)

echo ============================================================
echo           Domec DPS 一体机端一键关闭远程通道
echo ============================================================
echo.

powershell.exe -NoProfile -ExecutionPolicy Bypass -Command ^
    "$ErrorActionPreference = 'SilentlyContinue';" ^
    "Write-Host '[1/3] 正在恢复工作组安全协议默认设置...' -ForegroundColor Cyan;" ^
    "Set-Item -Path 'WSMan:\LocalHost\Service\Auth\Basic' -Value $false -Force | Out-Null;" ^
    "Set-Item -Path 'WSMan:\LocalHost\Service\AllowUnencrypted' -Value $false -Force | Out-Null;" ^
    "Write-Host '[2/3] 正在停用 WinRM 防火墙放行规则...' -ForegroundColor Cyan;" ^
    "Disable-NetFirewallRule -Name 'WINRM-HTTP-In-TCP' | Out-Null;" ^
    "Write-Host '[3/3] 正在停止 WinRM 远程管理服务...' -ForegroundColor Cyan;" ^
    "Stop-Service WinRM -Force | Out-Null;" ^
    "Set-Service WinRM -StartupType Manual | Out-Null;" ^
    "Write-Host '';" ^
    "Write-Host '============================================================' -ForegroundColor Green;" ^
    "Write-Host '  [OK] 一体机远程通道已彻底关闭并恢复初始防护状态！' -ForegroundColor Green;" ^
    "Write-Host '============================================================' -ForegroundColor Green;"

echo.
pause
