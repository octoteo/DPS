@echo off
chcp 65001 >nul
title Domec DPS 工业触控一体机一键卸载与清理

echo.
echo ============================================================
echo           Domec DPS 工业触控一体机一键卸载与清理            
echo ============================================================
echo.

:: 检查管理员提权
>nul 2>&1 "%SYSTEMROOT%\system32\cacls.exe" "%SYSTEMROOT%\system32\config\system"
if '%errorlevel%' NEQ '0' (
    echo [提示] 正在申请 Windows 系统管理员权限，请在弹窗中选择“是”...
    goto UACPrompt
) else ( goto GotAdmin )

:UACPrompt
    echo Set UAC = CreateObject^("Shell.Application"^) > "%temp%\getadmin_dps_un.vbs"
    echo UAC.ShellExecute "%~s0", "", "", "runas", 1 >> "%temp%\getadmin_dps_un.vbs"
    "%temp%\getadmin_dps_un.vbs"
    exit /B

:GotAdmin
    if exist "%temp%\getadmin_dps_un.vbs" ( del "%temp%\getadmin_dps_un.vbs" )
    pushd "%CD%"
    CD /D "%~dp0"

    echo [信息] 管理员提权成功，正在启动自动化卸载脚本...
    echo.
    if exist ".\Uninstall-DpsHost.ps1" (
        powershell.exe -NoProfile -ExecutionPolicy Bypass -File ".\Uninstall-DpsHost.ps1"
    ) else if exist ".\deploy\windows\Uninstall-DpsHost.ps1" (
        powershell.exe -NoProfile -ExecutionPolicy Bypass -File ".\deploy\windows\Uninstall-DpsHost.ps1"
    ) else (
        echo [错误] 未找到 Uninstall-DpsHost.ps1 卸载脚本！
        pause
    )

    echo.
    echo ============================================================
    echo 卸载脚本执行结束，请按任意键退出窗口...
    echo ============================================================
    pause >nul
