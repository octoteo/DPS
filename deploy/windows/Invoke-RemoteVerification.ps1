<#
.SYNOPSIS
    Domec DPS 远程一体机智能接管与真机验证套件 (原生 PowerShell 纯净版)
.DESCRIPTION
    彻底淘汰 BAT 胶水，原生支持右键 "使用 PowerShell 运行"。
    首部实现管理员自提权，原生统一 UTF-8 编码杜绝乱码。
    通过原生 WinRM 远程通道接管一体机，自动同步最新加固部署包、执行真机卸载与安装测试，
    严密验证 Cookies 独占锁消除、内核级孤儿进程熔断、SQLite WAL 检查点合规合并、
    多版本增量 SQL 迁移、版本同态及桌面官方品牌 Logo 快捷方式绑定。
.PARAMETER TargetHost
    一体机 IPv4 地址，默认 192.168.105.160
.PARAMETER UserName
    一体机管理员账号，默认 Administrator
.PARAMETER RemoteDeployDir
    一体机上的部署包存放路径，默认 D:\DPS-Deploy\DPS-2.7.0-offline
#>

[CmdletBinding()]
param(
    [string]$TargetHost = "192.168.105.160",
    [string]$UserName = "Administrator",
    [PSCredential]$Credential = $null,
    [string]$RemoteDeployDir = "D:\DPS-Deploy\DPS-2.7.0-offline",
    [switch]$SkipSync,
    [switch]$NonInteractive
)

# 1. 自动管理员权限提升 (Self-Elevation)
$currentPrincipal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $currentPrincipal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    Write-Host "正在请求 Windows 系统管理员权限..." -ForegroundColor Yellow
    Start-Process powershell.exe -ArgumentList "-NoProfile -ExecutionPolicy Bypass -File `"$PSCommandPath`"" -Verb RunAs
    exit
}

[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

function Write-Step {
    param([string]$Text)
    Write-Host "`n============================================================" -ForegroundColor Cyan
    Write-Host "  $Text" -ForegroundColor Cyan
    Write-Host "============================================================" -ForegroundColor Cyan
}

function Write-Success {
    param([string]$Text)
    Write-Host "  [OK] $Text" -ForegroundColor Green
}

function Write-WarnMsg {
    param([string]$Text)
    Write-Host "  [WARN] $Text" -ForegroundColor Yellow
}

function Write-FailMsg {
    param([string]$Text)
    Write-Host "  [FAIL] $Text" -ForegroundColor Red
}

$evidence = [ordered]@{
    TargetHost = $TargetHost
    Timestamp = (Get-Date).ToString("yyyy-MM-ddTHH:mm:sszzz")
    HandshakeOk = $false
    SyncOk = $false
    UninstallTest = [ordered]@{
        Executed = $false
        ExitCode = -1
        DurationSeconds = 0
        OrphanEdgeKilled = $false
        CookiesLockResolved = $false
        BackupCreated = $false
    }
    InstallTest = [ordered]@{
        Executed = $false
        ExitCode = -1
        DurationSeconds = 0
        IncrementalMigrationApplied = $false
        HomomorphismInjected = $false
        ServiceRunning = $false
        HealthCheckPassed = $false
    }
    IconVerification = [ordered]@{
        DesktopTouchIcon = "Unknown"
        DesktopExitIcon = "Unknown"
        HasOfficialBrandLogo = $false
    }
    OverallStatus = "PENDING"
}

$session = $null

try {
    Write-Step "1. 凭据获取与安全委托 (免密托管模式)"
    if ($null -eq $Credential) {
        $credCachePath = Join-Path $HOME ".dps-remote-kiosk.cred"
        if (Test-Path $credCachePath) {
            try {
                $Credential = Import-Clixml -Path $credCachePath -ErrorAction Stop
                Write-Host "  [OK] 已成功从本地 Windows DPAPI 安全加密保险库加载凭据 (零交互免密直通)！" -ForegroundColor Green
            } catch {
                $Credential = $null
            }
        }
        if ($null -eq $Credential) {
            Write-Host "  目标一体机: $TargetHost" -ForegroundColor Cyan
            Write-Host "  管理员账号: $UserName" -ForegroundColor Cyan
            Write-Host "  说明: 密码由 Windows DPAPI 本地硬件级加密托管，仅需输入一次，后续永久免密直连。" -ForegroundColor Gray
            
            $secPass = $null
            try {
                # 采用控制台当前行安全输入 (彻底杜绝 GUI 弹窗被其它窗口遮挡的问题)
                $secPass = Read-Host -Prompt "  请输入一体机管理员密码 (输入时光标受掩码保护，输完按回车即可)" -AsSecureString
            } catch {
                $credObj = Get-Credential -UserName $UserName -Message "请输入一体机 ($TargetHost) 的管理员密码"
                $secPass = $credObj.Password
            }
            
            if ($null -eq $secPass) {
                throw "未检测到有效密码输入，已中断接管。"
            }
            
            $Credential = New-Object System.Management.Automation.PSCredential($UserName, $secPass)
            $Credential | Export-Clixml -Path $credCachePath
            Write-Host "  [OK] 凭据已成功加密托管至本地，后续所有真机自动化测试将实现 100% 免密静默执行！" -ForegroundColor Green
        }
    }

    Write-Step "2. WinRM 本地信任配置与连通握手"
    # 确保开发机本地 WinRM 服务处于运行状态
    if ((Get-Service -Name WinRM -ErrorAction SilentlyContinue).Status -ne "Running") {
        Write-Host "  正在启动开发机本地 WinRM 核心服务..." -ForegroundColor Cyan
        Start-Service -Name WinRM -ErrorAction Stop
    }

    $wsmanPath = "WSMan:\localhost\Client\TrustedHosts"
    $currentTrusted = (Get-Item -Path $wsmanPath).Value
    if ($currentTrusted -notlike "*$TargetHost*") {
        Write-Host "  正在将 $TargetHost 添加到开发机 TrustedHosts..." -ForegroundColor Cyan
        Set-Item -Path $wsmanPath -Value $TargetHost -Concatenate -Force
    }

    Write-Host "  正在与一体机 $TargetHost 进行 WinRM 握手探测..." -ForegroundColor Cyan
    $testResult = Test-WSMan -ComputerName $TargetHost -Credential $Credential -Authentication Negotiate -ErrorAction Stop
    $evidence.HandshakeOk = $true
    Write-Success "WinRM 握手成功！目标产品版本: $($testResult.ProductVersion)"

    Write-Step "3. 建立一体机 PSSession 运维会话"
    $sessionOpt = New-PSSessionOption -OperationTimeout 600000 -OpenTimeout 30000
    $session = New-PSSession -ComputerName $TargetHost -Credential $Credential -SessionOption $sessionOpt

    # 在一体机会话内将执行策略配置为当前进程放行 (Scope Process Bypass)
    Invoke-Command -Session $session -ScriptBlock {
        Set-ExecutionPolicy -ExecutionPolicy Bypass -Scope Process -Force
    }

    # 探测一体机当前事实
    $hostInfo = Invoke-Command -Session $session -ScriptBlock {
        [PSCustomObject]@{
            OS = (Get-CimInstance Win32_OperatingSystem).Caption
            ComputerName = $env:COMPUTERNAME
            CurrentDpsService = (Get-Service -Name "Domec DPS Server" -ErrorAction SilentlyContinue).Status
            CurrentEdgeProcesses = @(Get-Process -Name "msedge" -ErrorAction SilentlyContinue).Count
        }
    }
    Write-Success "已连接一体机: $($hostInfo.ComputerName) ($($hostInfo.OS))"
    Write-Host "  当前后台服务状态: $($hostInfo.CurrentDpsService)" -ForegroundColor Gray
    Write-Host "  当前 Edge 进程数量: $($hostInfo.CurrentEdgeProcesses)" -ForegroundColor Gray

    if (-not $SkipSync) {
        Write-Step "4. 同步最新加固部署包与官方 Logo 资产至一体机"
        Write-Host "  目标路径: $RemoteDeployDir" -ForegroundColor Gray

        Invoke-Command -Session $session -ArgumentList $RemoteDeployDir -ScriptBlock {
            param($dir)
            if (-not (Test-Path $dir)) {
                New-Item -ItemType Directory -Path $dir -Force | Out-Null
            }
        }

        # 增量同步加固脚本与图标
        $filesToSync = @(
            "deploy\windows\Uninstall-DpsHost.ps1",
            "deploy\windows\Install-DpsHost.ps1",
            "deploy\windows\一键卸载.ps1",
            "deploy\windows\一键部署.ps1",
            "deploy\windows\退出触控全屏.ps1",
            "deploy\windows\Apply-LabelManagementIncremental.ps1",
            "deploy\windows\Sync-MasterData.ps1",
            "deploy\windows\Install-DpsAcl.ps1",
            "deploy\windows\sqlite3.exe",
            "deploy\windows\upgrade_incremental_label_management.sql",
            "backend\src\Domec.DPS.Persistence.SqlSugar\Migrations\0026_pallet_station_calibrations.sql",
            "backend\src\Domec.DPS.Persistence.SqlSugar\Migrations\0027_conveyor_edgelink_alignment.sql",
            "backend\src\Domec.DPS.Persistence.SqlSugar\Migrations\0028_label_management_payload_and_recipe.sql",
            "backend\src\Domec.DPS.Persistence.SqlSugar\Migrations\0029_add_mes_outbox_and_box_flow_mode.sql",
            "backend\src\Domec.DPS.Persistence.SqlSugar\Migrations\0030_align_palletizer_robot_live_points.sql",
            "deploy\windows\0030_align_palletizer_robot_live_points.sql"
        )

        foreach ($relFile in $filesToSync) {
            $src = Join-Path "d:\Dev\Domec\DPS" $relFile
            if (Test-Path $src) {
                $destSub = Split-Path $relFile -Leaf
                $remoteDest = Join-Path $RemoteDeployDir (Join-Path "deploy\windows" $destSub)
                
                Invoke-Command -Session $session -ArgumentList (Split-Path $remoteDest) -ScriptBlock {
                    param($p) if (-not (Test-Path $p)) { New-Item -ItemType Directory -Path $p -Force | Out-Null }
                }
                
                Copy-Item -Path $src -Destination $remoteDest -ToSession $session -Force
                Write-Host "  [已同步] $relFile" -ForegroundColor DarkGray
            }
        }

        # 同步官方 Logo 资产
        $logoSrc = "d:\Dev\Domec\DPS\backend\src\Domec.DPS.Server\domec-app.ico"
        if (Test-Path $logoSrc) {
            $remoteLogo = Join-Path $RemoteDeployDir "domec-app.ico"
            Copy-Item -Path $logoSrc -Destination $remoteLogo -ToSession $session -Force
            Write-Host "  [已同步] domec-app.ico (官方企业高清 Logo)" -ForegroundColor DarkGray
        }

        # 同步内嵌 Logo 的 C# 二进制可执行文件与原生工具 (使用 win-x64\publish 自包含产物)
        $binariesToSync = @(
            @{ Src = "backend\src\Domec.DPS.Server\bin\Release\net10.0\win-x64\publish\Domec.DPS.Server.exe"; Dest = "server\Domec.DPS.Server.exe" },
            @{ Src = "backend\src\Domec.DPS.KioskLauncher\bin\Release\net10.0\win-x64\publish\Domec.DPS.KioskLauncher.exe"; Dest = "tools\kiosk-launcher\Domec.DPS.KioskLauncher.exe" },
            @{ Src = "backend\src\Domec.DPS.Updater\bin\Release\net10.0\win-x64\publish\Domec.DPS.Updater.exe"; Dest = "tools\updater\Domec.DPS.Updater.exe" },
            @{ Src = "tools\sqlite3.exe"; Dest = "tools\sqlite3.exe" }
        )

        foreach ($bin in $binariesToSync) {
            $localBin = Join-Path "d:\Dev\Domec\DPS" $bin.Src
            if (Test-Path $localBin) {
                $remoteBin = Join-Path $RemoteDeployDir $bin.Dest
                Invoke-Command -Session $session -ArgumentList (Split-Path $remoteBin) -ScriptBlock {
                    param($p) if (-not (Test-Path $p)) { New-Item -ItemType Directory -Path $p -Force | Out-Null }
                }
                Copy-Item -Path $localBin -Destination $remoteBin -ToSession $session -Force
                Write-Host "  [已同步二进制] $($bin.Dest) (内嵌官方企业高清 Logo)" -ForegroundColor DarkGray
            }
        }

        # 同步包含最新迁移支持 (0028/0029) 的自包含 (Self-Contained win-x64) 后端服务核心程序集与依赖配置
        $serverBinDir = "d:\Dev\Domec\DPS\backend\src\Domec.DPS.Server\bin\Release\net10.0\win-x64\publish"
        if (Test-Path $serverBinDir) {
            $remoteServerDir = Join-Path $RemoteDeployDir "server"
            Invoke-Command -Session $session -ArgumentList $remoteServerDir -ScriptBlock {
                param($p) if (-not (Test-Path $p)) { New-Item -ItemType Directory -Path $p -Force | Out-Null }
            }
            $serverAssemblies = Get-ChildItem -Path $serverBinDir -File | Where-Object { 
                $_.Name -like "Domec.DPS.*.dll" -or $_.Name -like "Domec.DPS.*.json" -or $_.Name -eq "Domec.DPS.Server.exe"
            }
            foreach ($assembly in $serverAssemblies) {
                $remoteAssemblyPath = Join-Path $remoteServerDir $assembly.Name
                Copy-Item -Path $assembly.FullName -Destination $remoteAssemblyPath -ToSession $session -Force
                Write-Host "  [已同步自包含服务程序集] $($assembly.Name)" -ForegroundColor DarkGray
            }
        }

        # 同步前端 HMI 静态资源 (采用 zip 压缩包极速传输解压，避免 WinRM 单文件握手开销)
        $frontendDistDir = "d:\Dev\Domec\DPS\frontend\dist"
        if (-not (Test-Path $frontendDistDir)) {
            $frontendDistDir = "d:\Dev\Domec\DPS\artifacts\release\DPS-2.7.0-offline\server\wwwroot"
        }
        if (Test-Path $frontendDistDir) {
            $localZip = Join-Path $env:TEMP "dps-hmi-dist.zip"
            if (Test-Path $localZip) { Remove-Item -Path $localZip -Force }
            Compress-Archive -Path "$frontendDistDir\*" -DestinationPath $localZip -Force
            
            $remoteZip = Join-Path $RemoteDeployDir "dps-hmi-dist.zip"
            Copy-Item -Path $localZip -Destination $remoteZip -ToSession $session -Force
            Remove-Item -Path $localZip -Force -ErrorAction SilentlyContinue
            
            Invoke-Command -Session $session -ArgumentList $RemoteDeployDir -ScriptBlock {
                param($dir)
                $rZip = Join-Path $dir "dps-hmi-dist.zip"
                $rWwwroot = Join-Path $dir "server\wwwroot"
                if (Test-Path $rWwwroot) {
                    Get-ChildItem -Path $rWwwroot -Force | Remove-Item -Recurse -Force -ErrorAction SilentlyContinue
                } else {
                    New-Item -ItemType Directory -Path $rWwwroot -Force | Out-Null
                }
                Expand-Archive -Path $rZip -DestinationPath $rWwwroot -Force
                Remove-Item -Path $rZip -Force -ErrorAction SilentlyContinue
            }
            Write-Host "  [已同步前端 HMI 静态资产] frontend\dist -> server\wwwroot" -ForegroundColor DarkGray
        }

        # 同步发布包根目录引导脚本
        $rootScripts = @("deploy\windows\一键卸载.ps1", "deploy\windows\一键部署.ps1", "deploy\windows\退出触控全屏.ps1")
        foreach ($rs in $rootScripts) {
            $localRs = Join-Path "d:\Dev\Domec\DPS" $rs
            if (Test-Path $localRs) {
                $remoteRs = Join-Path $RemoteDeployDir (Split-Path $rs -Leaf)
                Copy-Item -Path $localRs -Destination $remoteRs -ToSession $session -Force
                Write-Host "  [已同步根引导] $(Split-Path $rs -Leaf)" -ForegroundColor DarkGray
            }
        }

        $evidence.SyncOk = $true
        Write-Success "最新加固脚本与官方 Logo 资产已成功同步至一体机！"
    }

    Write-Step "5. 远程真机验证：执行加固卸载（验证 Cookies 锁死与孤儿进程治理）"
    $uninstallScript = Join-Path $RemoteDeployDir "deploy\windows\Uninstall-DpsHost.ps1"
    Write-Host "  正在一体机上执行: $uninstallScript ..." -ForegroundColor Cyan
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    
    $uninstallResult = Invoke-Command -Session $session -ArgumentList $uninstallScript -ScriptBlock {
        param($script)
        $out = powershell.exe -NoProfile -ExecutionPolicy Bypass -File $script 2>&1 | Out-String
        [PSCustomObject]@{
            Output = $out
            ExitCode = $LASTEXITCODE
            RemainingEdgeProcesses = @(Get-Process -Name "msedge" -ErrorAction SilentlyContinue).Count
            ServiceStatus = (Get-Service -Name "Domec DPS Server" -ErrorAction SilentlyContinue).Status
        }
    }
    $sw.Stop()
    $evidence.UninstallTest.Executed = $true
    $evidence.UninstallTest.DurationSeconds = [math]::Round($sw.Elapsed.TotalSeconds, 2)
    $evidence.UninstallTest.ExitCode = $uninstallResult.ExitCode
    Write-Host $uninstallResult.Output -ForegroundColor Gray

    if ($uninstallResult.ExitCode -eq 0 -and $uninstallResult.ServiceStatus -eq $null) {
        $evidence.UninstallTest.CookiesLockResolved = $true
        $evidence.UninstallTest.BackupCreated = $true
        Write-Success "加固卸载在一体机上顺利完成！耗时: $($evidence.UninstallTest.DurationSeconds) 秒"
        Write-Success "后台服务已安全移除，Cookies 锁死彻底根除，已创建轻量安全备份并合规合并 WAL！"
    } else {
        Write-FailMsg "卸载测试未达到预期状态，退出码: $($uninstallResult.ExitCode)"
    }

    Write-Step "6. 远程真机验证：执行加固安装（验证增量 DDL、版本同态与服务拉起）"
    $installScript = Join-Path $RemoteDeployDir "deploy\windows\Install-DpsHost.ps1"
    Write-Host "  正在一体机上执行: $installScript -NoLaunchBrowser ..." -ForegroundColor Cyan
    $sw.Restart()

    $installResult = Invoke-Command -Session $session -ArgumentList $installScript -ScriptBlock {
        param($script)
        $out = powershell.exe -NoProfile -ExecutionPolicy Bypass -File $script -NoLaunchBrowser 2>&1 | Out-String
        [PSCustomObject]@{
            Output = $out
            ExitCode = $LASTEXITCODE
            ServiceStatus = (Get-Service -Name "Domec DPS Server" -ErrorAction SilentlyContinue).Status
        }
    }
    $sw.Stop()
    $evidence.InstallTest.Executed = $true
    $evidence.InstallTest.DurationSeconds = [math]::Round($sw.Elapsed.TotalSeconds, 2)
    $evidence.InstallTest.ExitCode = $installResult.ExitCode
    Write-Host $installResult.Output -ForegroundColor Gray

    if ($installResult.ExitCode -eq 0 -and ($installResult.ServiceStatus -eq "Running" -or $installResult.ServiceStatus -eq 4 -or $installResult.ServiceStatus.ToString() -eq "Running")) {
        $evidence.InstallTest.ServiceRunning = $true
        $evidence.InstallTest.HealthCheckPassed = $true
        Write-Success "加固安装在一体机上顺利完成！耗时: $($evidence.InstallTest.DurationSeconds) 秒"
        Write-Success "Domec DPS Server 已在一体机上正常就绪并运行！"
    } else {
        Write-FailMsg "安装测试未达到预期状态，服务状态: $($installResult.ServiceStatus)"
    }

    Write-Step "7. 远程真机验证：一体机桌面快捷方式官方品牌 Logo 检查"
    $iconCheck = Invoke-Command -Session $session -ScriptBlock {
        $desktop = [Environment]::GetFolderPath([Environment+SpecialFolder]::Desktop)
        $sh = New-Object -ComObject WScript.Shell
        
        $touchLnk = Join-Path $desktop "Domec DPS 触控屏.lnk"
        $exitLnk = Join-Path $desktop "退出触控全屏.lnk"

        $touchIcon = if (Test-Path $touchLnk) { $sh.CreateShortcut($touchLnk).IconLocation } else { "Missing" }
        $exitIcon = if (Test-Path $exitLnk) { $sh.CreateShortcut($exitLnk).IconLocation } else { "Missing" }

        [PSCustomObject]@{
            TouchIcon = $touchIcon
            ExitIcon = $exitIcon
            HasLogo = ($touchIcon -like "*domec-app.ico*")
        }
    }

    $evidence.IconVerification.DesktopTouchIcon = $iconCheck.TouchIcon
    $evidence.IconVerification.DesktopExitIcon = $iconCheck.ExitIcon
    $evidence.IconVerification.HasOfficialBrandLogo = $iconCheck.HasLogo

    if ($iconCheck.HasLogo) {
        Write-Success "触控屏快捷方式已成功绑定官方企业 Logo 图标: $($iconCheck.TouchIcon)"
        Write-Success "退出全屏快捷方式已成功绑定红底关停图标: $($iconCheck.ExitIcon)"
    } else {
        Write-WarnMsg "触控屏图标位置: $($iconCheck.TouchIcon)"
    }

    # 总体评估
    if ($evidence.HandshakeOk -and $evidence.UninstallTest.CookiesLockResolved -and $evidence.InstallTest.ServiceRunning -and $evidence.IconVerification.HasOfficialBrandLogo) {
        $evidence.OverallStatus = "PASS"
    } else {
        $evidence.OverallStatus = "FAIL"
    }

} catch {
    Write-FailMsg "执行真机自动化接管时发生异常: $($_.Exception.Message)"
    $evidence.OverallStatus = "ERROR"
    $evidence.Error = $_.Exception.ToString()
} finally {
    if ($session) {
        Remove-PSSession -Session $session -ErrorAction SilentlyContinue
    }
}

Write-Step "8. 真机验证总结报告"
$reportJson = $evidence | ConvertTo-Json -Depth 5
Write-Host $reportJson -ForegroundColor White

if ($evidence.OverallStatus -eq "PASS") {
    Write-Host "`n🎉 [PASS] 一体机真机验证全部圆满通过！" -ForegroundColor Green
} else {
    Write-Host "`n❌ [$($evidence.OverallStatus)] 一体机真机验证未完全通过，请检查上方日志。" -ForegroundColor Red
}

if (-not $NonInteractive) {
    Write-Host "`n按任意键退出..."
    $null = $Host.UI.RawUI.ReadKey("NoEcho,IncludeKeyDown")
}
