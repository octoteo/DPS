#requires -Version 5.1

[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [ValidatePattern('^[0-9A-Za-z][0-9A-Za-z._-]{2,63}$')]
    [string]$ReleaseId,

    [Parameter(Mandatory = $true)]
    [ValidatePattern('^\d+\.\d+\.\d+(?:[-+][0-9A-Za-z.-]+)?$')]
    [string]$ContractVersion,

    [switch]$EngineeringSmoke,
    [switch]$SkipSbom
)

$ErrorActionPreference = 'Stop'
$arguments = @{
    ReleaseId = $ReleaseId
    ContractVersion = $ContractVersion
    EngineeringSmoke = $EngineeringSmoke
    SkipSbom = $SkipSbom
}
& (Join-Path $PSScriptRoot 'eng/package.ps1') @arguments
