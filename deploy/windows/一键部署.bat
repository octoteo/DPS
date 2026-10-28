@echo off
chcp 65001 >nul
title Domec DPS 工业触控一体机一键智能部署向导

echo.
echo ============================================================
echo           Domec DPS 工业触控一体机一键智能部署              
echo ============================================================
echo.

:: 检查 Windows 管理员权限 (免 VBS 纯净提权)
net session >nul 2>&1
if %errorlevel% neq 0 (
    echo [提示] 正在申请 Windows 系统管理员权限，请在弹窗中选择“是”...
    powershell.exe -NoProfile -ExecutionPolicy Bypass -Command "Start-Process -FilePath '%~f0' -Verb RunAs"
    exit /b
)

pushd "%~dp0"

echo [信息] 管理员提权成功，正在启动自动化部署向导...
echo.
if exist ".\一键部署.ps1" (
    powershell.exe -NoProfile -ExecutionPolicy Bypass -File ".\一键部署.ps1" %*
) else if exist ".\Install-DpsHost.ps1" (
    powershell.exe -NoProfile -ExecutionPolicy Bypass -File ".\Install-DpsHost.ps1" %*
) else if exist ".\deploy\windows\Install-DpsHost.ps1" (
    powershell.exe -NoProfile -ExecutionPolicy Bypass -File ".\deploy\windows\Install-DpsHost.ps1" %*
) else (
    echo [错误] 未在当前目录或 deploy\windows 目录下找到 Install-DpsHost.ps1 部署脚本！
    pause
)

popd
