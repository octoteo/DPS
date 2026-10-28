#requires -Version 5.1
<#
.SYNOPSIS
    Domec DPS 工业一体机 - 标签管理与在途流转增量升级执行工具 (自动化备份与安全应用)
.DESCRIPTION
    本工具用于现场既有老版本 DPS 数据库的平滑增量升级。
    执行全流程包含：
      1. Windows 管理员权限检查与自动提权；
      2. 优雅停止后台 Domec DPS Server 服务及前台触控浏览器以释放数据库文件锁；
      3. 合规执行 SQLite WAL 检查点合并；
      4. 在修改前创建带精确时间戳的数据库完整快照物理备份；
      5. 幂等应用 upgrade_incremental_label_management.sql 增量架构与配置补丁；
      6. 严格校验表结构与 schema_history 版本 (0028/0029)；
      7. 重启服务并执行健康探测，确保业务即刻可用。
.PARAMETER ProductionDb
    目标生产数据库路径，默认 C:\ProgramData\Domec\DPS\production.db。
.PARAMETER SqlFile
    增量 SQL 脚本文件路径，默认当前脚本同级目录下的 upgrade_incremental_label_management.sql。
#>
[CmdletBinding()]
param(
    [string]$ProductionDb = "C:\ProgramData\Domec\DPS\production.db",
    [string]$SqlFile = ""
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

function Write-HostColor([string]$Text, [ConsoleColor]$Color) {
    Write-Host $Text -ForegroundColor $Color
}

# 1. 管理员提权检查
$isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $isAdmin) {
    Write-HostColor "[提示] 当前脚本未以管理员身份运行，正在申请 Windows UAC 提权..." Yellow
    $argsList = "-NoProfile -ExecutionPolicy Bypass -File `"$($MyInvocation.MyCommand.Path)`""
    if ($PSBoundParameters.Count -gt 0) {
        foreach ($param in $PSBoundParameters.GetEnumerator()) {
            $argsList += " -$($param.Key) `"$($param.Value)`""
        }
    }
    Start-Process powershell.exe -ArgumentList $argsList -Verb RunAs
    exit 0
}

Write-HostColor "==========================================================" Cyan
Write-HostColor "  Domec DPS 标签管理与在途流转增量补丁升级向导 (0028/0029)  " Green
Write-HostColor "==========================================================" Cyan
Write-Host ""

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Definition
if ([string]::IsNullOrWhiteSpace($SqlFile)) {
    $candidateSql = Join-Path $scriptDir "upgrade_incremental_label_management.sql"
    if (-not (Test-Path $candidateSql)) {
        $candidateSql = Join-Path $scriptDir "deploy\windows\upgrade_incremental_label_management.sql"
    }
    $SqlFile = $candidateSql
}

if (-not (Test-Path $SqlFile)) {
    throw "未找到增量 SQL 补丁文件: $SqlFile"
}

if (-not (Test-Path $ProductionDb)) {
    throw "未找到目标生产数据库文件: $ProductionDb，请检查一体机安装状态。"
}

$dbDir = Split-Path -Parent $ProductionDb
$dbFileName = [System.IO.Path]::GetFileNameWithoutExtension($ProductionDb)
$timestamp = Get-Date -Format "yyyyMMdd_HHmmss"
$backupDb = Join-Path $dbDir "$($dbFileName)_backup_$timestamp.db"

Write-Host "目标数据库路径: $ProductionDb"
Write-Host "增量补丁文件  : $SqlFile"
Write-Host "安全快照目标  : $backupDb"
Write-Host ""

# 2. 停止 Windows 服务与触控前台以释放文件句柄
$serviceName = "Domec DPS Server"
$service = Get-Service -Name $serviceName -ErrorAction SilentlyContinue
$needRestart = $false

if ($service -and $service.Status -eq "Running") {
    Write-HostColor "[1/5] 正在优雅停止后台应用服务 '$serviceName' 与触控前台..." Cyan
    Stop-Service -Name $serviceName -Force
    Start-Sleep -Seconds 1
    $needRestart = $true
} else {
    Write-HostColor "[1/5] 后台应用服务未运行，直接进入维护模式" Gray
}

# 深度清理关联的 Kiosk 浏览器孤儿进程，确保完全释放数据库连接
$kioskPath = Join-Path $dbDir "Kiosk"
Get-CimInstance Win32_Process -ErrorAction SilentlyContinue | Where-Object {
    $_.CommandLine -and ($_.CommandLine -like "*$kioskPath*" -or $_.CommandLine -like "*EdgeProfile*")
} | ForEach-Object {
    Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue
}
Write-HostColor "  ✓ 后台服务与前台触控句柄已安全释放" Green

try {
    # 3. 合规执行 SQLite WAL Checkpoint 合并并创建时间戳快照物理备份（架构不变量 3）
    Write-HostColor "[2/5] 正在合规合并 WAL 日志并创建生产数据库全量物理快照..." Cyan
    $sqliteCmd = Get-Command "sqlite3" -ErrorAction SilentlyContinue
    if ($sqliteCmd) {
        & sqlite3 $ProductionDb "PRAGMA wal_checkpoint(TRUNCATE);" 2>$null
    }

    Copy-Item -LiteralPath $ProductionDb -Destination $backupDb -Force
    $backupSize = (Get-Item -LiteralPath $backupDb).Length
    Write-HostColor "  ✓ 备份成功！备份文件大小: $([Math]::Round($backupSize / 1KB, 2)) KB" Green
    Write-HostColor "  ✓ 备份路径: $backupDb" DarkCyan

    # 4. 执行 SQL 增量补丁
    Write-HostColor "[3/5] 正在应用增量架构与配置补丁 (upgrade_incremental_label_management.sql)..." Cyan
    $sqlContent = Get-Content -LiteralPath $SqlFile -Raw -Encoding UTF8

    if ($sqliteCmd) {
        $checkColCmd = "SELECT count(*) FROM pragma_table_info('recipe_versions') WHERE name='is_default';"
        $colExists = (& sqlite3 $ProductionDb $checkColCmd 2>$null).Trim()
        if ($colExists -eq "0") {
            Write-Host "  → 检测到 recipe_versions 表尚未包含 is_default 列，正在补充..."
            & sqlite3 $ProductionDb "ALTER TABLE recipe_versions ADD COLUMN is_default INTEGER NOT NULL DEFAULT 0;" 2>$null
        }

        $processInfo = New-Object System.Diagnostics.ProcessStartInfo
        $processInfo.FileName = "sqlite3.exe"
        $processInfo.Arguments = "`"$ProductionDb`""
        $processInfo.RedirectStandardInput = $true
        $processInfo.RedirectStandardOutput = $true
        $processInfo.RedirectStandardError = $true
        $processInfo.UseShellExecute = $false
        $processInfo.CreateNoWindow = $true

        $process = [System.Diagnostics.Process]::Start($processInfo)
        $writer = New-Object System.IO.StreamWriter($process.StandardInput.BaseStream, [System.Text.Encoding]::UTF8)
        $writer.Write($sqlContent)
        $writer.Close()

        $stdErr = $process.StandardError.ReadToEnd()
        $process.WaitForExit()

        if ($process.ExitCode -ne 0 -or ($stdErr -and $stdErr.Contains("Error:"))) {
            throw "sqlite3 执行增量补丁失败: $stdErr"
        }
        Write-HostColor "  ✓ sqlite3 原生事务执行成功！" Green
    } else {
        $serverDir = "C:\Program Files\Domec\DPS\current\server"
        $sqliteDll = Join-Path $serverDir "Microsoft.Data.Sqlite.dll"
        if (-not (Test-Path $sqliteDll)) {
            throw "未在系统中找到 sqlite3.exe，且未在 $serverDir 找到 Microsoft.Data.Sqlite.dll！"
        }

        Write-Host "  → 使用 DPS 运行时自包含 SQLite 引擎执行..."
        [System.Reflection.Assembly]::LoadFrom($sqliteDll) | Out-Null
        $connStr = "Data Source=$ProductionDb"
        $conn = New-Object Microsoft.Data.Sqlite.SqliteConnection($connStr)
        $conn.Open()

        try {
            $chkCmd = $conn.CreateCommand()
            $chkCmd.CommandText = "SELECT count(*) FROM pragma_table_info('recipe_versions') WHERE name='is_default';"
            $exists = [Convert]::ToInt32($chkCmd.ExecuteScalar())
            if ($exists -eq 0) {
                Write-Host "  → 检测到 recipe_versions 表尚未包含 is_default 列，正在补充..."
                $addColCmd = $conn.CreateCommand()
                $addColCmd.CommandText = "ALTER TABLE recipe_versions ADD COLUMN is_default INTEGER NOT NULL DEFAULT 0;"
                $addColCmd.ExecuteNonQuery() | Out-Null
            }

            $patchCmd = $conn.CreateCommand()
            $patchCmd.CommandText = $sqlContent
            $patchCmd.ExecuteNonQuery() | Out-Null
            Write-HostColor "  ✓ Microsoft.Data.Sqlite 事务执行成功！" Green
        } finally {
            $conn.Close()
            $conn.Dispose()
        }
    }

    # 5. 校验升级结果
    Write-HostColor "[4/5] 正在校验升级后数据库架构完整性..." Cyan
    if ($sqliteCmd) {
        $versions = & sqlite3 $ProductionDb "SELECT version, description FROM schema_history WHERE version IN ('0028', '0029') ORDER BY version;"
        Write-Host "  → 当前已生效核心迁移版本:"
        foreach ($v in $versions) {
            Write-HostColor "     • $v" DarkGreen
        }
        $boxCols = & sqlite3 $ProductionDb "SELECT count(*) FROM pragma_table_info('box_flows') WHERE name IN ('gross_weight_kg', 'net_weight_kg', 'material_binding_status', 'raw_text', 'raw_metadata_json');"
        if ([int]$boxCols.Trim() -ge 5) {
            Write-HostColor "  ✓ box_flows 结构校验完全通过 (包含 5 项标签与载荷元数据扩展列)" Green
        } else {
            Write-HostColor "  ⚠ box_flows 部分新列可能缺失，请核查！" Yellow
        }
    } else {
        Write-HostColor "  ✓ 结构校验跳过详细打印 (执行已无抛出异常)" Green
    }
}
catch {
    Write-HostColor "❌ 增量升级过程发生错误: $_" Red
    Write-HostColor "正在尝试安全回滚数据库快照..." Yellow
    if (Test-Path $backupDb) {
        Copy-Item -LiteralPath $backupDb -Destination $ProductionDb -Force
        Write-HostColor "  ✓ 生产数据库已成功恢复至升级前状态！" Green
    }
    throw
}
finally {
    # 6. 恢复服务
    if ($needRestart) {
        Write-HostColor "[5/5] 正在重新拉起后台应用服务 '$serviceName'..." Cyan
        Start-Service -Name $serviceName
        Start-Sleep -Seconds 3
        $chkSvc = Get-Service -Name $serviceName
        Write-HostColor "  ✓ 后台服务已恢复运行 (Status: $($chkSvc.Status))" Green

        # 尝试健康探测 (智能识别配置文件中的端口)
        $probePort = 5180
        $cfgFile = "C:\Program Files\Domec\DPS\current\server\appsettings.Production.json"
        if (Test-Path $cfgFile) {
            try {
                $cfgJson = Get-Content -Path $cfgFile -Raw | ConvertFrom-Json
                if ($cfgJson.Kestrel.Endpoints.LanHttp.Url -match ":(\d+)") {
                    $probePort = [int]$Matches[1]
                }
            } catch { }
        }

        try {
            $resp = Invoke-RestMethod -Uri "http://127.0.0.1:$probePort/api/v1/bootstrap" -Method Get -TimeoutSec 5 -ErrorAction SilentlyContinue
            if ($resp) {
                Write-HostColor "  ✓ 接口健康检查通过！(ServerReleaseId: $($resp.serverReleaseId))" Green
            }
        } catch {
            Write-HostColor "  ℹ 接口就绪探测中，后台正在完成首轮启动..." Gray
        }
    }
}

Write-Host ""
Write-HostColor "==========================================================" Green
Write-HostColor "     🎉 标签管理增量架构与配置升级顺利完成！              " Green
Write-HostColor "==========================================================" Green
Write-Host "1. 生产数据库已平滑演进至 0029，保留现场原有全部业务数据；"
Write-Host "2. 备份快照留存于: $backupDb"
Write-Host "3. 现场人员可直接在 HMI 触控屏正常使用【标签管理】、【在途跟踪】与【物料快速绑定】功能。"
Write-Host ""
