#requires -Version 5.1

[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2.0
. (Join-Path $PSScriptRoot 'common.ps1')

$repositoryRoot = Get-DpsRepositoryRoot
$contractFiles = @(
    'contracts/contract-manifest.json',
    'contracts/tbc-register.json',
    'contracts/traceability.json',
    'contracts/operation-gate-matrix.json'
)

foreach ($relativePath in $contractFiles) {
    $path = Join-Path $repositoryRoot $relativePath
    Get-Content -LiteralPath $path -Raw | ConvertFrom-Json | Out-Null
}

Push-Location $repositoryRoot
try {
    Invoke-DpsNative 'dotnet' @(
        'test', 'backend/tests/Domec.DPS.Contract.Tests/Domec.DPS.Contract.Tests.csproj',
        '--configuration', 'Release', '--no-build', '--no-restore'
    )
    Invoke-DpsNative 'corepack' @(
        'pnpm@10.26.1', '--dir', (Join-Path $repositoryRoot 'frontend'), 'check:contract-drift'
    )
}
finally {
    Pop-Location
}
