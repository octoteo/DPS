#requires -Version 5.1
<#
.SYNOPSIS
    FT-006: 真实 Device I/O 超时/丢响应与副作用 Journal 的 Unknown 收敛验证。

.DESCRIPTION
    本测试不再用 System.Ping 代替设备命令。它执行两条互补证据链：
    1. Communication Integration Test 通过 Modbus Simulator 静默丢弃已发送请求，
       验证 IDeviceIo 返回 TimedOut/Unknown，且绝不隐式成功；
    2. Runtime Test 在 Dispatch Journal 已提交后注入超时，验证 Command 收敛为
       Unknown、记录 DispatchedButUnknown，并且不自动重复派发。

    Simulator 证据仅用于 Development/CI；正式 HIL/FAT/SAT 仍由 TBC gate 阻断。
#>
[CmdletBinding()]
param(
    [switch]$DryRun,

    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Debug',

    [int]$Port = 5043
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$scriptRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
$modulePath = Join-Path $scriptRoot 'CrashPoint-Harness.psm1'
Import-Module $modulePath -Force
$repoRoot = Resolve-DpsRepoRoot

$deviceProject = Join-Path $repoRoot 'backend\tests\Domec.DPS.Communication.IntegrationTests\Domec.DPS.Communication.IntegrationTests.csproj'
$runtimeProject = Join-Path $repoRoot 'backend\tests\Domec.DPS.Runtime.Tests\Domec.DPS.Runtime.Tests.csproj'
$deviceFilter = 'FullyQualifiedName~FT_ModbusSilentDrop_ResultsTimedOutOrUnknown_NeverImplicitSuccess'
$runtimeFilter = 'FullyQualifiedName~CancellationAfterDispatchCannotHideAnUnprovablePhysicalOutcome'

if ($DryRun) {
    Write-Host '=== FT-006 Device Timeout - DRY RUN ==='
    Write-Host "Configuration : $Configuration"
    Write-Host "Port          : $Port (reserved for orchestrator compatibility; no HTTP Server is started)"
    Write-Host "Device I/O    : $deviceProject"
    Write-Host "Device filter : $deviceFilter"
    Write-Host "Journal test  : $runtimeProject"
    Write-Host "Runtime filter: $runtimeFilter"
    Write-Host 'DRYRUN=OK'
    exit 0
}

foreach ($requiredProject in @($deviceProject, $runtimeProject)) {
    if (-not (Test-Path -LiteralPath $requiredProject -PathType Leaf)) {
        throw "Required FT-006 test project does not exist: $requiredProject"
    }
}

$testEnvironment = New-TestEnvironment -RepoRoot $repoRoot -TestName 'FT-006' -Port $Port
$evidence = @()
$testStatus = 'Pass'
$description = 'Device timeout/connection loss: real Device I/O never becomes implicit success; post-dispatch timeout converges to Unknown.'

function Invoke-RequiredDotnetTest {
    param(
        [Parameter(Mandatory)][string]$Project,
        [Parameter(Mandatory)][string]$Filter,
        [Parameter(Mandatory)][string]$EvidenceName,
        [Parameter(Mandatory)][string]$ResultName
    )

    Write-TestLog -Env $testEnvironment -Message "Running ${EvidenceName}: $Filter"
    $resultsDirectory = Join-Path $testEnvironment.RunRoot 'test-results'
    New-Item -ItemType Directory -Force -Path $resultsDirectory | Out-Null
    $trxPath = Join-Path $resultsDirectory "$ResultName.trx"
    & dotnet test $Project --configuration $Configuration --filter $Filter `
        --logger "trx;LogFileName=$ResultName.trx" --results-directory $resultsDirectory
    $exitCode = $LASTEXITCODE
    if ($exitCode -ne 0) {
        throw "$EvidenceName failed with exit code $exitCode."
    }
    if (-not (Test-Path -LiteralPath $trxPath -PathType Leaf)) {
        throw "$EvidenceName did not produce the required TRX report."
    }
    [xml]$trx = Get-Content -LiteralPath $trxPath -Raw
    $counters = $trx.TestRun.ResultSummary.Counters
    if ([int]$counters.total -lt 1 -or [int]$counters.executed -lt 1 -or [int]$counters.failed -ne 0) {
        throw "$EvidenceName did not execute and pass at least one test (total=$($counters.total), executed=$($counters.executed), failed=$($counters.failed))."
    }
    $script:evidence = Add-Evidence -Evidence $script:evidence -Description $EvidenceName -Value 'PASS'
}

try {
    Invoke-RequiredDotnetTest -Project $deviceProject -Filter $deviceFilter -EvidenceName 'Real Device I/O timeout injection' -ResultName 'ft006-device-io'
    Invoke-RequiredDotnetTest -Project $runtimeProject -Filter $runtimeFilter -EvidenceName 'Post-dispatch journal convergence' -ResultName 'ft006-journal'
    $evidence = Add-Evidence -Evidence $evidence -Description 'No implicit success' -Value 'PASS: transmitted request ended TimedOut/Unknown; command outcome ended Unknown'
}
catch {
    $testStatus = 'Fail'
    $evidence = Add-Evidence -Evidence $evidence -Description 'Failure' -Value $_.Exception.Message
    Write-TestLog -Env $testEnvironment -Message "FT-006 FAIL: $($_.Exception.Message)"
}

$report = New-TestReport -FaultId 'FT-006' -Status $testStatus -Description $description -Evidence $evidence -CrashPoint 'DeviceTimeout'
$reportPath = Write-TestReport -Env $testEnvironment -Report $report
Write-Host "REPORT=$reportPath"
Write-Host "FT-006: $testStatus"
if ($testStatus -ne 'Pass') { exit 1 }
exit 0
