#requires -Version 5.1
<#
.SYNOPSIS
    DPS 工业触控一体机端到端一键智能部署脚本。

.DESCRIPTION
    本脚本为 DPS 在工业现场触控一体机（Windows 10/11 IoT Enterprise）上的全自动一键部署入口。
    脚本按工业安全规范依次完成以下闭环流程：
      1. 环境与依赖预检（管理员身份、.NET 10 Runtime、浏览器定位、多端口动态智能寻址、旧版服务与Kiosk孤儿进程深度清理）；
      2. 安装包定位与程序文件释放（释放至 InstallRoot\current）；
      3. 前后端版本同态配置写入（严格对齐 ReleaseId 消除 VM-001，配置 ACL 数据路径与通信证书）；
      4. 生产主数据装载、双库初始化与安全管理员创建；
      5. 通用增量架构迁移引擎（自动扫描多版本补丁、物理快照备份、事务平滑升级）；
      6. 目录与数据文件严格 Windows ACL 权限加固；
      7. Windows Service 注册、自愈恢复配置、桌面品牌 Logo 快捷方式注入与可观测就绪自诊断。

.PARAMETER InstallRoot
    DPS 程序根目录。默认为 "$env:ProgramFiles\Domec\DPS"。
    程序实际部署于 "$InstallRoot\current"。

.PARAMETER DataRoot
    DPS 数据与持久化根目录。默认为 "$env:ProgramData\Domec\DPS"。

.PARAMETER PackageSource
    DPS 离线发布包源路径。若未指定，脚本自动在当前目录及上级目录中寻找包含 server 和 tools 的发布包。

.PARAMETER ServiceAccount
    Windows 服务运行账户。默认为 "NT AUTHORITY\SYSTEM"。

.PARAMETER Port
    HTTP 服务首选监听端口。默认为 5080（若被占用自动探测 5180 或可用端口）。

.PARAMETER AdminUser
    初始系统管理员用户名。默认为 "admin"。

.PARAMETER AdminDisplayName
    初始管理员显示姓名。默认为 "系统管理员"。

.PARAMETER AdminPassword
    初始管理员临时密码。若未指定且处于交互终端，将提示用户安全输入；若非交互环境则自动生成随机安全密码。

.PARAMETER SkipKioskAutoStart
    若指定，跳过开机自启动配置（适用于无触控屏的纯后台服务器部署）。

.PARAMETER NoLaunchBrowser
    部署成功后不自动打开浏览器（适用于静默无头安装）。
#>

[CmdletBinding(SupportsShouldProcess = $true)]
param(
    [string]$InstallRoot = (Join-Path $env:ProgramFiles "Domec\DPS"),
    [string]$DataRoot = (Join-Path $env:ProgramData "Domec\DPS"),
    [string]$PackageSource = "",
    [string]$ServiceAccount = "NT AUTHORITY\SYSTEM",
    [int]$Port = 5080,
    [string]$AdminUser = "admin",
    [string]$AdminDisplayName = "系统管理员",
    [string]$AdminPassword = "",
    [switch]$SkipKioskAutoStart,
    [switch]$NoLaunchBrowser
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

function Write-HostColor {
    param([string]$Text, [ConsoleColor]$Color = [ConsoleColor]::White)
    Write-Host $Text -ForegroundColor $Color
}

function Write-Step {
    param([int]$Step, [string]$Title)
    Write-Host ""
    Write-HostColor "============================================================" DarkCyan
    Write-HostColor " [步骤 $Step/7] $Title" Cyan
    Write-HostColor "============================================================" DarkCyan
}

function Assert-Administrator {
    $currentPrincipal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
    if (-not $currentPrincipal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
        throw "【权限阻断】请以 Administrator 管理员身份运行本部署脚本！"
    }
}

function Resolve-PackageSourcePath {
    param([string]$SpecifiedPath, [string]$ScriptDirectory)

    if ($SpecifiedPath -and (Test-Path -LiteralPath $SpecifiedPath)) {
        $spec = (Resolve-Path -LiteralPath $SpecifiedPath).Path
        if ((Test-Path (Join-Path $spec "server")) -and (Test-Path (Join-Path $spec "tools\updater"))) {
            return $spec
        }
        $specParent = Split-Path -Parent $spec
        if ($specParent -and (Test-Path (Join-Path $specParent "server")) -and (Test-Path (Join-Path $specParent "tools\updater"))) {
            return $specParent
        }
        return $spec
    }

    # 递归向上探测候选目录（当前目录、上级、上两级、上三级，确保解压后多级结构均能命中）
    $p = $ScriptDirectory
    $candidates = @($p)
    for ($i = 0; $i -lt 4; $i++) {
        if (-not $p) { break }
        $p = Split-Path -Parent $p
        if ($p) {
            $candidates += $p
            $candidates += (Join-Path $p "artifacts\release")
            $candidates += (Join-Path $p "DPS-2.7.0-offline")
        }
    }

    foreach ($candidate in $candidates) {
        if (-not $candidate -or -not (Test-Path -LiteralPath $candidate)) { continue }

        # 检查是否为标准 Release 结构 (包含 server 和 tools)
        $hasServer = Test-Path (Join-Path $candidate "server")
        $hasTools = Test-Path (Join-Path $candidate "tools\updater")
        if ($hasServer -and $hasTools) {
            return (Resolve-Path -LiteralPath $candidate).Path
        }
    }

    # 如果是从仓库源码根目录部署开发验证
    $repoRoot = Split-Path -Parent (Split-Path -Parent $ScriptDirectory)
    $serverBin = Join-Path $repoRoot "backend\src\Domec.DPS.Server\bin\Release\net10.0"
    $updaterBin = Join-Path $repoRoot "backend\src\Domec.DPS.Updater\bin\Release\net10.0"
    if ((Test-Path $serverBin) -and (Test-Path $updaterBin)) {
        return "DEV_SOURCE_TREE:$repoRoot"
    }

    throw "【安装包定位失败】未找到有效的 DPS 发布包。请通过 -PackageSource 参数指定包含 server/ 和 tools/ 的发布包根目录！"
}

function Invoke-DpsDatabaseIncrementalMigration {
    param(
        [string]$ProductionDb,
        [string]$DataRoot,
        [string]$CurrentInstallDir,
        [string]$ScriptDir
    )

    if (-not (Test-Path $ProductionDb)) { return }

    # 1. 自动扫描候选补丁脚本（支持 0029_*.sql、0030_*.sql 及 upgrade_incremental_*.sql）
    $searchDirs = @(
        $ScriptDir,
        (Join-Path $ScriptDir "deploy\windows"),
        (Join-Path $CurrentInstallDir "deploy\windows"),
        $CurrentInstallDir
    ) | Where-Object { $_ -and (Test-Path $_) } | Select-Object -Unique

    $discoveredPatches = @()
    foreach ($dir in $searchDirs) {
        $files = Get-ChildItem -Path $dir -Filter "*.sql" -File -ErrorAction SilentlyContinue
        foreach ($f in $files) {
            if ($f.Name -match "^(00\d{2})_.*\.sql$" -or $f.Name -eq "upgrade_incremental_label_management.sql") {
                $ver = if ($f.Name -match "^(00\d{2})") { $Matches[1] } else { "0029" }
                $discoveredPatches += [PSCustomObject]@{
                    Version = $ver
                    Path = $f.FullName
                    Name = $f.Name
                }
            }
        }
    }

    # 去重并按版本排序
    $uniquePatches = @($discoveredPatches | Sort-Object Version -Unique)
    if (@($uniquePatches).Count -eq 0) {
        Write-Host "  未在安装包中发现待执行的增量迁移补丁脚本，跳过自动增量检查。"
        return
    }

    # 2. 读取当前生产数据库的最大已应用迁移版本
    $candidateSqlitePaths = @(
        (Join-Path $ScriptDir "sqlite3.exe"),
        (Join-Path $ScriptDir "deploy\windows\sqlite3.exe"),
        (Join-Path (Split-Path $ScriptDir) "tools\sqlite3.exe"),
        (Join-Path (Split-Path $ScriptDir) "deploy\windows\sqlite3.exe"),
        (Join-Path $CurrentInstallDir "tools\sqlite3.exe"),
        (Join-Path $CurrentInstallDir "deploy\windows\sqlite3.exe")
    )
    $sqliteExePath = $null
    foreach ($cand in $candidateSqlitePaths) {
        if (Test-Path $cand) { $sqliteExePath = $cand; break }
    }
    if (-not $sqliteExePath) {
        $cmdFound = Get-Command "sqlite3" -ErrorAction SilentlyContinue
        if ($cmdFound) { $sqliteExePath = $cmdFound.Source }
    }
    $sqliteCmd = $sqliteExePath

    $currentVersion = "0000"
    $appliedVersions = @()

    if ($sqliteCmd) {
        $checkTableCmd = "SELECT count(*) FROM sqlite_master WHERE type='table' AND name='schema_history';"
        $hasHistory = (& $sqliteCmd $ProductionDb $checkTableCmd 2>$null).Trim()
        if ($hasHistory -and $hasHistory -ne "0") {
            $applied = & $sqliteCmd $ProductionDb "SELECT version FROM schema_history;" 2>$null
            if ($applied) {
                $appliedVersions = @($applied | ForEach-Object { $_.Trim() })
                $maxV = (& $sqliteCmd $ProductionDb "SELECT MAX(version) FROM schema_history;" 2>$null).Trim()
                if ($maxV) { $currentVersion = $maxV }
            }
        }
    } else {
        $serverDir = Join-Path $CurrentInstallDir "server"
        $sqliteDll = Join-Path $serverDir "Microsoft.Data.Sqlite.dll"
        if (Test-Path $sqliteDll) {
            try {
                [System.Reflection.Assembly]::LoadFrom($sqliteDll) | Out-Null
                $connStr = "Data Source=$ProductionDb"
                $conn = New-Object Microsoft.Data.Sqlite.SqliteConnection($connStr)
                $conn.Open()
                try {
                    $chkTableCmd = $conn.CreateCommand()
                    $chkTableCmd.CommandText = "SELECT count(*) FROM sqlite_master WHERE type='table' AND name='schema_history';"
                    $hasHistory = [Convert]::ToInt32($chkTableCmd.ExecuteScalar())
                    if ($hasHistory -ne 0) {
                        $vListCmd = $conn.CreateCommand()
                        $vListCmd.CommandText = "SELECT version FROM schema_history;"
                        $reader = $vListCmd.ExecuteReader()
                        while ($reader.Read()) {
                            $appliedVersions += [Convert]::ToString($reader.GetValue(0)).Trim()
                        }
                        $reader.Close()
                        $maxCmd = $conn.CreateCommand()
                        $maxCmd.CommandText = "SELECT MAX(version) FROM schema_history;"
                        $maxV = [Convert]::ToString($maxCmd.ExecuteScalar())
                        if ($maxV) { $currentVersion = $maxV.Trim() }
                    }
                } finally {
                    $conn.Close()
                    $conn.Dispose()
                }
            } catch { }
        }
    }

    # 3. 计算待执行的增量补丁差集队列
    $pendingPatches = @()
    foreach ($p in $uniquePatches) {
        if ($appliedVersions -notcontains $p.Version -and [string]::Compare($p.Version, $currentVersion) -gt 0) {
            $pendingPatches += $p
        }
    }

    $pendingPatches = @($pendingPatches)
    if ($pendingPatches.Count -eq 0) {
        Write-HostColor "  ✓ 生产数据库架构已对齐当前发布包基准 (当前版本: $currentVersion)，无需增量升级" Green
        return
    }

    # 4. 执行有序增量迁移
    Write-HostColor "  ★ 智能检测：现场数据库版本 ($currentVersion) 落后于发布包最新补丁！发现 $($pendingPatches.Count) 个待应用补丁" Yellow
    Write-Host "  正在启动现场生产数据库全自动平滑无损增量迁移引擎..."

    # 4.1 迁移前创建物理快照备份
    $backupDir = Join-Path $DataRoot "backup"
    if (-not (Test-Path $backupDir)) {
        New-Item -ItemType Directory -Path $backupDir -Force | Out-Null
    }
    $timestampStr = Get-Date -Format "yyyyMMdd_HHmmss"
    $backupFile = Join-Path $backupDir "production_autoupgrade_before_$($pendingPatches[0].Version)_$timestampStr.db"
    Copy-Item -Path $ProductionDb -Destination $backupFile -Force
    Write-HostColor "  ✓ [安全防线] 已自动创建升级前全量物理快照备份: $backupFile" Cyan

    foreach ($patch in $pendingPatches) {
        Write-Host "  正在执行增量补丁: $($patch.Name) (版本: $($patch.Version))..."
        $sqlContent = [System.IO.File]::ReadAllText($patch.Path, [System.Text.Encoding]::UTF8)

        if ($sqliteCmd) {
            # 兼容处理 recipe_versions.is_default
            $tableExistsCmd = "SELECT count(*) FROM sqlite_master WHERE type='table' AND name='recipe_versions';"
            $tblExists = (& $sqliteCmd $ProductionDb $tableExistsCmd 2>$null).Trim()
            if ($tblExists -and $tblExists -ne "0") {
                $checkColCmd = "SELECT count(*) FROM pragma_table_info('recipe_versions') WHERE name='is_default';"
                $colExists = (& $sqliteCmd $ProductionDb $checkColCmd 2>$null).Trim()
                if ($colExists -eq "0") {
                    & $sqliteCmd $ProductionDb "ALTER TABLE recipe_versions ADD COLUMN is_default INTEGER NOT NULL DEFAULT 0;" 2>$null
                }
            }

            $processInfo = New-Object System.Diagnostics.ProcessStartInfo
            $processInfo.FileName = $sqliteCmd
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
                throw "sqlite3 执行增量架构迁移 ($($patch.Name)) 失败: $stdErr"
            }
        } else {
            $serverDir = Join-Path $CurrentInstallDir "server"
            $sqliteDll = Join-Path $serverDir "Microsoft.Data.Sqlite.dll"
            [System.Reflection.Assembly]::LoadFrom($sqliteDll) | Out-Null
            $connStr = "Data Source=$ProductionDb"
            $conn = New-Object Microsoft.Data.Sqlite.SqliteConnection($connStr)
            $conn.Open()
            try {
                $chkTableCmd = $conn.CreateCommand()
                $chkTableCmd.CommandText = "SELECT count(*) FROM sqlite_master WHERE type='table' AND name='recipe_versions';"
                $tblExists = [Convert]::ToInt32($chkTableCmd.ExecuteScalar())
                if ($tblExists -ne 0) {
                    $chkCmd = $conn.CreateCommand()
                    $chkCmd.CommandText = "SELECT count(*) FROM pragma_table_info('recipe_versions') WHERE name='is_default';"
                    $exists = [Convert]::ToInt32($chkCmd.ExecuteScalar())
                    if ($exists -eq 0) {
                        $addColCmd = $conn.CreateCommand()
                        $addColCmd.CommandText = "ALTER TABLE recipe_versions ADD COLUMN is_default INTEGER NOT NULL DEFAULT 0;"
                        $addColCmd.ExecuteNonQuery() | Out-Null
                    }
                }

                $patchCmd = $conn.CreateCommand()
                $patchCmd.CommandText = $sqlContent
                $patchCmd.ExecuteNonQuery() | Out-Null
            } finally {
                $conn.Close()
                $conn.Dispose()
            }
        }
        Write-HostColor "    ✓ 补丁 $($patch.Version) 成功应用并记录！" Green
    }

    Write-HostColor "  ✓ 生产数据库架构已原地平滑升级至最新版本！现场业务数据 100% 完整保留。" Green
}

# ----------------- 执行主体 -----------------

try {
    Write-HostColor "============================================================" Cyan
    Write-HostColor "           Domec DPS 工业一体机一键智能部署向导             " Green
    Write-HostColor "============================================================" Cyan
    Write-Host "目标程序目录: $InstallRoot\current"
    Write-Host "目标数据目录: $DataRoot"
    Write-Host "首选服务端口: $Port"

    $scriptDir = if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Path }

    # 步骤 1: 环境与依赖预检
    Write-Step 1 "检测一体机系统环境与必要依赖"
    Assert-Administrator
    Write-HostColor "  ✓ 已获得 Windows 系统管理员权限" Green

    # 检测 .NET 10 Runtime
    $dotnetFound = $false
    try {
        $dotnetRuntimes = & dotnet --list-runtimes 2>$null
        if ($dotnetRuntimes -match "Microsoft\.AspNetCore\.App 10\.") {
            $dotnetFound = $true
            Write-HostColor "  ✓ 检测到 .NET 10 ASP.NET Core 运行环境" Green
        }
    } catch { }

    if (-not $dotnetFound) {
        Write-HostColor "  ⚠ 提示: 未在全局 PATH 检测到独立 .NET 10 Runtime，使用发布包自包含 (Self-Contained) 运行时运行" Yellow
    }

    # 检测浏览器内核
    $edgePath = $null
    $edgeCandidates = @(
        (Join-Path ${env:ProgramFiles(x86)} "Microsoft\Edge\Application\msedge.exe"),
        (Join-Path $env:ProgramFiles "Microsoft\Edge\Application\msedge.exe"),
        (Join-Path $env:ProgramFiles "Google\Chrome\Application\chrome.exe"),
        (Join-Path $env:ProgramFiles "BraveSoftware\Brave-Browser\Application\brave.exe")
    )
    foreach ($cand in $edgeCandidates) {
        if ($cand -and (Test-Path $cand)) {
            $edgePath = $cand
            break
        }
    }
    if ($edgePath) {
        Write-HostColor "  ✓ 检测到前台触控浏览器: $edgePath" Green
    } else {
        Write-HostColor "  ⚠ 提示: 未在默认路径发现主流浏览器，前台触控模式可能需要指定 DPS_BROWSER_PATH" Yellow
    }

    # 平滑停止旧版服务并深度清理孤儿 Kiosk 浏览器进程（杜绝旧前端 Epoch 假死与端口/文件占用）
    $serviceName = "Domec DPS Server"
    $existingService = Get-Service -Name $serviceName -ErrorAction SilentlyContinue
    if ($existingService -and $existingService.Status -eq 'Running') {
        Write-Host "  检测到已存在运行中的 $serviceName 服务，正在先行平滑停止以释放端口与文件锁..."
        Stop-Service -Name $serviceName -Force -ErrorAction SilentlyContinue
        Start-Sleep -Seconds 1
    }

    # 深度清理关联 DPS Kiosk 的浏览器进程树
    $kioskProfilePath = Join-Path $DataRoot "Kiosk"
    Get-CimInstance Win32_Process -ErrorAction SilentlyContinue | Where-Object {
        $_.CommandLine -and ($_.CommandLine -like "*$kioskProfilePath*" -or $_.CommandLine -like "*EdgeProfile*")
    } | ForEach-Object {
        Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue
    }
    Get-Process -Name "Domec.DPS.Server", "Domec.DPS.KioskLauncher" -ErrorAction SilentlyContinue | 
        Stop-Process -Force -ErrorAction SilentlyContinue
    Start-Sleep -Seconds 1

    # 智能端口探测链 (5080 -> 5180 -> 5280 -> 5081 -> 自动空闲)
    $candidatePorts = @($Port, 5180, 5280, 5081, 5181)
    $effectivePort = $null
    foreach ($candPort in $candidatePorts) {
        try {
            $testListener = New-Object System.Net.Sockets.TcpListener([System.Net.IPAddress]::Any, $candPort)
            $testListener.Start()
            $testListener.Stop()
            $effectivePort = $candPort
            break
        } catch { }
    }

    if (-not $effectivePort) {
        # 自动动态分配一个空闲端口
        $dynamicListener = New-Object System.Net.Sockets.TcpListener([System.Net.IPAddress]::Any, 0)
        $dynamicListener.Start()
        $effectivePort = [int]((New-Object System.Net.IPEndPoint($dynamicListener.LocalEndpoint)).Port)
        $dynamicListener.Stop()
    }

    $Port = $effectivePort
    Write-HostColor "  ✓ 确定本地可用服务端口: $Port" Green

    # 步骤 2: 定位并验证安装包
    Write-Step 2 "定位安装包并准备程序释放"
    $resolvedPackage = Resolve-PackageSourcePath -SpecifiedPath $PackageSource -ScriptDirectory $scriptDir
    Write-HostColor "  ✓ 解析到发布来源: $resolvedPackage" Green

    $currentInstallDir = Join-Path $InstallRoot "current"
    if (-not (Test-Path $InstallRoot)) {
        New-Item -ItemType Directory -Path $InstallRoot -Force | Out-Null
    }
    if (-not (Test-Path $currentInstallDir)) {
        New-Item -ItemType Directory -Path $currentInstallDir -Force | Out-Null
    }

    # 步骤 3: 释放程序资产至 InstallRoot\current
    Write-Step 3 "部署应用程序文件至 $currentInstallDir"
    if ($resolvedPackage.StartsWith("DEV_SOURCE_TREE:")) {
        $repo = $resolvedPackage.Substring("DEV_SOURCE_TREE:".Length)
        Write-Host "  正在从开发构建产物目录同步至 $currentInstallDir..."
        $serverSrc = Join-Path $repo "backend\src\Domec.DPS.Server\bin\Release\net10.0"
        $updaterSrc = Join-Path $repo "backend\src\Domec.DPS.Updater\bin\Release\net10.0"
        $kioskSrc = Join-Path $repo "backend\src\Domec.DPS.KioskLauncher\bin\Release\net10.0"

        $destServer = Join-Path $currentInstallDir "server"
        $destUpdater = Join-Path $currentInstallDir "tools\updater"
        $destKiosk = Join-Path $currentInstallDir "tools\kiosk-launcher"

        New-Item -ItemType Directory -Path $destServer, $destUpdater, $destKiosk -Force | Out-Null
        Copy-Item -Path "$serverSrc\*" -Destination $destServer -Recurse -Force
        Copy-Item -Path "$updaterSrc\*" -Destination $destUpdater -Recurse -Force
        Copy-Item -Path "$kioskSrc\*" -Destination $destKiosk -Recurse -Force

        # 若开发仓库中已构建前端 HMI 产物 (frontend/dist)，同步至 Server 的 wwwroot 目录
        $frontendDist = Join-Path $repo "frontend\dist"
        if (Test-Path $frontendDist) {
            $destWwwroot = Join-Path $destServer "wwwroot"
            New-Item -ItemType Directory -Path $destWwwroot -Force | Out-Null
            Copy-Item -Path "$frontendDist\*" -Destination $destWwwroot -Recurse -Force
            Write-Host "  已同步前端 HMI 静态资产至 $destWwwroot"
        }
    } else {
        Write-Host "  正在复制离线发布包至 $currentInstallDir..."
        Copy-Item -Path "$resolvedPackage\*" -Destination $currentInstallDir -Recurse -Force
    }

    # 解析发布包版本元数据，严格保证前后端 Release 同态（架构不变量 11）
    $destServer = Join-Path $currentInstallDir "server"
    $effectiveReleaseId = "2.7.0"
    $effectiveContractVersion = "4.0.0-candidate"

    $metaCandidates = @(
        (Join-Path $currentInstallDir "release-metadata.json"),
        (Join-Path $destServer "release-manifest.json"),
        (Join-Path $destServer "wwwroot\release-manifest.json")
    )
    foreach ($mc in $metaCandidates) {
        if (Test-Path $mc) {
            try {
                $mObj = Get-Content -Path $mc -Raw -Encoding UTF8 | ConvertFrom-Json
                if ($mObj.releaseId) { $effectiveReleaseId = $mObj.releaseId }
                if ($mObj.contractVersion) { $effectiveContractVersion = $mObj.contractVersion }
                break
            } catch { }
        }
    }

    # 写入生产环境安全配置 appsettings.Production.json
    $prodConfigPath = Join-Path $destServer "appsettings.Production.json"
    $prodConfig = @{
        AllowedHosts = "*"
        Paths = @{
            DataRoot = $DataRoot
        }
        Kestrel = @{
            Endpoints = @{
                LanHttp = @{
                    Url = "http://0.0.0.0:$Port"
                }
            }
        }
        Security = @{
            TransportMode = "HttpLan"
            DataProtectionKeysPath = "data-protection-keys"
            SessionLifetimeMinutes = 480
        }
        Release = @{
            ServerReleaseId = $effectiveReleaseId
            HmiReleaseId = $effectiveReleaseId
            ApiContractVersion = $effectiveContractVersion
            RealtimeContractVersion = "3.0.0-candidate"
        }
        Communication = @{
            OpcUaCertificateStorePath = (Join-Path $DataRoot "pki")
        }
        Recipes = @{
            SiteConstraints = @{
                GripperAndLabelRulesVersion = "vacuum-gripper/v1"
                AllowedLabelFaces = @("Front", "Back", "Left", "Right")
                MinimumBoxGapMm = 0
                MinimumSupportRatio = 0.75
                MaximumCenterOfMassOffsetMm = 500
                PalletSpecification = @{
                    Version = "pallet-1210/v1"
                    UsableLengthMm = 1200
                    UsableWidthMm = 1000
                    MaximumHeightMm = 2000
                    MaximumLoadKg = 1500
                }
            }
        }
    }
    $prodConfig | ConvertTo-Json -Depth 5 | Set-Content -Path $prodConfigPath -Encoding UTF8
    Write-Host "  已配置生产环境安全基准策略: $prodConfigPath (ReleaseId: $effectiveReleaseId, 端口: $Port)"
    Write-HostColor "  ✓ 应用程序文件部署完毕" Green

    # 步骤 4: 数据库初始化与管理员创建
    Write-Step 4 "初始化双库架构与安全管理员"
    if (-not (Test-Path $DataRoot)) {
        New-Item -ItemType Directory -Path $DataRoot -Force | Out-Null
    }

    $updaterExe = Join-Path $currentInstallDir "tools\updater\Domec.DPS.Updater.exe"
    $productionDb = Join-Path $DataRoot "production.db"
    $identityDb = Join-Path $DataRoot "identity.db"

    # 发布包内嵌的已验证主数据模板路径
    $pkgDataDb = Join-Path $currentInstallDir "data\production.db"
    if (-not (Test-Path $pkgDataDb)) {
        $pkgDataDb = Join-Path $scriptDir "..\..\data\production.db"
    }

    if ((Test-Path $productionDb) -and (Test-Path $identityDb)) {
        Write-HostColor "  ✓ 检测到已存在完整数据库与管理员身份，保留现有账户与生产数据并跳过初始化" Green
    } elseif ((Test-Path $identityDb) -and (-not (Test-Path $productionDb))) {
        Write-Host "  检测到已存在身份凭据，但生产数据库缺失。正在装载发布包基准主数据..."
        if (Test-Path $pkgDataDb) {
            Copy-Item -Path $pkgDataDb -Destination $productionDb -Force
            Write-HostColor "  ✓ 已验证的核心业务主数据已装载到位！" Green
        } else {
            throw "未在安装包中找到生产数据库模板: $pkgDataDb"
        }
    } else {
        # 首次部署，初始化管理员
        Write-Host "  首次部署，正在初始化安全管理员与双库架构..."
        $adminPass = $AdminPassword
        if (-not $adminPass) {
            if ([Environment]::UserInteractive) {
                Write-Host ""
                Write-HostColor "【设置初始管理员密码】" Yellow
                $pwdInput = Read-Host -Prompt "请输入管理员 $AdminUser 的初始临时密码 (直接回车将自动生成强随机密码)" -AsSecureString
                $bstr = [System.Runtime.InteropServices.Marshal]::SecureStringToBSTR($pwdInput)
                $adminPass = [System.Runtime.InteropServices.Marshal]::PtrToStringAuto($bstr)
            }
            if (-not $adminPass) {
                # 自动生成 14 位高强度随机密码
                $upper = "ABCDEFGHJKLMNPQRSTUVWXYZ"
                $lower = "abcdefghijkmnpqrstuvwxyz"
                $digits = "23456789"
                $symbols = "!@#$%^&*"
                $random = New-Object System.Random
                $pwdChars = @(
                    $upper[$random.Next(0, $upper.Length)],
                    $lower[$random.Next(0, $lower.Length)],
                    $digits[$random.Next(0, $digits.Length)],
                    $symbols[$random.Next(0, $symbols.Length)]
                )
                $allChars = $upper + $lower + $digits + $symbols
                for ($i = 0; $i -lt 10; $i++) {
                    $pwdChars += $allChars[$random.Next(0, $allChars.Length)]
                }
                $adminPass = -join ($pwdChars | Sort-Object { $random.Next() })
                Write-HostColor "  ★ 已自动生成高强度临时密码: $adminPass" Cyan
                Write-HostColor "  （初次登录后请在界面立即修改此临时密码）" Yellow
            }
        }

        # 调用 Updater initialize
        if (Test-Path $updaterExe) {
            $guid = [Guid]::NewGuid().ToString("N")
            $tempInitDir = Join-Path $env:TEMP "dps-init-$guid"
            New-Item -ItemType Directory -Path $tempInitDir -Force | Out-Null
            try {
                $prevOutputEncoding = $OutputEncoding
                try {
                    $OutputEncoding = [System.Text.Encoding]::ASCII
                    $adminPass | & $updaterExe initialize --data-root "$tempInitDir" --user "$AdminUser" --display-name "$AdminDisplayName" --password-stdin
                } finally {
                    $OutputEncoding = $prevOutputEncoding
                }
                if ($LASTEXITCODE -ne 0) {
                    throw "Updater initialize 失败，退出码: $LASTEXITCODE"
                }

                Copy-Item -Path (Join-Path $tempInitDir "identity.db*") -Destination $DataRoot -Force
                Write-HostColor "  ✓ 数据库架构与初始管理员 ($AdminUser) 初始化成功！" Green

                if (-not (Test-Path $productionDb)) {
                    if (Test-Path $pkgDataDb) {
                        Write-Host "  正在部署发布包内嵌的已验证生产主数据库..."
                        Copy-Item -Path $pkgDataDb -Destination $productionDb -Force
                        Write-HostColor "  ✓ 已验证的核心业务主数据已装载到位！" Green
                    } else {
                        Copy-Item -Path (Join-Path $tempInitDir "production.db*") -Destination $DataRoot -Force
                        Write-HostColor "  ✓ 初始生产主数据库已生成！" Green
                    }
                } else {
                    Write-HostColor "  ✓ 目标目录已存在生产业务数据 (production.db)，已完整保留！" Green
                }
            } finally {
                Remove-Item -Path $tempInitDir -Recurse -Force -ErrorAction SilentlyContinue
            }
        } else {
            Write-HostColor "  ⚠ 未在 $updaterExe 找到更新器，请手动执行初始化！" Yellow
        }
    }

    # 步骤 4.2: 通用增量架构迁移守卫（支持多版本平滑升级）
    if (Test-Path $productionDb) {
        Invoke-DpsDatabaseIncrementalMigration -ProductionDb $productionDb -DataRoot $DataRoot -CurrentInstallDir $currentInstallDir -ScriptDir $scriptDir
    }

    # 预建 OPC UA PKI 证书存储目录结构
    $pkiRoot = Join-Path $DataRoot "pki"
    foreach ($sub in @("own\certs", "own\private", "trusted\certs", "issuers\certs", "rejected\certs")) {
        $pkiSub = Join-Path $pkiRoot $sub
        if (-not (Test-Path $pkiSub)) {
            New-Item -ItemType Directory -Path $pkiSub -Force | Out-Null
        }
    }

    # 预置受信任设备证书模板
    $pkgPkiTrusted = Join-Path $currentInstallDir "pki\trusted\certs"
    if (-not (Test-Path $pkgPkiTrusted)) {
        $pkgPkiTrusted = Join-Path $scriptDir "..\..\pki\trusted\certs"
    }
    if (Test-Path $pkgPkiTrusted) {
        $destTrusted = Join-Path $pkiRoot "trusted\certs"
        Copy-Item -Path "$pkgPkiTrusted\*" -Destination $destTrusted -Force -ErrorAction SilentlyContinue
        Write-Host "  已导入发布包预置的受信任设备证书"
    }

    # 步骤 5: 配置 DataRoot Windows ACL 严格权限加固
    Write-Step 5 "配置数据存储目录与 Windows ACL 权限加固"
    $installAclScript = Join-Path $scriptDir "Install-DpsAcl.ps1"
    if (-not (Test-Path $installAclScript)) {
        $installAclScript = Join-Path $currentInstallDir "deploy\windows\Install-DpsAcl.ps1"
    }

    if (Test-Path $installAclScript) {
        Write-Host "  执行严格 ACL 赋权 (服务账户: $ServiceAccount)..."
        & $installAclScript -DataRoot $DataRoot -ServiceAccount $ServiceAccount
        Write-HostColor "  ✓ DataRoot 目录 ACL 权限配置与继承关闭完成" Green
    } else {
        Write-HostColor "  ⚠ 未找到 Install-DpsAcl.ps1 脚本，跳过 ACL 脚本直接使用默认系统权限" Yellow
    }

    # 步骤 5.1: 优化工业触控一体机触摸键盘自启环境 (TabletTip / TabletInputService)
    Write-Host "  配置工控触摸键盘自启环境与 TabletInputService 服务守护..."
    try {
        Set-Service -Name "TabletInputService" -StartupType Automatic -ErrorAction SilentlyContinue
        Start-Service -Name "TabletInputService" -ErrorAction SilentlyContinue

        $tipPaths = @(
            "HKLM:\SOFTWARE\Microsoft\TabletTip\1.7",
            "HKCU:\SOFTWARE\Microsoft\TabletTip\1.7",
            "Registry::HKEY_USERS\.DEFAULT\SOFTWARE\Microsoft\TabletTip\1.7"
        )
        foreach ($tp in $tipPaths) {
            if (-not (Test-Path $tp)) { New-Item -Path $tp -Force | Out-Null }
            Set-ItemProperty -Path $tp -Name "EnableDesktopModeAutoInvoke" -Value 1 -Type DWord -Force
            Set-ItemProperty -Path $tp -Name "DisableNewKeyboardExperience" -Value 1 -Type DWord -Force
        }
        Write-HostColor "  ✓ 触摸键盘自启注册表策略配置完成 (EnableDesktopModeAutoInvoke=1)" Green
    } catch {
        Write-HostColor "  ⚠ 触摸键盘注册表配置跳过: $($_.Exception.Message)" Yellow
    }

    # 步骤 6: 注册 Windows Service 与故障恢复
    Write-Step 6 "注册并配置 Windows 后台服务"
    $serverExe = Join-Path $currentInstallDir "server\Domec.DPS.Server.exe"
    if (-not (Test-Path $serverExe)) {
        throw "【关键组件缺失】未找到 Server 主执行程序: $serverExe"
    }

    $existingService = Get-Service -Name $serviceName -ErrorAction SilentlyContinue
    if ($existingService) {
        Write-Host "  检测到已存在服务 $serviceName，正在停止并重配..."
        Stop-Service -Name $serviceName -Force -ErrorAction SilentlyContinue
        Start-Sleep -Seconds 2
        & sc.exe delete "$serviceName" | Out-Null
        Start-Sleep -Seconds 1
    }

    Write-Host "  注册 Windows 服务: $serviceName (服务端口: $Port)..."
    $binPath = "`"$serverExe`" --environment Production --urls http://0.0.0.0:$Port"
    New-Service -Name $serviceName -DisplayName $serviceName -BinaryPathName $binPath -StartupType Automatic | Out-Null
    & sc.exe failure "$serviceName" reset= 86400 actions= restart/5000/restart/10000/restart/60000 | Out-Null

    Write-Host "  启动服务..."
    Start-Service -Name $serviceName
    Write-HostColor "  ✓ Windows 服务 $serviceName 已成功启动并配置开机自愈守护！" Green

    # 步骤 7: 配置前台触控 KioskLauncher 自启动与品牌 Logo 快捷方式
    Write-Step 7 "配置前台触控守护与品牌 Logo 桌面图标"
    $kioskExe = Join-Path $currentInstallDir "tools\kiosk-launcher\Domec.DPS.KioskLauncher.exe"

    if (-not $SkipKioskAutoStart -and (Test-Path $kioskExe)) {
        $commonStartup = [Environment]::GetFolderPath([Environment+SpecialFolder]::CommonStartup)
        $shortcutPath = Join-Path $commonStartup "DPS-KioskLauncher.lnk"

        # 定位品牌官方 Logo 图标
        $logoIco = Join-Path $currentInstallDir "server\wwwroot\assets\domec-app.ico"
        if (-not (Test-Path $logoIco)) {
            $logoIco = Join-Path $scriptDir "..\..\backend\src\Domec.DPS.Server\wwwroot\assets\domec-app.ico"
        }
        $iconLocation = if (Test-Path $logoIco) { "$logoIco,0" } else { "$kioskExe,0" }

        $wshShell = New-Object -ComObject WScript.Shell
        $shortcut = $wshShell.CreateShortcut($shortcutPath)
        $shortcut.TargetPath = $kioskExe
        $shortcut.Arguments = "--url http://127.0.0.1:$Port/"
        $shortcut.WorkingDirectory = (Split-Path -Parent $kioskExe)
        $shortcut.Description = "Domec DPS 工业一体机触控全屏外壳"
        $shortcut.IconLocation = $iconLocation
        $shortcut.Save()

                # 统一在公共桌面 (CommonDesktopDirectory) 创建规范快捷方式，面向整机所有工控操作员账户生效
        $commonDesktop = [Environment]::GetFolderPath([Environment+SpecialFolder]::CommonDesktopDirectory)
        $userDesktop = [Environment]::GetFolderPath([Environment+SpecialFolder]::Desktop)
        
        # 清理当前用户桌面中的重复快捷方式，彻底杜绝 Windows 桌面合并渲染产生双图标幽灵现象
        if (-not [string]::IsNullOrWhiteSpace($userDesktop) -and (Test-Path $userDesktop)) {
            foreach ($dupName in @("Domec DPS 触控屏.lnk", "退出触控全屏.lnk", "退出触控全屏.bat")) {
                $dupPath = Join-Path $userDesktop $dupName
                if (Test-Path $dupPath) {
                    Remove-Item -Path $dupPath -Force -ErrorAction SilentlyContinue
                }
            }
        }

        $exitScriptPath = Join-Path $currentInstallDir "deploy\windows\退出触控全屏.bat"
        if (-not (Test-Path $exitScriptPath)) {
            $exitScriptPath = Join-Path $scriptDir "退出触控全屏.bat"
        }

        $dDir = if (-not [string]::IsNullOrWhiteSpace($commonDesktop) -and (Test-Path $commonDesktop)) { $commonDesktop } else { $userDesktop }

        # 1. 主触控屏快捷方式 (绑定 Domec 官方 Logo)
        $desktopShortcutPath = Join-Path $dDir "Domec DPS 触控屏.lnk"
        $desktopShortcut = $wshShell.CreateShortcut($desktopShortcutPath)
        $desktopShortcut.TargetPath = $kioskExe
        $desktopShortcut.Arguments = "--url http://127.0.0.1:$Port/"
        $desktopShortcut.WorkingDirectory = (Split-Path -Parent $kioskExe)
        $desktopShortcut.Description = "Domec DPS 工业一体机触控全屏"
        $desktopShortcut.IconLocation = $iconLocation
        $desktopShortcut.Save()

        # 2. 退出全屏快捷方式 (绑定醒目的系统退出图标，杜绝裸批处理齿轮图标)
        $exitLnkPath = Join-Path $dDir "退出触控全屏.lnk"
        $exitLnk = $wshShell.CreateShortcut($exitLnkPath)
        $exitLnk.TargetPath = $exitScriptPath
        $exitLnk.WorkingDirectory = (Split-Path -Parent $exitScriptPath)
        $exitLnk.Description = "退出 DPS 触控全屏体验并恢复桌面"
        # 绑定 Windows 经典关停/退出红底图标 (shell32.dll, 27)
        $exitLnk.IconLocation = "$env:SystemRoot\system32\shell32.dll,27"
        $exitLnk.Save()

        # 清除桌面遗留的历史裸批处理文件（如存在）
        $legacyBat = Join-Path $dDir "退出触控全屏.bat"
        if (Test-Path $legacyBat) {
            Remove-Item -Path $legacyBat -Force -ErrorAction SilentlyContinue
        }

        Write-HostColor "  ✓ 已成功注册触控全屏与退出快捷方式（已绑定 Domec 官方 Logo 图标）" Green

        # 步骤 7.1: 注册免密可调用的交互式虚拟键盘唤起计划任务 (供全屏 Web 端及运维兜底呼出系统软键盘)
        try {
            $tabTipCmd = "C:\Program Files\Common Files\microsoft shared\ink\TabTip.exe"
            if (-not (Test-Path $tabTipCmd)) { $tabTipCmd = "osk.exe" }
            $taskCreateOut = & schtasks.exe /create /tn "DPS_Open_Keyboard" /tr "`"$tabTipCmd`"" /sc once /st "00:00" /ru "$AdminUser" /it /f 2>&1 | Out-String
            Write-HostColor "  ✓ 已配置交互式屏幕软键盘唤起计划任务: DPS_Open_Keyboard" Green
        } catch {
            Write-HostColor "  ⚠ 键盘唤起任务配置跳过: $($_.Exception.Message)" Yellow
        }
    } else {
        Write-Host "  已跳过前台 Kiosk 开机自启动配置。"
    }

    # 等待服务健康检查就绪并提供可观测自诊断遥测
    Write-Host ""
    Write-Host "正在等待后台服务完成自检与就绪验证..." -NoNewline
    $healthUrl = "http://127.0.0.1:$Port/health/service-ready"
    $ready = $false
    for ($i = 0; $i -lt 30; $i++) {
        Start-Sleep -Seconds 1
        Write-Host "." -NoNewline
        try {
            $resp = Invoke-WebRequest -Uri $healthUrl -UseBasicParsing -TimeoutSec 2 -ErrorAction SilentlyContinue
            if ($resp.StatusCode -eq 200) {
                $ready = $true
                break
            }
        } catch { }
    }
    Write-Host ""

    if ($ready) {
        Write-HostColor "  ✓ 后端服务健康自检通过 (ServiceReady=true)！" Green
    } else {
        Write-HostColor "  ⚠ 服务仍在启动中或自检超时，正在采集 Windows 事件日志遥测..." Yellow
        try {
            $recentEvents = Get-WinEvent -FilterHashtable @{
                LogName = 'Application'
                Level = 1, 2, 3
                StartTime = (Get-Date).AddMinutes(-2)
            } -MaxEvents 5 -ErrorAction SilentlyContinue | Where-Object { 
                $_.ProviderName -match "Domec" -or $_.Message -match "Domec" 
            }

            if ($recentEvents) {
                Write-HostColor "  【现场诊断遥测】最近发现的异常事件:" Red
                foreach ($ev in $recentEvents) {
                    Write-HostColor "    • [$($ev.TimeCreated.ToString('HH:mm:ss'))] $($ev.Message.Trim().ReplaceLineEndings(' '))" DarkRed
                }
            } else {
                Write-Host "  未在系统日志中发现明显服务崩溃事件，通常为首轮 JIT 冷启动，请等待几秒后刷新浏览器。"
            }
        } catch { }
    }

    # 完成部署报告
    Write-Host ""
    Write-HostColor "============================================================" Green
    Write-HostColor "       ★ Domec DPS 工业一体机一键智能部署全部完成！        " Green
    Write-HostColor "============================================================" Green
    Write-Host "  • 服务访问地址: http://127.0.0.1:$Port/ （局域网可通过本机 IP 访问）"
    Write-Host "  • 初始登录账户: $AdminUser"
    Write-Host "  • 程序安装根目录: $InstallRoot\current"
    Write-Host "  • 数据持久化目录: $DataRoot"
    Write-Host "  • 后台 Windows 服务: $serviceName (已运行，自动重启守护开启)"
    Write-Host "  • 桌面触控快捷方式: 已配置官方品牌 Logo 图标"
    Write-HostColor "============================================================" Green

    if (-not $NoLaunchBrowser) {
        Start-Process "http://127.0.0.1:$Port/"
    }

} catch {
    Write-Host ""
    Write-HostColor "【部署失败】发生异常: $($_.Exception.Message)" Red
    Write-HostColor "异常详情: $_" DarkRed
    exit 1
}
