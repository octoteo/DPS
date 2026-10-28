#requires -Version 5.1
<#
.SYNOPSIS
    DPS 前台触控守护、进程锁治理与品牌 Logo 图标模块 (Dps.Kiosk)
#>

function Stop-DpsEdgeOrphans {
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
    if (Test-Path $cookiesPath) {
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
    [CmdletBinding()]
    param()

    $desktopPaths = @(
        [Environment]::GetFolderPath([Environment+SpecialFolder]::Desktop),
        [Environment]::GetFolderPath([Environment+SpecialFolder]::CommonDesktopDirectory)
    )

    $touchLnkIcon = "Missing"
    $exitLnkIcon = "Missing"

    $wsh = New-Object -ComObject WScript.Shell
    try {
        foreach ($dp in $desktopPaths) {
            $touchPath = Join-Path $dp "DPS 触控屏全屏.lnk"
            if (Test-Path $touchPath) {
                $sc = $wsh.CreateShortcut($touchPath)
                $touchLnkIcon = $sc.IconLocation
            }
            $exitPath = Join-Path $dp "退出触控全屏.lnk"
            if (Test-Path $exitPath) {
                $sc = $wsh.CreateShortcut($exitPath)
                $exitLnkIcon = $sc.IconLocation
            }
        }
    } finally {
        [System.Runtime.InteropServices.Marshal]::ReleaseComObject($wsh) | Out-Null
    }

    $hasBrandLogo = ($touchLnkIcon -like "*domec-app.ico*")
    return [PSCustomObject]@{
        DesktopTouchIcon = $touchLnkIcon
        DesktopExitIcon = $exitLnkIcon
        HasOfficialBrandLogo = $hasBrandLogo
    }
}

Export-ModuleMember -Function Stop-DpsEdgeOrphans, Test-DpsShortcutIcons
