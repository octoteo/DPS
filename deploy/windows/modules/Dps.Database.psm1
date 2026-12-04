#requires -Version 5.1
<#
.SYNOPSIS
    DPS 数据库双库管理与增量迁移模块 (Dps.Database)
#>

function Get-DpsDatabaseStatus {
    [CmdletBinding()]
    param(
        [string]$DataRoot = "",
        [string]$SqliteExe = ""
    )

    $DataRoot = Resolve-DpsDataRoot -DataRoot $DataRoot
    $prodDb = Join-Path $DataRoot "production.db"
    $idDb = Join-Path $DataRoot "identity.db"

    if ([string]::IsNullOrWhiteSpace($SqliteExe)) {
        $installDir = Resolve-DpsInstallDir
        $SqliteExe = "tools\sqlite3.exe"
        if (-not (Test-Path $SqliteExe)) {
            $SqliteExe = Join-Path $installDir "tools\sqlite3.exe"
        }
        if (-not (Test-Path $SqliteExe)) {
            $SqliteExe = "D:\DPS-Deploy\DPS-2.7.0-offline\tools\sqlite3.exe"
        }
    }

    $currentMigration = "None"
    $boxFlowColumns = @()

    if ((Test-Path $prodDb) -and (Test-Path $SqliteExe)) {
        try {
            $migOut = & $SqliteExe $prodDb "SELECT version FROM migration_history ORDER BY id DESC LIMIT 1;" 2>$null
            if ($migOut) { $currentMigration = $migOut.Trim() }
            
            $colsOut = & $SqliteExe $prodDb "PRAGMA table_info(box_flows);" 2>$null
            if ($colsOut) {
                $boxFlowColumns = @($colsOut | ForEach-Object { ($_ -split '\|')[1] })
            }
        } catch { }
    }

    return [PSCustomObject]@{
        ProductionDbExists = (Test-Path $prodDb)
        ProductionDbSizeKB = if (Test-Path $prodDb) { [Math]::Round((Get-Item $prodDb).Length / 1KB, 2) } else { 0 }
        IdentityDbExists = (Test-Path $idDb)
        IdentityDbSizeKB = if (Test-Path $idDb) { [Math]::Round((Get-Item $idDb).Length / 1KB, 2) } else { 0 }
        CurrentMigration = $currentMigration
        HasFlowModeColumn = ($boxFlowColumns -contains "flow_mode")
        HasRecipeVersionColumn = ($boxFlowColumns -contains "recipe_version")
    }
}

function New-DpsDatabaseSnapshot {
    [CmdletBinding()]
    param(
        [string]$DataRoot = "",
        [string]$Tag = "manual"
    )

    $DataRoot = Resolve-DpsDataRoot -DataRoot $DataRoot
    $prodDb = Join-Path $DataRoot "production.db"
    if (-not (Test-Path $prodDb)) {
        throw "生产数据库未找到: $prodDb"
    }

    $timestamp = (Get-Date).ToString("yyyyMMdd_HHmmss")
    $snapshotName = "production_snapshot_${Tag}_${timestamp}.db"
    $snapshotPath = Join-Path $DataRoot $snapshotName

    Copy-Item -Path $prodDb -Destination $snapshotPath -Force

    return [PSCustomObject]@{
        SnapshotName = $snapshotName
        SnapshotPath = $snapshotPath
        SizeKB = [Math]::Round((Get-Item $snapshotPath).Length / 1KB, 2)
        Timestamp = $timestamp
    }
}

function Invoke-DpsDatabaseMigration {
    [CmdletBinding()]
    param(
        [string]$DataRoot = "",
        [string]$SqliteExe = "",
        [string]$PatchSqlPath = "",
        [string]$TargetVersion = "0029"
    )

    $DataRoot = Resolve-DpsDataRoot -DataRoot $DataRoot
    $prodDb = Join-Path $DataRoot "production.db"
    if (-not (Test-Path $prodDb)) {
        throw "未找到生产数据库: $prodDb"
    }

    if ([string]::IsNullOrWhiteSpace($SqliteExe)) {
        $installDir = Resolve-DpsInstallDir
        $SqliteExe = Join-Path $installDir "tools\sqlite3.exe"
        if (-not (Test-Path $SqliteExe)) { $SqliteExe = "D:\DPS-Deploy\DPS-2.7.0-offline\tools\sqlite3.exe" }
        if (-not (Test-Path $SqliteExe)) { $SqliteExe = "deploy\windows\sqlite3.exe" }
    }

    # 1. 强制前置物理快照
    $snap = New-DpsDatabaseSnapshot -DataRoot $DataRoot -Tag "autoupgrade_before_${TargetVersion}"
    Write-Host "  已完成前置物理快照: $($snap.SnapshotName)" -ForegroundColor Green

    # 2. 定位补丁 SQL
    if ([string]::IsNullOrWhiteSpace($PatchSqlPath) -or (-not (Test-Path $PatchSqlPath))) {
        $candidates = @(
            "deploy\windows\upgrade_incremental_label_management.sql",
            "D:\DPS-Deploy\DPS-2.7.0-offline\deploy\windows\upgrade_incremental_label_management.sql"
        )
        foreach ($c in $candidates) {
            if (Test-Path $c) { $PatchSqlPath = $c; break }
        }
    }

    if (-not (Test-Path $PatchSqlPath)) {
        throw "未找到增量 SQL 补丁: $PatchSqlPath"
    }

    # 3. 打入补丁
    & $SqliteExe $prodDb ".read `"$PatchSqlPath`""
    if ($LASTEXITCODE -ne 0) {
        throw "增量迁移补丁执行失败 (ExitCode: $LASTEXITCODE)"
    }

    # 4. 验证新状态
    $newStatus = Get-DpsDatabaseStatus -DataRoot $DataRoot -SqliteExe $SqliteExe
    return [PSCustomObject]@{
        TargetVersion = $TargetVersion
        AppliedSuccessfully = ($newStatus.CurrentMigration -eq $TargetVersion)
        NewMigrationVersion = $newStatus.CurrentMigration
        SnapshotCreated = $snap.SnapshotPath
    }
}

Export-ModuleMember -Function Get-DpsDatabaseStatus, New-DpsDatabaseSnapshot, Invoke-DpsDatabaseMigration
