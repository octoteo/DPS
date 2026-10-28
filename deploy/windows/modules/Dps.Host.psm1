#requires -Version 5.1
<#
.SYNOPSIS
    DPS 服务端生命周期与健康自检模块 (Dps.Host)
#>

function Get-DpsHostStatus {
    [CmdletBinding()]
    param(
        [string]$ServiceName = "Domec DPS Server"
    )

    $svc = Get-Service -Name $ServiceName -ErrorAction SilentlyContinue
    $proc = Get-Process -Name "Domec.DPS.Server" -ErrorAction SilentlyContinue

    return [PSCustomObject]@{
        ServiceName = $ServiceName
        ServiceInstalled = ($null -ne $svc)
        Status = if ($svc) { $svc.Status.ToString() } else { "NotInstalled" }
        StartupType = if ($svc) { $svc.StartType.ToString() } else { "None" }
        ProcessId = if ($proc) { $proc.Id } else { $null }
        MemoryMB = if ($proc) { [Math]::Round($proc.WorkingSet64 / 1MB, 2) } else { 0 }
    }
}

function Test-DpsHostHealth {
    [CmdletBinding()]
    param(
        [string]$BaseUrl = "http://127.0.0.1:5080",
        [int]$TimeoutSeconds = 10
    )

    $readyUrl = "$BaseUrl/health/service-ready"
    $liveUrl = "$BaseUrl/health/live"
    $versionUrl = "$BaseUrl/health/version"

    $isLive = $false
    $isReady = $false
    $versionInfo = $null
    $errorMsg = $null

    try {
        $liveRes = Invoke-RestMethod -Uri $liveUrl -TimeoutSec $TimeoutSeconds -ErrorAction Stop
        if ($liveRes -eq "Healthy") { $isLive = $true }

        $readyRes = Invoke-RestMethod -Uri $readyUrl -TimeoutSec $TimeoutSeconds -ErrorAction Stop
        if ($readyRes -eq "Healthy") { $isReady = $true }

        try {
            $versionInfo = Invoke-RestMethod -Uri $versionUrl -TimeoutSec $TimeoutSeconds -ErrorAction SilentlyContinue
        } catch { }
    } catch {
        $errorMsg = $_.Exception.Message
    }

    return [PSCustomObject]@{
        BaseUrl = $BaseUrl
        Live = $isLive
        ServiceReady = $isReady
        Version = $versionInfo
        Error = $errorMsg
    }
}

function Restart-DpsHost {
    [CmdletBinding()]
    param(
        [string]$ServiceName = "Domec DPS Server",
        [string]$BaseUrl = "http://127.0.0.1:5080"
    )

    Write-Host "正在重启 Windows 服务: $ServiceName ..." -ForegroundColor Cyan
    Restart-Service -Name $ServiceName -Force
    $svc = Get-Service -Name $ServiceName
    $svc.WaitForStatus("Running", (New-TimeSpan -Seconds 15))

    Write-Host "正在验证健康自检..." -ForegroundColor Cyan
    Start-Sleep -Seconds 2
    $health = Test-DpsHostHealth -BaseUrl $BaseUrl
    return [PSCustomObject]@{
        Status = $svc.Status.ToString()
        ServiceReady = $health.ServiceReady
    }
}

Export-ModuleMember -Function Get-DpsHostStatus, Test-DpsHostHealth, Restart-DpsHost
