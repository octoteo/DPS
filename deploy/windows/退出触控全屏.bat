@echo off
chcp 65001 >nul
title 退出 DPS 触控屏全屏

pushd "%~dp0"
if exist ".\退出触控全屏.ps1" (
    powershell.exe -NoProfile -ExecutionPolicy Bypass -File ".\退出触控全屏.ps1"
) else if exist ".\deploy\windows\退出触控全屏.ps1" (
    powershell.exe -NoProfile -ExecutionPolicy Bypass -File ".\deploy\windows\退出触控全屏.ps1"
) else (
    echo 正在退出 DPS 触控屏全屏体验与守护进程...
    taskkill /f /im Domec.DPS.KioskLauncher.exe >nul 2>&1
    taskkill /f /im msedge.exe >nul 2>&1
    taskkill /f /im chrome.exe >nul 2>&1
    taskkill /f /im brave.exe >nul 2>&1
    taskkill /f /im firefox.exe >nul 2>&1
    echo 退出完成。后台生产服务（Domec DPS Server）继续保持正常运行。
    timeout /t 2 >nul
)
popd
