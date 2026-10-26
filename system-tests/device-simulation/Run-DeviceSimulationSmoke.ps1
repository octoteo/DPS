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
Write-Host "[1/6] dotnet build $Configuration Domec.DPS.Simulation ..."
dotnet build $simulationProject --configuration $Configuration --no-restore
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

Write-Host '[2/6] generating OS-assigned-port configuration ...'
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
# Allocate independent HTTP control port for smoke test
# ---------------------------------------------------------------------------
$freeHttpListener = [System.Net.Sockets.TcpListener]::new([System.Net.IPAddress]::Loopback, 0)
$freeHttpListener.Start()
$smokeHttpPort = [int](([System.Net.IPEndPoint]$freeHttpListener.LocalEndpoint).Port)
$freeHttpListener.Stop()

# ---------------------------------------------------------------------------
# Start the simulator in the background.
# ---------------------------------------------------------------------------
Write-Host "[3/6] starting simulator (config: $runtimeConfigPath, http-port: $smokeHttpPort) ..."
$processInfo = [System.Diagnostics.ProcessStartInfo]::new()
$processInfo.FileName = $exePath
$processInfo.Arguments = "--config `"$runtimeConfigPath`" --http-port $smokeHttpPort"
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
$httpResult = $null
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
    Write-Host '[4/6] probing devices ...'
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
                    # OPC UA basic probe: verify TCP port accepts connection.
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
    # Probe Simulation HTTP Control API & Fault Injection / Self-Healing
    # -----------------------------------------------------------------------
    Write-Host '[5/6] probing simulation HTTP control api & fault injection ...'
    $httpBaseUrl = "http://127.0.0.1:$smokeHttpPort"
    $httpResult = [ordered]@{
        statusEndpointOk = $false
        faultInjectionOk = $false
        resumeFaultOk    = $false
        corsAllowedOk    = $false
        corsBlockedOk    = $false
        detail           = ''
    }

    try {
        # 1. Verify /api/sim/status and verify device ports match this run's configuration
        $statusResp = Invoke-RestMethod -Uri "$httpBaseUrl/api/sim/status" -Method Get -TimeoutSec 5
        if ($null -ne $statusResp.devices -and @($statusResp.devices).Count -ge 6) {
            # 核对返回设备端口与本次运行配置严格一致（防止跨实例串扰或端口漂移）
            foreach ($expectedDev in @($sample.devices)) {
                $matchedDev = @($statusResp.devices) | Where-Object { $_.id -eq $expectedDev.id }
                if ($null -eq $matchedDev) {
                    throw "Status response missing device: $($expectedDev.id)"
                }
                if ([int]$matchedDev.port -ne [int]$expectedDev.port) {
                    throw "Port mismatch for device $($expectedDev.id): expected $($expectedDev.port), got $($matchedDev.port) (cross-instance pollution detected!)"
                }
            }
            $httpResult.statusEndpointOk = $true
        } else {
            throw "Invalid /api/sim/status response shape: $(ConvertTo-Json $statusResp -Compress)"
        }

        # 2. Verify allowed origin CORS response
        $corsAllowedReq = [System.Net.HttpWebRequest]::Create("$httpBaseUrl/api/sim/status")
        $corsAllowedReq.Headers.Add('Origin', 'http://localhost:5173')
        $corsAllowedReq.Timeout = 5000
        $corsAllowedResp = $corsAllowedReq.GetResponse()
        $allowedOrigin = $corsAllowedResp.Headers.Get('Access-Control-Allow-Origin')
        $corsAllowedResp.Close()
        if ($allowedOrigin -eq 'http://localhost:5173') {
            $httpResult.corsAllowedOk = $true
        } else {
            throw "CORS allow origin mismatch: expected 'http://localhost:5173', got '$allowedOrigin'"
        }

        # 3. Verify untrusted origin blocked by 403 (both external malicious and unwhitelisted local port)
        foreach ($untrustedOrigin in @('http://malicious-site.com', 'http://localhost:9999')) {
            $corsBlockedReq = [System.Net.HttpWebRequest]::Create("$httpBaseUrl/api/sim/status")
            $corsBlockedReq.Headers.Add('Origin', $untrustedOrigin)
            $corsBlockedReq.Timeout = 5000
            try {
                $blockedResp = $corsBlockedReq.GetResponse()
                $blockedResp.Close()
                throw "CORS blocked request for '$untrustedOrigin' unexpectedly succeeded."
            }
            catch {
                $ex = $_.Exception
                while ($null -ne $ex -and -not ($ex -is [System.Net.WebException])) {
                    $ex = $ex.InnerException
                }
                if ($null -ne $ex -and ($ex -is [System.Net.WebException]) -and $null -ne $ex.Response) {
                    $webResp = [System.Net.HttpWebResponse]$ex.Response
                    if ([int]$webResp.StatusCode -ne 403) {
                        throw "CORS blocked request for '$untrustedOrigin' unexpected status code: $([int]$webResp.StatusCode)"
                    }
                } else {
                    throw "CORS blocked request for '$untrustedOrigin' failed without WebResponse: $_"
                }
            }
        }
        $httpResult.corsBlockedOk = $true

        # 4. Verify fault injection on CONVEYOR-01
        $faultPayload = (@{ deviceId = 'CONVEYOR-01'; faultType = 'delay'; delayMs = 100 } | ConvertTo-Json)
        $faultResp = Invoke-RestMethod -Uri "$httpBaseUrl/api/sim/fault" -Method Post -Body $faultPayload -ContentType 'application/json' -TimeoutSec 5
        if ($faultResp.ok -eq $true -or $faultResp.success -eq $true) {
            $checkStatus = Invoke-RestMethod -Uri "$httpBaseUrl/api/sim/status" -Method Get -TimeoutSec 5
            $plcDevice = @($checkStatus.devices) | Where-Object { $_.id -eq 'CONVEYOR-01' }
            if ($null -ne $plcDevice -and @($plcDevice.injectedFaults) -match 'delay') {
                $httpResult.faultInjectionOk = $true
            } else {
                throw "CONVEYOR-01 injectedFaults expected containing 'delay', got: $(ConvertTo-Json $plcDevice.injectedFaults -Compress)"
            }
        } else {
            throw "Fault injection API returned failure: $(ConvertTo-Json $faultResp -Compress)"
        }

        # 5. Verify fault resume
        $resumePayload = (@{ deviceId = 'CONVEYOR-01' } | ConvertTo-Json)
        $resumeResp = Invoke-RestMethod -Uri "$httpBaseUrl/api/sim/fault/resume" -Method Post -Body $resumePayload -ContentType 'application/json' -TimeoutSec 5
        if ($resumeResp.ok -eq $true -or $resumeResp.success -eq $true) {
            $checkStatusAfterResume = Invoke-RestMethod -Uri "$httpBaseUrl/api/sim/status" -Method Get -TimeoutSec 5
            $plcDeviceAfter = @($checkStatusAfterResume.devices) | Where-Object { $_.id -eq 'CONVEYOR-01' }
            if ($null -ne $plcDeviceAfter -and @($plcDeviceAfter.injectedFaults).Count -eq 0) {
                $httpResult.resumeFaultOk = $true
            } else {
                throw "CONVEYOR-01 injectedFaults expected empty, got: $(ConvertTo-Json $plcDeviceAfter.injectedFaults -Compress)"
            }
        } else {
            throw "Resume fault API returned failure: $(ConvertTo-Json $resumeResp -Compress)"
        }

        $httpResult.detail = 'All HTTP simulation APIs and security controls verified successfully.'
    }
    catch {
        $httpResult.detail = "HTTP probe failed: $($_.Exception.Message)"
        Write-Warning $httpResult.detail
    }

    Write-Host ("  HTTP Status API   : ok={0}" -f $httpResult.statusEndpointOk)
    Write-Host ("  HTTP CORS Allow   : ok={0}" -f $httpResult.corsAllowedOk)
    Write-Host ("  HTTP CORS Block   : ok={0}" -f $httpResult.corsBlockedOk)
    Write-Host ("  HTTP Fault Inject : ok={0}" -f $httpResult.faultInjectionOk)
    Write-Host ("  HTTP Resume Fault : ok={0}" -f $httpResult.resumeFaultOk)

    # -----------------------------------------------------------------------
    # Stop the simulator (graceful quit via stdin, force after timeout).
    # -----------------------------------------------------------------------
    Write-Host '[6/6] stopping simulator ...'
    # Stop strategy: send quit -> close stdin -> kill timeout fallback.
    try {
        $simulatorProcess.StandardInput.WriteLine("quit")
        $simulatorProcess.StandardInput.Close()
    }
    catch {
    }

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

$httpSuccess = ($null -ne $httpResult) -and $httpResult.statusEndpointOk -and $httpResult.corsAllowedOk -and $httpResult.corsBlockedOk -and $httpResult.faultInjectionOk -and $httpResult.resumeFaultOk
$devicesSuccess = @($results | Where-Object { -not $_.listening -or -not $_.probeOk }).Count -eq 0
$processExitOk = ($null -ne $simulatorExitCode) -and ($simulatorExitCode -eq 0)
$success = $devicesSuccess -and $httpSuccess -and $processExitOk
$report = [ordered]@{
    timestamp        = [DateTime]::UtcNow.ToString('O')
    configuration    = $Configuration
    simulatorConfig  = $runtimeConfigPath
    simulatorLog     = $stdoutLog
    processExitCode  = $simulatorExitCode
    success          = $success
    devices          = $results
    httpControl      = $httpResult
}

[System.IO.Directory]::CreateDirectory([System.IO.Path]::GetDirectoryName($ReportPath)) | Out-Null
[System.IO.File]::WriteAllText($ReportPath, (ConvertTo-Json -InputObject $report -Depth 8) + [System.Environment]::NewLine, [System.Text.UTF8Encoding]::new($false))
Write-Host "REPORT=$ReportPath"
Write-Host "SMOKE=$(if ($success) { 'PASS' } else { 'FAIL' })"
if (-not $success) {
    exit 1
}

exit 0
