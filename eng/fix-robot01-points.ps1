#requires -Version 5.1

# ==============================================================================
# ROBOT-01 A 鍖虹爜鍨涙満姊版墜 OPC UA 鐐逛綅缁戝畾娌荤悊涓庣儹淇宸ュ叿
# ==============================================================================
# 鍔熻兘锛?# 1. 鎵弿涓氬姟鏁版嵁搴撲腑 ROBOT-01 鐨?binding_profile 鐐逛綅鍙拌处锛?# 2. 妫€鏌ユ槸鍚﹀瓨鍦ㄩ敊璇寚鍚?"璇诲彇B鍖哄彉閲? 鐨勬祴鐐癸紱
# 3. 鍦ㄤ慨澶嶆ā寮忎笅鎵ц鍘熷瓙浜嬪姟鏇挎崲锛岀籂姝ｄ负 "璇诲彇A鍖哄彉閲?锛屽苟鍚屾鍒锋柊 device_config_assets 蹇収銆?# ==============================================================================

[CmdletBinding()]
param(
    [string]$DatabasePath = "D:\Dev\Domec\DPS\backend\src\Domec.DPS.Server\data\production.db",
    [switch]$CheckOnly
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2.0

$toolDir = Join-Path $PSScriptRoot 'tools/FixRobotPoints'
if (-not (Test-Path -LiteralPath $toolDir)) {
    Write-Error "鏈壘鍒版不鐞嗗伐鍏烽」鐩洰褰? $toolDir"
    exit 1
}

$dbFullPath = if ([System.IO.Path]::IsPathRooted($DatabasePath)) {
    $DatabasePath
} else {
    Join-Path (Get-Location) $DatabasePath
}

if (-not (Test-Path -LiteralPath $dbFullPath)) {
    Write-Error "鎸囧畾鐨勬暟鎹簱鏂囦欢涓嶅瓨鍦? $dbFullPath"
    exit 1
}

Write-Host "============================================================" -ForegroundColor Cyan
Write-Host "   DPS ROBOT-01 鐐逛綅缁戝畾娌荤悊宸ュ叿 (A 鍖烘浜ゆ€т繚闅?" -ForegroundColor Cyan
Write-Host "============================================================" -ForegroundColor Cyan
Write-Host "鐩爣鏁版嵁搴? $dbFullPath"

$checkOnlyArg = if ($CheckOnly.IsPresent) { "true" } else { "false" }

dotnet run --project "$toolDir" -c Release -- "$dbFullPath" "$checkOnlyArg"
$exitCode = $LASTEXITCODE

exit $exitCode

