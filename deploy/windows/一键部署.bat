@echo off
chcp 65001 >nul
title Domec DPS 工业触控一体机一键智能部署向导

echo.
echo ============================================================
echo           Domec DPS 工业触控一体机一键智能部署              
echo ============================================================
echo.

:: 检查管理员提权
>nul 2>&1 "%SYSTEMROOT%\system32\cacls.exe" "%SYSTEMROOT%\system32\config\system"
if '%errorlevel%' NEQ '0' (
    echo [提示] 正在申请 Windows 系统管理员权限，请在弹窗中选择“是”...
    goto UACPrompt
) else ( goto GotAdmin )

:UACPrompt
    echo Set UAC = CreateObject^("Shell.Application"^) > "%temp%\getadmin_dps.vbs"
    echo UAC.ShellExecute "%~s0", "", "", "runas", 1 >> "%temp%\getadmin_dps.vbs"
    "%temp%\getadmin_dps.vbs"
    exit /B

:GotAdmin
    if exist "%temp%\getadmin_dps.vbs" ( del "%temp%\getadmin_dps.vbs" )
    pushd "%CD%"
    CD /D "%~dp0"

    echo [信息] 管理员提权成功，正在启动自动化部署脚本...
    echo.
    if exist ".\Install-DpsHost.ps1" (
        powershell.exe -NoProfile -ExecutionPolicy Bypass -File ".\Install-DpsHost.ps1"
    ) else if exist ".\deploy\windows\Install-DpsHost.ps1" (
        powershell.exe -NoProfile -ExecutionPolicy Bypass -File ".\deploy\windows\Install-DpsHost.ps1"
    ) else (
        echo [错误] 未找到 Install-DpsHost.ps1 部署脚本！
        pause
    )

    echo.
    echo ============================================================
    echo 部署脚本执行结束，请按任意键退出窗口...
    echo ============================================================
    pause >nul
