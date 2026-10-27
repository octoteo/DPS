@echo off
chcp 65001 >nul
title Domec DPS 工业触控一体机 - 标签管理增量升级工具

echo.
echo ============================================================
echo      Domec DPS 标签管理与在途流转增量升级向导 (0028/0029)    
echo ============================================================
echo.

:: 检查管理员提权
>nul 2>&1 "%SYSTEMROOT%\system32\cacls.exe" "%SYSTEMROOT%\system32\config\system"
if '%errorlevel%' NEQ '0' (
    echo [提示] 正在申请 Windows 系统管理员权限，请在弹窗中选择“是”...
    goto UACPrompt
) else ( goto GotAdmin )

:UACPrompt
    echo Set UAC = CreateObject^("Shell.Application"^) > "%temp%\getadmin_dps_patch.vbs"
    echo UAC.ShellExecute "%~s0", "", "", "runas", 1 >> "%temp%\getadmin_dps_patch.vbs"
    "%temp%\getadmin_dps_patch.vbs"
    exit /B

:GotAdmin
    if exist "%temp%\getadmin_dps_patch.vbs" ( del "%temp%\getadmin_dps_patch.vbs" )
    pushd "%CD%"
    CD /D "%~dp0"

    echo [信息] 管理员提权成功，正在执行增量补丁升级...
    echo.
    if exist ".\Apply-LabelManagementIncremental.ps1" (
        powershell.exe -NoProfile -ExecutionPolicy Bypass -File ".\Apply-LabelManagementIncremental.ps1"
    ) else if exist ".\deploy\windows\Apply-LabelManagementIncremental.ps1" (
        powershell.exe -NoProfile -ExecutionPolicy Bypass -File ".\deploy\windows\Apply-LabelManagementIncremental.ps1"
    ) else (
        echo [错误] 未找到 Apply-LabelManagementIncremental.ps1 增量升级脚本！
        pause
    )

    echo.
    echo ============================================================
    echo 增量补丁执行结束，请按任意键退出窗口...
    echo ============================================================
    pause >nul
