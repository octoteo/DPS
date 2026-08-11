#requires -Version 5.1

[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$root = (Resolve-Path -LiteralPath $PSScriptRoot).Path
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
    dotnet test .\backend\DPS.slnx --no-restore --logger 'console;verbosity=minimal'
    Assert-NativeSuccess -CommandName 'dotnet test'
    corepack pnpm@10.26.1 --dir .\frontend install --frozen-lockfile
    Assert-NativeSuccess -CommandName 'corepack pnpm@10.26.1 install'
    corepack pnpm@10.26.1 --dir .\frontend typecheck
    Assert-NativeSuccess -CommandName 'corepack pnpm@10.26.1 typecheck'
    corepack pnpm@10.26.1 --dir .\frontend lint
    Assert-NativeSuccess -CommandName 'corepack pnpm@10.26.1 lint'
    corepack pnpm@10.26.1 --dir .\frontend lint:style
    Assert-NativeSuccess -CommandName 'corepack pnpm@10.26.1 lint:style'
    corepack pnpm@10.26.1 --dir .\frontend format:check
    Assert-NativeSuccess -CommandName 'corepack pnpm@10.26.1 format:check'
    corepack pnpm@10.26.1 --dir .\frontend test:unit
    Assert-NativeSuccess -CommandName 'corepack pnpm@10.26.1 test:unit'
    corepack pnpm@10.26.1 --dir .\frontend test:integration
    Assert-NativeSuccess -CommandName 'corepack pnpm@10.26.1 test:integration'
}
finally {
    [System.Environment]::SetEnvironmentVariable('CI', $previousCI, 'Process')
    Pop-Location
}
