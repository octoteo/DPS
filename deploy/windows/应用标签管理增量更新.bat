@echo off
chcp 65001 >nul
title Domec DPS 工业触控一体机 - 标签管理增量升级工具

echo.
echo ============================================================
echo      Domec DPS 标签管理与在途流转增量升级向导 (0028/0029)    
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

echo [信息] 管理员提权成功，正在执行增量补丁升级...
echo.
if exist ".\Apply-LabelManagementIncremental.ps1" (
    powershell.exe -NoProfile -ExecutionPolicy Bypass -File ".\Apply-LabelManagementIncremental.ps1" %*
) else if exist ".\deploy\windows\Apply-LabelManagementIncremental.ps1" (
    powershell.exe -NoProfile -ExecutionPolicy Bypass -File ".\deploy\windows\Apply-LabelManagementIncremental.ps1" %*
) else (
    echo [错误] 未找到 Apply-LabelManagementIncremental.ps1 增量升级脚本！
    pause
)

popd
