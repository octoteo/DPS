@echo off
setlocal enabledelayedexpansion

:: ============================================================
:: Domec DPS 一体机远程接管通道一键配置向导
:: ============================================================

title Domec DPS 一体机远程接管配置

:: 检查并自动提升管理员权限 (纯净免 VBS 提权)
net session >nul 2>&1
if %errorlevel% neq 0 (
    echo [INFO] 正在请求 Windows 系统管理员权限...
    powershell.exe -NoProfile -Command "Start-Process -FilePath '%~f0' -Verb RunAs"
    exit /b
)

echo ============================================================
echo           Domec DPS 一体机端一键开启远程通道
echo ============================================================
echo.

powershell.exe -NoProfile -ExecutionPolicy Bypass -Command ^
    "$ErrorActionPreference = 'Stop';" ^
    "Write-Host '[1/4] 正在配置 WinRM 远程管理服务...' -ForegroundColor Cyan;" ^
    "Enable-PSRemoting -Force -SkipNetworkProfileCheck | Out-Null;" ^
    "winrm quickconfig -quiet -force | Out-Null;" ^
    "Write-Host '[2/4] 正在配置局域网工控防火墙放行规则...' -ForegroundColor Cyan;" ^
    "Set-NetFirewallRule -Name 'WINRM-HTTP-In-TCP' -RemoteAddress Any -Enabled True | Out-Null;" ^
    "Write-Host '[3/4] 正在配置工作组安全通信协议...' -ForegroundColor Cyan;" ^
    "Set-Item -Path 'WSMan:\LocalHost\Service\Auth\Basic' -Value $true -Force | Out-Null;" ^
    "Set-Item -Path 'WSMan:\LocalHost\Service\AllowUnencrypted' -Value $true -Force | Out-Null;" ^
    "Set-Item -Path 'WSMan:\LocalHost\Service\MaxConcurrentOperationsPerUser' -Value 4294967295 -Force | Out-Null;" ^
    "Restart-Service WinRM -Force;" ^
    "Write-Host '[4/4] 正在检查本地 IP 与服务就绪状态...' -ForegroundColor Cyan;" ^
    "$ips = (Get-NetIPAddress -AddressFamily IPv4 | Where-Object { $_.IPAddress -notlike '127.*' -and $_.IPAddress -notlike '169.*' }).IPAddress;" ^
    "Write-Host '';" ^
    "Write-Host '============================================================' -ForegroundColor Green;" ^
    "Write-Host '  [OK] 一体机远程通道已成功开启！' -ForegroundColor Green;" ^
    "Write-Host ('  一体机可用 IP: ' + ($ips -join ', ')) -ForegroundColor Yellow;" ^
    "Write-Host '  通信端口: 5985 (HTTP WinRM)' -ForegroundColor Yellow;" ^
    "Write-Host '  说明: 现在可以在开发机发起一键真机自动化接管与验证。' -ForegroundColor Gray;" ^
    "Write-Host '  提示: 验证结束后可随时运行【一体机端一键关闭远程.bat】彻底复原。' -ForegroundColor Gray;" ^
    "Write-Host '============================================================' -ForegroundColor Green;"

echo.
pause
