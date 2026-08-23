#requires -Version 5.1

[CmdletBinding()]
param(
    [ValidateSet('Build', 'Full')]
    [string]$Mode = 'Build',
    [string]$ReleaseId = '0.1.0-engineering-build',
    [string]$ContractVersion = '2.0.0-candidate'
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2.0
. (Join-Path $PSScriptRoot 'common.ps1')

$repositoryRoot = Get-DpsRepositoryRoot
$frontendRoot = Join-Path $repositoryRoot 'frontend'
$pnpm = 'pnpm@10.26.1'
Assert-DpsCommand 'corepack'

$previous = @{}
foreach ($name in @('CI', 'DPS_RELEASE_ID', 'DPS_CONTRACT_VERSION', 'DPS_ALLOW_DRAFT_CONTRACT', 'DPS_ARTIFACT_CLASS')) {
    $previous[$name] = [System.Environment]::GetEnvironmentVariable($name, 'Process')
}

Push-Location $repositoryRoot
try {
    [System.Environment]::SetEnvironmentVariable('CI', 'true', 'Process')
    [System.Environment]::SetEnvironmentVariable('DPS_RELEASE_ID', $ReleaseId, 'Process')
    [System.Environment]::SetEnvironmentVariable('DPS_CONTRACT_VERSION', $ContractVersion, 'Process')
    [System.Environment]::SetEnvironmentVariable('DPS_ALLOW_DRAFT_CONTRACT', 'true', 'Process')
    [System.Environment]::SetEnvironmentVariable('DPS_ARTIFACT_CLASS', 'Development', 'Process')

    Invoke-DpsNative 'corepack' @($pnpm, '--dir', $frontendRoot, 'typecheck')
    if ($Mode -eq 'Full') {
        Invoke-DpsNative 'corepack' @($pnpm, '--dir', $frontendRoot, 'lint')
        Invoke-DpsNative 'corepack' @($pnpm, '--dir', $frontendRoot, 'lint:style')
        Invoke-DpsNative 'corepack' @($pnpm, '--dir', $frontendRoot, 'format:check')
        Invoke-DpsNative 'corepack' @($pnpm, '--dir', $frontendRoot, 'test:unit')
        Invoke-DpsNative 'corepack' @($pnpm, '--dir', $frontendRoot, 'test:integration')
        Invoke-DpsNative 'corepack' @($pnpm, '--dir', $frontendRoot, 'test:e2e')
    }
    Invoke-DpsNative 'corepack' @($pnpm, '--dir', $frontendRoot, 'build')
}
finally {
    foreach ($name in $previous.Keys) {
        [System.Environment]::SetEnvironmentVariable($name, $previous[$name], 'Process')
    }
    Pop-Location
}
