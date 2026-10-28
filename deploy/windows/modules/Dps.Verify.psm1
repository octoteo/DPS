#requires -Version 5.1
<#
.SYNOPSIS
    DPS 端到端真机验收套件驱动模块 (Dps.Verify)
#>

function Invoke-DpsKioskRemoteVerification {
    [CmdletBinding()]
    param(
        [string]$TargetHost = "192.168.105.160",
        [string]$RemoteDeployDir = "D:\DPS-Deploy\DPS-2.7.0-offline",
        [switch]$SkipSync
    )

    $verifyScript = "deploy\windows\Invoke-RemoteVerification.ps1"
    if (-not (Test-Path $verifyScript)) {
        throw "未找到验收脚本: $verifyScript"
    }

    $argsList = @("-TargetHost", $TargetHost, "-RemoteDeployDir", $RemoteDeployDir, "-NonInteractive")
    if ($SkipSync) { $argsList += "-SkipSync" }

    powershell.exe -NoProfile -ExecutionPolicy Bypass -File $verifyScript @argsList
}

Export-ModuleMember -Function Invoke-DpsKioskRemoteVerification
