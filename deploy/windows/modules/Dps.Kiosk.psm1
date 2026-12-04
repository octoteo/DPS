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
    try {
        $regImg = (Get-ItemProperty -Path "HKLM:\SYSTEM\CurrentControlSet\Services\Domec DPS Server" -Name "ImagePath" -ErrorAction SilentlyContinue).ImagePath
        if ($regImg -and $regImg -match '"?([^"]+?\\server\\Domec\.DPS\.Server\.exe)"?') {
            $cand = Split-Path -Parent (Split-Path -Parent $Matches[1])
            if (Test-Path -LiteralPath $cand) { $installRoot = $cand }
        }
    } catch { }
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
    $workDir = Join-Path $env:SystemRoot "Temp"
    $tempScript = Join-Path $workDir "__capture_screen.ps1"
    $remoteOut = Join-Path $workDir "__kiosk_capture.png"
    $logPath = Join-Path $workDir "__capture.log"

    $scriptContent = @'
Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing

$remoteOut = "__REMOTEOUT__"
$logPath = "__LOGPATH__"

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
'@.Replace("__REMOTEOUT__", $remoteOut).Replace("__LOGPATH__", $logPath)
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

    $workDir = Join-Path $env:SystemRoot "Temp"
    $tempScript = Join-Path $workDir "__autologin.ps1"
    $shotPath = Join-Path $workDir "__autologin_screen.png"
    $logPath = Join-Path $workDir "__autologin.log"

    # 密码特殊字符转义 (保留原始值供 STA 剪贴板真实粘贴，杜绝 SendKeys 字符篡改与 CapsLock 冲突)
    $cleanPassword = $Password
    $escaped = $cleanPassword.Replace("{", "{{}").Replace("}", "{}}").Replace("+", "{+}").Replace("^", "{^}").Replace("%", "{%}").Replace("~", "{~}").Replace("!", "{!}").Replace(" ", "")

    $rawTemplate = @'
Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName Microsoft.VisualBasic

$code = @"
using System;
using System.Runtime.InteropServices;
using System.Threading;

public class WinAutoHelper {
    [DllImport("user32.dll")]
    public static extern bool SetCursorPos(int X, int Y);

    [DllImport("user32.dll")]
    public static extern void mouse_event(uint dwFlags, uint dx, uint dy, uint dwData, int dwExtraInfo);

    [DllImport("user32.dll")]
    public static extern short GetKeyState(int keyCode);

    [DllImport("user32.dll")]
    public static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, int dwExtraInfo);

    [DllImport("user32.dll")]
    public static extern IntPtr ActivateKeyboardLayout(IntPtr hkl, uint Flags);

    [DllImport("user32.dll")]
    public static extern bool SetForegroundWindow(IntPtr hWnd);

    private const uint MOUSEEVENTF_LEFTDOWN = 0x02;
    private const uint MOUSEEVENTF_LEFTUP = 0x04;
    private const uint KEYEVENTF_KEYUP = 0x02;
    private const uint KEYEVENTF_EXTENDEDKEY = 0x01;

    public static void ClickAt(int x, int y) {
        SetCursorPos(x, y);
        Thread.Sleep(80);
        mouse_event(MOUSEEVENTF_LEFTDOWN, 0, 0, 0, 0);
        Thread.Sleep(50);
        mouse_event(MOUSEEVENTF_LEFTUP, 0, 0, 0, 0);
        Thread.Sleep(150);
    }

    public static void EnsureCapsLockOff() {
        if ((GetKeyState(0x14) & 0x0001) != 0) {
            keybd_event(0x14, 0x45, KEYEVENTF_EXTENDEDKEY, 0);
            Thread.Sleep(50);
            keybd_event(0x14, 0x45, KEYEVENTF_EXTENDEDKEY | KEYEVENTF_KEYUP, 0);
            Thread.Sleep(100);
        }
    }

    public static void SetEnglishKeyboardLayout() {
        // 0x04090409: 强制激活纯英文 US 键盘布局，彻底免疫中文输入法 (微软拼音 IME) 拦截
        ActivateKeyboardLayout((IntPtr)0x04090409, 0);
    }
}
"@

$shotPath = "__SHOTPATH__"
$logPath = "__LOGPATH__"

try {
    Add-Type -TypeDefinition $code -ErrorAction SilentlyContinue

    # 1. 强制激活并置顶前台 Edge 浏览器全屏窗口
    $edgeProc = Get-Process -Name msedge | Where-Object { $_.MainWindowHandle -ne [IntPtr]::Zero } | Select-Object -First 1
    if (-not $edgeProc) { $edgeProc = Get-Process -Name msedge | Select-Object -First 1 }
    if ($edgeProc) {
        [WinAutoHelper]::SetForegroundWindow($edgeProc.MainWindowHandle)
        try { [Microsoft.VisualBasic.Interaction]::AppActivate($edgeProc.Id) } catch {}
    }
    Start-Sleep -Milliseconds 400

    # 2. 刷新页面恢复初始干净表单状态，杜绝任何历史焦点污染
    [System.Windows.Forms.SendKeys]::SendWait("{F5}")
    Start-Sleep -Seconds 3

    # 3. 状态纠偏：自愈工控 CapsLock 大写锁定状态，并强制切换为纯英文 US 键盘布局
    [WinAutoHelper]::EnsureCapsLockOff()
    [WinAutoHelper]::SetEnglishKeyboardLayout()
    Start-Sleep -Milliseconds 150

    $bounds = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
    $cx = [int]($bounds.Width * 0.5)

    # 4. 激活页面视口并利用工业标准 Tab 链精准导航 (彻底杜绝鼠标漂移与全局 Ctrl+A 文本选中)
    # 点击卡片上方背景确保浏览器页面获得物理输入焦点
    [WinAutoHelper]::ClickAt($cx, [int]($bounds.Height * 0.30))
    Start-Sleep -Milliseconds 200

    # Tab 首次跳转 -> 聚焦账号输入框
    [System.Windows.Forms.SendKeys]::SendWait("{TAB}")
    Start-Sleep -Milliseconds 150
    Set-Clipboard -Value "__ACCOUNT__"
    Start-Sleep -Milliseconds 100
    [System.Windows.Forms.SendKeys]::SendWait("^v")
    Start-Sleep -Milliseconds 200

    # Tab 再次跳转 -> 聚焦密码输入框
    [System.Windows.Forms.SendKeys]::SendWait("{TAB}")
    Start-Sleep -Milliseconds 150
    Set-Clipboard -Value "__RAW_PASSWORD__"
    Start-Sleep -Milliseconds 100
    [System.Windows.Forms.SendKeys]::SendWait("^v")
    Start-Sleep -Milliseconds 250

    # 5. 回车提交安全登录
    [System.Windows.Forms.SendKeys]::SendWait("{ENTER}")

    # 等待前端鉴权与路由跳转
    Start-Sleep -Seconds 6

    # 5. 可选全屏截屏验证
    if (__CAPTURE__) {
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

    $captureVal = if ($TakeScreenshot) { '$true' } else { '$false' }
    $scriptContent = $rawTemplate.Replace("__SHOTPATH__", $shotPath).Replace("__LOGPATH__", $logPath).Replace("__ACCOUNT__", $User).Replace("__RAW_PASSWORD__", $Password).Replace("__PASSWORD__", $escaped).Replace("__CAPTURE__", $captureVal)

    Set-Content -LiteralPath $tempScript -Value $scriptContent -Encoding UTF8

    $taskName = "DPS_AutoLogin_Task"
    $cmd = "powershell.exe -STA -NoProfile -WindowStyle Hidden -ExecutionPolicy Bypass -File `"$tempScript`""

    & schtasks.exe /delete /tn $taskName /f 2>&1 | Out-Null
    & schtasks.exe /create /tn $taskName /tr $cmd /sc once /st "23:59" /ru "Administrator" /it /f 2>&1 | Out-Null
    & schtasks.exe /run /tn $taskName 2>&1 | Out-Null

    $waited = 0
    while (-not (Test-Path -LiteralPath $logPath) -and $waited -lt 60) {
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

function Start-DpsKiosk {
    <#
    .SYNOPSIS
        在一体机 Session 1 交互式物理桌面中启动 Kiosk 全屏触控屏 (支持本地与远程调度)
    #>
    [CmdletBinding()]
    param(
        [string]$TargetHost = "",
        [int]$Port = 0
    )

    if (-not [string]::IsNullOrWhiteSpace($TargetHost) -and $TargetHost -ne "localhost" -and $TargetHost -ne "127.0.0.1") {
        $session = New-DpsRemoteSession -TargetHost $TargetHost
        try {
            Write-Host "正在远程调度一体机 ($TargetHost) 启动前台全屏触控屏..." -ForegroundColor Cyan
            $sb = [scriptblock]::Create("function Start-DpsKiosk { ${function:Start-DpsKiosk} }; Start-DpsKiosk -Port $Port")
            return Invoke-Command -Session $session -ScriptBlock $sb
        } finally {
            Remove-PSSession -Session $session -ErrorAction SilentlyContinue
        }
    }

    $installRoot = "C:\Program Files\Domec\DPS\current"
    try {
        $regImg = (Get-ItemProperty -Path "HKLM:\SYSTEM\CurrentControlSet\Services\Domec DPS Server" -Name "ImagePath" -ErrorAction SilentlyContinue).ImagePath
        if ($regImg -and $regImg -match '"?([^"]+?\\server\\Domec\.DPS\.Server\.exe)"?') {
            $cand = Split-Path -Parent (Split-Path -Parent $Matches[1])
            if (Test-Path -LiteralPath $cand) { $installRoot = $cand }
        }
    } catch { }
    $launcherExe = Join-Path $installRoot "tools\kiosk-launcher\Domec.DPS.KioskLauncher.exe"
    if (-not (Test-Path -LiteralPath $launcherExe)) {
        throw "未找到 KioskLauncher 程序: $launcherExe"
    }

    if ($Port -le 0) {
        $Port = 5080
        $cfgPath = Join-Path $installRoot "server\appsettings.Production.json"
        if (Test-Path -LiteralPath $cfgPath) {
            try {
                $cfg = Get-Content -LiteralPath $cfgPath -Raw -Encoding UTF8 | ConvertFrom-Json
                if ($cfg.Kestrel.Endpoints.LanHttp.Url -match ":(\d+)") {
                    $Port = [int]$Matches[1]
                }
            } catch { }
        }
    }

    $cmdFile = Join-Path $env:SystemRoot "Temp\__launch_kiosk.cmd"
    $lines = @(
        "@echo off",
        "start `"`" `"$launcherExe`" --url http://127.0.0.1:$Port/"
    )
    [System.IO.File]::WriteAllLines($cmdFile, $lines, [System.Text.Encoding]::ASCII)

    $taskName = "DPS_LaunchKiosk_Interactive"
    & schtasks.exe /delete /tn $taskName /f 2>&1 | Out-Null
    & schtasks.exe /create /tn $taskName /tr $cmdFile /sc once /st "23:59" /ru "Administrator" /it /f 2>&1 | Out-Null
    & schtasks.exe /run /tn $taskName 2>&1 | Out-Null

    Start-Sleep -Seconds 3
    & schtasks.exe /delete /tn $taskName /f 2>&1 | Out-Null
    Remove-Item -LiteralPath $cmdFile -Force -ErrorAction SilentlyContinue

    $running = @(Get-Process -Name "msedge", "Domec.DPS.KioskLauncher" -ErrorAction SilentlyContinue).Count -gt 0

    return [PSCustomObject]@{
        Status   = if ($running) { "Running" } else { "Launched" }
        Port     = $Port
        Launcher = $launcherExe
    }
}

function Restart-DpsKiosk {
    <#
    .SYNOPSIS
        平滑自愈并重启前台触控屏：深度查杀孤儿 Edge 与 Launcher，重新在 Session 1 中全屏拉起
    #>
    [CmdletBinding()]
    param(
        [string]$TargetHost = "",
        [int]$Port = 0
    )

    if (-not [string]::IsNullOrWhiteSpace($TargetHost) -and $TargetHost -ne "localhost" -and $TargetHost -ne "127.0.0.1") {
        $session = New-DpsRemoteSession -TargetHost $TargetHost
        try {
            Write-Host "正在远程平滑自愈并重启一体机 ($TargetHost) 前台触控屏..." -ForegroundColor Cyan
            $sb = [scriptblock]::Create("function Stop-DpsEdgeOrphans { ${function:Stop-DpsEdgeOrphans} }; function Start-DpsKiosk { ${function:Start-DpsKiosk} }; function Restart-DpsKiosk { ${function:Restart-DpsKiosk} }; Restart-DpsKiosk -Port $Port")
            return Invoke-Command -Session $session -ScriptBlock $sb
        } finally {
            Remove-PSSession -Session $session -ErrorAction SilentlyContinue
        }
    }

    Stop-DpsEdgeOrphans | Out-Null
    Get-Process -Name "Domec.DPS.KioskLauncher" -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
    Start-Sleep -Seconds 1

    return Start-DpsKiosk -Port $Port
}

Export-ModuleMember -Function Stop-DpsEdgeOrphans, Test-DpsShortcutIcons, Repair-DpsShortcutIcons, Capture-DpsScreen, Invoke-DpsKioskAutoLogin, Start-DpsKiosk, Restart-DpsKiosk
