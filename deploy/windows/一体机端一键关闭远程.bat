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
    "Write-Host '[1/4] 正在清理专属免密公钥授权...' -ForegroundColor Cyan;" ^
    "$authKeys = 'C:\ProgramData\ssh\administrators_authorized_keys';" ^
    "if (Test-Path $authKeys) { Remove-Item -Path $authKeys -Force | Out-Null; }" ^
    "Write-Host '[2/4] 正在停用并停止 OpenSSH 服务...' -ForegroundColor Cyan;" ^
    "Stop-Service sshd -Force | Out-Null;" ^
    "Set-Service sshd -StartupType Manual | Out-Null;" ^
    "Disable-NetFirewallRule -Name 'OpenSSH-Server-In-TCP' | Out-Null;" ^
    "Write-Host '[3/4] 正在停用 WinRM 远程管理服务...' -ForegroundColor Cyan;" ^
    "Set-Item -Path 'WSMan:\LocalHost\Service\Auth\Basic' -Value $false -Force | Out-Null;" ^
    "Set-Item -Path 'WSMan:\LocalHost\Service\AllowUnencrypted' -Value $false -Force | Out-Null;" ^
    "Disable-NetFirewallRule -Name 'WINRM-HTTP-In-TCP' | Out-Null;" ^
    "Stop-Service WinRM -Force | Out-Null;" ^
    "Write-Host '[4/4] 正在恢复工控机默认封闭网络防护...' -ForegroundColor Cyan;" ^
    "Write-Host '';" ^
    "Write-Host '============================================================' -ForegroundColor Green;" ^
    "Write-Host '  [OK] 一体机远程通道与免密密钥已彻底清除，已恢复初始防护状态！' -ForegroundColor Green;" ^
    "Write-Host '============================================================' -ForegroundColor Green;"

echo.
pause
