@echo off
setlocal enabledelayedexpansion

:: ============================================================
:: Domec DPS 开发机端一键接管一体机真机验证向导
:: ============================================================

title Domec DPS 一键真机接管验证

net session >nul 2>&1
if %errorlevel% neq 0 (
    echo [INFO] 正在请求 Windows 系统管理员权限...
    powershell.exe -NoProfile -Command "Start-Process -FilePath '%~f0' -Verb RunAs"
    exit /b
)

echo ============================================================
echo           Domec DPS 远程一体机智能接管与真机验证
echo ============================================================
echo.

set "SCRIPT_DIR=%~dp0"
set "PS_SCRIPT=%SCRIPT_DIR%Invoke-RemoteVerification.ps1"

powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%PS_SCRIPT%" -TargetHost "192.168.105.160"

echo.
pause
