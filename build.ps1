#requires -Version 5.1

[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release',
    [string]$ReleaseId = '0.1.0-ci',
    [string]$ContractVersion = '2.0.0-draft'
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$root = (Resolve-Path -LiteralPath $PSScriptRoot).Path
$previousReleaseId = [System.Environment]::GetEnvironmentVariable('DPS_RELEASE_ID', 'Process')
$previousContractVersion = [System.Environment]::GetEnvironmentVariable('DPS_CONTRACT_VERSION', 'Process')
$previousDraftPermission = [System.Environment]::GetEnvironmentVariable('DPS_ALLOW_DRAFT_CONTRACT', 'Process')
$previousArtifactClass = [System.Environment]::GetEnvironmentVariable('DPS_ARTIFACT_CLASS', 'Process')
$previousCI = [System.Environment]::GetEnvironmentVariable('CI', 'Process')

foreach ($command in @('dotnet', 'corepack')) {
    if ($null -eq (Get-Command $command -ErrorAction SilentlyContinue)) {
        throw "Required command is unavailable: $command"
    }
}

function Assert-NativeSuccess {
    param([Parameter(Mandatory)][string]$CommandName)
    if ($LASTEXITCODE -ne 0) {
        throw "$CommandName failed with exit code $LASTEXITCODE."
    }
}

Push-Location $root
try {
    [System.Environment]::SetEnvironmentVariable('CI', 'true', 'Process')
    dotnet restore .\backend\DPS.slnx --locked-mode
    Assert-NativeSuccess -CommandName 'dotnet restore'
    dotnet build .\backend\DPS.slnx --configuration $Configuration --no-restore
    Assert-NativeSuccess -CommandName 'dotnet build'

    corepack pnpm@10.26.1 --dir .\frontend install --frozen-lockfile
    Assert-NativeSuccess -CommandName 'corepack pnpm@10.26.1 install'
    $env:DPS_RELEASE_ID = $ReleaseId
    $env:DPS_CONTRACT_VERSION = $ContractVersion
    $env:DPS_ALLOW_DRAFT_CONTRACT = 'true'
    $env:DPS_ARTIFACT_CLASS = 'Development'
    corepack pnpm@10.26.1 --dir .\frontend build
    Assert-NativeSuccess -CommandName 'corepack pnpm@10.26.1 build'

    $hmiManifestPath = Join-Path $root 'frontend\dist\release-manifest.json'
    if (-not (Test-Path -LiteralPath $hmiManifestPath -PathType Leaf)) {
        throw "Development build did not create HMI release manifest: $hmiManifestPath"
    }
    $hmiManifest = Get-Content -LiteralPath $hmiManifestPath -Raw | ConvertFrom-Json
    if ($hmiManifest.releaseId -ne $ReleaseId -or
        $hmiManifest.contractVersion -ne $ContractVersion -or
        $hmiManifest.artifactClass -ne 'Development') {
        throw 'Development HMI release manifest does not match the requested build identity.'
    }

    Write-Output 'BUILD_ARTIFACT_CLASS=Development'
}
finally {
    [System.Environment]::SetEnvironmentVariable('DPS_RELEASE_ID', $previousReleaseId, 'Process')
    [System.Environment]::SetEnvironmentVariable('DPS_CONTRACT_VERSION', $previousContractVersion, 'Process')
    [System.Environment]::SetEnvironmentVariable('DPS_ALLOW_DRAFT_CONTRACT', $previousDraftPermission, 'Process')
    [System.Environment]::SetEnvironmentVariable('DPS_ARTIFACT_CLASS', $previousArtifactClass, 'Process')
    [System.Environment]::SetEnvironmentVariable('CI', $previousCI, 'Process')
    Pop-Location
}
