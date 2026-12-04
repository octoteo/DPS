#requires -Version 5.1
<#
.SYNOPSIS
    DPS 身份认证与安全凭据管理模块 (Dps.Auth)
#>

function Get-DpsAuthStatus {
    [CmdletBinding()]
    param(
        [string]$DataRoot = "",
        [string]$SqliteExe = ""
    )

    $DataRoot = Resolve-DpsDataRoot -DataRoot $DataRoot
    $idDb = Join-Path $DataRoot "identity.db"
    if (-not (Test-Path $idDb)) {
        return [PSCustomObject]@{ IdentityDbExists = $false }
    }

    if ([string]::IsNullOrWhiteSpace($SqliteExe)) {
        $installDir = Resolve-DpsInstallDir
        $SqliteExe = Join-Path $installDir "tools\sqlite3.exe"
        if (-not (Test-Path $SqliteExe)) { $SqliteExe = "D:\DPS-Deploy\DPS-2.7.0-offline\tools\sqlite3.exe" }
        if (-not (Test-Path $SqliteExe)) { $SqliteExe = "deploy\windows\sqlite3.exe" }
    }

    $raw = & $SqliteExe $idDb "SELECT Id, UserName, DisplayName, AccessFailedCount, LockoutEnd FROM users WHERE UserName = 'admin' LIMIT 1;" 2>$null
    $sessionCount = & $SqliteExe $idDb "SELECT count(*) FROM sessions;" 2>$null

    if (-not $raw) {
        return [PSCustomObject]@{
            IdentityDbExists = $true
            AdminUserFound = $false
        }
    }

    $parts = $raw.Trim().Split('|')
    $failedCount = 0
    if ($parts.Length -ge 4) { [int]::TryParse($parts[3], [ref]$failedCount) | Out-Null }
    $lockout = $null
    if ($parts.Length -ge 5 -and -not [string]::IsNullOrWhiteSpace($parts[4])) { $lockout = $parts[4] }

    return [PSCustomObject]@{
        IdentityDbExists = $true
        AdminUserFound = $true
        UserId = $parts[0]
        UserName = $parts[1]
        DisplayName = $parts[2]
        AccessFailedCount = $failedCount
        IsLocked = ($null -ne $lockout)
        LockoutEnd = $lockout
        ActiveSessions = [int]$sessionCount
    }
}

function Unlock-DpsUser {
    [CmdletBinding()]
    param(
        [string]$UserName = "admin",
        [string]$DataRoot = "",
        [string]$SqliteExe = ""
    )

    $DataRoot = Resolve-DpsDataRoot -DataRoot $DataRoot
    $idDb = Join-Path $DataRoot "identity.db"
    if (-not (Test-Path $idDb)) { throw "身份库不存在: $idDb" }

    if ([string]::IsNullOrWhiteSpace($SqliteExe)) {
        $installDir = Resolve-DpsInstallDir
        $SqliteExe = Join-Path $installDir "tools\sqlite3.exe"
        if (-not (Test-Path $SqliteExe)) { $SqliteExe = "D:\DPS-Deploy\DPS-2.7.0-offline\tools\sqlite3.exe" }
        if (-not (Test-Path $SqliteExe)) { $SqliteExe = "deploy\windows\sqlite3.exe" }
    }

    & $SqliteExe $idDb "UPDATE users SET AccessFailedCount = 0, LockoutEnd = NULL WHERE UserName = '$UserName';"
    return [PSCustomObject]@{
        UserName = $UserName
        Unlocked = $true
    }
}

function Invoke-DpsPasswordReset {
    [CmdletBinding()]
    param(
        [string]$NewPassword = "Domec@DPS2026!",
        [string]$DataRoot = "",
        [string]$InstallDir = ""
    )

    $InstallDir = Resolve-DpsInstallDir -InstallDir $InstallDir
    $DataRoot = Resolve-DpsDataRoot -DataRoot $DataRoot -InstallDir $InstallDir

    $scriptPath = Join-Path $InstallDir "deploy\windows\Reset-DpsAdminPassword.ps1"
    if (-not (Test-Path $scriptPath)) {
        $scriptPath = "deploy\windows\Reset-DpsAdminPassword.ps1"
        if (-not (Test-Path $scriptPath)) {
            $scriptPath = "D:\DPS-Deploy\DPS-2.7.0-offline\deploy\windows\Reset-DpsAdminPassword.ps1"
        }
    }

    if (-not (Test-Path $scriptPath)) {
        throw "未找到重置脚本: Reset-DpsAdminPassword.ps1"
    }

    powershell.exe -NoProfile -ExecutionPolicy Bypass -File $scriptPath -NewPassword $NewPassword -NonInteractive -DataRoot $DataRoot -InstallDir $InstallDir
    return [PSCustomObject]@{
        UserName = "admin"
        NewPassword = $NewPassword
        Status = "ResetSuccess"
    }
}

Export-ModuleMember -Function Get-DpsAuthStatus, Unlock-DpsUser, Invoke-DpsPasswordReset
