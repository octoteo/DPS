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
set "SSH_SCRIPT=%SCRIPT_DIR%Invoke-SshRemoteVerification.ps1"
set "WINRM_SCRIPT=%SCRIPT_DIR%Invoke-RemoteVerification.ps1"
set "KEY_FILE=%USERPROFILE%\.ssh\id_dps_kiosk"
set "TARGET_HOST=192.168.105.160"

echo [1/2] 正在探测目标一体机通信通道与专属免密密钥...

if exist "%KEY_FILE%" (
    echo   [检测] 已检测到本地 Ed25519 专属免密密钥！
    echo   [握手] 正在尝试 SSH 专属公钥免密直连 (零密码模式)...
    ssh.exe -i "%KEY_FILE%" -o StrictHostKeyChecking=no -o ConnectTimeout=3 Administrator@%TARGET_HOST% "exit" >nul 2>&1
    if !errorlevel! equ 0 (
        echo   [OK] 免密通道握手成功！启动零密码全自动真机验证流水线...
        powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%SSH_SCRIPT%" -TargetHost "%TARGET_HOST%"
        goto :END
    ) else (
        echo   [提示] 一体机尚未开启免密通道或公钥未绑定，自动回退到 WinRM 模式...
    )
) else (
    echo   [提示] 本地未生成专属私钥，准备通过 WinRM 模式接管...
)

echo.
echo [2/2] 正在启动 WinRM 安全接管模式...
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%WINRM_SCRIPT%" -TargetHost "%TARGET_HOST%"

:END
echo.
pause
