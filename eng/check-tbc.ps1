#requires -Version 5.1

[CmdletBinding()]
param(
    [Parameter(Position = 0)]
    [switch]$Production
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2.0
. (Join-Path $PSScriptRoot 'common.ps1')

$repositoryRoot = Get-DpsRepositoryRoot
$registerPath = Join-Path $repositoryRoot 'contracts/tbc-register.json'
$register = Get-Content -LiteralPath $registerPath -Raw | ConvertFrom-Json
$items = @($register.items)
$ids = @($items | ForEach-Object { $_.id })
if ($ids.Count -ne @($ids | Sort-Object -Unique).Count) {
    throw 'TBC register contains duplicate IDs.'
}

$allowedStates = @('Open', 'Accepted', 'Configured', 'Verified', 'Superseded')
foreach ($item in $items) {
    if ($item.status -notin $allowedStates) {
        throw "Invalid TBC state for $($item.id): $($item.status)"
    }
}

if ($Production) {
    $blocking = @($items | Where-Object {
        $_.releaseImpact -eq 'BlocksProduction' -and $_.status -ne 'Verified'
    })
    if ($blocking.Count -gt 0) {
        Write-Host 'TBC_GATE=BLOCKED_TBC'
        Write-Host "BLOCKING_IDS=$($blocking.id -join ',')"
        throw "BLOCKED_TBC: $($blocking.Count) production-blocking item(s) remain open."
    }
}

Write-Host "TBC gate passed (Production=$Production, items=$($items.Count))."
