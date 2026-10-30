#requires -Version 5.1
<#
.SYNOPSIS
    DPS 前台触控守护、进程锁治理、真机桌面截屏与自动化运维模块 (Dps.Kiosk)
.DESCRIPTION
    集成工控触摸屏 Edge 孤儿进程治理、Cookies 文件锁自愈、桌面企业 Logo 图标绑定与双胞胎排查、
    Session 1 交互式桌面无闪烁截屏及前台全屏触控自动化登录能力。
#>

function Stop-DpsEdgeOrphans {
    <#
    .SYNOPSIS
        靶向查杀残留的 Edge 孤儿进程树，解除 Cookies 数据库写入排他锁
    #>
    [CmdletBinding()]
    param()

    $processes = @(Get-Process -Name "msedge" -ErrorAction SilentlyContinue)
    $killedCount = $processes.Count
    if ($killedCount -gt 0) {
        $processes | Stop-Process -Force -ErrorAction SilentlyContinue
    }

    # 验证 Cookies 锁状态
    $cookiesUnlocked = $true
    $cookiesPath = "$env:LOCALAPPDATA\Microsoft\Edge\User Data\Default\Network\Cookies"
    if (Test-Path -LiteralPath $cookiesPath) {
        try {
            [System.IO.File]::Open($cookiesPath, 'Open', 'ReadWrite', 'None').Dispose()
        } catch {
            $cookiesUnlocked = $false
        }
    }

    return [PSCustomObject]@{
        OrphanEdgeProcessesKilled = $killedCount
        CookiesLockResolved = $cookiesUnlocked
    }
}

function Test-DpsShortcutIcons {
    <#
    .SYNOPSIS
        全面检查工控桌面快捷方式、企业高清 Logo 绑定及双胞胎重复图标（支持本地与远程探测）
    #>
    [CmdletBinding()]
    param(
        [string]$TargetHost = ""
    )

    if (-not [string]::IsNullOrWhiteSpace($TargetHost) -and $TargetHost -ne "localhost" -and $TargetHost -ne "127.0.0.1") {
        $session = New-DpsRemoteSession -TargetHost $TargetHost
        try {
            $sb = [scriptblock]::Create("function Test-DpsShortcutIcons { ${function:Test-DpsShortcutIcons} }; Test-DpsShortcutIcons")
            return Invoke-Command -Session $session -ScriptBlock $sb
        } finally {
            Remove-PSSession -Session $session -ErrorAction SilentlyContinue
        }
    }

    $userDesktop = [Environment]::GetFolderPath([Environment+SpecialFolder]::Desktop)
    $publicDesktop = [Environment]::GetFolderPath([Environment+SpecialFolder]::CommonDesktopDirectory)

    $touchLnkIcon = "Missing"
    $exitLnkIcon = "Missing"
    $userDuplicates = @()

    $shortcutNames = @("Domec DPS 触控屏.lnk", "DPS 触控屏全屏.lnk", "退出触控全屏.lnk")

    # 检查当前用户桌面中是否存在幽灵残留（双胞胎图标的罪魁祸首）
    foreach ($name in $shortcutNames) {
        $p = Join-Path $userDesktop $name
        if (Test-Path -LiteralPath $p) {
            $userDuplicates += $name
        }
    }

    $wsh = New-Object -ComObject WScript.Shell
    try {
        # 优先读取公共桌面中托管的规范快捷方式
        $touchPath = Join-Path $publicDesktop "DPS 触控屏全屏.lnk"
        if (-not (Test-Path -LiteralPath $touchPath)) {
            $touchPath = Join-Path $publicDesktop "Domec DPS 触控屏.lnk"
        }
        if (-not (Test-Path -LiteralPath $touchPath)) {
            $touchPath = Join-Path $userDesktop "DPS 触控屏全屏.lnk"
        }

        if (Test-Path -LiteralPath $touchPath) {
            $sc = $wsh.CreateShortcut($touchPath)
            $touchLnkIcon = $sc.IconLocation
        }

        $exitPath = Join-Path $publicDesktop "退出触控全屏.lnk"
        if (-not (Test-Path -LiteralPath $exitPath)) {
            $exitPath = Join-Path $userDesktop "退出触控全屏.lnk"
        }
        if (Test-Path -LiteralPath $exitPath) {
            $sc = $wsh.CreateShortcut($exitPath)
            $exitLnkIcon = $sc.IconLocation
        }
    } finally {
        [System.Runtime.InteropServices.Marshal]::ReleaseComObject($wsh) | Out-Null
    }

    $hasBrandLogo = ($touchLnkIcon -like "*domec-app.ico*")
    $hasDuplicate = (@($userDuplicates).Count -gt 0)

    return [PSCustomObject]@{
        DesktopTouchIcon     = $touchLnkIcon
        DesktopExitIcon      = $exitLnkIcon
        HasOfficialBrandLogo = $hasBrandLogo
        HasDuplicateIcons    = $hasDuplicate
        UserDuplicates       = ($userDuplicates -join ", ")
    }
}

function Repair-DpsShortcutIcons {
    <#
    .SYNOPSIS
        一键自愈快捷方式：根除用户桌面双胞胎残留，确保公共桌面唯一企业 Logo 快捷方式
    #>
    [CmdletBinding()]
    param(
        [string]$TargetHost = ""
    )

    if (-not [string]::IsNullOrWhiteSpace($TargetHost) -and $TargetHost -ne "localhost" -and $TargetHost -ne "127.0.0.1") {
        $session = New-DpsRemoteSession -TargetHost $TargetHost
        try {
            $sb = [scriptblock]::Create("function Repair-DpsShortcutIcons { ${function:Repair-DpsShortcutIcons} }; Repair-DpsShortcutIcons")
            return Invoke-Command -Session $session -ScriptBlock $sb
        } finally {
            Remove-PSSession -Session $session -ErrorAction SilentlyContinue
        }
    }

    $userDesktop = [Environment]::GetFolderPath([Environment+SpecialFolder]::Desktop)
    $publicDesktop = [Environment]::GetFolderPath([Environment+SpecialFolder]::CommonDesktopDirectory)

    $cleanedDuplicates = @()
    $candidateNames = @("Domec DPS 触控屏.lnk", "DPS 触控屏全屏.lnk", "退出触控全屏.lnk")

    # 1. 彻底清除当前用户桌面历史重复残留
    foreach ($name in $candidateNames) {
        $p = Join-Path $userDesktop $name
        if (Test-Path -LiteralPath $p) {
            Remove-Item -LiteralPath $p -Force -ErrorAction SilentlyContinue
            $cleanedDuplicates += $p
        }
    }

    # 2. 检查并确保公共桌面标准快捷方式完好
    $installRoot = "C:\Program Files\Domec\DPS\current"
    $launcherExe = Join-Path $installRoot "launcher\Domec.DPS.KioskLauncher.exe"
    $logoIco = Join-Path $installRoot "server\wwwroot\assets\domec-app.ico"
    $exitScript = "C:\DPS-Deploy\DPS-2.7.0-offline\deploy\windows\退出触控全屏.ps1"
    if (-not (Test-Path -LiteralPath $exitScript)) {
        $exitScript = Join-Path $installRoot "deploy\windows\退出触控全屏.ps1"
    }

    $createdShortcuts = @()
    $wsh = New-Object -ComObject WScript.Shell
    try {
        if (Test-Path -LiteralPath $launcherExe) {
            $touchLnk = Join-Path $publicDesktop "DPS 触控屏全屏.lnk"
            $sc = $wsh.CreateShortcut($touchLnk)
            $sc.TargetPath = $launcherExe
            $sc.Arguments = "--url http://127.0.0.1:5080/ --edge-kiosk-type=fullscreen"
            $sc.WorkingDirectory = Split-Path -Parent $launcherExe
            $sc.Description = "Domec DPS 智能码垛工控触控屏全屏工作站"
            if (Test-Path -LiteralPath $logoIco) {
                $sc.IconLocation = "$logoIco,0"
            }
            $sc.Save()
            $createdShortcuts += $touchLnk
        }

        if (Test-Path -LiteralPath $exitScript) {
            $exitLnk = Join-Path $publicDesktop "退出触控全屏.lnk"
            $sc = $wsh.CreateShortcut($exitLnk)
            $sc.TargetPath = "powershell.exe"
            $sc.Arguments = "-NoProfile -ExecutionPolicy Bypass -File `"$exitScript`""
            $sc.WorkingDirectory = Split-Path -Parent $exitScript
            $sc.Description = "安全退出触控全屏并返回 Windows 桌面"
            $sc.IconLocation = "C:\Windows\system32\shell32.dll,27"
            $sc.Save()
            $createdShortcuts += $exitLnk
        }
    } finally {
        [System.Runtime.InteropServices.Marshal]::ReleaseComObject($wsh) | Out-Null
    }

    return [PSCustomObject]@{
        Status               = "Repaired"
        CleanedUserResiduals = ($cleanedDuplicates -join "; ")
        PublicShortcuts      = ($createdShortcuts -join "; ")
    }
}

function Capture-DpsScreen {
    <#
    .SYNOPSIS
        捕获工控机 Session 1 交互式桌面全屏截图（支持本地与纯离线 WinRM 远程调用）
    .DESCRIPTION
        利用 Windows 计划任务以交互式管理员特权（/it）在物理桌面无闪烁捕获真实屏幕，
        自动解决 WinRM Session 0 黑屏局限，并防御 GDI+ Bitmap 标量构造器参数类型绑定异常。
    #>
    [CmdletBinding()]
    param(
        [string]$TargetHost = "",
        [string]$OutFile = ""
    )

    if (-not [string]::IsNullOrWhiteSpace($TargetHost) -and $TargetHost -ne "localhost" -and $TargetHost -ne "127.0.0.1") {
        $session = New-DpsRemoteSession -TargetHost $TargetHost
        try {
            Write-Host "正在远程调度一体机 ($TargetHost) 执行前台桌面截屏..." -ForegroundColor Cyan
            $sb = [scriptblock]::Create("function Capture-DpsScreen { ${function:Capture-DpsScreen} }; Capture-DpsScreen")
            $remoteResult = Invoke-Command -Session $session -ScriptBlock $sb

            if ($remoteResult.Status -eq "Success" -and (-not [string]::IsNullOrWhiteSpace($remoteResult.RemoteFilePath))) {
                $destPath = $OutFile
                if ([string]::IsNullOrWhiteSpace($destPath)) {
                    $timestamp = Get-Date -Format "yyyyMMdd_HHmmss"
                    $destPath = Join-Path (Get-Location) "kiosk_screen_${TargetHost}_${timestamp}.png"
                }

                Copy-Item -LiteralPath $remoteResult.RemoteFilePath -Destination $destPath -FromSession $session -Force
                Write-Host "  [OK] 远程截图已成功下载至: $destPath" -ForegroundColor Green

                # 提取下载后的本地图像元数据
                $res = "Unknown"
                try {
                    Add-Type -AssemblyName System.Drawing -ErrorAction SilentlyContinue
                    $img = [System.Drawing.Image]::FromFile($destPath)
                    $res = "$($img.Width)x$($img.Height)"
                    $img.Dispose()
                } catch {
                    $res = if ($remoteResult.Resolution) { $remoteResult.Resolution } else { "Unknown" }
                }

                # 清理远端临时图片
                Invoke-Command -Session $session -ArgumentList $remoteResult.RemoteFilePath -ScriptBlock {
                    param($p) Remove-Item -LiteralPath $p -Force -ErrorAction SilentlyContinue
                }

                return [PSCustomObject]@{
                    Status     = "Success"
                    TargetHost = $TargetHost
                    LocalFile  = $destPath
                    Resolution = $res
                    SizeBytes  = (Get-Item -LiteralPath $destPath).Length
                    CapturedAt = $remoteResult.CapturedAt
                }
            } else {
                throw "远程一体机未能成功生成截屏: $($remoteResult.Error)"
            }
        } finally {
            Remove-PSSession -Session $session -ErrorAction SilentlyContinue
        }
    }

    # 本地执行模式（通过计划任务保证在 Session 1 桌面渲染上下文中捕获）
    $tempScript = "C:\ProgramData\Domec\DPS\__capture_screen.ps1"
    $remoteOut = "C:\ProgramData\Domec\DPS\__kiosk_capture.png"
    $logPath = "C:\ProgramData\Domec\DPS\__capture.log"

    $scriptContent = @'
Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing

$remoteOut = "C:\ProgramData\Domec\DPS\__kiosk_capture.png"
$logPath = "C:\ProgramData\Domec\DPS\__capture.log"

try {
    $bounds = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
    # 强制 [int] 强转防御 PowerShell 5.1/7+ 构造函数重载歧义
    $bmp = New-Object System.Drawing.Bitmap ([int]$bounds.Width), ([int]$bounds.Height)
    $graphics = [System.Drawing.Graphics]::FromImage($bmp)
    $graphics.CopyFromScreen($bounds.Location, [System.Drawing.Point]::Empty, $bounds.Size)
    $bmp.Save($remoteOut, [System.Drawing.Imaging.ImageFormat]::Png)
    $graphics.Dispose()
    $bmp.Dispose()
    "SUCCESS|$($bounds.Width)x$($bounds.Height)" | Out-File $logPath -Encoding UTF8
} catch {
    "ERROR|$($_.Exception.Message)" | Out-File $logPath -Encoding UTF8
}
'@
    Set-Content -LiteralPath $tempScript -Value $scriptContent -Encoding UTF8

    $taskName = "DPS_CaptureScreen_Task"
    & schtasks.exe /delete /tn $taskName /f 2>&1 | Out-Null
    & schtasks.exe /create /tn $taskName /tr "powershell.exe -NoProfile -WindowStyle Hidden -ExecutionPolicy Bypass -File `"$tempScript`"" /sc once /st "23:59" /ru "Administrator" /it /f 2>&1 | Out-Null
    & schtasks.exe /run /tn $taskName 2>&1 | Out-Null

    # 等待执行完成（最多等待 6 秒）
    $waited = 0
    while (-not (Test-Path -LiteralPath $logPath) -and $waited -lt 12) {
        Start-Sleep -Milliseconds 500
        $waited++
    }
    & schtasks.exe /delete /tn $taskName /f 2>&1 | Out-Null

    $log = if (Test-Path -LiteralPath $logPath) { Get-Content -LiteralPath $logPath -Raw } else { "TIMEOUT" }
    Remove-Item -LiteralPath $tempScript, $logPath -Force -ErrorAction SilentlyContinue

    if ($log -like "SUCCESS*") {
        $resTokens = $log.Trim().Split('|')
        $resolution = if ($resTokens.Length -gt 1) { $resTokens[1] } else { "Unknown" }
        return [PSCustomObject]@{
            Status         = "Success"
            RemoteFilePath = $remoteOut
            Resolution     = $resolution
            SizeBytes      = (Get-Item -LiteralPath $remoteOut).Length
            CapturedAt     = (Get-Date -Format "yyyy-MM-dd HH:mm:ss")
        }
    } else {
        return [PSCustomObject]@{
            Status = "Failed"
            Error  = $log
        }
    }
}

function Invoke-DpsKioskAutoLogin {
    <#
    .SYNOPSIS
        在前台全屏触控屏上自动完成管理员凭据输入并点击登录（支持本地与远程调度）
    .DESCRIPTION
        利用底层 Windows API (SetCursorPos/mouse_event) 智能定位自适应登录卡片，
        支持包含特殊符号的合规密码转义与键入，并联动截屏实现端到端证据闭环。
    #>
    [CmdletBinding()]
    param(
        [string]$TargetHost = "",
        [string]$User = "admin",
        [string]$Password = "Domec@DPS2026!",
        [switch]$TakeScreenshot
    )

    if (-not [string]::IsNullOrWhiteSpace($TargetHost) -and $TargetHost -ne "localhost" -and $TargetHost -ne "127.0.0.1") {
        $session = New-DpsRemoteSession -TargetHost $TargetHost
        try {
            Write-Host "正在远程向一体机 ($TargetHost) 触控屏派发自动化登录指令..." -ForegroundColor Cyan
            $sb = [scriptblock]::Create("function Invoke-DpsKioskAutoLogin { ${function:Invoke-DpsKioskAutoLogin} }; Invoke-DpsKioskAutoLogin -User `"$User`" -Password `"$Password`" -TakeScreenshot:`$$($TakeScreenshot.IsPresent)")
            $remoteResult = Invoke-Command -Session $session -ScriptBlock $sb

            if ($remoteResult.Status -eq "Success" -and (-not [string]::IsNullOrWhiteSpace($remoteResult.ScreenshotPath))) {
                $timestamp = Get-Date -Format "yyyyMMdd_HHmmss"
                $destPath = Join-Path (Get-Location) "kiosk_autologin_${TargetHost}_${timestamp}.png"
                Copy-Item -LiteralPath $remoteResult.ScreenshotPath -Destination $destPath -FromSession $session -Force
                # 清理远端临时截图
                Invoke-Command -Session $session -ArgumentList $remoteResult.ScreenshotPath -ScriptBlock {
                    param($p) Remove-Item -LiteralPath $p -Force -ErrorAction SilentlyContinue
                }
                $remoteResult.ScreenshotPath = $destPath
                Write-Host "  [OK] 登录验证全屏截图已成功回传: $destPath" -ForegroundColor Green
            }

            return $remoteResult
        } finally {
            Remove-PSSession -Session $session -ErrorAction SilentlyContinue
        }
    }

    $tempScript = "C:\ProgramData\Domec\DPS\__autologin.ps1"
    $shotPath = "C:\ProgramData\Domec\DPS\__autologin_screen.png"
    $logPath = "C:\ProgramData\Domec\DPS\__autologin.log"

    $scriptContent = @'
param(
    [string]$Account = "admin",
    [string]$Secret = "Domec@DPS2026!",
    [switch]$Capture
)

Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing

$code = @"
using System;
using System.Runtime.InteropServices;
using System.Threading;

public class WinAutoHelper {
    [DllImport("user32.dll")]
    public static extern bool SetCursorPos(int X, int Y);

    [DllImport("user32.dll")]
    public static extern void mouse_event(uint dwFlags, uint dx, uint dy, uint dwData, int dwExtraInfo);

    private const uint MOUSEEVENTF_LEFTDOWN = 0x02;
    private const uint MOUSEEVENTF_LEFTUP = 0x04;

    public static void ClickAt(int x, int y) {
        SetCursorPos(x, y);
        Thread.Sleep(100);
        mouse_event(MOUSEEVENTF_LEFTDOWN, 0, 0, 0, 0);
        Thread.Sleep(50);
        mouse_event(MOUSEEVENTF_LEFTUP, 0, 0, 0, 0);
        Thread.Sleep(200);
    }
}
"@

$shotPath = "C:\ProgramData\Domec\DPS\__autologin_screen.png"
$logPath = "C:\ProgramData\Domec\DPS\__autologin.log"

try {
    Add-Type -TypeDefinition $code -ErrorAction SilentlyContinue

    $bounds = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
    $cx = [int]($bounds.Width * 0.5)
    $yAcc = [int]($bounds.Height * 0.46)
    $yPwd = [int]($bounds.Height * 0.53)
    $yBtn = [int]($bounds.Height * 0.62)

    # 密码特殊字符转义 (SendKeys 规则: + ^ % ~ { } [ ])
    $escaped = $Secret
    $escaped = $escaped.Replace("{", "{{}")
    $escaped = $escaped.Replace("}", "{}}")
    $escaped = $escaped.Replace("+", "{+}")
    $escaped = $escaped.Replace("^", "{^}")
    $escaped = $escaped.Replace("%", "{%}")
    $escaped = $escaped.Replace("~", "{~}")
    $escaped = $escaped.Replace("!", "{!} ")

    # 1. 点击账号框并输入
    [WinAutoHelper]::ClickAt($cx, $yAcc)
    Start-Sleep -Milliseconds 150
    [System.Windows.Forms.SendKeys]::SendWait("^a{BACKSPACE}$Account")
    Start-Sleep -Milliseconds 250

    # 2. 点击密码框并键入
    [WinAutoHelper]::ClickAt($cx, $yPwd)
    Start-Sleep -Milliseconds 150
    [System.Windows.Forms.SendKeys]::SendWait("^a{BACKSPACE}$escaped")
    Start-Sleep -Milliseconds 250

    # 3. 点击【安全登录】按钮
    [WinAutoHelper]::ClickAt($cx, $yBtn)

    # 等待前端路由跳转与会话同步
    Start-Sleep -Seconds 5

    # 4. 可选全屏截屏验证
    if ($Capture) {
        $bmp = New-Object System.Drawing.Bitmap ([int]$bounds.Width), ([int]$bounds.Height)
        $graphics = [System.Drawing.Graphics]::FromImage($bmp)
        $graphics.CopyFromScreen($bounds.Location, [System.Drawing.Point]::Empty, $bounds.Size)
        $bmp.Save($shotPath, [System.Drawing.Imaging.ImageFormat]::Png)
        $graphics.Dispose()
        $bmp.Dispose()
    }

    "SUCCESS" | Out-File $logPath -Encoding UTF8
} catch {
    "ERROR|$($_.Exception.Message)" | Out-File $logPath -Encoding UTF8
}
'@
    # 注意把 `{! }` 改为 `{!}`
    $scriptContent = $scriptContent.Replace("`{! }`"", "`{!}`"")
    Set-Content -LiteralPath $tempScript -Value $scriptContent -Encoding UTF8

    $taskName = "DPS_AutoLogin_Task"
    $capArg = if ($TakeScreenshot) { "-Capture" } else { "" }
    $cmd = "powershell.exe -NoProfile -WindowStyle Hidden -ExecutionPolicy Bypass -File `"$tempScript`" -Account `"$User`" -Secret `"$Password`" $capArg"

    & schtasks.exe /delete /tn $taskName /f 2>&1 | Out-Null
    & schtasks.exe /create /tn $taskName /tr $cmd /sc once /st "23:59" /ru "Administrator" /it /f 2>&1 | Out-Null
    & schtasks.exe /run /tn $taskName 2>&1 | Out-Null

    $waited = 0
    while (-not (Test-Path -LiteralPath $logPath) -and $waited -lt 24) {
        Start-Sleep -Milliseconds 500
        $waited++
    }
    & schtasks.exe /delete /tn $taskName /f 2>&1 | Out-Null

    $log = if (Test-Path -LiteralPath $logPath) { Get-Content -LiteralPath $logPath -Raw } else { "TIMEOUT" }
    Remove-Item -LiteralPath $tempScript, $logPath -Force -ErrorAction SilentlyContinue

    if ($log -like "SUCCESS*") {
        return [PSCustomObject]@{
            Status         = "Success"
            UserName       = $User
            ScreenshotPath = if (Test-Path -LiteralPath $shotPath) { $shotPath } else { $null }
            ExecutedAt     = (Get-Date -Format "yyyy-MM-dd HH:mm:ss")
        }
    } else {
        return [PSCustomObject]@{
            Status = "Failed"
            Error  = $log
        }
    }
}

Export-ModuleMember -Function Stop-DpsEdgeOrphans, Test-DpsShortcutIcons, Repair-DpsShortcutIcons, Capture-DpsScreen, Invoke-DpsKioskAutoLogin
