<#
.SYNOPSIS
    Domec DPS 一体机端一键开启免密远程接管 (原生 PowerShell 纯净版)
.DESCRIPTION
    支持右键 "使用 PowerShell 运行" 或双击运行。
    第一行自动检测管理员权限，未提权时自动弹出 UAC 请求提升。
    使用 UTF-8 BOM 规范编码，原生规避 CMD 代码页乱码。
#>

[CmdletBinding()]
param()

# 1. 自动管理员权限提升 (Self-Elevation)
$currentPrincipal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $currentPrincipal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    Write-Host "正在请求 Windows 系统管理员权限..." -ForegroundColor Yellow
    Start-Process powershell.exe -ArgumentList "-NoProfile -ExecutionPolicy Bypass -File `"$PSCommandPath`"" -Verb RunAs
    exit
}

[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$ErrorActionPreference = "Stop"

Clear-Host
Write-Host "============================================================" -ForegroundColor Cyan
Write-Host "      Domec DPS 一体机端一键开启免密远程通道 (OpenSSH)       " -ForegroundColor Cyan
Write-Host "============================================================" -ForegroundColor Cyan
Write-Host ""

try {
    # 2. 检查并安装 OpenSSH Server
    Write-Host "[1/5] 正在检查 Windows 原生 OpenSSH 服务组件..." -ForegroundColor Cyan
    $sshCapability = Get-WindowsCapability -Online -Name "OpenSSH.Server*" -ErrorAction SilentlyContinue
    if ($null -ne $sshCapability -and $sshCapability.State -ne "Installed") {
        Write-Host "  正在为您安装 OpenSSH 服务组件 (请稍候，系统正在挂载组件)..." -ForegroundColor Yellow
        Add-WindowsCapability -Online -Name $sshCapability.Name | Out-Null
    }
    
    # 启动服务
    Start-Service sshd -ErrorAction SilentlyContinue | Out-Null
    Set-Service -Name sshd -StartupType "Automatic" | Out-Null
    Write-Host "  [OK] OpenSSH 服务已就绪并配置开机自启！" -ForegroundColor Green

    # 3. 配置防火墙
    Write-Host "[2/5] 正在配置局域网防火墙放行 22 端口..." -ForegroundColor Cyan
    if (-not (Get-NetFirewallRule -Name "OpenSSH-Server-In-TCP" -ErrorAction SilentlyContinue)) {
        New-NetFirewallRule -Name "OpenSSH-Server-In-TCP" -DisplayName "OpenSSH SSH Server" -Enabled True -Direction Inbound -Protocol TCP -Action Allow -LocalPort 22 | Out-Null
    }
    Write-Host "  [OK] 防火墙 22 端口放行规则已配置！" -ForegroundColor Green

    # 4. 导入开发机专用免密公钥
    Write-Host "[3/5] 正在写入开发机专属免密公钥..." -ForegroundColor Cyan
    $sshDataDir = "C:\ProgramData\ssh"
    if (-not (Test-Path $sshDataDir)) {
        New-Item -ItemType Directory -Path $sshDataDir -Force | Out-Null
    }
    
    $authKeysPath = Join-Path $sshDataDir "administrators_authorized_keys"
    $targetPubKey = "ssh-ed25519 AAAAC3NzaC1lZDI1NTE5AAAAIJ5QFIIhXSdYKX5tg+eHeZ1z7B9M810mvofdc64dNmXv dps-automation@domec"
    
    $existing = if (Test-Path $authKeysPath) { Get-Content $authKeysPath -Raw } else { "" }
    if ($existing -notlike "*$targetPubKey*") {
        Add-Content -Path $authKeysPath -Value $targetPubKey -Force
    }
    Write-Host "  [OK] 开发机专属免密公钥已成功绑定！" -ForegroundColor Green

    # 5. 配置严格的安全 ACL (OpenSSH 必需)
    Write-Host "[4/5] 正在配置工控安全访问控制 (ACL)..." -ForegroundColor Cyan
    $acl = Get-Acl $authKeysPath
    $acl.SetAccessRuleProtection($true, $false)
    $adminRule = New-Object System.Security.AccessControl.FileSystemAccessRule("BUILTIN\Administrators", "FullControl", "Allow")
    $systemRule = New-Object System.Security.AccessControl.FileSystemAccessRule("NT AUTHORITY\SYSTEM", "FullControl", "Allow")
    $acl.ResetAccessRule($adminRule)
    $acl.AddAccessRule($systemRule)
    Set-Acl -Path $authKeysPath -AclObject $acl

    # 重启生效
    Restart-Service sshd -Force
    Write-Host "  [OK] 安全访问控制已生效，sshd 已安全热加载！" -ForegroundColor Green

    # 6. 获取网络地址与就绪通报
    Write-Host "[5/5] 检查网络连接就绪状态..." -ForegroundColor Cyan
    $ips = (Get-NetIPAddress -AddressFamily IPv4 | Where-Object { $_.IPAddress -notlike "127.*" -and $_.IPAddress -notlike "169.*" }).IPAddress

    Write-Host ""
    Write-Host "============================================================" -ForegroundColor Green
    Write-Host "  🎉 [OK] 一体机免密远程通道已成功开启！" -ForegroundColor Green
    Write-Host ("  一体机 IP 地址: " + ($ips -join ", ")) -ForegroundColor Yellow
    Write-Host "  认证模式: Ed25519 专属公钥认证 (无需密码)" -ForegroundColor Yellow
    Write-Host "  说明: 开发机现在可以直接免密接管一体机进行真机验证。" -ForegroundColor Gray
    Write-Host "============================================================" -ForegroundColor Green

} catch {
    Write-Host ""
    Write-Host "============================================================" -ForegroundColor Red
    Write-Host "  ❌ 配置过程中发生异常: $($_.Exception.Message)" -ForegroundColor Red
    Write-Host "============================================================" -ForegroundColor Red
}

Write-Host "`n按任意键退出..."
$null = $Host.UI.RawUI.ReadKey("NoEcho,IncludeKeyDown")
