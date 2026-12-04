#requires -Version 5.1
<#
.SYNOPSIS
    DPS CLI 公共工具模块 (Dps.Common)
#>

function Write-DpsHostColor([string]$Text, [ConsoleColor]$Color) {
    Write-Host $Text -ForegroundColor $Color
}

function Write-DpsStep([string]$Title) {
    Write-Host ""
    Write-Host "============================================================" -ForegroundColor Cyan
    Write-Host "  $Title" -ForegroundColor Green
    Write-Host "============================================================" -ForegroundColor Cyan
}

function Write-DpsSuccess([string]$Message) {
    Write-Host "  [OK] $Message" -ForegroundColor Green
}

function Write-DpsFail([string]$Message) {
    Write-Host "  [FAIL] $Message" -ForegroundColor Red
}

function Write-DpsWarn([string]$Message) {
    Write-Host "  [WARN] $Message" -ForegroundColor Yellow
}

function Assert-DpsAdministrator([string]$ScriptPath, [string[]]$Arguments) {
    $currentIdentity = [Security.Principal.WindowsIdentity]::GetCurrent()
    $principal = [Security.Principal.WindowsPrincipal]$currentIdentity
    $isAdmin = $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
    if (-not $isAdmin) {
        Write-Host "检测到需要 Windows 系统管理员权限，正在唤起 UAC 自提权..." -ForegroundColor Yellow
        $argList = "-NoProfile -ExecutionPolicy Bypass -File `"$ScriptPath`""
        if ($Arguments -and $Arguments.Count -gt 0) {
            $argList += " " + ($Arguments -join " ")
        }
        Start-Process powershell.exe -Verb RunAs -ArgumentList $argList
        exit 0
    }
}

function Get-DpsCredential([string]$TargetHost = "192.168.105.8", [string]$UserName = "Administrator", [switch]$PromptIfMissing) {
    $credCachePath = Join-Path $HOME ".dps-remote-kiosk.cred"
    $cred = $null
    if (Test-Path $credCachePath) {
        try {
            $cred = Import-Clixml -Path $credCachePath -ErrorAction Stop
        } catch {
            $cred = $null
        }
    }

    if ($null -eq $cred -and $PromptIfMissing) {
        Write-Host "  目标一体机: $TargetHost" -ForegroundColor Cyan
        Write-Host "  管理员账号: $UserName" -ForegroundColor Cyan
        Write-Host "  说明: 密码由 Windows DPAPI 本地硬件级加密托管，仅需输入一次，后续永久免密直连。" -ForegroundColor Gray
        
        $secPass = $null
        try {
            $secPass = Read-Host -Prompt "  请输入一体机管理员密码 (输入受掩码保护)" -AsSecureString
        } catch {
            $credObj = Get-Credential -UserName $UserName -Message "请输入一体机 ($TargetHost) 的管理员密码"
            $secPass = $credObj.Password
        }
        
        if ($null -ne $secPass) {
            $cred = New-Object System.Management.Automation.PSCredential($UserName, $secPass)
            $cred | Export-Clixml -Path $credCachePath
            Write-DpsSuccess "凭据已安全加密托管至本地！"
        }
    }

    return $cred
}

function Resolve-DpsInstallDir {
    [CmdletBinding()]
    param([string]$InstallDir = "")

    if (-not [string]::IsNullOrWhiteSpace($InstallDir)) {
        return $InstallDir
    }

    try {
        $regPath = "HKLM:\SYSTEM\CurrentControlSet\Services\Domec DPS Server"
        if (Test-Path $regPath) {
            $img = (Get-ItemProperty -Path $regPath -Name "ImagePath" -ErrorAction SilentlyContinue).ImagePath
            if ($img -and $img -match '"?([^"]+?\\server\\Domec\.DPS\.Server\.exe)"?') {
                $serverDir = Split-Path -Parent $Matches[1]
                $candidate = Split-Path -Parent $serverDir
                if (Test-Path $candidate) { return $candidate }
            }
        }
    } catch { }

    return "C:\Program Files\Domec\DPS\current"
}

function Resolve-DpsDataRoot {
    [CmdletBinding()]
    param(
        [string]$DataRoot = "",
        [string]$InstallDir = ""
    )

    if (-not [string]::IsNullOrWhiteSpace($DataRoot)) {
        return $DataRoot
    }

    $resolvedInstall = Resolve-DpsInstallDir -InstallDir $InstallDir
    $cfgPath = Join-Path $resolvedInstall "server\appsettings.Production.json"
    if (Test-Path -LiteralPath $cfgPath) {
        try {
            $cfg = Get-Content -LiteralPath $cfgPath -Raw -Encoding UTF8 | ConvertFrom-Json
            if ($cfg.Paths -and -not [string]::IsNullOrWhiteSpace($cfg.Paths.DataRoot)) {
                return $cfg.Paths.DataRoot
            }
        } catch { }
    }

    if (Test-Path -LiteralPath "D:\Domec\DPS\production.db") {
        return "D:\Domec\DPS"
    }

    return "C:\ProgramData\Domec\DPS"
}

function Find-DpsSqlite([string]$RepoRoot) {
    $installedDir = Resolve-DpsInstallDir
    $candidates = @(
        (Join-Path $RepoRoot "deploy\windows\sqlite3.exe"),
        (Join-Path $RepoRoot "tools\sqlite3.exe"),
        (Join-Path $installedDir "tools\sqlite3.exe"),
        "C:\Program Files\Domec\DPS\current\tools\sqlite3.exe",
        "D:\DPS-Deploy\DPS-2.7.0-offline\tools\sqlite3.exe"
    )
    foreach ($c in $candidates) {
        if (Test-Path $c) { return $c }
    }
    return $null
}

function Find-DpsUpdater([string]$RepoRoot) {
    $installedDir = Resolve-DpsInstallDir
    $candidates = @(
        (Join-Path $RepoRoot "backend\src\Domec.DPS.Updater\bin\Release\net10.0\win-x64\publish\Domec.DPS.Updater.exe"),
        (Join-Path $RepoRoot "tools\updater\Domec.DPS.Updater.exe"),
        (Join-Path $installedDir "tools\updater\Domec.DPS.Updater.exe"),
        "C:\Program Files\Domec\DPS\current\tools\updater\Domec.DPS.Updater.exe",
        "D:\DPS-Deploy\DPS-2.7.0-offline\tools\updater\Domec.DPS.Updater.exe"
    )
    foreach ($c in $candidates) {
        if (Test-Path $c) { return $c }
    }
    return $null
}

function Out-DpsResult($ResultObject, [switch]$AsJson) {
    if ($AsJson) {
        $ResultObject | ConvertTo-Json -Depth 5
    } else {
        if ($ResultObject -is [string]) {
            Write-Host $ResultObject
        } else {
            $ResultObject | Format-List
        }
    }
}

Export-ModuleMember -Function Write-DpsHostColor, Write-DpsStep, Write-DpsSuccess, Write-DpsFail, Write-DpsWarn, Assert-DpsAdministrator, Get-DpsCredential, Resolve-DpsInstallDir, Resolve-DpsDataRoot, Find-DpsSqlite, Find-DpsUpdater, Out-DpsResult
