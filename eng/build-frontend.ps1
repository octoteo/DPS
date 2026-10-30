#requires -Version 5.1
param(
    [string]$ReleaseId = "2.7.0"
)
Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Definition
$repoRoot = [System.IO.Path]::GetFullPath((Join-Path $scriptDir ".."))
$frontendDir = Join-Path $repoRoot "frontend"

$env:CI = "true"
$env:DPS_RELEASE_ID = $ReleaseId
$env:DPS_CONTRACT_VERSION = "3.1.0-candidate"
$env:DPS_ALLOW_DRAFT_CONTRACT = "true"
$env:DPS_ARTIFACT_CLASS = "Development"

Write-Host "正在构建前端 HMI (ReleaseId: $ReleaseId)..." -ForegroundColor Cyan
& corepack "pnpm@10.26.1" --dir $frontendDir build
if ($LASTEXITCODE -ne 0) { throw "前端构建失败" }
Write-Host "前端构建完成，产物位于: $frontendDir\dist" -ForegroundColor Green
