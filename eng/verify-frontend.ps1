#requires -Version 5.1

[CmdletBinding()]
param(
    [ValidateSet('Build', 'Full')]
    [string]$Mode = 'Build',
    [string]$ReleaseId = '2.7.0-engineering-build',
    [string]$ContractVersion = '4.0.0-candidate',
    [switch]$SyncWwwroot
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

    function Clear-DpsE2EPort {
        try {
            $connections = Get-NetTCPConnection -LocalPort 4173 -State Listen -ErrorAction SilentlyContinue
            if ($connections) {
                $pids = $connections | Select-Object -ExpandProperty OwningProcess -Unique | Where-Object { $_ -gt 4 }
                if ($pids) {
                    Stop-Process -Id $pids -Force -ErrorAction SilentlyContinue
                }
            }
        } catch { }
    }

    Invoke-DpsNative 'corepack' @($pnpm, '--dir', $frontendRoot, 'typecheck')
    if ($Mode -eq 'Full') {
        Invoke-DpsNative 'corepack' @($pnpm, '--dir', $frontendRoot, 'lint')
        Invoke-DpsNative 'corepack' @($pnpm, '--dir', $frontendRoot, 'lint:style')
        Invoke-DpsNative 'corepack' @($pnpm, '--dir', $frontendRoot, 'format:check')
        Invoke-DpsNative 'corepack' @($pnpm, '--dir', $frontendRoot, 'test:unit')
        Invoke-DpsNative 'corepack' @($pnpm, '--dir', $frontendRoot, 'test:integration')
        Clear-DpsE2EPort
        try {
            Invoke-DpsNative 'corepack' @($pnpm, '--dir', $frontendRoot, 'test:e2e')
        }
        finally {
            Clear-DpsE2EPort
        }
    }
    Invoke-DpsNative 'corepack' @($pnpm, '--dir', $frontendRoot, 'build')

    # 普通验证只读构建产物，不得清空或改写后端 Server/wwwroot。
    # 需要联调时显式加 -SyncWwwroot（或单独执行 sync-frontend-to-wwwroot.ps1），
    # 让产物同步成为明确的开发/部署动作，而不是验证的副作用。
    if ($SyncWwwroot) {
        Invoke-DpsNative 'powershell' @(
            '-NoProfile', '-ExecutionPolicy', 'Bypass',
            '-File', (Join-Path $PSScriptRoot 'sync-frontend-to-wwwroot.ps1')
        )
    }
}
finally {
    Clear-DpsE2EPort
    foreach ($name in $previous.Keys) {
        [System.Environment]::SetEnvironmentVariable($name, $previous[$name], 'Process')
    }
    Pop-Location
}
