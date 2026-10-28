@echo off
setlocal enabledelayedexpansion

:: ============================================================
:: Domec DPS 一体机原生 OpenSSH 密钥免密接管一键配置
:: ============================================================

title Domec DPS 一体机免密通道配置

net session >nul 2>&1
if %errorlevel% neq 0 (
    echo [INFO] 正在请求 Windows 系统管理员权限...
    powershell.exe -NoProfile -Command "Start-Process -FilePath '%~f0' -Verb RunAs"
    exit /b
)

echo ============================================================
echo      Domec DPS 一体机端一键开启免密远程接管 (OpenSSH)
echo ============================================================
echo.

powershell.exe -NoProfile -ExecutionPolicy Bypass -Command ^
    "$ErrorActionPreference = 'Stop';" ^
    "Write-Host '[1/5] 正在检查并启用 Windows 原生 OpenSSH 服务...' -ForegroundColor Cyan;" ^
    "$cap = Get-WindowsCapability -Online -Name 'OpenSSH.Server*';" ^
    "if ($cap.State -ne 'Installed') { Write-Host '  正在安装 OpenSSH 服务组件...' -ForegroundColor Yellow; Add-WindowsCapability -Online -Name $cap.Name | Out-Null; }" ^
    "Start-Service sshd -ErrorAction SilentlyContinue | Out-Null;" ^
    "Set-Service -Name sshd -StartupType 'Automatic' | Out-Null;" ^
    "Write-Host '[2/5] 正在配置防火墙放行 22 端口...' -ForegroundColor Cyan;" ^
    "if (-not (Get-NetFirewallRule -Name 'OpenSSH-Server-In-TCP' -ErrorAction SilentlyContinue)) { New-NetFirewallRule -Name 'OpenSSH-Server-In-TCP' -DisplayName 'OpenSSH SSH Server' -Enabled True -Direction Inbound -Protocol TCP -Action Allow -LocalPort 22 | Out-Null; }" ^
    "Write-Host '[3/5] 正在导入开发机专用免密公钥...' -ForegroundColor Cyan;" ^
    "$sshDataDir = 'C:\ProgramData\ssh';" ^
    "if (-not (Test-Path $sshDataDir)) { New-Item -ItemType Directory -Path $sshDataDir -Force | Out-Null; }" ^
    "$authKeys = Join-Path $sshDataDir 'administrators_authorized_keys';" ^
    "$pubKey = 'ssh-ed25519 AAAAC3NzaC1lZDI1NTE5AAAAIJ5QFIIhXSdYKX5tg+eHeZ1z7B9M810mvofdc64dNmXv dps-automation@domec';" ^
    "if (-not (Test-Path $authKeys) -or (Get-Content $authKeys -Raw) -notlike ('*' + $pubKey + '*')) { Add-Content -Path $authKeys -Value $pubKey -Force; }" ^
    "Write-Host '[4/5] 正在配置安全访问控制列表 (ACL 防御加固)...' -ForegroundColor Cyan;" ^
    "$acl = Get-Acl $authKeys;" ^
    "$acl.SetAccessRuleProtection($true, $false);" ^
    "$adminRule = New-Object System.Security.AccessControl.FileSystemAccessRule('BUILTIN\Administrators', 'FullControl', 'Allow');" ^
    "$systemRule = New-Object System.Security.AccessControl.FileSystemAccessRule('NT AUTHORITY\SYSTEM', 'FullControl', 'Allow');" ^
    "$acl.ResetAccessRule($adminRule);" ^
    "$acl.AddAccessRule($systemRule);" ^
    "Set-Acl -Path $authKeys -AclObject $acl;" ^
    "Restart-Service sshd -Force;" ^
    "Write-Host '[5/5] 检查网络连接就绪状态...' -ForegroundColor Cyan;" ^
    "$ips = (Get-NetIPAddress -AddressFamily IPv4 | Where-Object { $_.IPAddress -notlike '127.*' -and $_.IPAddress -notlike '169.*' }).IPAddress;" ^
    "Write-Host '';" ^
    "Write-Host '============================================================' -ForegroundColor Green;" ^
    "Write-Host '  [OK] 一体机免密远程通道已成功开启并绑定专属公钥！' -ForegroundColor Green;" ^
    "Write-Host ('  一体机 IP: ' + ($ips -join ', ')) -ForegroundColor Yellow;" ^
    "Write-Host '  认证模式: Ed25519 专属公钥认证 (无需任何密码)' -ForegroundColor Yellow;" ^
    "Write-Host '  说明: 开发机现在可以直接免密接管一体机进行真机验证。' -ForegroundColor Gray;" ^
    "Write-Host '============================================================' -ForegroundColor Green;"

echo.
pause
