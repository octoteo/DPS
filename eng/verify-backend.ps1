#requires -Version 5.1

[CmdletBinding()]
param(
    [ValidateSet('Build', 'Full')]
    [string]$Mode = 'Build'
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2.0
. (Join-Path $PSScriptRoot 'common.ps1')

$repositoryRoot = Get-DpsRepositoryRoot
Assert-DpsCommand 'dotnet'

Push-Location $repositoryRoot
try {
    Invoke-DpsNative 'dotnet' @(
        'build', 'backend/DPS.slnx',
        '--configuration', 'Release',
        '--no-restore',
        '-p:ContinuousIntegrationBuild=true'
    )

    if ($Mode -eq 'Full') {
        $resultsRoot = Join-Path $repositoryRoot 'artifacts/test-results/backend'
        [System.IO.Directory]::CreateDirectory($resultsRoot) | Out-Null
        Invoke-DpsNative 'dotnet' @(
            'test', 'backend/DPS.slnx',
            '--configuration', 'Release',
            '--no-build', '--no-restore',
            # 现场写入用例由独立授权的硬件验收执行。
            '--filter', 'Category!=RealHardware',
            '--logger', 'trx',
            '--results-directory', $resultsRoot,
            '--', 'RunConfiguration.MaxCpuCount=4'
        )
    }
}
finally {
    Pop-Location
}
