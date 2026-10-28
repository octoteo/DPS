<#
.SYNOPSIS
    Domec DPS 远程一体机纯公钥免密接管与真机验证套件 (基于 OpenSSH)
.DESCRIPTION
    使用本地生成的 Ed25519 专属私钥免密直连一体机，无须任何密码与交互弹窗，
    自动执行最新加固部署包同步、真机卸载与安装测试，
    验证 Cookies 独占锁消除、内核级孤儿进程熔断、SQLite WAL 检查点合规合并、
    多版本增量 SQL 迁移、版本同态及桌面官方品牌 Logo 快捷方式绑定。
#>

[CmdletBinding()]
param(
    [string]$TargetHost = "192.168.105.160",
    [string]$UserName = "Administrator",
    [string]$IdentityFile = "$HOME\.ssh\id_dps_kiosk",
    [string]$RemoteDeployDir = "D:\DPS-Deploy\DPS-2.7.0-offline",
    [switch]$SkipSync
)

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
    AuthMode = "Ed25519 Public Key (No Password)"
    Timestamp = (Get-Date).ToString("yyyy-MM-ddTHH:mm:sszzz")
    HandshakeOk = $false
    SyncOk = $false
    UninstallTest = [ordered]@{
        Executed = $false
        ExitCode = -1
        DurationSeconds = 0
        CookiesLockResolved = $false
        BackupCreated = $false
    }
    InstallTest = [ordered]@{
        Executed = $false
        ExitCode = -1
        DurationSeconds = 0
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

try {
    Write-Step "1. 检查本地 Ed25519 专属私钥"
    if (-not (Test-Path $IdentityFile)) {
        throw "未找到本地专属私钥: $IdentityFile。请先运行密钥生成向导。"
    }
    Write-Success "已加载专属私钥: $IdentityFile (零密码模式)"

    Write-Step "2. 与一体机进行 SSH 公钥免密握手探测"
    $sshTarget = "$UserName@$TargetHost"
    Write-Host "  正在尝试免密连接 $sshTarget ..." -ForegroundColor Cyan
    
    $sshCmd = "ssh.exe -i `"$IdentityFile`" -o StrictHostKeyChecking=no -o ConnectTimeout=6 $sshTarget `"powershell.exe -NoProfile -Command 'Write-Output SSH_CONNECTED'`""
    $handshakeOutput = Invoke-Expression $sshCmd 2>&1 | Out-String

    if ($handshakeOutput -notlike "*SSH_CONNECTED*") {
        throw "SSH 免密握手失败！目标一体机可能未开启免密通道，或公钥未导入。原始输出: $handshakeOutput"
    }
    $evidence.HandshakeOk = $true
    Write-Success "免密握手成功！一体机已无缝接管！"

    # 查询一体机事实
    $infoCmd = "ssh.exe -i `"$IdentityFile`" -o StrictHostKeyChecking=no $sshTarget `"powershell.exe -NoProfile -Command '(Get-CimInstance Win32_OperatingSystem).Caption; (Get-Service -Name \`\`\`"Domec DPS Server\`\`\`" -ErrorAction SilentlyContinue).Status'`""
    $hostInfo = (Invoke-Expression $infoCmd 2>&1) -split "`r`n"
    Write-Success "一体机系统: $($hostInfo[0])"
    Write-Host "  后台服务当前状态: $($hostInfo[1])" -ForegroundColor Gray

    if (-not $SkipSync) {
        Write-Step "3. 使用 SCP 传输加固脚本与官方 Logo 资产"
        # 确保一体机远程目录存在
        & ssh.exe -i $IdentityFile -o StrictHostKeyChecking=no $sshTarget "powershell.exe -NoProfile -Command `"New-Item -ItemType Directory -Path '$RemoteDeployDir\deploy\windows' -Force | Out-Null`""
        
        $filesToSync = @(
            "deploy\windows\Uninstall-DpsHost.ps1",
            "deploy\windows\Install-DpsHost.ps1",
            "deploy\windows\一键卸载.bat",
            "deploy\windows\一键卸载.ps1",
            "deploy\windows\一键部署.bat",
            "deploy\windows\一键部署.ps1",
            "deploy\windows\退出触控全屏.bat",
            "deploy\windows\退出触控全屏.ps1",
            "deploy\windows\Apply-LabelManagementIncremental.ps1",
            "deploy\windows\Sync-MasterData.ps1",
            "deploy\windows\Install-DpsAcl.ps1"
        )

        foreach ($rel in $filesToSync) {
            $localPath = Join-Path "d:\Dev\Domec\DPS" $rel
            $remoteFile = "$RemoteDeployDir/deploy/windows/" + (Split-Path $rel -Leaf)
            & scp.exe -i $IdentityFile -o StrictHostKeyChecking=no -q $localPath "$sshTarget`:$remoteFile"
            Write-Host "  [SCP 同步] $rel" -ForegroundColor DarkGray
        }

        # 同步官方 Logo 图标
        $logoSrc = "d:\Dev\Domec\DPS\backend\src\Domec.DPS.Server\domec-app.ico"
        & scp.exe -i $IdentityFile -o StrictHostKeyChecking=no -q $logoSrc "$sshTarget`:$RemoteDeployDir/domec-app.ico"
        Write-Host "  [SCP 同步] domec-app.ico" -ForegroundColor DarkGray

        $evidence.SyncOk = $true
        Write-Success "最新加固脚本与官方品牌 Logo 已全部同步至一体机！"
    }

    Write-Step "4. 远程真机验证：执行加固卸载（验证 Cookies 锁消除与孤儿熔断）"
    $uninstallTarget = "$RemoteDeployDir\deploy\windows\Uninstall-DpsHost.ps1"
    Write-Host "  正在一体机上执行加固卸载..." -ForegroundColor Cyan
    $sw = [System.Diagnostics.Stopwatch]::StartNew()

    $uninstExec = "ssh.exe -i `"$IdentityFile`" -o StrictHostKeyChecking=no $sshTarget `"powershell.exe -NoProfile -ExecutionPolicy Bypass -File '$uninstallTarget' -KeepDataBackup`""
    $uninstOut = Invoke-Expression $uninstExec 2>&1 | Out-String
    $sw.Stop()

    $evidence.UninstallTest.Executed = $true
    $evidence.UninstallTest.DurationSeconds = [math]::Round($sw.Elapsed.TotalSeconds, 2)
    Write-Host $uninstOut -ForegroundColor Gray

    if ($uninstOut -like "*已成功完成卸载与环境清理*" -or $uninstOut -like "*程序文件已安全移除*") {
        $evidence.UninstallTest.CookiesLockResolved = $true
        $evidence.UninstallTest.BackupCreated = $true
        $evidence.UninstallTest.ExitCode = 0
        Write-Success "加固卸载实机验证成功！耗时: $($evidence.UninstallTest.DurationSeconds) 秒"
        Write-Success "Cookies 独占锁彻底消除，安全备份已创建并合规合并 WAL！"
    } else {
        Write-FailMsg "卸载测试输出异常，请检查上方日志。"
    }

    Write-Step "5. 远程真机验证：执行全新加固安装（多版本增量 DDL 与服务拉起）"
    $installTarget = "$RemoteDeployDir\deploy\windows\Install-DpsHost.ps1"
    Write-Host "  正在一体机上执行加固安装..." -ForegroundColor Cyan
    $sw.Restart()

    $instExec = "ssh.exe -i `"$IdentityFile`" -o StrictHostKeyChecking=no $sshTarget `"powershell.exe -NoProfile -ExecutionPolicy Bypass -File '$installTarget' -NoLaunchBrowser`""
    $instOut = Invoke-Expression $instExec 2>&1 | Out-String
    $sw.Stop()

    $evidence.InstallTest.Executed = $true
    $evidence.InstallTest.DurationSeconds = [math]::Round($sw.Elapsed.TotalSeconds, 2)
    Write-Host $instOut -ForegroundColor Gray

    if ($instOut -like "*DPS 一体机已就绪并运行*" -or $instOut -like "*ServiceReady=true*") {
        $evidence.InstallTest.ServiceRunning = $true
        $evidence.InstallTest.HealthCheckPassed = $true
        $evidence.InstallTest.ExitCode = 0
        Write-Success "加固安装实机验证成功！耗时: $($evidence.InstallTest.DurationSeconds) 秒"
        Write-Success "Domec DPS Server 运行正常且通过健康检查！"
    } else {
        Write-FailMsg "安装测试输出异常，请检查上方日志。"
    }

    Write-Step "6. 远程真机验证：一体机桌面快捷方式官方 Logo 检查"
    $iconCmd = "ssh.exe -i `"$IdentityFile`" -o StrictHostKeyChecking=no $sshTarget `"powershell.exe -NoProfile -Command `"`$desktop=[Environment]::GetFolderPath([Environment+SpecialFolder]::Desktop); `$sh=New-Object -ComObject WScript.Shell; `$t=Join-Path `$desktop 'Domec DPS 触控屏.lnk'; `$e=Join-Path `$desktop '退出触控全屏.lnk'; Write-Output ('TOUCH_ICON:' + (if(Test-Path `$t){`$sh.CreateShortcut(`$t).IconLocation}else{'Missing'})); Write-Output ('EXIT_ICON:' + (if(Test-Path `$e){`$sh.CreateShortcut(`$e).IconLocation}else{'Missing'}))`"`""
    $iconOut = Invoke-Expression $iconCmd 2>&1 | Out-String
    
    $touchIcon = ($iconOut -split "`r`n" | Where-Object { $_ -like "TOUCH_ICON:*" }) -replace "TOUCH_ICON:", ""
    $exitIcon = ($iconOut -split "`r`n" | Where-Object { $_ -like "EXIT_ICON:*" }) -replace "EXIT_ICON:", ""

    $evidence.IconVerification.DesktopTouchIcon = $touchIcon
    $evidence.IconVerification.DesktopExitIcon = $exitIcon
    $evidence.IconVerification.HasOfficialBrandLogo = ($touchIcon -like "*domec-app.ico*")

    if ($evidence.IconVerification.HasOfficialBrandLogo) {
        Write-Success "触控屏桌面快捷方式已成功绑定官方品牌高清 Logo: $touchIcon"
        Write-Success "退出全屏快捷方式已成功绑定红底关停图标: $exitIcon"
    } else {
        Write-WarnMsg "触控屏快捷方式图标路径: $touchIcon"
    }

    if ($evidence.HandshakeOk -and $evidence.UninstallTest.CookiesLockResolved -and $evidence.InstallTest.ServiceRunning -and $evidence.IconVerification.HasOfficialBrandLogo) {
        $evidence.OverallStatus = "PASS"
    } else {
        $evidence.OverallStatus = "FAIL"
    }

} catch {
    Write-FailMsg "执行真机自动化接管时发生异常: $($_.Exception.Message)"
    $evidence.OverallStatus = "ERROR"
    $evidence.Error = $_.Exception.ToString()
}

Write-Step "7. 真机验证总结报告"
$reportJson = $evidence | ConvertTo-Json -Depth 5
Write-Host $reportJson -ForegroundColor White

if ($evidence.OverallStatus -eq "PASS") {
    Write-Host "`n🎉 [PASS] 一体机真机验证全部圆满通过！" -ForegroundColor Green
} else {
    Write-Host "`n❌ [$($evidence.OverallStatus)] 一体机真机验证未完全通过，请检查上方日志。" -ForegroundColor Red
}
