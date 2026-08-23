#requires -Version 5.1
<#
.SYNOPSIS
    Device Simulation smoke test (Task 12.6).

.DESCRIPTION
    Builds Domec.DPS.Simulation, starts it in the background with a
    randomized-port configuration derived from simulation.sample.json,
    polls every declared device port, sends one basic probe per protocol
    (Modbus FC03 register read / Custom TCP LineDelimitedJson read frame /
    OPC UA TCP port probe), stops the simulator, and writes a JSON report.

    Development/CI evidence only - simulator results are not production
    evidence (system-tests/README.md).

.PARAMETER DryRun
    Syntax check only: validate parameters, sample configuration shape and
    print the plan without building or starting any process.

.PARAMETER Configuration
    .NET build configuration (Debug or Release).

.PARAMETER StartupTimeoutSeconds
    Total budget for waiting until all device ports are listening.

.PARAMETER ReportPath
    Output JSON report path (default: artifacts/system-tests/device-simulation/smoke-report.json).
#>
[CmdletBinding()]
param(
    [switch]$DryRun,

    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Debug',

    [int]$StartupTimeoutSeconds = 60,

    [string]$ReportPath
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$scriptRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
$repoRoot = (Resolve-Path -LiteralPath (Join-Path $scriptRoot '..\..')).Path
$simulationProject = Join-Path $repoRoot 'backend\src\Domec.DPS.Simulation\Domec.DPS.Simulation.csproj'
$sampleConfigPath = Join-Path $repoRoot 'backend\src\Domec.DPS.Simulation\simulation.sample.json'
$artifactsRoot = Join-Path $repoRoot 'artifacts\system-tests\device-simulation'
if ([string]::IsNullOrWhiteSpace($ReportPath)) {
    $ReportPath = Join-Path $artifactsRoot 'smoke-report.json'
}

foreach ($requiredFile in @($simulationProject, $sampleConfigPath)) {
    if (-not [System.IO.File]::Exists($requiredFile)) {
        throw "Required file does not exist: $requiredFile"
    }
}

# ---------------------------------------------------------------------------
# Load sample configuration (strip full-line // comments, keep PS 5.1 compatible).
# ---------------------------------------------------------------------------
function Read-SimulationSample {
    param([Parameter(Mandatory)][string]$Path)
    $rawLines = [System.IO.File]::ReadAllLines($Path) |
        Where-Object { $_ -notmatch '^\s*//' }
    $json = ($rawLines -join [System.Environment]::NewLine)
    try {
        return ConvertFrom-Json -InputObject $json
    }
    catch {
        throw "simulation.sample.json is not valid JSON after comment stripping: $($_.Exception.Message)"
    }
}

$sample = Read-SimulationSample -Path $sampleConfigPath
if (@($sample.devices).Count -lt 6) {
    throw "simulation.sample.json must declare the six-device baseline (found $(@($sample.devices).Count))."
}

# ---------------------------------------------------------------------------
# DryRun: syntax/shape check only.
# ---------------------------------------------------------------------------
if ($DryRun) {
    Write-Host '=== Device Simulation Smoke - DRY RUN ==='
    Write-Host "RepoRoot            : $repoRoot"
    Write-Host "SimulationProject   : $simulationProject"
    Write-Host "SampleConfig        : $sampleConfigPath"
    Write-Host "Configuration       : $Configuration"
    Write-Host "ReportPath          : $ReportPath"
    Write-Host 'Declared devices    :'
    foreach ($device in @($sample.devices)) {
        Write-Host ("  {0,-12} type={1,-9} port={2}" -f $device.id, $device.type, $device.port)
    }
    Write-Host 'DRYRUN=OK'
    exit 0
}

# ---------------------------------------------------------------------------
# Build the simulator.
# ---------------------------------------------------------------------------
Write-Host "[1/5] dotnet build $Configuration Domec.DPS.Simulation ..."
dotnet build $simulationProject --configuration $Configuration
if ($LASTEXITCODE -ne 0) {
    throw "dotnet build failed with exit code $LASTEXITCODE."
}

# ---------------------------------------------------------------------------
# Generate an OS-assigned-port runtime configuration.
# ---------------------------------------------------------------------------
function Get-AvailableLoopbackTcpPort {
    param([Parameter(Mandatory)][hashtable]$UsedPorts)

    for ($attempt = 1; $attempt -le 20; $attempt++) {
        $listener = [System.Net.Sockets.TcpListener]::new([System.Net.IPAddress]::Loopback, 0)
        try {
            $listener.Start()
            $port = ([System.Net.IPEndPoint]$listener.LocalEndpoint).Port
            if (-not $UsedPorts.ContainsKey($port)) {
                return $port
            }
        }
        finally {
            $listener.Stop()
        }
    }

    throw 'Unable to allocate a unique loopback TCP port after 20 attempts.'
}

Write-Host '[2/5] generating OS-assigned-port configuration ...'
$usedPorts = @{}
foreach ($device in @($sample.devices)) {
    $port = Get-AvailableLoopbackTcpPort -UsedPorts $usedPorts
    $usedPorts[$port] = $device.id
    $device.port = $port
}

[System.IO.Directory]::CreateDirectory($artifactsRoot) | Out-Null
$runtimeConfigPath = Join-Path $artifactsRoot 'simulation.runtime.json'
$runtimeJson = ConvertTo-Json -InputObject $sample -Depth 32
[System.IO.File]::WriteAllText($runtimeConfigPath, $runtimeJson + [System.Environment]::NewLine, [System.Text.UTF8Encoding]::new($false))

$exePath = Join-Path $repoRoot ("backend\src\Domec.DPS.Simulation\bin\{0}\net10.0\Domec.DPS.Simulation.exe" -f $Configuration)
if (-not [System.IO.File]::Exists($exePath)) {
    throw "Simulator executable not found after build: $exePath"
}

$stdoutLog = Join-Path $artifactsRoot 'simulator-stdout.log'
$stderrLog = Join-Path $artifactsRoot 'simulator-stderr.log'

# ---------------------------------------------------------------------------
# Start the simulator in the background.
# ---------------------------------------------------------------------------
Write-Host "[3/5] starting simulator (config: $runtimeConfigPath) ..."
$processInfo = [System.Diagnostics.ProcessStartInfo]::new()
$processInfo.FileName = $exePath
$processInfo.Arguments = "--config `"$runtimeConfigPath`""
$processInfo.WorkingDirectory = $repoRoot
$processInfo.UseShellExecute = $false
$processInfo.RedirectStandardInput = $true
$processInfo.RedirectStandardOutput = $true
$processInfo.RedirectStandardError = $true
$processInfo.StandardOutputEncoding = [System.Text.Encoding]::UTF8
$processInfo.StandardErrorEncoding = [System.Text.Encoding]::UTF8
$processInfo.CreateNoWindow = $true
$simulatorProcess = [System.Diagnostics.Process]::Start($processInfo)

$stdoutTask = $simulatorProcess.StandardOutput.ReadToEndAsync()
$stderrTask = $simulatorProcess.StandardError.ReadToEndAsync()

$results = New-Object System.Collections.Generic.List[object]
$simulatorProcessExited = $false
$simulatorExitCode = $null
try {
    # -----------------------------------------------------------------------
    # Poll ports.
    # -----------------------------------------------------------------------
    $deadline = [DateTime]::UtcNow.AddSeconds($StartupTimeoutSeconds)
    foreach ($device in @($sample.devices)) {
        $listening = $false
        while ([DateTime]::UtcNow -lt $deadline) {
            if ($simulatorProcess.HasExited) {
                throw "Simulator exited early with code $($simulatorProcess.ExitCode)."
            }

            $client = [System.Net.Sockets.TcpClient]::new()
            try {
                $asyncResult = $client.BeginConnect('127.0.0.1', [int]$device.port, $null, $null)
                if ($asyncResult.AsyncWaitHandle.WaitOne(500) -and $client.Connected) {
                    $client.EndConnect($asyncResult)
                    $listening = $true
                    break
                }
            }
            catch {
            }
            finally {
                $client.Close()
            }

            Start-Sleep -Milliseconds 300
        }

        $results.Add([ordered]@{
            id        = $device.id
            type      = $device.type
            port      = [int]$device.port
            listening = $listening
            probe     = 'none'
            probeOk   = $false
            detail    = ''
        })
        Write-Host ("  {0,-12} port={1,-6} listening={2}" -f $device.id, $device.port, $listening)
        if (-not $listening) {
            throw "Port $($device.port) for device $($device.id) did not start listening."
        }
    }

    # -----------------------------------------------------------------------
    # Protocol probes.
    # -----------------------------------------------------------------------
    Write-Host '[4/5] probing devices ...'
    foreach ($result in $results) {
        $client = [System.Net.Sockets.TcpClient]::new()
        $client.ReceiveTimeout = 5000
        $client.SendTimeout = 5000
        try {
            $client.Connect('127.0.0.1', [int]$result.port)
            switch ($result.type) {
                'modbustcp' {
                    $result.probe = 'modbus-fc03-read'
                    $frame = [byte[]](0, 1, 0, 0, 0, 6, 1, 3, 0, 100, 0, 1)
                    $stream = $client.GetStream()
                    $stream.Write($frame, 0, $frame.Length)
                    $stream.Flush()
                    $buffer = [byte[]]::new(64)
                    $read = $stream.Read($buffer, 0, $buffer.Length)
                    $result.probeOk = ($read -ge 10) -and ($buffer[7] -eq 3) -and ($buffer[8] -eq 2)
                    $result.detail = "read=$read bytes fc=$($buffer[7]) byteCount=$($buffer[8])"
                }
                'customtcp' {
                    $result.probe = 'tcp-json-read'
                    $source = if ($result.id -like 'SCALE*') { 'Data.Unit' } else { 'Data.LastCode' }
                    $frameText = '{"cmd":"read","id":1,"payload":{"source":"' + $source + '"}}'
                    $payload = [System.Text.Encoding]::UTF8.GetBytes($frameText + "`n")
                    $stream = $client.GetStream()
                    $stream.Write($payload, 0, $payload.Length)
                    $stream.Flush()
                    $lineBytes = [System.Collections.Generic.List[byte]]::new()
                    $chunk = [byte[]]::new(1024)
                    while ($true) {
                        $read = $stream.Read($chunk, 0, $chunk.Length)
                        if ($read -le 0) { break }
                        $newlineIndex = [Array]::IndexOf($chunk, [byte]10, 0, $read)
                        if ($newlineIndex -ge 0) {
                            for ($i = 0; $i -lt $newlineIndex; $i++) { $lineBytes.Add($chunk[$i]) }
                            break
                        }
                        for ($i = 0; $i -lt $read; $i++) { $lineBytes.Add($chunk[$i]) }
                    }

                    $responseText = [System.Text.Encoding]::UTF8.GetString($lineBytes.ToArray())
                    $response = ConvertFrom-Json -InputObject $responseText
                    $result.probeOk = ($response.cmd -eq 'read') -and ($response.id -eq 1) -and ($null -ne $response.payload)
                    $result.detail = "response=$responseText"
                }
                'opcua' {
                    # OPC UA 基础探测：TCP 端口可建立连接（完整 HEL/握手不在冒烟范围）。
                    $result.probe = 'opcua-tcp-connect'
                    $result.probeOk = $client.Connected
                    $result.detail = 'tcp-connected'
                }
                default {
                    throw "Unknown device type: $($result.type)"
                }
            }
        }
        catch {
            $result.probeOk = $false
            $result.detail = "error: $($_.Exception.Message)"
        }
        finally {
            $client.Close()
        }

        Write-Host ("  {0,-12} probe={1,-18} ok={2}" -f $result.id, $result.probe, $result.probeOk)
    }

    # -----------------------------------------------------------------------
    # Stop the simulator (graceful quit via stdin, force after timeout).
    # -----------------------------------------------------------------------
    Write-Host '[5/5] stopping simulator ...'
    # 停机策略：发送 'quit'（ASCII 字节）→ 关闭 stdin（宿主把 EOF 视为优雅停机）→ 超时强杀兜底。
    $quitBytes = [System.Text.Encoding]::ASCII.GetBytes("quit`n")
    $simulatorProcess.StandardInput.BaseStream.Write($quitBytes, 0, $quitBytes.Length)
    $simulatorProcess.StandardInput.BaseStream.Flush()
    $simulatorProcess.StandardInput.Close()
    if (-not $simulatorProcess.WaitForExit(5000)) {
        $simulatorProcess.Kill()
        $simulatorProcess.WaitForExit(5000) | Out-Null
    }

    $simulatorProcessExited = $true
    $simulatorExitCode = $simulatorProcess.ExitCode
    [System.IO.File]::WriteAllText($stdoutLog, $stdoutTask.Result, [System.Text.UTF8Encoding]::new($false))
    [System.IO.File]::WriteAllText($stderrLog, $stderrTask.Result, [System.Text.UTF8Encoding]::new($false))
}
finally {
    if (-not $simulatorProcess.HasExited) {
        try { $simulatorProcess.Kill() } catch { }
        $simulatorProcess.WaitForExit(5000) | Out-Null
    }

    if (-not $simulatorProcessExited) {
        [System.IO.File]::WriteAllText($stdoutLog, $stdoutTask.Result, [System.Text.UTF8Encoding]::new($false))
        [System.IO.File]::WriteAllText($stderrLog, $stderrTask.Result, [System.Text.UTF8Encoding]::new($false))
    }

    $simulatorProcess.Dispose()
}

$success = @($results | Where-Object { -not $_.listening -or -not $_.probeOk }).Count -eq 0
$report = [ordered]@{
    timestamp        = [DateTime]::UtcNow.ToString('O')
    configuration    = $Configuration
    simulatorConfig  = $runtimeConfigPath
    simulatorLog     = $stdoutLog
    processExitCode  = $simulatorExitCode
    success          = $success
    devices          = $results
}

[System.IO.Directory]::CreateDirectory([System.IO.Path]::GetDirectoryName($ReportPath)) | Out-Null
[System.IO.File]::WriteAllText($ReportPath, (ConvertTo-Json -InputObject $report -Depth 8) + [System.Environment]::NewLine, [System.Text.UTF8Encoding]::new($false))
Write-Host "REPORT=$ReportPath"
Write-Host "SMOKE=$(if ($success) { 'PASS' } else { 'FAIL' })"
if (-not $success) {
    exit 1
}

exit 0
