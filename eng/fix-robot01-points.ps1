#requires -Version 5.1

# ==============================================================================
# ROBOT-01 A 区码垛机械手 OPC UA 点位绑定治理与热修复工具
# ==============================================================================
# 功能：
# 1. 扫描业务数据库中 ROBOT-01 的 binding_profile 点位台账；
# 2. 检查是否存在错误指向 "读取B区变量" 的测点；
# 3. 在修复模式下执行原子事务替换，纠正为 "读取A区变量"，并同步刷新 device_config_assets 快照；
# 4. 支持命令行指定路径、环境变量 DPS_DATA_ROOT 或全自动智能探测。
# ==============================================================================

[CmdletBinding()]
param(
    [string]$DatabasePath,
    [switch]$CheckOnly
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2.0

$toolDir = Join-Path $PSScriptRoot 'tools/FixRobotPoints'
if (-not (Test-Path -LiteralPath $toolDir)) {
    Write-Error "未找到治理工具项目目录: $toolDir"
    exit 1
}

# 智能探测数据库路径
$targetDbPath = $DatabasePath
if ([string]::IsNullOrWhiteSpace($targetDbPath)) {
    $repoRoot = Split-Path -Parent $PSScriptRoot
    $candidates = @(
        $(if ($env:DPS_DATA_ROOT) { Join-Path $env:DPS_DATA_ROOT 'production.db' } else { $null }),
        (Join-Path $repoRoot 'backend/src/Domec.DPS.Server/data/production.db'),
        (Join-Path $repoRoot 'data/production.db'),
        (Join-Path (Get-Location) 'data/production.db'),
        (Join-Path (Get-Location) 'production.db')
    )
    foreach ($cand in $candidates) {
        if ($cand -and (Test-Path -LiteralPath $cand)) {
            $targetDbPath = $cand
            break
        }
    }
}

$dbArg = if ($targetDbPath) {
    if ([System.IO.Path]::IsPathRooted($targetDbPath)) { $targetDbPath } else { Join-Path (Get-Location) $targetDbPath }
} else {
    ""
}

Write-Host "============================================================" -ForegroundColor Cyan
Write-Host "   DPS ROBOT-01 点位绑定治理工具 (A 区正交性保障)" -ForegroundColor Cyan
Write-Host "============================================================" -ForegroundColor Cyan
if ($dbArg) {
    Write-Host "定位目标数据库: $dbArg"
} else {
    Write-Host "未提供指定数据库，将交由底层工具进行智能多级回退探测..."
}

$checkOnlyArg = if ($CheckOnly.IsPresent) { "true" } else { "false" }

if ($dbArg) {
    dotnet run --project "$toolDir" -c Release -- "$dbArg" "$checkOnlyArg"
} else {
    dotnet run --project "$toolDir" -c Release -- "" "$checkOnlyArg"
}
$exitCode = $LASTEXITCODE

exit $exitCode
