[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2.0

$repositoryRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$frontendRoot = Join-Path $repositoryRoot 'frontend'
$requiredDotnetSdk = '10.0.400'
$requiredNodeMajor = 22
$requiredPnpm = '10.26.1'

function Invoke-CheckedCommand {
    param(
        [Parameter(Mandatory = $true)][string]$Executable,
        [Parameter(Mandatory = $true)][string[]]$Arguments
    )

    & $Executable @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "Command failed (exit $LASTEXITCODE): $Executable $($Arguments -join ' ')"
    }
}

function Require-Command {
    param([Parameter(Mandatory = $true)][string]$Name)

    if (-not (Get-Command $Name -ErrorAction SilentlyContinue)) {
        throw "Required tool is missing: $Name. Bootstrap does not install system software."
    }
}

Require-Command 'dotnet'
Require-Command 'node'
Require-Command 'corepack'

$actualDotnetSdk = (& dotnet --version).Trim()
if ($LASTEXITCODE -ne 0 -or $actualDotnetSdk -ne $requiredDotnetSdk) {
    throw "Required .NET SDK: $requiredDotnetSdk. Actual: '$actualDotnetSdk'."
}

$nodeVersionText = (& node --version).Trim().TrimStart('v')
if ($LASTEXITCODE -ne 0) {
    throw 'Unable to read the Node.js version.'
}
$nodeMajor = [int]($nodeVersionText.Split('.')[0])
if ($nodeMajor -lt $requiredNodeMajor) {
    throw "Required Node.js: >= $requiredNodeMajor. Actual: $nodeVersionText."
}

$pnpmVersion = (& corepack "pnpm@$requiredPnpm" --version).Trim()
if ($LASTEXITCODE -ne 0 -or $pnpmVersion -ne $requiredPnpm) {
    throw "Required pnpm: $requiredPnpm. Actual: '$pnpmVersion'."
}

Push-Location $repositoryRoot
try {
    Invoke-CheckedCommand 'dotnet' @('restore', 'backend/DPS.slnx', '--locked-mode')
    Invoke-CheckedCommand 'corepack' @("pnpm@$requiredPnpm", '--dir', $frontendRoot, 'install', '--frozen-lockfile')
    Invoke-CheckedCommand 'git' @('config', 'core.hooksPath', '.githooks')
}
finally {
    Pop-Location
}

Write-Host 'Bootstrap complete: tool versions are valid, dependencies restored, and git hooks configured.' -ForegroundColor Green
