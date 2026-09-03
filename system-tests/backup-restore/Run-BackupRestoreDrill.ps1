<#
.SYNOPSIS
    DPS 双库 Backup/Restore 演练脚本。

.DESCRIPTION
    执行一次完整的 Backup/Restore 演练：
    1. 启动 Server（确保数据库已迁移且 WAL 就绪）。
    2. 在线备份（SQLite VACUUM INTO）。
    3. 生成 Backup Manifest（双库 SHA256 + SchemaVersion）。
    4. 篡改检测：再次生成 Manifest，比对 SHA256 一致性。
    5. 停机 Restore：用 Backup 文件覆盖 live 数据库。
    6. 校验：integrity/schema、Outbox/未完成命令、ReleaseId/Schema 兼容性、ServiceReady/OperationalReady。
    7. 输出 JSON 报告。

    兼容 Windows PowerShell 5.1 与 PowerShell 7+。所有 native command 退出码均显式检查。

.PARAMETER ServerRoot
    Server 部署根目录，包含 DPS.Server.dll、appsettings.json、dotnet.exe 可访问的运行时。
    默认 backend/src/Domec.DPS.Server/bin/Debug/net10.0。

.PARAMETER DataRoot
    数据根目录，包含 production.db（或兼容的 dps.db）、identity.db。默认与 ServerRoot 相同。
    演练会在此目录下创建 backup-restore-drill/<timestamp> 子目录。

.PARAMETER ReleaseId
    预期 ReleaseId，与 appsettings.json Release:ServerReleaseId 必须一致。
    默认从 appsettings.json 读取。

.PARAMETER ServerUrl
    Server 健康/状态端点 URL。默认 http://localhost:5099/health。

.PARAMETER ServerStartupTimeoutSeconds
    Server 启动等待超时（秒）。默认 60。

.PARAMETER DotNetPath
    dotnet.exe 完整路径。若未指定，使用 PATH 中的 dotnet。

.PARAMETER SkipServerStart
    跳过启动 Server（适用于已运行的实例）。默认 $false。

.EXAMPLE
    .\Run-BackupRestoreDrill.ps1 -ServerRoot D:\DPS\deploy\server -DataRoot D:\DPS\data -ReleaseId 0.1.0-dev

.NOTES
    该脚本仅作为开发/演练证据；生产环境 Restore 必须在受控停机窗口、由具名 Operator 执行。
#>

[CmdletBinding()]
param(
    [Parameter(Mandatory = $false)]
    [string]$ServerRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..\backend\src\Domec.DPS.Server\bin\Debug\net10.0' -ErrorAction SilentlyContinue) -ErrorAction SilentlyContinue).Path,

    [Parameter(Mandatory = $false)]
    [string]$DataRoot,

    [Parameter(Mandatory = $false)]
    [string]$ReleaseId,

    [Parameter(Mandatory = $false)]
    [string]$ServerUrl = 'http://localhost:5099/health',

    [Parameter(Mandatory = $false)]
    [int]$ServerStartupTimeoutSeconds = 60,

    [Parameter(Mandatory = $false)]
    [string]$DotNetPath = 'dotnet',

    [Parameter(Mandatory = $false)]
    [switch]$SkipServerStart
)

# PowerShell 5.1 兼容：在 $ErrorActionPreference 中保留 Stop，但显式 try/catch native command
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

# 兼容 PS 5.1：没有 $PSScriptRoot 时使用 $MyInvocation
if (-not $PSScriptRoot) {
    $PSScriptRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
}

# ====== 工具函数 ======

function Write-Log {
    param(
        [Parameter(Mandatory = $true)]
        [string]$Message,
        [ValidateSet('INFO', 'WARN', 'ERROR', 'STEP')]
        [string]$Level = 'INFO'
    )
    $stamp = (Get-Date).ToString('yyyy-MM-ddTHH:mm:ss.fffZ')
    $line = "[$stamp] [$Level] $Message"
    switch ($Level) {
        'ERROR' { Write-Host $line -ForegroundColor Red }
        'WARN'  { Write-Host $line -ForegroundColor Yellow }
        'STEP'  { Write-Host $line -ForegroundColor Cyan }
        default { Write-Host $line -ForegroundColor Gray }
    }
}

function Invoke-NativeCommand {
    <#
        显式检查每个 native command 退出码。
        PS 5.1 不支持 $PSNativeCommandUseErrorActionPreference，故手动检查 $LASTEXITCODE。
    #>
    param(
        [Parameter(Mandatory = $true)]
        [scriptblock]$ScriptBlock,
        [Parameter(Mandatory = $true)]
        [string]$Description
    )
    Write-Log "Execute: $Description"
    & $ScriptBlock
    if ($LASTEXITCODE -ne 0) {
        $msg = "Command failed (exit $LASTEXITCODE): $Description"
        Write-Log $msg -Level ERROR
        throw $msg
    }
}

function Get-FileSha256 {
    param([Parameter(Mandatory = $true)][string]$Path)
    if (-not (Test-Path -LiteralPath $Path)) {
        throw "File not found: $Path"
    }
    # PS 5.1 使用 Get-FileHash -Algorithm SHA256（兼容）
    $hash = Get-FileHash -LiteralPath $Path -Algorithm SHA256
    return $hash.Hash.ToLowerInvariant()
}

function Invoke-SqliteScalar {
    <#
        通过 dotnet sqlite-cli 或 ADO.NET 读取 scalar。本脚本不假设 sqlite3.exe 可用，
        改用内置的 .NET Microsoft.Data.Sqlite 通过临时 C# 代码读取。
        但为保证脚本自包含，这里使用一个最小 .NET console 调用——通过 dotnet-script 不可假设。
        实际做法：通过 dotnet run 执行一个临时 csx 不通用，所以使用 sqlite3.exe（如可用）+ fallback。
    #>
    param(
        [Parameter(Mandatory = $true)][string]$DbPath,
        [Parameter(Mandatory = $true)][string]$Query
    )

    $sqlite3 = Get-Command sqlite3 -ErrorAction SilentlyContinue
    if ($sqlite3) {
        $output = & $sqlite3.Source $DbPath $Query
        if ($LASTEXITCODE -ne 0) {
            throw "sqlite3 query failed (exit $LASTEXITCODE): $Query on $DbPath"
        }
        return ($output | Out-String).Trim()
    }

    # 无 sqlite3.exe 时，使用 .NET 内联。这里依赖 dotnet 的 Microsoft.Data.Sqlite 通过 dotnet-script，
    # 但为避免额外依赖，调用方（Run-Drill）改用 BackupManifestGenerator 服务输出 Manifest，
    # 不在此函数中执行。
    throw "sqlite3.exe not found in PATH; SchemaVersion 读取请使用 -DrillMode GenerateManifestViaServer。"
}

function Read-AppSetting {
    param(
        [Parameter(Mandatory = $true)][string]$JsonPath,
        [Parameter(Mandatory = $true)][string]$Section
    )
    if (-not (Test-Path -LiteralPath $JsonPath)) {
        throw "appsettings.json not found at: $JsonPath"
    }
    $json = Get-Content -LiteralPath $JsonPath -Raw | ConvertFrom-Json
    $parts = $Section -split ':'
    $current = $json
    foreach ($part in $parts) {
        if ($null -eq $current.$part) {
            return $null
        }
        $current = $current.$part
    }
    return $current
}

function Wait-ServerReady {
    param(
        [Parameter(Mandatory = $true)][string]$Url,
        [Parameter(Mandatory = $true)][int]$TimeoutSeconds
    )
    $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
    while ((Get-Date) -lt $deadline) {
        try {
            $response = Invoke-WebRequest -Uri $Url -UseBasicParsing -TimeoutSec 5 -ErrorAction Stop
            if ($response.StatusCode -eq 200) {
                return $true
            }
        } catch {
            # 仍启动中
        }
        Start-Sleep -Seconds 1
    }
    return $false
}

function Stop-ServerProcess {
    param([Parameter(Mandatory = $true)][System.Diagnostics.Process]$Process)
    if (-not $Process.HasExited) {
        Write-Log "Stopping server process (PID=$($Process.Id))..."
        # 优雅停止：先 ctrl-c 不可靠，直接 kill tree
        try {
            $Process.Kill($true)
            $Process.WaitForExit(10000) | Out-Null
        } catch {
            Write-Log "Force kill failed: $_" -Level WARN
        }
    }
}

# ====== 主流程 ======

Write-Log "DPS Backup/Restore Drill starting." -Level STEP
Write-Log "PowerShell version: $($PSVersionTable.PSVersion.ToString())"
Write-Log "ServerRoot: $ServerRoot"
Write-Log "DataRoot:   $DataRoot"
Write-Log "ReleaseId:  $ReleaseId"

if (-not $ServerRoot -or -not (Test-Path -LiteralPath $ServerRoot)) {
    throw "ServerRoot 不存在或未指定: $ServerRoot"
}

if (-not $DataRoot) {
    $DataRoot = $ServerRoot
}

if (-not (Test-Path -LiteralPath $DataRoot)) {
    New-Item -ItemType Directory -Path $DataRoot -Force | Out-Null
    Write-Log "Created DataRoot: $DataRoot"
}

# 读取 appsettings.json
$appSettingsPath = Join-Path $ServerRoot 'appsettings.json'
$configuredDpsPath = Read-AppSetting -JsonPath $appSettingsPath -Section 'Persistence:Dps:DatabasePath'
$configuredIdentityPath = Read-AppSetting -JsonPath $appSettingsPath -Section 'Persistence:Identity:DatabasePath'
$configuredReleaseId = Read-AppSetting -JsonPath $appSettingsPath -Section 'Release:ServerReleaseId'

if (-not $ReleaseId) {
    $ReleaseId = $configuredReleaseId
    Write-Log "ReleaseId 从 appsettings.json 读取: $ReleaseId"
}

if (-not $ReleaseId) {
    throw "无法确定 ReleaseId。请通过 -ReleaseId 参数或 appsettings.json Release:ServerReleaseId 提供。"
}

$dpsDbPath = Join-Path $DataRoot $configuredDpsPath
$identityDbPath = Join-Path $DataRoot $configuredIdentityPath
$productionDbFileName = [System.IO.Path]::GetFileName($dpsDbPath)

Write-Log "DpsDb path:      $dpsDbPath"
Write-Log "IdentityDb path: $identityDbPath"

# 演练工作目录
$drillStamp = (Get-Date).ToString('yyyyMMddTHHmmssZ')
$drillRoot = Join-Path $DataRoot "backup-restore-drill\$drillStamp"
New-Item -ItemType Directory -Path $drillRoot -Force | Out-Null
Write-Log "Drill workspace: $drillRoot"

# 报告对象
$report = [ordered]@{
    drillId              = $drillStamp
    startedAtUtc         = (Get-Date).ToUniversalTime().ToString('O')
    powerShellVersion    = $PSVersionTable.PSVersion.ToString()
    serverRoot           = $ServerRoot
    dataRoot             = $DataRoot
    releaseId            = $ReleaseId
    steps                = @()
    tamperDetection      = $null
    restoreValidation    = $null
    overallResult        = $null
}

function Add-ReportStep {
    param(
        [Parameter(Mandatory = $true)][string]$Name,
        [Parameter(Mandatory = $true)][string]$Status,
        [string]$Detail,
        [hashtable]$Data
    )
    $step = [ordered]@{
        name      = $Name
        status    = $Status
        detail    = $Detail
        data      = $Data
        timestamp = (Get-Date).ToUniversalTime().ToString('O')
    }
    $report.steps += [pscustomobject]$step
}

# ====== Step 1: 启动 Server ======
$serverProcess = $null
if (-not $SkipServerStart) {
    Write-Log "STEP 1: 启动 Server，确保数据库迁移完成。" -Level STEP
    $serverDll = Join-Path $ServerRoot 'Domec.DPS.Server.dll'
    if (-not (Test-Path -LiteralPath $serverDll)) {
        throw "Server DLL not found: $serverDll"
    }

    $startInfo = New-Object System.Diagnostics.ProcessStartInfo
    $startInfo.FileName = $DotNetPath
    $startInfo.Arguments = "`"$serverDll`""
    $startInfo.WorkingDirectory = $ServerRoot
    $startInfo.UseShellExecute = $false
    $startInfo.RedirectStandardOutput = $true
    $startInfo.RedirectStandardError = $true
    $startInfo.CreateNoWindow = $true

    $serverProcess = New-Object System.Diagnostics.Process
    $serverProcess.StartInfo = $startInfo

    $stdoutLog = Join-Path $drillRoot 'server-stdout.log'
    $stderrLog = Join-Path $drillRoot 'server-stderr.log'

    $outAction = {
        if ($EventArgs.Data) {
            Add-Content -LiteralPath $Event.MessageData -Value $EventArgs.Data
        }
    }
    Register-ObjectEvent -InputObject $serverProcess -EventName 'OutputDataReceived' -Action $outAction -MessageData $stdoutLog | Out-Null
    Register-ObjectEvent -InputObject $serverProcess -EventName 'ErrorDataReceived' -Action $outAction -MessageData $stderrLog | Out-Null

    [void]$serverProcess.Start()
    $serverProcess.BeginOutputReadLine()
    $serverProcess.BeginErrorReadLine()
    Write-Log "Server process started (PID=$($serverProcess.Id))."

    $ready = Wait-ServerReady -Url $ServerUrl -TimeoutSeconds $ServerStartupTimeoutSeconds
    if (-not $ready) {
        Stop-ServerProcess -Process $serverProcess
        throw "Server 在 ${ServerStartupTimeoutSeconds}s 内未就绪。请查看 $stdoutLog 与 $stderrLog。"
    }
    Add-ReportStep -Name 'StartServer' -Status 'Pass' -Detail "Server ready at $ServerUrl."
} else {
    Write-Log "STEP 1: 跳过 Server 启动（-SkipServerStart）。" -Level STEP
    Add-ReportStep -Name 'StartServer' -Status 'Skipped' -Detail "SkipServerStart=true."
}

# ====== Step 2: 在线备份 VACUUM INTO ======
try {
    Write-Log "STEP 2: 在线备份（SQLite VACUUM INTO）。" -Level STEP

    $backupDir = Join-Path $drillRoot 'backup'
    New-Item -ItemType Directory -Path $backupDir -Force | Out-Null
    $dpsBackupPath = Join-Path $backupDir $productionDbFileName
    $identityBackupPath = Join-Path $backupDir 'identity.db'

    # 使用 sqlite3.exe 执行 VACUUM INTO；如无 sqlite3，可调用 server-side endpoint 备份。
    $sqlite3 = Get-Command sqlite3 -ErrorAction SilentlyContinue
    if (-not $sqlite3) {
        throw "sqlite3.exe 未找到。VACUUM INTO 需要 sqlite3.exe（>= 3.27）。请将其加入 PATH。"
    }

    if (-not (Test-Path -LiteralPath $dpsDbPath)) {
        throw "生产数据库不存在: $dpsDbPath"
    }
    if (-not (Test-Path -LiteralPath $identityDbPath)) {
        throw "identity.db 不存在: $identityDbPath"
    }

    Invoke-NativeCommand -Description "VACUUM INTO production database -> $dpsBackupPath" -ScriptBlock {
        & $sqlite3.Source $dpsDbPath "VACUUM INTO '$dpsBackupPath';"
    }
    Invoke-NativeCommand -Description "VACUUM INTO identity.db -> $identityBackupPath" -ScriptBlock {
        & $sqlite3.Source $identityDbPath "VACUUM INTO '$identityBackupPath';"
    }

    Add-ReportStep -Name 'BackupVacuumInto' -Status 'Pass' -Detail "VACUUM INTO 完成。" -Data @{
        dpsDbBackup      = $dpsBackupPath
        identityDbBackup = $identityBackupPath
    }
} catch {
    Add-ReportStep -Name 'BackupVacuumInto' -Status 'Fail' -Detail $_.Exception.Message
    if ($serverProcess) { Stop-ServerProcess -Process $serverProcess }
    throw
}

# ====== Step 3: 生成 Backup Manifest ======
try {
    Write-Log "STEP 3: 生成 Backup Manifest（双库 SHA256 + SchemaVersion）。" -Level STEP

    $dpsBackupSha = Get-FileSha256 -Path $dpsBackupPath
    $identityBackupSha = Get-FileSha256 -Path $identityBackupPath

    $dpsSchemaVersion = Invoke-SqliteScalar -DbPath $dpsBackupPath -Query "SELECT version FROM schema_history ORDER BY version DESC LIMIT 1;"
    $identitySchemaVersion = Invoke-SqliteScalar -DbPath $identityBackupPath -Query "SELECT MigrationId FROM __EFMigrationsHistory ORDER BY MigrationId DESC LIMIT 1;"

    $manifest = [ordered]@{
        releaseId                = $ReleaseId
        backupEpoch              = (Get-Date).ToUniversalTime().ToString('O')
        dpsDbSchemaVersion       = $dpsSchemaVersion
        dpsDbSha256              = $dpsBackupSha
        identityDbSchemaVersion  = $identitySchemaVersion
        identityDbSha256         = $identityBackupSha
        configurationVersion     = 'TODO_SITE_CONFIRMATION'
        configurationSha256      = ''
        createdAtUtc             = (Get-Date).ToUniversalTime().ToString('O')
        createdBy                = "drill-script:$env:USERNAME"
        backupMethod             = 'VACUUM INTO'
    }

    $manifestPath = Join-Path $drillRoot 'backup-manifest.json'
    $manifest | ConvertTo-Json -Depth 5 | Out-File -LiteralPath $manifestPath -Encoding utf8
    Write-Log "Manifest written to: $manifestPath"

    Add-ReportStep -Name 'GenerateManifest' -Status 'Pass' -Detail "Manifest 生成完成。" -Data $manifest
} catch {
    Add-ReportStep -Name 'GenerateManifest' -Status 'Fail' -Detail $_.Exception.Message
    if ($serverProcess) { Stop-ServerProcess -Process $serverProcess }
    throw
}

# ====== Step 4: 篡改检测——重算 SHA256，比对一致性 ======
try {
    Write-Log "STEP 4: 篡改检测——重算 SHA256 并与第一次 Manifest 比对。" -Level STEP

    $dpsSha2 = Get-FileSha256 -Path $dpsBackupPath
    $identitySha2 = Get-FileSha256 -Path $identityBackupPath

    $tamper = [ordered]@{
        dpsSha256Before      = $dpsBackupSha
        dpsSha256After       = $dpsSha2
        dpsTampered          = ($dpsSha2 -ne $dpsBackupSha)
        identitySha256Before = $identityBackupSha
        identitySha256After  = $identitySha2
        identityTampered     = ($identitySha2 -ne $identityBackupSha)
    }

    if ($tamper.dpsTampered -or $tamper.identityTampered) {
        Add-ReportStep -Name 'TamperDetection' -Status 'Fail' -Detail "Backup 文件 SHA256 在两次读取间发生变化。" -Data $tamper
        $report.tamperDetection = [pscustomobject]$tamper
        if ($serverProcess) { Stop-ServerProcess -Process $serverProcess }
        throw "Backup 文件被篡改或并发修改。"
    }

    Add-ReportStep -Name 'TamperDetection' -Status 'Pass' -Detail "SHA256 两次读取一致。" -Data $tamper
    $report.tamperDetection = [pscustomobject]$tamper
} catch {
    if ($report.steps | Where-Object { $_.name -eq 'TamperDetection' -and $_.status -ne 'Fail' }) {
        Add-ReportStep -Name 'TamperDetection' -Status 'Fail' -Detail $_.Exception.Message
    }
    if ($serverProcess) { Stop-ServerProcess -Process $serverProcess }
    throw
}

# ====== Step 5: 停机 Restore ======
try {
    Write-Log "STEP 5: 停机 Server，用 Backup 文件覆盖 live 数据库。" -Level STEP

    if ($serverProcess) {
        Stop-ServerProcess -Process $serverProcess
        Start-Sleep -Seconds 2
        Add-ReportStep -Name 'StopServer' -Status 'Pass' -Detail "Server process stopped."
    }

    # 备份 live 文件到 pre-restore 目录，便于回滚
    $preRestoreDir = Join-Path $drillRoot 'pre-restore'
    New-Item -ItemType Directory -Path $preRestoreDir -Force | Out-Null
    Copy-Item -LiteralPath $dpsDbPath -Destination (Join-Path $preRestoreDir $productionDbFileName) -Force
    Copy-Item -LiteralPath $identityDbPath -Destination (Join-Path $preRestoreDir 'identity.db') -Force

    # 同时清理 WAL/SHM（VACUUM INTO 产物不包含 WAL，覆盖后旧 WAL 会被 SQLite 重建）
    foreach ($db in @($dpsDbPath, $identityDbPath)) {
        foreach ($suffix in @('-wal', '-shm', '-journal')) {
            $sidecar = "$db$suffix"
            if (Test-Path -LiteralPath $sidecar) {
                Remove-Item -LiteralPath $sidecar -Force
                Write-Log "Removed sidecar: $sidecar"
            }
        }
    }

    Copy-Item -LiteralPath $dpsBackupPath -Destination $dpsDbPath -Force
    Copy-Item -LiteralPath $identityBackupPath -Destination $identityDbPath -Force
    Write-Log "Restore 完成: backup 文件已覆盖 live 数据库。"

    Add-ReportStep -Name 'RestoreOverwrite' -Status 'Pass' -Detail "Backup 文件覆盖 live 数据库。" -Data @{
        restoredDpsDb      = $dpsDbPath
        restoredIdentityDb = $identityDbPath
    }
} catch {
    Add-ReportStep -Name 'RestoreOverwrite' -Status 'Fail' -Detail $_.Exception.Message
    throw
}

# ====== Step 6: 校验 ======
try {
    Write-Log "STEP 6: Restore 后校验（6 项 + ServiceReady/OperationalReady）。" -Level STEP

    $validation = [ordered]@{
        checks = @()
    }

    # 6.1 双库 integrity/schema
    $dpsIntegrity = Invoke-SqliteScalar -DbPath $dpsDbPath -Query 'PRAGMA integrity_check;'
    $identityIntegrity = Invoke-SqliteScalar -DbPath $identityDbPath -Query 'PRAGMA integrity_check;'
    $dpsJournal = Invoke-SqliteScalar -DbPath $dpsDbPath -Query 'PRAGMA journal_mode;'
    $identityJournal = Invoke-SqliteScalar -DbPath $identityDbPath -Query 'PRAGMA journal_mode;'

    $dpsIntegrityPass = ($dpsIntegrity -eq 'ok') -and ($dpsJournal -eq 'wal')
    $identityIntegrityPass = ($identityIntegrity -eq 'ok') -and ($identityJournal -eq 'wal')

    $validation.checks += [pscustomobject]@{
        name   = 'DpsIntegrity'
        status = if ($dpsIntegrityPass) { 'Pass' } else { 'Fail' }
        detail = "integrity_check=$dpsIntegrity; journal_mode=$dpsJournal."
    }
    $validation.checks += [pscustomobject]@{
        name   = 'IdentityIntegrity'
        status = if ($identityIntegrityPass) { 'Pass' } else { 'Fail' }
        detail = "integrity_check=$identityIntegrity; journal_mode=$identityJournal."
    }

    # 6.2 Identity Data Protection/Session 一致性（只校验 sessions 表存在性）
    $sessionsCount = Invoke-SqliteScalar -DbPath $identityDbPath -Query "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='sessions';"
    if ($sessionsCount -eq '1') {
        $sessionRowCount = Invoke-SqliteScalar -DbPath $identityDbPath -Query 'SELECT COUNT(*) FROM sessions;'
        $validation.checks += [pscustomobject]@{
            name   = 'IdentityDataProtectionConsistency'
            status = 'Pass'
            detail = "sessions table present; $sessionRowCount row(s)."
        }
    } else {
        $validation.checks += [pscustomobject]@{
            name   = 'IdentityDataProtectionConsistency'
            status = 'Warning'
            detail = 'sessions table not present; Identity DB may be in initial state.'
        }
    }

    # 6.3 未完成业务事务、Inbox/Outbox
    $crExists = Invoke-SqliteScalar -DbPath $dpsDbPath -Query "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='command_records';"
    $obExists = Invoke-SqliteScalar -DbPath $dpsDbPath -Query "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='outbox_events';"
    if ($crExists -eq '1' -and $obExists -eq '1') {
        $unfinished = Invoke-SqliteScalar -DbPath $dpsDbPath -Query "SELECT COUNT(*) FROM command_records WHERE status IN ('Validating','Accepted','Executing');"
        $unpublished = Invoke-SqliteScalar -DbPath $dpsDbPath -Query 'SELECT COUNT(*) FROM outbox_events WHERE published_at IS NULL;'
        if ([int64]$unfinished -eq 0 -and [int64]$unpublished -eq 0) {
            $validation.checks += [pscustomobject]@{
                name   = 'UnfinishedBusinessAndOutbox'
                status = 'Pass'
                detail = 'No unfinished business transactions; Outbox fully published.'
            }
        } else {
            $validation.checks += [pscustomobject]@{
                name   = 'UnfinishedBusinessAndOutbox'
                status = 'Warning'
                detail = "$unfinished unfinished command(s), $unpublished unpublished outbox event(s); Recovery needed."
            }
        }
    } else {
        $validation.checks += [pscustomobject]@{
            name   = 'UnfinishedBusinessAndOutbox'
            status = 'Warning'
            detail = 'command_records 或 outbox_events 表不存在；可能迁移未完成。'
        }
    }

    # 6.4 PLC/设备权威状态——保留 TODO_SITE_CONFIRMATION
    $validation.checks += [pscustomobject]@{
        name   = 'PlcDeviceAuthoritativeState'
        status = 'Warning'
        detail = 'TODO_SITE_CONFIRMATION: PLC/设备权威状态校验需要现场设备证据（HIL/FAT/SAT + 签署 ICD）。'
    }

    # 6.5 ReleaseId/Schema 兼容性
    $actualDpsSchema = Invoke-SqliteScalar -DbPath $dpsDbPath -Query 'SELECT version FROM schema_history ORDER BY version DESC LIMIT 1;'
    $actualIdentitySchema = Invoke-SqliteScalar -DbPath $identityDbPath -Query 'SELECT MigrationId FROM __EFMigrationsHistory ORDER BY MigrationId DESC LIMIT 1;'

    $releaseIdMatch = (-not $ReleaseId) -or ($ReleaseId -eq $configuredReleaseId)
    $schemaMatch = (-not $dpsSchemaVersion -or $actualDpsSchema -eq $dpsSchemaVersion) -and `
                   (-not $identitySchemaVersion -or $actualIdentitySchema -eq $identitySchemaVersion)

    $validation.checks += [pscustomobject]@{
        name   = 'ReleaseIdCompatibility'
        status = if ($releaseIdMatch) { 'Pass' } else { 'Fail' }
        detail = "configured=$configuredReleaseId, requested=$ReleaseId."
    }
    $validation.checks += [pscustomobject]@{
        name   = 'SchemaCompatibility'
        status = if ($schemaMatch) { 'Pass' } else { 'Fail' }
        detail = "production database expected=$dpsSchemaVersion, actual=$actualDpsSchema; " +
                 "identity.db expected=$identitySchemaVersion, actual=$actualIdentitySchema."
    }

    # 6.6 ServiceReady / OperationalReady 重新计算
    $requiredForService = @('DpsIntegrity', 'IdentityIntegrity', 'ReleaseIdCompatibility', 'SchemaCompatibility')
    $serviceReady = ($validation.checks | Where-Object { $_.name -in $requiredForService -and $_.status -eq 'Fail' }).Count -eq 0
    $operationalReady = ($validation.checks | Where-Object { $_.status -ne 'Pass' }).Count -eq 0

    $validation.checks += [pscustomobject]@{
        name   = 'ServiceReadyRecompute'
        status = if ($serviceReady) { 'Pass' } else { 'Fail' }
        detail = "ServiceReady=$serviceReady."
    }
    $validation.checks += [pscustomobject]@{
        name   = 'OperationalReadyRecompute'
        status = if ($operationalReady) { 'Pass' } elseif ($serviceReady) { 'Warning' } else { 'Fail' }
        detail = if ($operationalReady) {
            'OperationalReady=true.'
        } else {
            'OperationalReady=false; PLC/device or other post-Restore reconciliation remains pending.'
        }
    }

    $validation.serviceReady = $serviceReady
    $validation.operationalReady = $operationalReady

    $report.restoreValidation = [pscustomobject]$validation
    Add-ReportStep -Name 'RestoreValidation' -Status $(if ($serviceReady) { 'Pass' } else { 'Fail' }) -Detail "ServiceReady=$serviceReady; OperationalReady=$operationalReady."
} catch {
    Add-ReportStep -Name 'RestoreValidation' -Status 'Fail' -Detail $_.Exception.Message
    throw
}

# ====== Step 7: 输出报告 ======
$report.endedAtUtc = (Get-Date).ToUniversalTime().ToString('O')
$failedSteps = @($report.steps | Where-Object { $_.status -eq 'Fail' })
if ($failedSteps.Count -eq 0 -and $report.restoreValidation.operationalReady) {
    $report.overallResult = 'Pass'
} elseif ($failedSteps.Count -eq 0 -and $report.restoreValidation.serviceReady) {
    $report.overallResult = 'BlockedTbc'
} else {
    $report.overallResult = 'Fail'
}

$reportPath = Join-Path $drillRoot 'drill-report.json'
$report | ConvertTo-Json -Depth 8 | Out-File -LiteralPath $reportPath -Encoding utf8

Write-Log "Drill report written to: $reportPath" -Level STEP
Write-Log "Overall result: $($report.overallResult)" -Level STEP

if ($report.overallResult -eq 'BlockedTbc') {
    Write-Log "Drill software Restore PASSED, but OperationalReady remains blocked pending PLC/device reconciliation. 查看 $reportPath。" -Level WARN
    exit 3
}

if ($report.overallResult -ne 'Pass') {
    Write-Log "Drill FAILED. 查看 $reportPath。" -Level ERROR
    exit 2
}

Write-Log "Drill PASSED." -Level STEP
exit 0
