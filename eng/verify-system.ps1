#requires -Version 5.1

[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2.0
. (Join-Path $PSScriptRoot 'common.ps1')

$repositoryRoot = Get-DpsRepositoryRoot
$hostExecutable = (Get-Process -Id $PID).Path

Push-Location $repositoryRoot
try {
    Invoke-DpsNative $hostExecutable @(
        '-NoProfile', '-File', 'system-tests/device-simulation/Run-DeviceSimulationSmoke.ps1',
        '-Configuration', 'Release'
    )
    Invoke-DpsNative $hostExecutable @(
        '-NoProfile', '-File', 'system-tests/crash-point/Run-CrashPointTests.ps1',
        '-Configuration', 'Release', '-RunAll', '-Port', '5200'
    )
}
finally {
    Pop-Location
}
