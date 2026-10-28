@echo off
chcp 65001 >nul
title Domec DPS 工业触控一体机一键卸载与清理

echo.
echo ============================================================
echo           Domec DPS 工业触控一体机一键卸载与清理            
echo ============================================================
echo.

:: 检查 Windows 管理员提权 (免 VBS 纯净提权)
net session >nul 2>&1
if %errorlevel% neq 0 (
    echo [提示] 正在申请 Windows 系统管理员权限，请在弹窗中选择“是”...
    powershell.exe -NoProfile -ExecutionPolicy Bypass -Command "Start-Process -FilePath '%~f0' -Verb RunAs"
    exit /b
)

pushd "%~dp0"

echo [信息] 管理员提权成功，正在启动自动化卸载向导...
echo.
if exist ".\一键卸载.ps1" (
    powershell.exe -NoProfile -ExecutionPolicy Bypass -File ".\一键卸载.ps1" %*
) else if exist ".\Uninstall-DpsHost.ps1" (
    powershell.exe -NoProfile -ExecutionPolicy Bypass -File ".\Uninstall-DpsHost.ps1" %*
) else if exist ".\deploy\windows\Uninstall-DpsHost.ps1" (
    powershell.exe -NoProfile -ExecutionPolicy Bypass -File ".\deploy\windows\Uninstall-DpsHost.ps1" %*
) else (
    echo [错误] 未找到 Uninstall-DpsHost.ps1 卸载脚本！
    pause
)

popd
