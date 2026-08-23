#requires -Version 5.1

[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release',
    [string]$ReleaseId = '0.1.0-engineering-build',
    [string]$ContractVersion = '2.0.0-candidate'
)

$ErrorActionPreference = 'Stop'
if ($Configuration -ne 'Release') {
    Write-Warning 'The canonical Build profile always uses Release configuration.'
}
& (Join-Path $PSScriptRoot 'eng/verify.ps1') `
    -Profile Build `
    -ReleaseId $ReleaseId `
    -ContractVersion $ContractVersion
