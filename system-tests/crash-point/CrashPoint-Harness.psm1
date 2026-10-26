#requires -Version 5.1

# CrashPoint-Harness.psm1
# Shared utilities for DPS crash-point system tests.
# Compatible with Windows PowerShell 5.1 and PowerShell 7+.
#
# Usage: Import-Module .\CrashPoint-Harness.psm1 -Force

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

# ---------------------------------------------------------------------------
# Constants
# ---------------------------------------------------------------------------

# Default admin credentials used by the Updater initialize flow.
# Tests change this password immediately after first login.
$script:DefaultAdminUserName = 'dps-test-admin'
$script:DefaultAdminDisplayName = 'DPS Test Administrator'
$script:DefaultTempPassword = 'Dps-Test-Init-2026!'
$script:DefaultChangedPassword = 'Dps-Test-Chgd-2026!'

# Crash points supported by the harness, aligned with system-tests/README.md.
$script:CrashPoints = @(
    'BeforeTxA',
    'AfterTxA',
    'BeforeDeviceSend',
    'AfterDeviceSend',
    'Accepted',
    'Completed',
    'BeforeTxB',
    'AfterTxB'
)

# ---------------------------------------------------------------------------
# Path resolution
# ---------------------------------------------------------------------------

function Resolve-DpsRepoRoot {
    <#
        Walks up from the module directory to find the DPS repository root
        (the directory containing backend/ and system-tests/).
    #>
    $moduleDir = Split-Path -Parent $MyInvocation.MyCommand.Module.Path
    $candidate = Split-Path -Parent $moduleDir
    $candidate = Split-Path -Parent $candidate
    if (Test-Path -LiteralPath (Join-Path $candidate 'backend\DPS.slnx') -PathType Leaf) {
        return (Resolve-Path -LiteralPath $candidate).Path
    }
    throw "Could not resolve DPS repository root from '$moduleDir'."
}

function Get-DpsServerProjectPath {
    param([string]$RepoRoot)
    $path = Join-Path $RepoRoot 'backend\src\Domec.DPS.Server\Domec.DPS.Server.csproj'
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) {
        throw "Server project not found at '$path'."
    }
    return $path
}

function Get-DpsUpdaterProjectPath {
    param([string]$RepoRoot)
    $path = Join-Path $RepoRoot 'backend\src\Domec.DPS.Updater\Domec.DPS.Updater.csproj'
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) {
        throw "Updater project not found at '$path'."
    }
    return $path
}

function Get-ProductionDatabasePath {
    <#
        Resolves the production database using the same compatibility order as
        the Server: production.db first, then the legacy dps.db.  When neither
        file exists yet, returns the canonical path for a new installation.
    #>
    param(
        [Parameter(Mandatory = $true)]
        [string]$DataRoot
    )

    $canonicalPath = Join-Path $DataRoot 'production.db'
    if (Test-Path -LiteralPath $canonicalPath -PathType Leaf) {
        return $canonicalPath
    }

    $legacyPath = Join-Path $DataRoot 'dps.db'
    if (Test-Path -LiteralPath $legacyPath -PathType Leaf) {
        return $legacyPath
    }

    return $canonicalPath
}

# ---------------------------------------------------------------------------
# Native command exit code assertion
# ---------------------------------------------------------------------------

function Assert-NativeSuccess {
    param(
        [Parameter(Mandatory = $true)]
        [string]$CommandName
    )
    if ($LASTEXITCODE -ne 0) {
        throw "$CommandName failed with exit code $LASTEXITCODE."
    }
}

# ---------------------------------------------------------------------------
# Test environment management
# ---------------------------------------------------------------------------

function New-TestEnvironment {
    <#
        Creates a fresh temp data root for an isolated test run.
        Returns a hashtable with paths and configuration.
    #>
    param(
        [string]$RepoRoot,
        [string]$TestName,
        [int]$Port = 5043,
        [string]$ServerReleaseId = '0.1.0-test',
        [string]$HmiReleaseId = '0.1.0-test',
        [string]$ApiContractVersion = '3.0.0-candidate',
        [string]$RealtimeContractVersion = '2.1.0-candidate'
    )

    $stamp = (Get-Date -Format 'yyyyMMdd-HHmmss')
    $tempBase = Join-Path $env:TEMP 'dps-crashpoint-tests'
    $runRoot = Join-Path $tempBase "$TestName-$stamp"
    $dataRoot = Join-Path $runRoot 'data'

    if (Test-Path -LiteralPath $runRoot -PathType Container) {
        Remove-Item -LiteralPath $runRoot -Recurse -Force
    }
    New-Item -Path $dataRoot -ItemType Directory -Force | Out-Null

    # Fail fast when the test port is already occupied (e.g. a developer-run
    # server instance). A foreign server on $Port would answer health probes
    # and logins with ITS data root, silently corrupting the test verdict.
    $occupied = Get-NetTCPConnection -LocalPort $Port -State Listen -ErrorAction SilentlyContinue
    if ($null -ne $occupied) {
        throw "Crash-point test port $Port is already in use by PID(s) $(($occupied | Select-Object -ExpandProperty OwningProcess -Unique) -join ','). Stop the other instance or pass a different -Port."
    }

    $reportsDir = Join-Path $runRoot 'reports'
    New-Item -Path $reportsDir -ItemType Directory -Force | Out-Null

    return @{
        RepoRoot              = $RepoRoot
        TestName              = $TestName
        RunRoot               = $runRoot
        DataRoot              = $dataRoot
        ReportsDir            = $reportsDir
        Port                  = $Port
        BaseUrl               = "http://localhost:$Port"
        ServerReleaseId       = $ServerReleaseId
        HmiReleaseId          = $HmiReleaseId
        ApiContractVersion    = $ApiContractVersion
        RealtimeContractVersion = $RealtimeContractVersion
        AdminUserName         = $script:DefaultAdminUserName
        AdminDisplayName      = $script:DefaultAdminDisplayName
        TempPassword          = $script:DefaultTempPassword
        ChangedPassword       = $script:DefaultChangedPassword
        ServerProcess         = $null
        UpdaterProcess        = $null
        Session               = $null
        AntiforgeryToken      = $null
        AntiforgeryHeaderName = $null
    }
}

function Remove-TestEnvironment {
    param([hashtable]$Env)
    if ($null -ne $Env.ServerProcess -and -not $Env.ServerProcess.HasExited) {
        try { $Env.ServerProcess | Stop-Process -Force -ErrorAction SilentlyContinue } catch {}
    }
    if ($null -ne $Env.RunRoot -and (Test-Path -LiteralPath $Env.RunRoot -PathType Container)) {
        # Best-effort cleanup; WAL files may be locked briefly after kill.
        try { Remove-Item -LiteralPath $Env.RunRoot -Recurse -Force -ErrorAction SilentlyContinue } catch {}
    }
}

# ---------------------------------------------------------------------------
# Database initialization via Updater
# ---------------------------------------------------------------------------

function Initialize-TestDataRoot {
    <#
        Runs the DPS Updater to create production.db, identity.db, and the initial
        administrator account.  Must be called BEFORE Start-DpsServer.
    #>
    param(
        [Parameter(Mandatory = $true)]
        [hashtable]$Env,
        [string]$Configuration = 'Debug'
    )

    $repoRoot = $Env.RepoRoot
    $updaterProject = Get-DpsUpdaterProjectPath -RepoRoot $repoRoot

    Write-TestLog -Env $Env -Message "Initializing data root via Updater: $($Env.DataRoot)"

    # Use --password-stdin so the password is not visible in the process list.
    $updaterArgs = @(
        'initialize'
        '--data-root', $Env.DataRoot
        '--user', $Env.AdminUserName
        '--display-name', $Env.AdminDisplayName
        '--password-stdin'
    )

    # Ensure the project is built first.
    $buildArgs = @('build', $updaterProject, '--configuration', $Configuration, '--no-restore', '--nologo')
    & dotnet @buildArgs 2>&1 | ForEach-Object { Write-TestLog -Env $Env -Message "[dotnet build] $_" }
    Assert-NativeSuccess -CommandName 'dotnet build (Updater)'

    $updaterAssembly = Join-Path ([System.IO.Path]::GetDirectoryName($updaterProject)) `
        "bin/$Configuration/net10.0/Domec.DPS.Updater.dll"
    if (-not (Test-Path -LiteralPath $updaterAssembly -PathType Leaf)) {
        throw "Built Updater assembly not found at '$updaterAssembly'."
    }

    $processArgs = @($updaterAssembly) + $updaterArgs
    $quotedArgs = @($processArgs | ForEach-Object { '"' + $_.Replace('"', '\"') + '"' })
    $stdOutFile = Join-Path $Env.RunRoot 'updater-stdout.log'
    $stdErrFile = Join-Path $Env.RunRoot 'updater-stderr.log'
    $passwordFile = Join-Path $Env.RunRoot 'updater-password.stdin'
    $passwordBytes = (New-Object System.Text.UTF8Encoding($false)).GetBytes($Env.TempPassword + "`n")
    [System.IO.File]::WriteAllBytes($passwordFile, $passwordBytes)

    try {
        $process = Start-Process -FilePath 'dotnet' -ArgumentList ($quotedArgs -join ' ') `
            -WorkingDirectory $repoRoot -NoNewWindow -PassThru -Wait `
            -RedirectStandardInput $passwordFile -RedirectStandardOutput $stdOutFile `
            -RedirectStandardError $stdErrFile
        if ($process.ExitCode -ne 0) {
            $stderr = Get-Content -LiteralPath $stdErrFile -Raw
            throw "dotnet Updater initialize failed with exit code $($process.ExitCode): $stderr"
        }
    }
    finally {
        Remove-Item -LiteralPath $passwordFile -Force -ErrorAction SilentlyContinue
    }

    $stdout = Get-Content -LiteralPath $stdOutFile -Raw
    $stderr = Get-Content -LiteralPath $stdErrFile -Raw
    Write-TestLog -Env $Env -Message "Updater stdout: $stdout"
    if ($stderr) {
        Write-TestLog -Env $Env -Message "Updater stderr: $stderr"
    }

    # Verify databases exist.
    $dpsDbPath = Get-ProductionDatabasePath -DataRoot $Env.DataRoot
    $identityDbPath = Join-Path $Env.DataRoot 'identity.db'
    if (-not (Test-Path -LiteralPath $dpsDbPath -PathType Leaf)) {
        throw "Updater did not create the production database at '$dpsDbPath'. stderr: $stderr"
    }
    if (-not (Test-Path -LiteralPath $identityDbPath -PathType Leaf)) {
        throw "Updater did not create identity.db at '$identityDbPath'. stderr: $stderr"
    }

    Write-TestLog -Env $Env -Message "Data root initialized successfully."
    return $true
}

# ---------------------------------------------------------------------------
# Server process management
# ---------------------------------------------------------------------------

function Start-DpsServer {
    <#
        Starts the DPS Server process with the test environment configuration.
        Returns the System.Diagnostics.Process object.
    #>
    param(
        [Parameter(Mandatory = $true)]
        [hashtable]$Env,
        [string]$Configuration = 'Debug',
        [int]$TimeoutSeconds = 60
    )

    $repoRoot = $Env.RepoRoot
    $serverProject = Get-DpsServerProjectPath -RepoRoot $repoRoot

    # Ensure the project is built.
    $buildArgs = @('build', $serverProject, '--configuration', $Configuration, '--no-restore', '--nologo')
    & dotnet @buildArgs 2>&1 | ForEach-Object { Write-TestLog -Env $Env -Message "[dotnet build] $_" }
    Assert-NativeSuccess -CommandName 'dotnet build (Server)'

    $stdOutFile = Join-Path $Env.RunRoot 'server-stdout.log'
    $stdErrFile = Join-Path $Env.RunRoot 'server-stderr.log'

    # Build environment variables for the child process.
    # ASP.NET Core uses __ as the separator for environment variable configuration keys.
    $processEnv = @{}
    foreach ($key in [System.Environment]::GetEnvironmentVariables().Keys) {
        $processEnv[$key] = [System.Environment]::GetEnvironmentVariable($key, 'Process')
    }
    $processEnv['ASPNETCORE_ENVIRONMENT'] = 'Development'
    $processEnv['ASPNETCORE_URLS'] = $Env.BaseUrl
    $processEnv['ASPNETCORE_SUPPRESSSTATUSMESSAGES'] = 'true'
    $processEnv['Paths__DataRoot'] = $Env.DataRoot
    $processEnv['DatabaseStartup__Mode'] = 'ValidateOnly'
    $processEnv['Security__TransportMode'] = 'HttpLan'
    $processEnv['Security__DataProtectionKeysPath'] = 'data-protection-keys'
    $processEnv['Security__SessionLifetimeMinutes'] = '480'
    $processEnv['Release__ServerReleaseId'] = $Env.ServerReleaseId
    $processEnv['Release__HmiReleaseId'] = $Env.HmiReleaseId
    $processEnv['Release__ApiContractVersion'] = $Env.ApiContractVersion
    $processEnv['Release__RealtimeContractVersion'] = $Env.RealtimeContractVersion

    $serverAssembly = Join-Path ([System.IO.Path]::GetDirectoryName($serverProject)) `
        "bin/$Configuration/net10.0/Domec.DPS.Server.dll"
    if (-not (Test-Path -LiteralPath $serverAssembly -PathType Leaf)) {
        throw "Built Server assembly not found at '$serverAssembly'."
    }

    Write-TestLog -Env $Env -Message "Starting DPS Server on $($Env.BaseUrl), data root: $($Env.DataRoot)"

    # Start the process with redirected output and custom environment.
    $startInfo = New-Object System.Diagnostics.ProcessStartInfo
    $startInfo.FileName = 'dotnet'
    $startInfo.Arguments = '"' + $serverAssembly + '"'
    $startInfo.UseShellExecute = $false
    $startInfo.RedirectStandardOutput = $true
    $startInfo.RedirectStandardError = $true
    $startInfo.CreateNoWindow = $true
    $startInfo.WorkingDirectory = $repoRoot
    foreach ($pair in $processEnv.GetEnumerator()) {
        $startInfo.EnvironmentVariables[$pair.Key] = $pair.Value
    }

    $process = New-Object System.Diagnostics.Process
    $process.StartInfo = $startInfo

    # Register async event handlers to write output to log files.
    $outBuilder = New-Object System.Text.StringBuilder
    $errBuilder = New-Object System.Text.StringBuilder
    $outAction = {
        if ($EventArgs.Data) {
            [System.IO.File]::AppendAllText($Event.MessageData, $EventArgs.Data + "`n")
        }
    }
    $errAction = {
        if ($EventArgs.Data) {
            [System.IO.File]::AppendAllText($Event.MessageData, $EventArgs.Data + "`n")
        }
    }

    Register-ObjectEvent -InputObject $process -EventName 'OutputDataReceived' `
        -Action $outAction -MessageData $stdOutFile | Out-Null
    Register-ObjectEvent -InputObject $process -EventName 'ErrorDataReceived' `
        -Action $errAction -MessageData $stdErrFile | Out-Null

    $null = $process.Start()
    $process.BeginOutputReadLine()
    $process.BeginErrorReadLine()

    $Env.ServerProcess = $process
    Write-TestLog -Env $Env -Message "Server process started, PID=$($process.Id)."

    # Wait for the server to become ready.
    $ready = Wait-ForServerReady -Env $Env -TimeoutSeconds $TimeoutSeconds
    if ($process.HasExited) {
        $tail = ''
        if (Test-Path -LiteralPath $stdErrFile -PathType Leaf) {
            $tail = Get-Content -LiteralPath $stdErrFile -Raw
        }
        throw "DPS Server exited during startup with code $($process.ExitCode). stderr: $tail"
    }
    if (-not $ready) {
        $tail = ''
        if (Test-Path -LiteralPath $stdErrFile -PathType Leaf) {
            $tail = Get-Content -LiteralPath $stdErrFile -Raw
        }
        throw "DPS Server did not become ready within $TimeoutSeconds seconds. stderr: $tail"
    }

    Write-TestLog -Env $Env -Message "Server is ready."
    return $process
}

function Stop-DpsServer {
    <#
        Graceful stop: sends SIGINT-equivalent (Ctrl+C) via taskkill /T on Windows.
    #>
    param(
        [Parameter(Mandatory = $true)]
        [hashtable]$Env,
        [int]$TimeoutSeconds = 15
    )

    if ($null -eq $Env.ServerProcess -or $Env.ServerProcess.HasExited) {
        return
    }

    $pid = $Env.ServerProcess.Id
    Write-TestLog -Env $Env -Message "Graceful stop of server PID=$pid."

    # Test processes must not survive a lane and occupy the next test port.
    & taskkill /PID $pid /T /F 2>&1 | Out-Null
    $exited = $Env.ServerProcess.WaitForExit($TimeoutSeconds * 1000)
    if (-not $exited) {
        Write-TestLog -Env $Env -Message "Server did not exit gracefully within ${TimeoutSeconds}s; forcing."
        $Env.ServerProcess | Stop-Process -Force -ErrorAction SilentlyContinue
        $Env.ServerProcess.WaitForExit(5000) | Out-Null
    }
}

function Stop-DpsServerForce {
    <#
        Hard kill: simulates a crash by calling Stop-Process -Force.
        This is the crash-point injection used by FT-003.
    #>
    param(
        [Parameter(Mandatory = $true)]
        [hashtable]$Env
    )

    if ($null -eq $Env.ServerProcess -or $Env.ServerProcess.HasExited) {
        Write-TestLog -Env $Env -Message "Server already exited; crash-point is a no-op."
        return
    }

    $pid = $Env.ServerProcess.Id
    Write-TestLog -Env $Env -Message "CRASH POINT: hard-killing server PID=$pid (Stop-Process -Force)."

    # Kill the entire process tree to ensure child processes (if any) are also terminated.
    & taskkill /PID $pid /T /F 2>&1 | Out-Null
    # Also call Stop-Process for the .NET Process object to update its state.
    try {
        $Env.ServerProcess.Kill()
    } catch {
        $Env.ServerProcess | Stop-Process -Force -ErrorAction SilentlyContinue
    }
    $Env.ServerProcess.WaitForExit(5000) | Out-Null
    Write-TestLog -Env $Env -Message "Server process killed. ExitCode=$($Env.ServerProcess.ExitCode)."
}

function Wait-ForServerExit {
    param(
        [Parameter(Mandatory = $true)]
        [hashtable]$Env,
        [int]$TimeoutSeconds = 30
    )
    if ($null -eq $Env.ServerProcess) { return $true }
    return $Env.ServerProcess.WaitForExit($TimeoutSeconds * 1000)
}

# ---------------------------------------------------------------------------
# HTTP probing
# ---------------------------------------------------------------------------

function Wait-ForServerReady {
    param(
        [Parameter(Mandatory = $true)]
        [hashtable]$Env,
        [int]$TimeoutSeconds = 60
    )

    $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
    $url = "$($Env.BaseUrl)/health/live"
    while ((Get-Date) -lt $deadline) {
        if ($null -ne $Env.ServerProcess -and $Env.ServerProcess.HasExited) {
            return $false
        }
        try {
            $response = Invoke-RestMethod -Uri $url -Method Get -TimeoutSec 3 -ErrorAction Stop
            Write-TestLog -Env $Env -Message "Health probe OK: $url"
            return $true
        } catch {
            Start-Sleep -Milliseconds 500
        }
    }
    return $false
}

function Get-Bootstrap {
    <#
        GET /api/v1/bootstrap - returns the BootstrapResponse with release IDs,
        server epoch, runtime state, and readiness flags.
    #>
    param(
        [Parameter(Mandatory = $true)]
        [hashtable]$Env
    )
    $url = "$($Env.BaseUrl)/api/v1/bootstrap"
    return (Invoke-RestMethod -Uri $url -Method Get -TimeoutSec 10 -ErrorAction Stop)
}

function Get-RuntimeSnapshot {
    <#
        GET /api/v1/runtime/snapshot - requires authentication.
    #>
    param(
        [Parameter(Mandatory = $true)]
        [hashtable]$Env
    )
    $url = "$($Env.BaseUrl)/api/v1/runtime/snapshot"
    $headers = Get-AuthHeaders -Env $Env
    return (Invoke-RestMethod -Uri $url -Method Get -Headers $headers -WebSession $Env.Session -TimeoutSec 10 -ErrorAction Stop)
}

function Get-HealthVersion {
    param(
        [Parameter(Mandatory = $true)]
        [hashtable]$Env
    )
    $url = "$($Env.BaseUrl)/health/version"
    return (Invoke-RestMethod -Uri $url -Method Get -TimeoutSec 10 -ErrorAction Stop)
}

function Get-HealthOperational {
    param(
        [Parameter(Mandatory = $true)]
        [hashtable]$Env
    )
    $url = "$($Env.BaseUrl)/health/operational"
    try {
        $response = Invoke-WebRequest -Uri $url -Method Get -TimeoutSec 10 -ErrorAction Stop -UseBasicParsing
        return @{
            Status = $response.StatusCode
            Body = $response.Content
        }
    } catch {
        $response = $_.Exception.Response
        if ($null -ne $response) {
            return @{ Status = [int]$response.StatusCode; Body = $response.StatusCode.ToString() }
        }
        throw
    }
}

# ---------------------------------------------------------------------------
# Authentication helpers
# ---------------------------------------------------------------------------

function Get-AntiforgeryToken {
    <#
        GET /api/v1/security/antiforgery - establishes a session cookie and
        returns the antiforgery request token.
    #>
    param(
        [Parameter(Mandatory = $true)]
        [hashtable]$Env
    )
    $url = "$($Env.BaseUrl)/api/v1/security/antiforgery"
    if ($null -eq $Env.Session) {
        $response = Invoke-RestMethod -Uri $url -Method Get -SessionVariable session `
            -TimeoutSec 10 -ErrorAction Stop
        $Env.Session = $session
    }
    else {
        $response = Invoke-RestMethod -Uri $url -Method Get -WebSession $Env.Session `
            -TimeoutSec 10 -ErrorAction Stop
    }
    $Env.AntiforgeryToken = $response.requestToken
    $Env.AntiforgeryHeaderName = $response.headerName
    Write-TestLog -Env $Env -Message "Antiforgery token acquired. Header=$($Env.AntiforgeryHeaderName)."
    return $response
}

function Get-AuthHeaders {
    param([hashtable]$Env)
    $headers = @{}
    if ($null -ne $Env.AntiforgeryToken -and $null -ne $Env.AntiforgeryHeaderName) {
        $headers[$Env.AntiforgeryHeaderName] = $Env.AntiforgeryToken
    }
    return $headers
}

function Invoke-DpsLogin {
    <#
        POST /api/v1/auth/login - authenticates and establishes the session cookie.
    #>
    param(
        [Parameter(Mandatory = $true)]
        [hashtable]$Env,
        [string]$UserName = $Env.AdminUserName,
        [string]$Password = $Env.TempPassword
    )
    if ($null -eq $Env.Session) {
        Get-AntiforgeryToken -Env $Env | Out-Null
    }
    $url = "$($Env.BaseUrl)/api/v1/auth/login"
    $body = @{
        userName = $UserName
        password = $Password
        rememberMe = $false
    } | ConvertTo-Json -Compress
    $headers = Get-AuthHeaders -Env $Env
    $headers['Content-Type'] = 'application/json'
    try {
        $response = Invoke-RestMethod -Uri $url -Method Post -Body $body -Headers $headers `
            -WebSession $Env.Session -TimeoutSec 10 -ErrorAction Stop
    }
    catch {
        $responseBody = ''
        if ($null -ne $_.Exception.Response) {
            try {
                $reader = New-Object System.IO.StreamReader($_.Exception.Response.GetResponseStream())
                $responseBody = $reader.ReadToEnd()
            }
            catch {}
        }
        throw "Login failed for '$UserName': $($_.Exception.Message) $responseBody"
    }
    Write-TestLog -Env $Env -Message "Login successful for '$UserName'. requiresPasswordChange=$($response.requiresPasswordChange)."
    return $response
}

function Invoke-DpsChangePassword {
    <#
        POST /api/v1/auth/change-password - satisfies the PasswordChanged policy
        after first login (admin created with RequiresPasswordChange=true).
    #>
    param(
        [Parameter(Mandatory = $true)]
        [hashtable]$Env,
        [string]$CurrentPassword = $Env.TempPassword,
        [string]$NewPassword = $Env.ChangedPassword
    )
    # Re-fetch antiforgery token to ensure it's fresh after login cookie change.
    Get-AntiforgeryToken -Env $Env | Out-Null
    $url = "$($Env.BaseUrl)/api/v1/auth/change-password"
    $body = @{
        currentPassword = $CurrentPassword
        newPassword = $NewPassword
    } | ConvertTo-Json -Compress
    $headers = Get-AuthHeaders -Env $Env
    $headers['Content-Type'] = 'application/json'
    # change-password returns 204 No Content on success.
    Invoke-RestMethod -Uri $url -Method Post -Body $body -Headers $headers `
        -WebSession $Env.Session -TimeoutSec 10 -ErrorAction Stop | Out-Null
    Write-TestLog -Env $Env -Message "Password changed successfully."

    # After password change, the session cookie is refreshed. Re-fetch antiforgery.
    Get-AntiforgeryToken -Env $Env | Out-Null
}

function Invoke-DpsUnlockWorkstation {
    <#
        POST /api/v1/auth/unlock - ensures the workstation is unlocked.
        Only needed if the session was locked.
    #>
    param(
        [Parameter(Mandatory = $true)]
        [hashtable]$Env,
        [string]$Password = $Env.ChangedPassword
    )
    Get-AntiforgeryToken -Env $Env | Out-Null
    $url = "$($Env.BaseUrl)/api/v1/auth/unlock"
    $body = @{
        password = $Password
    } | ConvertTo-Json -Compress
    $headers = Get-AuthHeaders -Env $Env
    $headers['Content-Type'] = 'application/json'
    try {
        Invoke-RestMethod -Uri $url -Method Post -Body $body -Headers $headers `
            -WebSession $Env.Session -TimeoutSec 10 -ErrorAction Stop | Out-Null
        Write-TestLog -Env $Env -Message "Workstation unlocked."
    } catch {
        # 409 Conflict means the workstation is already unlocked, which is fine.
        $status = $_.Exception.Response.StatusCode
        if ($null -ne $status -and [int]$status -eq 409) {
            Write-TestLog -Env $Env -Message "Workstation already unlocked (409)."
            return
        }
        throw
    }
    Get-AntiforgeryToken -Env $Env | Out-Null
}

function Initialize-DpsTestSession {
    <#
        Full authentication bootstrap: antiforgery -> login -> change password -> unlock.
        After this, the session can submit commands.
    #>
    param(
        [Parameter(Mandatory = $true)]
        [hashtable]$Env
    )
    Get-AntiforgeryToken -Env $Env | Out-Null
    $loginResponse = Invoke-DpsLogin -Env $Env
    if ($loginResponse.requiresPasswordChange) {
        Invoke-DpsChangePassword -Env $Env | Out-Null
    }
    Invoke-DpsUnlockWorkstation -Env $Env | Out-Null
    Write-TestLog -Env $Env -Message "Test session fully initialized."
}

# ---------------------------------------------------------------------------
# Command submission and status
# ---------------------------------------------------------------------------

function Submit-DpsCommand {
    <#
        POST /api/v1/commands/{commandType} - submits a command and returns
        the CommandAcceptedResponse (HTTP 202).
    #>
    param(
        [Parameter(Mandatory = $true)]
        [hashtable]$Env,
        [Parameter(Mandatory = $true)]
        [string]$CommandType,
        [Parameter(Mandatory = $true)]
        [guid]$CommandId,
        [string]$PayloadJson = '{}',
        [long]$ExpectedVersion,
        [string]$Reason = 'crash-point-test'
    )
    $url = "$($Env.BaseUrl)/api/v1/commands/$CommandType"
    $body = @{
        commandId = $CommandId.ToString('D')
        clientTimestamp = (Get-Date).ToString('O')
        payload = ($PayloadJson | ConvertFrom-Json)
    }
    if ($PSBoundParameters.ContainsKey('ExpectedVersion')) {
        $body['expectedVersion'] = $ExpectedVersion
    }
    if (-not [string]::IsNullOrWhiteSpace($Reason)) {
        $body['reason'] = $Reason
    }
    $bodyJson = $body | ConvertTo-Json -Compress -Depth 10
    $headers = Get-AuthHeaders -Env $Env
    $headers['Content-Type'] = 'application/json'
    $response = Invoke-RestMethod -Uri $url -Method Post -Body $bodyJson -Headers $headers `
        -WebSession $Env.Session -TimeoutSec 10 -ErrorAction Stop
    Write-TestLog -Env $Env -Message "Command submitted: type=$CommandType, id=$CommandId, state=$($response.currentState)."
    return $response
}

function Get-DpsCommandStatus {
    <#
        GET /api/v1/commands/{commandId} - returns the current command status.
    #>
    param(
        [Parameter(Mandatory = $true)]
        [hashtable]$Env,
        [Parameter(Mandatory = $true)]
        [guid]$CommandId
    )
    $url = "$($Env.BaseUrl)/api/v1/commands/$($CommandId.ToString('D'))"
    $headers = Get-AuthHeaders -Env $Env
    return (Invoke-RestMethod -Uri $url -Method Get -Headers $headers -WebSession $Env.Session -TimeoutSec 10 -ErrorAction Stop)
}

function Wait-ForCommandStatus {
    <#
        Polls the command status until it reaches the desired state or times out.
    #>
    param(
        [Parameter(Mandatory = $true)]
        [hashtable]$Env,
        [Parameter(Mandatory = $true)]
        [guid]$CommandId,
        [Parameter(Mandatory = $true)]
        [string[]]$TargetStates,
        [int]$TimeoutSeconds = 15,
        [int]$PollIntervalMs = 200
    )
    $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
    while ((Get-Date) -lt $deadline) {
        try {
            $status = Get-DpsCommandStatus -Env $Env -CommandId $CommandId
            if ($TargetStates -contains $status.state) {
                return $status
            }
        } catch {
            # Server may be restarting; retry.
        }
        Start-Sleep -Milliseconds $PollIntervalMs
    }
    return $null
}

# ---------------------------------------------------------------------------
# SQLite fault injection helpers
# ---------------------------------------------------------------------------

function Set-DatabaseReadOnly {
    <#
        Sets the read-only attribute on the SQLite database files using
        Windows attrib +r.  This causes SQLite to fail on write operations,
        simulating a read-only or disk-full condition.
    #>
    param(
        [Parameter(Mandatory = $true)]
        [hashtable]$Env
    )
    $dpsDb = Get-ProductionDatabasePath -DataRoot $Env.DataRoot
    $identityDb = Join-Path $Env.DataRoot 'identity.db'
    foreach ($path in @($dpsDb, $identityDb)) {
        if (Test-Path -LiteralPath $path -PathType Leaf) {
            & attrib +r $path 2>&1 | Out-Null
            Write-TestLog -Env $Env -Message "Set read-only: $path"
        }
    }
    # Also set the directory read-only to prevent WAL file creation.
    & attrib +r $Env.DataRoot 2>&1 | Out-Null
    Write-TestLog -Env $Env -Message "Set read-only: $($Env.DataRoot) (directory)"
}

function Set-DatabaseReadWrite {
    <#
        Removes the read-only attribute set by Set-DatabaseReadOnly.
    #>
    param(
        [Parameter(Mandatory = $true)]
        [hashtable]$Env
    )
    # Clear directory readonly first so we can modify files.
    & attrib -r $Env.DataRoot 2>&1 | Out-Null
    $dpsDb = Get-ProductionDatabasePath -DataRoot $Env.DataRoot
    $identityDb = Join-Path $Env.DataRoot 'identity.db'
    foreach ($path in @($dpsDb, $identityDb)) {
        if (Test-Path -LiteralPath $path -PathType Leaf) {
            & attrib -r $path 2>&1 | Out-Null
            Write-TestLog -Env $Env -Message "Cleared read-only: $path"
        }
    }
    # Also clear WAL and SHM files.
    foreach ($suffix in @('-wal', '-shm')) {
        foreach ($db in @($dpsDb, $identityDb)) {
            $sidecar = "$db$suffix"
            if (Test-Path -LiteralPath $sidecar -PathType Leaf) {
                & attrib -r $sidecar 2>&1 | Out-Null
            }
        }
    }
}

# ---------------------------------------------------------------------------
# Logging
# ---------------------------------------------------------------------------

function Write-TestLog {
    param(
        [hashtable]$Env,
        [string]$Message
    )
    $timestamp = (Get-Date).ToString('yyyy-MM-dd HH:mm:ss.fff')
    $line = "[$timestamp] $Message"
    Write-Host $line
    if ($null -ne $Env -and $null -ne $Env.RunRoot) {
        $logFile = Join-Path $Env.RunRoot 'test.log'
        [System.IO.File]::AppendAllText($logFile, $line + "`n")
    }
}

# ---------------------------------------------------------------------------
# JSON report generation
# ---------------------------------------------------------------------------

function New-TestReport {
    <#
        Creates a test report object with the required fields.
    #>
    param(
        [Parameter(Mandatory = $true)]
        [string]$FaultId,
        [Parameter(Mandatory = $true)]
        [string]$Status,
        [string]$Description = '',
        [array]$Evidence = @(),
        [string]$CrashPoint = ''
    )
    return [PSCustomObject]@{
        faultId = $FaultId
        status = $Status
        description = $Description
        crashPoint = $CrashPoint
        timestamp = (Get-Date).ToString('O')
        hostname = $env:COMPUTERNAME
        evidence = $Evidence
    }
}

function Add-Evidence {
    <#
        Adds an evidence entry to a report array.
    #>
    param(
        [Parameter(Mandatory = $true)]
        [AllowEmptyCollection()]
        [array]$Evidence,
        [Parameter(Mandatory = $true)]
        [string]$Description,
        $Value
    )
    $entry = [PSCustomObject]@{
        description = $Description
        value = if ($null -eq $Value) { $null } else { $Value.ToString() }
        capturedAt = (Get-Date).ToString('O')
    }
    $Evidence += $entry
    return ,$Evidence
}

function Write-TestReport {
    <#
        Writes the test report to a JSON file and prints it to stdout.
    #>
    param(
        [Parameter(Mandatory = $true)]
        [hashtable]$Env,
        [Parameter(Mandatory = $true)]
        [PSCustomObject]$Report
    )
    $stamp = (Get-Date -Format 'yyyyMMdd-HHmmss')
    $fileName = "$($Report.faultId)-$stamp.json"
    $filePath = Join-Path $Env.ReportsDir $fileName
    $json = $Report | ConvertTo-Json -Depth 10
    [System.IO.File]::WriteAllText($filePath, $json)
    Write-Host "`n=== TEST REPORT ==="
    Write-Host $json
    Write-Host "=== END REPORT ($filePath) ===`n"
    return $filePath
}

# ---------------------------------------------------------------------------
# Updater evidence inspection (for FT-008)
# ---------------------------------------------------------------------------

function Get-UpdaterEvidence {
    <#
        Collects auditable evidence from the data root after Updater initialize.
    #>
    param(
        [Parameter(Mandatory = $true)]
        [hashtable]$Env
    )
    $evidence = @()
    $dpsDb = Get-ProductionDatabasePath -DataRoot $Env.DataRoot
    $identityDb = Join-Path $Env.DataRoot 'identity.db'
    $schemaHistory = Join-Path $Env.DataRoot 'schema-history.json'

    if (Test-Path -LiteralPath $dpsDb -PathType Leaf) {
        $info = Get-Item -LiteralPath $dpsDb
        $evidence += [PSCustomObject]@{
            item = [System.IO.Path]::GetFileName($dpsDb)
            exists = $true
            sizeBytes = $info.Length
            lastModified = $info.LastWriteTime.ToString('O')
        }
    } else {
        $evidence += [PSCustomObject]@{
            item = [System.IO.Path]::GetFileName($dpsDb)
            exists = $false
            sizeBytes = 0
            lastModified = $null
        }
    }

    if (Test-Path -LiteralPath $identityDb -PathType Leaf) {
        $info = Get-Item -LiteralPath $identityDb
        $evidence += [PSCustomObject]@{
            item = 'identity.db'
            exists = $true
            sizeBytes = $info.Length
            lastModified = $info.LastWriteTime.ToString('O')
        }
    } else {
        $evidence += [PSCustomObject]@{
            item = 'identity.db'
            exists = $false
            sizeBytes = 0
            lastModified = $null
        }
    }

    # Check for lock file (should NOT exist when no process is running).
    $lockFile = Join-Path $Env.DataRoot '.dps-data-root.lock'
    $evidence += [PSCustomObject]@{
        item = '.dps-data-root.lock'
        exists = (Test-Path -LiteralPath $lockFile -PathType Leaf)
    }

    # List all files in the data root.
    $files = Get-ChildItem -LiteralPath $Env.DataRoot -File -ErrorAction SilentlyContinue |
        Select-Object -ExpandProperty Name
    $evidence += [PSCustomObject]@{
        item = 'data-root-contents'
        files = $files
    }

    return $evidence
}

# ---------------------------------------------------------------------------
# Export
# ---------------------------------------------------------------------------

Export-ModuleMember -Function @(
    'Resolve-DpsRepoRoot',
    'Get-DpsServerProjectPath',
    'Get-DpsUpdaterProjectPath',
    'Get-ProductionDatabasePath',
    'Assert-NativeSuccess',
    'New-TestEnvironment',
    'Remove-TestEnvironment',
    'Initialize-TestDataRoot',
    'Start-DpsServer',
    'Stop-DpsServer',
    'Stop-DpsServerForce',
    'Wait-ForServerExit',
    'Wait-ForServerReady',
    'Get-Bootstrap',
    'Get-RuntimeSnapshot',
    'Get-HealthVersion',
    'Get-HealthOperational',
    'Get-AntiforgeryToken',
    'Get-AuthHeaders',
    'Invoke-DpsLogin',
    'Invoke-DpsChangePassword',
    'Invoke-DpsUnlockWorkstation',
    'Initialize-DpsTestSession',
    'Submit-DpsCommand',
    'Get-DpsCommandStatus',
    'Wait-ForCommandStatus',
    'Set-DatabaseReadOnly',
    'Set-DatabaseReadWrite',
    'Write-TestLog',
    'New-TestReport',
    'Add-Evidence',
    'Write-TestReport',
    'Get-UpdaterEvidence'
) -Variable @(
    'CrashPoints',
    'DefaultAdminUserName',
    'DefaultAdminDisplayName',
    'DefaultTempPassword',
    'DefaultChangedPassword'
)
