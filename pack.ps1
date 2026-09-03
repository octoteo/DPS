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
    [switch]$SkipSbom,
    [string[]]$CompatibleSourceReleaseIds = @(),
    [string]$SigningCertificateThumbprint,
    [string]$TimestampServer,
    [string]$TrustedCertificatePath,
    [string]$SignToolPath
)

$ErrorActionPreference = 'Stop'
$arguments = @{
    ReleaseId = $ReleaseId
    ContractVersion = $ContractVersion
    EngineeringSmoke = $EngineeringSmoke
    SkipSbom = $SkipSbom
    CompatibleSourceReleaseIds = $CompatibleSourceReleaseIds
    SigningCertificateThumbprint = $SigningCertificateThumbprint
    TimestampServer = $TimestampServer
    TrustedCertificatePath = $TrustedCertificatePath
    SignToolPath = $SignToolPath
}
& (Join-Path $PSScriptRoot 'eng/package.ps1') @arguments
