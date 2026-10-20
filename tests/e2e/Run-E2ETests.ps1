#requires -Version 5.1
<#
.SYNOPSIS
    四轴双工区码垛机器人（PalletizerRobot.V1）端到端黑盒测试（E2E）执行器。

.DESCRIPTION
    执行基于 4-Tier 方法学编写的端到端黑盒测试套件：
    - Tier 1: 功能覆盖（Feature Coverage，覆盖 R1~R6）
    - Tier 2: 边界与极端异常（Boundary & Corner Cases）
    - Tier 3: 跨功能组合交互（Pairwise Cross-Feature Interactions）
    - Tier 4: 真实工况全流程场景（Real-World Application Scenarios）

.PARAMETER Tier
    指定执行的测试层级：Tier1, Tier2, Tier3, Tier4 或 All（默认 All）。

.PARAMETER Configuration
    .NET 编译配置：Release（默认）或 Debug。

.PARAMETER ReportPath
    测试结果摘要输出路径（默认为 artifacts/test-results/e2e/summary.json）。
#>
[CmdletBinding()]
param(
    [ValidateSet('All', 'Tier1', 'Tier2', 'Tier3', 'Tier4')]
    [string]$Tier = 'All',

    [ValidateSet('Release', 'Debug')]
    [string]$Configuration = 'Release',

    [string]$ReportPath
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2.0

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$repoRoot = (Resolve-Path -LiteralPath (Join-Path $scriptDir '..\..')).Path
$projectPath = Join-Path $scriptDir 'Domec.DPS.Tests.E2E.csproj'

if (-not (Test-Path $projectPath)) {
    throw "E2E test project not found at: $projectPath"
}

if ([string]::IsNullOrWhiteSpace($ReportPath)) {
    $stamp = [DateTime]::UtcNow.ToString('yyyyMMddTHHmmssZ')
    $artifactsDir = Join-Path $repoRoot "artifacts/test-results/e2e"
    if (-not (Test-Path $artifactsDir)) {
        [System.IO.Directory]::CreateDirectory($artifactsDir) | Out-Null
    }
    $ReportPath = Join-Path $artifactsDir "e2e-summary-$stamp.json"
}

Write-Host "==========================================================" -ForegroundColor Cyan
Write-Host " DPS PalletizerRobot.V1 4-Tier E2E Test Suite Orchestrator" -ForegroundColor Cyan
Write-Host " Tier Selection: $Tier | Configuration: $Configuration" -ForegroundColor Cyan
Write-Host " Project: $projectPath" -ForegroundColor Cyan
Write-Host "==========================================================" -ForegroundColor Cyan

$filter = switch ($Tier) {
    'Tier1' { 'Category=Tier1' }
    'Tier2' { 'Category=Tier2' }
    'Tier3' { 'Category=Tier3' }
    'Tier4' { 'Category=Tier4' }
    default { '' }
}

$dotnetArgs = @('test', $projectPath, '--configuration', $Configuration, '--logger', 'console;verbosity=normal')
if (-not [string]::IsNullOrWhiteSpace($filter)) {
    $dotnetArgs += @('--filter', $filter)
}

$startTime = [DateTime]::UtcNow
$exitCode = 0
$output = ''

try {
    Push-Location $repoRoot
    & dotnet @dotnetArgs
    $exitCode = $LASTEXITCODE
}
catch {
    $exitCode = 1
    Write-Error "E2E test runner encountered an error: $_"
}
finally {
    Pop-Location
}

$duration = [Math]::Round(([DateTime]::UtcNow - $startTime).TotalSeconds, 2)
$status = if ($exitCode -eq 0) { 'PASS' } else { 'FAIL' }

Write-Host ""
Write-Host "==========================================================" -ForegroundColor Cyan
Write-Host " E2E Test Suite Execution Complete" -ForegroundColor Cyan
Write-Host " Status: $status | Duration: ${duration}s | ExitCode: $exitCode" -ForegroundColor $(if ($exitCode -eq 0) { 'Green' } else { 'Red' })
Write-Host "==========================================================" -ForegroundColor Cyan

$summary = [ordered]@{
    schemaVersion = '1.0.0'
    suite = 'PalletizerRobot.V1-4Tier-E2E'
    tier = $Tier
    status = $status
    exitCode = $exitCode
    durationSeconds = $duration
    executedAtUtc = [DateTime]::UtcNow.ToString('O')
    project = $projectPath
}

$jsonDir = Split-Path -Parent $ReportPath
if (-not (Test-Path $jsonDir)) {
    [System.IO.Directory]::CreateDirectory($jsonDir) | Out-Null
}
$summaryJson = ConvertTo-Json $summary -Depth 4
[System.IO.File]::WriteAllText($ReportPath, $summaryJson, [System.Text.Encoding]::UTF8)

Write-Host "Report written to: $ReportPath" -ForegroundColor Yellow

if ($exitCode -ne 0) {
    exit $exitCode
}
