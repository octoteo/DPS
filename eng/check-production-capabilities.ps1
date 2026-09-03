#requires -Version 5.1

[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2.0
. (Join-Path $PSScriptRoot 'common.ps1')

$repositoryRoot = Get-DpsRepositoryRoot
$matrixPath = Join-Path $repositoryRoot 'contracts/operation-gate-matrix.json'
if (-not (Test-Path -LiteralPath $matrixPath -PathType Leaf)) {
    throw "Production capability gate failed: operation gate matrix is missing at '$matrixPath'."
}

$matrix = Get-Content -LiteralPath $matrixPath -Raw | ConvertFrom-Json
$failures = New-Object System.Collections.Generic.List[string]

if ($matrix.status -ne 'frozen') {
    $failures.Add("operation-gate-matrix.status must be 'frozen' (actual: '$($matrix.status)').")
}

$disabledRoutes = @($matrix.routePolicies | Where-Object { $_.implementation -eq 'PlaceholderDisabled' })
foreach ($route in $disabledRoutes) {
    $failures.Add("route $($route.path) is PlaceholderDisabled.")
}

$disabledQueries = @($matrix.queryPolicies | Where-Object { $_.implementation -ne 'Active' })
foreach ($query in $disabledQueries) {
    $failures.Add("query $($query.queryType) is $($query.implementation).")
}

$disabledCommands = @($matrix.commandPolicies | Where-Object { $_.implementation -ne 'Active' })
foreach ($command in $disabledCommands) {
    $failures.Add("command $($command.commandType) is $($command.implementation).")
}

if ($failures.Count -gt 0) {
    Write-Host '=== Production Capability Gate ===' -ForegroundColor Red
    foreach ($failure in $failures) {
        Write-Host "[FAIL] $failure" -ForegroundColor Red
    }
    Write-Host "PRODUCTION_CAPABILITY_FAILURES=$($failures.Count)"
    throw 'Production capability gate failed. Draft or disabled declared capabilities cannot be released to Production.'
}

Write-Host 'Production capability gate passed.'
