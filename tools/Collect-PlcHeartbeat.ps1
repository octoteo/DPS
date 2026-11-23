[CmdletBinding()]
param(
    [Parameter(Position = 0)]
    [ValidateRange(1, 100000)]
    [int]$TargetCount = 1000,

    [Parameter(Position = 1)]
    [ValidateRange(10, 60000)]
    [int]$IntervalMs = 1000,

    [Parameter()]
    [string]$EndpointUrl = 'opc.tcp://192.168.105.20:4840',

    [Parameter()]
    [string]$NodeId = 'ns=3;s="上位机读写变量"."上位机在线状态"',

    [Parameter()]
    [string]$OutputPath
)

<#
.SYNOPSIS
    西门子 S7-1500 PLC 物理心跳看门狗（Watchdog.Heartbeat）物理采样与跳变分析工具。

.DESCRIPTION
    本脚本直接建立与西门子 S7-1500 PLC 物理硬件的 OPC UA 通信通道，
    支持自定义采样周期（如 1000ms / 1秒），直接读取 PLC 寄存器中的当前物理值，
    采集满设定次数（默认 1000 次）自动停止，输出跳变统计并导出为带精确毫秒时戳的 CSV 报表。

.EXAMPLE
    # 按照 1 秒采集周期读取物理节点，采集 1000 次
    .\tools\Collect-PlcHeartbeat.ps1 -IntervalMs 1000 -TargetCount 1000

.EXAMPLE
    # 按照 1 秒采集周期读取物理节点，快速采集 30 次观察
    .\tools\Collect-PlcHeartbeat.ps1 -IntervalMs 1000 -TargetCount 30
#>

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

# 1. 自动定位执行引擎 (优先使用预编译二进制，其次使用 dotnet run)
$scriptDir = $PSScriptRoot
$dpsRoot = (Get-Item $scriptDir).Parent.FullName
$binDll = Join-Path $scriptDir 'bin\OpcUaSampler\OpcUaExplorer.dll'
$projectPath = Join-Path $dpsRoot '.tmp\opcua-explorer\OpcUaExplorer.csproj'

# 2. 确定输出路径
if ([string]::IsNullOrWhiteSpace($OutputPath)) {
    $artifactsDir = Join-Path $dpsRoot 'artifacts'
    if (-not (Test-Path -LiteralPath $artifactsDir)) {
        New-Item -Path $artifactsDir -ItemType Directory -Force | Out-Null
    }
    $timestamp = Get-Date -Format 'yyyyMMdd_HHmmss'
    $OutputPath = Join-Path $artifactsDir "plc_heartbeat_${IntervalMs}ms_${TargetCount}_${timestamp}.csv"
}

# 3. 校验 dotnet CLI
$dotnetCmd = Get-Command 'dotnet' -ErrorAction SilentlyContinue
if (-not $dotnetCmd) {
    Write-Error "系统未找到 dotnet 命令。请确保已安装 .NET SDK/Runtime 并加入系统环境变量 PATH。"
    exit 1
}

# 4. 执行物理采集
$estimatedSeconds = [Math]::Round(($TargetCount * $IntervalMs) / 1000.0, 1)

Write-Host "==========================================================================" -ForegroundColor Cyan
Write-Host " 西门子 S7-1500 PLC 物理心跳节点高频采集器" -ForegroundColor Cyan
Write-Host " 端点地址   : $EndpointUrl"
Write-Host " 物理测点   : $NodeId"
Write-Host " 采样周期   : ${IntervalMs}ms | 采样目标: $TargetCount 次 | 预计耗时: 约 ${estimatedSeconds} 秒"
Write-Host " 导出路径   : $OutputPath"
Write-Host "==========================================================================" -ForegroundColor Cyan
Write-Host "提示: 正在直接通过 OPC UA 读取 PLC 物理寄存器，按 Ctrl+C 可随时提前停止并保存数据。`n" -ForegroundColor Yellow

$appArgs = @(
    '--count', $TargetCount,
    '--interval', $IntervalMs,
    '--endpoint', $EndpointUrl,
    '--node', $NodeId,
    '--output', $OutputPath
)

if (Test-Path -LiteralPath $binDll) {
    & $dotnetCmd.Source $binDll @appArgs
} elseif (Test-Path -LiteralPath $projectPath) {
    & $dotnetCmd.Source run --project $projectPath -- @appArgs
} else {
    Write-Error "未找到采集器执行组件: 既无 $binDll，亦无 $projectPath"
    exit 1
}
