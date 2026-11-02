#requires -Version 5.1
<#
.SYNOPSIS
    DPS 远程通信与离线 WinRM 通道模块 (Dps.Remote)
#>

function Enable-DpsRemoteWinRM {
    [CmdletBinding()]
    param()
    
    Write-Host "正在就地配置网络类型为专用网络 (Private)..." -ForegroundColor Cyan
    Get-NetConnectionProfile | Where-Object { $_.NetworkCategory -ne "DomainAuthenticated" } | ForEach-Object {
        Set-NetConnectionProfile -InterfaceIndex $_.InterfaceIndex -NetworkCategory Private -ErrorAction SilentlyContinue
    }

    Write-Host "正在激活 Windows 原生内置 WinRM 服务..." -ForegroundColor Cyan
    Start-Service WinRM -ErrorAction SilentlyContinue
    Set-Service WinRM -StartupType Automatic

    Write-Host "正在配置 WinRM 监听与防火墙规则..." -ForegroundColor Cyan
    & winrm quickconfig -quiet -force 2>&1 | Out-Null
    & winrm set winrm/config/service/auth '@{Basic="true"}' 2>&1 | Out-Null
    & winrm set winrm/config/service '@{AllowUnencrypted="true"}' 2>&1 | Out-Null

    $ruleName = "DPS-WinRM-Inbound"
    if (-not (Get-NetFirewallRule -Name $ruleName -ErrorAction SilentlyContinue)) {
        New-NetFirewallRule -Name $ruleName -DisplayName "Domec DPS Remote WinRM (HTTP 5985)" -Direction Inbound -LocalPort 5985 -Protocol TCP -Action Allow -Profile Any | Out-Null
    }

    return [PSCustomObject]@{
        Status = "Enabled"
        Port = 5985
        Service = (Get-Service WinRM).Status
    }
}

function Disable-DpsRemoteWinRM {
    [CmdletBinding()]
    param()

    Write-Host "正在关闭 WinRM 远程通道并收拢防火墙..." -ForegroundColor Yellow
    Stop-Service WinRM -Force -ErrorAction SilentlyContinue
    Set-Service WinRM -StartupType Manual -ErrorAction SilentlyContinue

    $ruleName = "DPS-WinRM-Inbound"
    Remove-NetFirewallRule -Name $ruleName -ErrorAction SilentlyContinue | Out-Null

    return [PSCustomObject]@{
        Status = "Disabled"
        Service = (Get-Service WinRM).Status
    }
}

function Test-DpsRemote {
    [CmdletBinding()]
    param(
        [string]$TargetHost = "192.168.105.160",
        [System.Management.Automation.PSCredential]$Credential = $null
    )

    if ($null -eq $Credential) {
        $Credential = Get-DpsCredential -TargetHost $TargetHost -PromptIfMissing
    }

    if ((Get-Service -Name WinRM -ErrorAction SilentlyContinue).Status -ne "Running") {
        Start-Service -Name WinRM -ErrorAction Stop
    }

    $wsmanPath = "WSMan:\localhost\Client\TrustedHosts"
    $currentTrusted = (Get-Item -Path $wsmanPath).Value
    if ($currentTrusted -notlike "*$TargetHost*") {
        Set-Item -Path $wsmanPath -Value $TargetHost -Concatenate -Force
    }

    $res = Test-WSMan -ComputerName $TargetHost -Credential $Credential -Authentication Negotiate -ErrorAction Stop
    return [PSCustomObject]@{
        TargetHost = $TargetHost
        Online = $true
        ProductVersion = $res.ProductVersion
        StackVersion = $res.StackVersion
    }
}

function New-DpsRemoteSession {
    [CmdletBinding()]
    param(
        [string]$TargetHost = "192.168.105.160",
        [System.Management.Automation.PSCredential]$Credential = $null
    )

    if ($null -eq $Credential) {
        $Credential = Get-DpsCredential -TargetHost $TargetHost -PromptIfMissing
    }

    $opt = New-PSSessionOption -OperationTimeout 600000 -OpenTimeout 30000
    $session = New-PSSession -ComputerName $TargetHost -Credential $Credential -SessionOption $opt
    Invoke-Command -Session $session -ScriptBlock {
        Set-ExecutionPolicy -ExecutionPolicy Bypass -Scope Process -Force
    }
    return $session
}

function Sync-DpsRemoteAssets {
    [CmdletBinding()]
    param(
        [string]$TargetHost = "192.168.105.160",
        [string]$RemoteDir = "D:\DPS-Deploy\DPS-2.7.0-offline",
        [string]$RepoRoot = "d:\Dev\Domec\DPS"
    )

    $session = New-DpsRemoteSession -TargetHost $TargetHost
    try {
        Write-Host "正在向一体机 ($TargetHost) 同步最新加固资产与自包含程序集..." -ForegroundColor Cyan

        # 确保远端目录结构
        Invoke-Command -Session $session -ArgumentList $RemoteDir -ScriptBlock {
            param($dir)
            if (-not (Test-Path $dir)) { New-Item -ItemType Directory -Path $dir -Force | Out-Null }
        }

        # 同步核心加固脚本
        $scripts = @(
            "deploy\windows\Uninstall-DpsHost.ps1",
            "deploy\windows\Install-DpsHost.ps1",
            "deploy\windows\Reset-DpsAdminPassword.ps1",
            "deploy\windows\一键卸载.ps1",
            "deploy\windows\一键部署.ps1",
            "deploy\windows\退出触控全屏.ps1",
            "deploy\windows\sqlite3.exe",
            "deploy\windows\upgrade_incremental_label_management.sql",
            "deploy\windows\0030_align_palletizer_robot_live_points.sql"
        )
        foreach ($s in $scripts) {
            $src = Join-Path $RepoRoot $s
            if (Test-Path $src) {
                $leaf = Split-Path $s -Leaf
                $dest = Join-Path $RemoteDir (Join-Path "deploy\windows" $leaf)
                Copy-Item -Path $src -Destination $dest -ToSession $session -Force
                # 根目录镜像一份入口脚本
                if ($leaf -like "*.ps1" -and $leaf -notlike "Uninstall*" -and $leaf -notlike "Install*") {
                    Copy-Item -Path $src -Destination (Join-Path $RemoteDir $leaf) -ToSession $session -Force
                }
            }
        }

        # 同步 CLI 模块目录
        $modulesSrc = Join-Path $RepoRoot "deploy\windows\modules"
        if (Test-Path $modulesSrc) {
            $destModules = Join-Path $RemoteDir "deploy\windows\modules"
            Invoke-Command -Session $session -ArgumentList $destModules -ScriptBlock {
                param($m) if (-not (Test-Path $m)) { New-Item -ItemType Directory -Path $m -Force | Out-Null }
            }
            Get-ChildItem -Path $modulesSrc -Filter "*.psm1" | ForEach-Object {
                Copy-Item -Path $_.FullName -Destination (Join-Path $destModules $_.Name) -ToSession $session -Force
            }
        }
        # 同步自包含程序集
        $serverPublishDir = Join-Path $RepoRoot "backend\src\Domec.DPS.Server\bin\Release\net10.0\win-x64\publish"
        if (Test-Path $serverPublishDir) {
            $remoteServerDir = Join-Path $RemoteDir "server"
            Invoke-Command -Session $session -ArgumentList $remoteServerDir -ScriptBlock {
                param($p) if (-not (Test-Path $p)) { New-Item -ItemType Directory -Path $p -Force | Out-Null }
            }
            $assemblies = Get-ChildItem -Path $serverPublishDir -File | Where-Object {
                $_.Name -like "Domec.DPS.*.dll" -or $_.Name -like "Domec.DPS.*.json" -or $_.Name -eq "Domec.DPS.Server.exe"
            }
            foreach ($asm in $assemblies) {
                Copy-Item -Path $asm.FullName -Destination (Join-Path $remoteServerDir $asm.Name) -ToSession $session -Force
            }
        }

        # 同步 Logo 图标与工具
        $logoSrc = Join-Path $RepoRoot "backend\src\Domec.DPS.Server\domec-app.ico"
        if (Test-Path $logoSrc) {
            Copy-Item -Path $logoSrc -Destination (Join-Path $RemoteDir "domec-app.ico") -ToSession $session -Force
        }
        $sqliteTool = Join-Path $RepoRoot "tools\sqlite3.exe"
        if (Test-Path $sqliteTool) {
            $remTools = Join-Path $RemoteDir "tools"
            Invoke-Command -Session $session -ArgumentList $remTools -ScriptBlock { param($p) if (-not (Test-Path $p)) { New-Item -ItemType Directory -Path $p -Force | Out-Null } }
            Copy-Item -Path $sqliteTool -Destination (Join-Path $remTools "sqlite3.exe") -ToSession $session -Force
        }

        return [PSCustomObject]@{
            TargetHost = $TargetHost
            RemoteDir = $RemoteDir
            SyncStatus = "Completed"
        }
    } finally {
        Remove-PSSession -Session $session -ErrorAction SilentlyContinue
    }
}

Export-ModuleMember -Function Enable-DpsRemoteWinRM, Disable-DpsRemoteWinRM, Test-DpsRemote, New-DpsRemoteSession, Sync-DpsRemoteAssets
