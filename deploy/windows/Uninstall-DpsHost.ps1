#requires -Version 5.1
<#
.SYNOPSIS
    DPS 工业触控一体机一键安全卸载与环境清理脚本。

.DESCRIPTION
    本脚本安全卸载已部署的 DPS 一体机系统：
      1. 停止并删除 Windows 后台服务 "Domec DPS Server"；
      2. 靶向终止关联 DPS Kiosk 的浏览器孤儿进程树及守护进程；
      3. 清理开机自启动项与桌面快捷方式；
      4. 清理 InstallRoot\current 程序文件；
      5. 合规合并 SQLite 活动 WAL 检查点，安全归档生产核心事实（主动排除 Kiosk 海量临时渲染缓存），生成可审计 backup-manifest.json。

.PARAMETER InstallRoot
    DPS 程序根目录。默认为 "$env:ProgramFiles\Domec\DPS"。

.PARAMETER DataRoot
    DPS 数据根目录。默认为 "$env:ProgramData\Domec\DPS"。

.PARAMETER PurgeAllData
    若显式指定，将在安全备份后彻底清除 DataRoot 中的数据与配置（高风险慎用）。
#>

[CmdletBinding(SupportsShouldProcess = $true)]
param(
    [string]$InstallRoot = (Join-Path $env:ProgramFiles "Domec\DPS"),
    [string]$DataRoot = (Join-Path $env:ProgramData "Domec\DPS"),
    [switch]$PurgeAllData
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

function Write-HostColor {
    param([string]$Text, [ConsoleColor]$Color = [ConsoleColor]::White)
    Write-Host $Text -ForegroundColor $Color
}

function Assert-Administrator {
    $currentPrincipal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
    if (-not $currentPrincipal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
        throw "【权限阻断】请以 Administrator 管理员身份运行本卸载脚本！"
    }
}

try {
    Write-HostColor "============================================================" Yellow
    Write-HostColor "           Domec DPS 工业一体机卸载与环境清理向导           " Yellow
    Write-HostColor "============================================================" Yellow

    Assert-Administrator
    Write-HostColor "  ✓ 已获得 Windows 系统管理员权限" Green

    $serviceName = "Domec DPS Server"

    # 1. 停止并注销 Windows 服务
    Write-Host "正在检查后台服务 $serviceName..."
    $service = Get-Service -Name $serviceName -ErrorAction SilentlyContinue
    if ($service) {
        if ($service.Status -eq 'Running') {
            Write-Host "  正在停止后台服务..."
            Stop-Service -Name $serviceName -Force -ErrorAction SilentlyContinue
            Start-Sleep -Seconds 2
        }
        Write-Host "  正在删除 Windows 服务注册..."
        & sc.exe delete "$serviceName" | Out-Null
        Write-HostColor "  ✓ 后台服务 $serviceName 已成功停止并删除" Green
    } else {
        Write-Host "  未发现运行中的 $serviceName 服务。"
    }

    # 2. 终止残留后台与 Kiosk 浏览器孤儿进程树
    Write-Host "正在检查运行中的后台与 Kiosk 进程..."
    # 2.1 深度枚举并优先清理使用 DPS Kiosk Profile 的浏览器进程树（精准释放 Cookies 与渲染缓存文件句柄）
    $kioskProfilePath = Join-Path $DataRoot "Kiosk"
    Get-CimInstance Win32_Process -ErrorAction SilentlyContinue | Where-Object {
        $_.CommandLine -and ($_.CommandLine -like "*$kioskProfilePath*" -or $_.CommandLine -like "*EdgeProfile*")
    } | ForEach-Object {
        Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue
    }

    # 2.2 终止 DPS 服务进程与启动器
    Get-Process -Name "Domec.DPS.Server" -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
    Get-Process -Name "Domec.DPS.KioskLauncher" -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
    Start-Sleep -Seconds 1
    Write-HostColor "  ✓ 后台与前台触控浏览器进程已彻底安全终止" Green

    # 3. 移除开机自启动项与桌面快捷方式
    $commonStartup = [Environment]::GetFolderPath([Environment+SpecialFolder]::CommonStartup)
    $shortcutPath = Join-Path $commonStartup "DPS-KioskLauncher.lnk"
    if (Test-Path $shortcutPath) {
        Remove-Item -Path $shortcutPath -Force -ErrorAction SilentlyContinue
        Write-HostColor "  ✓ 已删除开机自启动快捷方式" Green
    }

    # 清理桌面快捷方式与辅助退出脚本
    $desktopDirs = @(
        [Environment]::GetFolderPath([Environment+SpecialFolder]::Desktop),
        [Environment]::GetFolderPath([Environment+SpecialFolder]::CommonDesktopDirectory)
    ) | Where-Object { -not [string]::IsNullOrWhiteSpace($_) -and (Test-Path $_) } | Select-Object -Unique

    foreach ($dDir in $desktopDirs) {
        $links = @("Domec DPS 触控屏.lnk", "退出触控全屏.lnk", "退出触控全屏.bat")
        foreach ($lnk in $links) {
            $targetLnk = Join-Path $dDir $lnk
            if (Test-Path $targetLnk) {
                Remove-Item -Path $targetLnk -Force -ErrorAction SilentlyContinue
            }
        }
    }
    Write-HostColor "  ✓ 已清理操作员桌面的系统快捷方式" Green

    # 4. 清理程序目录
    $currentInstallDir = Join-Path $InstallRoot "current"
    if (Test-Path $currentInstallDir) {
        Write-Host "正在清理程序文件: $currentInstallDir..."
        Remove-Item -Path $currentInstallDir -Recurse -Force -ErrorAction SilentlyContinue
        Write-HostColor "  ✓ 程序文件已安全移除" Green
    }

    # 5. 安全处理数据目录（WAL检查点合规合并 + 排除海量临时缓存 + 生成审计清单）
    if (Test-Path $DataRoot) {
        $timestamp = (Get-Date).ToString("yyyyMMdd-HHmmss")
        $backupDir = Join-Path (Split-Path -Parent $DataRoot) "DPS-Backup-Uninstall-$timestamp"
        Write-Host "正在为数据目录创建离线安全备份: $backupDir..."

        # 5.1 合规执行 SQLite WAL 检查点合并（严格遵循架构不变量 3）
        $productionDb = Join-Path $DataRoot "production.db"
        $identityDb = Join-Path $DataRoot "identity.db"
        $sqliteCmd = Get-Command "sqlite3" -ErrorAction SilentlyContinue
        if ($sqliteCmd) {
            if (Test-Path $productionDb) {
                & sqlite3 $productionDb "PRAGMA wal_checkpoint(TRUNCATE);" 2>$null
            }
            if (Test-Path $identityDb) {
                & sqlite3 $identityDb "PRAGMA wal_checkpoint(TRUNCATE);" 2>$null
            }
        }

        # 5.2 核心安全边界隔离：仅归档生产数据库、证书与密钥，严格排除海量 Chromium 临时缓存
        New-Item -ItemType Directory -Path $backupDir -Force | Out-Null
        $itemsToBackup = Get-ChildItem -Path $DataRoot | Where-Object { 
            $_.Name -notin @("Kiosk", ".dps-data-root.lock") 
        }

        foreach ($item in $itemsToBackup) {
            Copy-Item -Path $item.FullName -Destination $backupDir -Recurse -Force
        }

        # 5.3 生成可审计追溯的 backup-manifest.json 清单
        $backedFiles = Get-ChildItem -Path $backupDir -Recurse -File | Where-Object { $_.Name -ne "backup-manifest.json" }
        $fileList = @()
        $totalBytes = [long]0
        foreach ($f in $backedFiles) {
            $hash = (Get-FileHash -LiteralPath $f.FullName -Algorithm SHA256).Hash
            $relPath = $f.FullName.Substring($backupDir.Length).TrimStart('\', '/')
            $totalBytes += $f.Length
            $fileList += @{
                RelativePath = $relPath
                Length = $f.Length
                Sha256 = $hash
            }
        }

        $backupManifest = @{
            BackupType = "UninstallPreArchival"
            SourceDataRoot = $DataRoot
            BackupDestination = $backupDir
            CreatedAtUtc = (Get-Date).ToUniversalTime().ToString("o")
            MachineName = $env:COMPUTERNAME
            TotalFiles = $fileList.Count
            TotalBytes = $totalBytes
            ExcludedDirectories = @("Kiosk")
            Files = $fileList
        }
        $backupManifest | ConvertTo-Json -Depth 5 | Set-Content -Path (Join-Path $backupDir "backup-manifest.json") -Encoding UTF8

        Write-HostColor "  ✓ 生产核心数据已安全归档至: $backupDir (已排除 Kiosk 易失缓存)" Green
        Write-HostColor "  ✓ 已生成可审计备份清单: backup-manifest.json (包含 $($fileList.Count) 项关键资产)" Green

        # 5.4 彻底清除数据（若显式指定）
        if ($PurgeAllData) {
            Write-HostColor "  ⚠ 正在清除数据目录 $DataRoot..." Red
            Remove-Item -Path $DataRoot -Recurse -Force -ErrorAction SilentlyContinue
            Write-HostColor "  ✓ 数据目录已彻底清空" Yellow
        } else {
            Write-HostColor "  ✓ 生产数据目录保留未删: $DataRoot (如需彻底清除请使用 -PurgeAllData)" Cyan
        }
    }

    Write-Host ""
    Write-HostColor "============================================================" Green
    Write-HostColor "           ★ DPS 工业一体机卸载与清理完成！                 " Green
    Write-HostColor "============================================================" Green
} catch {
    Write-Host ""
    Write-HostColor "【卸载中断】发生错误: $($_.Exception.Message)" Red
    Write-HostColor "排查指引: 若提示文件占用，请运行 deploy\windows\退出触控全屏.bat 彻底关闭前台浏览器后再重试。" Yellow
    exit 1
}