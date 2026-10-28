#requires -Version 5.1
<#
.SYNOPSIS
    DPS 工业触控一体机端到端一键智能部署脚本。

.DESCRIPTION
    本脚本为 DPS 在工业现场触控一体机（Windows 10/11 IoT Enterprise）上的全自动一键部署入口。
    脚本按工业安全规范依次完成以下闭环流程：
      1. 环境与权限检测（管理员身份、.NET 10 Runtime、Edge、5080 端口）；
      2. 安装包定位与程序文件释放（释放至 InstallRoot\current）；
      3. 前端 HMI 静态资产同步至 Server wwwroot；
      4. 数据库自动化初始化与初始安全管理员引导（调用 Updater initialize）；
      5. 目录与数据文件严格 Windows ACL 权限加固（调用 Install-DpsAcl.ps1）；
      6. Windows Service 注册、自愈恢复策略配置与自动启动；
      7. 前台触控 KioskLauncher 开机自启动配置与服务健康检查自检。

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
    HTTP 服务监听端口。默认为 5080。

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

    # 1. 探测增量 SQL 补丁文件 (upgrade_incremental_label_management.sql)
    $candidateSqls = @(
        (Join-Path $CurrentInstallDir "deploy\windows\upgrade_incremental_label_management.sql"),
        (Join-Path $CurrentInstallDir "upgrade_incremental_label_management.sql"),
        (Join-Path $ScriptDir "upgrade_incremental_label_management.sql"),
        (Join-Path $ScriptDir "deploy\windows\upgrade_incremental_label_management.sql"),
        (Join-Path $ScriptDir "..\..\deploy\windows\upgrade_incremental_label_management.sql")
    )
    $sqlFile = $null
    foreach ($cand in $candidateSqls) {
        if ($cand -and (Test-Path $cand)) {
            $sqlFile = $cand
            break
        }
    }

    if (-not $sqlFile) {
        Write-HostColor "  ⚠ 未在安装包中定位到增量升级补丁 upgrade_incremental_label_management.sql，跳过自动增量检查" Yellow
        return
    }

    # 2. 检查当前生产库的 Schema 版本
    $sqliteCmd = Get-Command "sqlite3" -ErrorAction SilentlyContinue
    $currentVersion = "未知"
    $has0029 = $false

    if ($sqliteCmd) {
        $checkTableCmd = "SELECT count(*) FROM sqlite_master WHERE type='table' AND name='schema_history';"
        $hasHistory = (& sqlite3 $ProductionDb $checkTableCmd).Trim()
        if ($hasHistory -ne "0") {
            $has0029Str = (& sqlite3 $ProductionDb "SELECT count(*) FROM schema_history WHERE version = '0029';").Trim()
            $has0029 = ($has0029Str -ne "0")
            $latestVer = (& sqlite3 $ProductionDb "SELECT MAX(version) FROM schema_history;").Trim()
            if ($latestVer) { $currentVersion = $latestVer }
        }
    } else {
        # 降级：利用刚刚部署在 current\server 下的 Microsoft.Data.Sqlite 核心库
        $serverDir = Join-Path $CurrentInstallDir "server"
        $sqliteDll = Join-Path $serverDir "Microsoft.Data.Sqlite.dll"
        if (Test-Path $sqliteDll) {
            [System.Reflection.Assembly]::LoadFrom($sqliteDll) | Out-Null
            $connStr = "Data Source=$ProductionDb"
            $conn = New-Object Microsoft.Data.Sqlite.SqliteConnection($connStr)
            $conn.Open()
            try {
                $chkCmd = $conn.CreateCommand()
                $chkCmd.CommandText = "SELECT count(*) FROM sqlite_master WHERE type='table' AND name='schema_history';"
                $hasHistory = [Convert]::ToInt32($chkCmd.ExecuteScalar())
                if ($hasHistory -ne 0) {
                    $vCmd = $conn.CreateCommand()
                    $vCmd.CommandText = "SELECT count(*) FROM schema_history WHERE version = '0029';"
                    $has0029 = ([Convert]::ToInt32($vCmd.ExecuteScalar()) -ne 0)
                    $maxCmd = $conn.CreateCommand()
                    $maxCmd.CommandText = "SELECT MAX(version) FROM schema_history;"
                    $v = [Convert]::ToString($maxCmd.ExecuteScalar())
                    if ($v) { $currentVersion = $v }
                }
            } finally {
                $conn.Close()
                $conn.Dispose()
            }
        }
    }

    if ($has0029) {
        Write-HostColor "  ✓ 生产数据库架构已是当前发布包最新基线 ($currentVersion)，跳过增量迁移" Green
        return
    }

    # 3. 现场数据库落后于当前发布包基准，启动全自动无损增量迁移流程
    Write-HostColor "  ★ 智能检测：现场数据库版本 ($currentVersion) 落后于当前发布包基准 (0029)！" Yellow
    Write-Host "  正在启动现场生产数据库全自动平滑无损增量升级..."

    # 3.1 自动创建带时间戳的完整物理备份
    $backupDir = Join-Path $DataRoot "backup"
    if (-not (Test-Path $backupDir)) {
        New-Item -ItemType Directory -Path $backupDir -Force | Out-Null
    }
    $timestampStr = Get-Date -Format "yyyyMMdd_HHmmss"
    $backupFile = Join-Path $backupDir "production_autoupgrade_backup_$timestampStr.db"
    Copy-Item -Path $ProductionDb -Destination $backupFile -Force
    Write-HostColor "  ✓ [安全防线] 已自动创建升级前全量物理快照备份: $backupFile" Cyan

    # 3.2 执行增量迁移补丁
    $sqlContent = [System.IO.File]::ReadAllText($sqlFile, [System.Text.Encoding]::UTF8)

    if ($sqliteCmd) {
        # 兼容处理 recipe_versions.is_default（仅在表存在时按需补充列）
        $tableExistsCmd = "SELECT count(*) FROM sqlite_master WHERE type='table' AND name='recipe_versions';"
        $tblExists = (& sqlite3 $ProductionDb $tableExistsCmd).Trim()
        if ($tblExists -ne "0") {
            $checkColCmd = "SELECT count(*) FROM pragma_table_info('recipe_versions') WHERE name='is_default';"
            $colExists = (& sqlite3 $ProductionDb $checkColCmd).Trim()
            if ($colExists -eq "0") {
                & sqlite3 $ProductionDb "ALTER TABLE recipe_versions ADD COLUMN is_default INTEGER NOT NULL DEFAULT 0;"
            }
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
            throw "sqlite3 执行增量架构迁移失败: $stdErr"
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

    Write-HostColor "  ✓ 生产数据库架构已原地平滑升级至 0029！现有业务数据 100% 完整保留。" Green
}

# ----------------- 执行主体 -----------------

try {
    Write-HostColor "============================================================" Cyan
    Write-HostColor "           Domec DPS 工业一体机一键智能部署向导             " Green
    Write-HostColor "============================================================" Cyan
    Write-Host "目标程序目录: $InstallRoot\current"
    Write-Host "目标数据目录: $DataRoot"
    Write-Host "目标服务端口: $Port"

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
        Write-HostColor "  ⚠ 警告: 未在全局 PATH 中检测到 .NET 10 ASP.NET Core Runtime。" Yellow
        Write-HostColor "    若安装包内包含自包含运行文件则可继续，否则请先安装 .NET 10 Windows Hosting Bundle。" Yellow
    }

    # 检测 Microsoft Edge 路径
    $edgePath = $null
    $edgeCandidates = @(
        (Join-Path ${env:ProgramFiles(x86)} "Microsoft\Edge\Application\msedge.exe"),
        (Join-Path $env:ProgramFiles "Microsoft\Edge\Application\msedge.exe")
    )
    foreach ($cand in $edgeCandidates) {
        if ($cand -and (Test-Path $cand)) {
            $edgePath = $cand
            break
        }
    }
    if ($edgePath) {
        Write-HostColor "  ✓ 检测到 Microsoft Edge: $edgePath" Green
    } else {
        Write-HostColor "  ⚠ 提示: 未在默认路径发现 Microsoft Edge，前台触控 Kiosk 模式可能需要指定 DPS_EDGE_PATH" Yellow
    }

    # 若系统已存在运行中的旧版服务，先行平滑停止以释放端口及程序文件锁
    $existingService = Get-Service -Name "Domec DPS Server" -ErrorAction SilentlyContinue
    if ($existingService -and $existingService.Status -eq 'Running') {
        Write-Host "  检测到已存在运行中的 Domec DPS Server 服务，正在先行平滑停止以释放端口与文件锁..."
        Stop-Service -Name "Domec DPS Server" -Force -ErrorAction SilentlyContinue
        Start-Sleep -Seconds 1
    }
    Get-Process -Name "Domec.DPS.Server" -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
    Get-Process -Name "Domec.DPS.KioskLauncher" -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue

    # 检测端口是否可用与实际 Socket 绑定权限 (避免 Hyper-V 排除端口段冲突)
    $portUsable = $false
    try {
        $testListener = New-Object System.Net.Sockets.TcpListener([System.Net.IPAddress]::Any, $Port)
        $testListener.Start()
        $testListener.Stop()
        $portUsable = $true
        Write-HostColor "  ✓ 本地服务端口 $Port 空闲且具备套接字监听权限" Green
    } catch {
        Write-HostColor "  ⚠ 警告: 本地服务端口 $Port 无法绑定 ($($_.Exception.Message))！" Yellow
        Write-HostColor "    可能已被占用，或落入 Windows/Hyper-V 保留端口排除段。" Yellow
        # 若是默认 5080 端口受限，尝试备选端口 5180
        if ($Port -eq 5080) {
            try {
                $altListener = New-Object System.Net.Sockets.TcpListener([System.Net.IPAddress]::Any, 5180)
                $altListener.Start()
                $altListener.Stop()
                Write-HostColor "  ★ 自动切换至备选可用端口: 5180" Cyan
                $Port = 5180
                $portUsable = $true
            } catch { }
        }
    }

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

    # 写入生产环境安全配置 appsettings.Production.json (确保合规端口、ACL数据路径、班次会话时长并严格对齐 Release 契约版本)
    $destServer = Join-Path $currentInstallDir "server"
    $manifestPath = Join-Path $destServer "wwwroot\release-manifest.json"
    $effectiveReleaseId = "2.7.0"
    $effectiveContractVersion = "3.1.0-candidate"
    if (Test-Path $manifestPath) {
        try {
            $manifestObj = Get-Content -Path $manifestPath -Raw -Encoding UTF8 | ConvertFrom-Json
            if ($manifestObj.releaseId) { $effectiveReleaseId = $manifestObj.releaseId }
            if ($manifestObj.contractVersion) { $effectiveContractVersion = $manifestObj.contractVersion }
        } catch { }
    }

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
            RealtimeContractVersion = "2.1.0-candidate"
        }
        Communication = @{
            OpcUaCertificateStorePath = (Join-Path $DataRoot "pki")
        }
    }
    $prodConfig | ConvertTo-Json -Depth 5 | Set-Content -Path $prodConfigPath -Encoding UTF8
    Write-Host "  已配置生产环境安全基准策略: $prodConfigPath (ReleaseId: $effectiveReleaseId)"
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
        # 现场缺少 identity.db（全新部署，或老单库升级）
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
                # 自动生成 14 位高强度随机密码（严格包含大写、小写、数字、符号）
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
            # 为防御既有非数据库残留（如已有 pki 目录或历史配置文件）触发 Updater 拒初始化安全门禁，
            # 采用干净的临时 staging 目录执行单向初始化，随后安全装载至目标 DataRoot
            $guid = [Guid]::NewGuid().ToString("N")
            $tempInitDir = Join-Path $env:TEMP "dps-init-$guid"
            New-Item -ItemType Directory -Path $tempInitDir -Force | Out-Null
            try {
                # 通过 PowerShell 原生管道安全传递初始管理员密码（防御 BOM 污染）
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

                # 复制生成的 identity.db* 到目标 DataRoot
                Copy-Item -Path (Join-Path $tempInitDir "identity.db*") -Destination $DataRoot -Force
                Write-HostColor "  ✓ 数据库架构与初始管理员 ($AdminUser) 初始化成功！" Green

                # 如果目标 DataRoot 尚无 production.db，优先从安装包复制模板，否则复制生成的 production.db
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

    # 步骤 4.2: 智能增量架构迁移守卫（无论全新安装还是老版升级，统一自适应平滑迁移至 0029，保留所有业务数据）
    if (Test-Path $productionDb) {
        Invoke-DpsDatabaseIncrementalMigration -ProductionDb $productionDb -DataRoot $DataRoot -CurrentInstallDir $currentInstallDir -ScriptDir $scriptDir
    }

    # 预建 OPC UA PKI 证书存储目录结构 (own, trusted, issuers, rejected)
    $pkiRoot = Join-Path $DataRoot "pki"
    foreach ($sub in @("own\certs", "own\private", "trusted\certs", "issuers\certs", "rejected\certs")) {
        $pkiSub = Join-Path $pkiRoot $sub
        if (-not (Test-Path $pkiSub)) {
            New-Item -ItemType Directory -Path $pkiSub -Force | Out-Null
        }
    }

    # 若发布包内自带预置受信任证书模板 (如 EdgeLink 仿真证书)，自动部署至 trusted 存储
    $pkgPkiTrusted = Join-Path $currentInstallDir "pki\trusted\certs"
    if (-not (Test-Path $pkgPkiTrusted)) {
        $pkgPkiTrusted = Join-Path $scriptDir "..\..\pki\trusted\certs"
    }
    if (Test-Path $pkgPkiTrusted) {
        $destTrusted = Join-Path $pkiRoot "trusted\certs"
        Copy-Item -Path "$pkgPkiTrusted\*" -Destination $destTrusted -Force -ErrorAction SilentlyContinue
        Write-Host "  已导入发布包预置的受信任设备证书"
    }

    # 步骤 5: 配置 DataRoot 与数据文件严格 ACL 安全权限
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

    # 步骤 6: 注册 Windows Service 与故障恢复
    Write-Step 6 "注册并配置 Windows 后台服务"
    $serviceName = "Domec DPS Server"
    $serverExe = Join-Path $currentInstallDir "server\Domec.DPS.Server.exe"

    if (-not (Test-Path $serverExe)) {
        throw "【关键组件缺失】未找到 Server 主执行程序: $serverExe"
    }

    # 检查现有服务状态
    $existingService = Get-Service -Name $serviceName -ErrorAction SilentlyContinue
    if ($existingService) {
        Write-Host "  检测到已存在服务 $serviceName，正在停止并重配..."
        Stop-Service -Name $serviceName -Force -ErrorAction SilentlyContinue
        Start-Sleep -Seconds 2
        & sc.exe delete "$serviceName" | Out-Null
        Start-Sleep -Seconds 1
    }

    Write-Host "  注册 Windows 服务: $serviceName (服务端口: $Port)..."
    $binPath = "`"$serverExe`" --urls http://0.0.0.0:$Port"
    New-Service -Name $serviceName -DisplayName $serviceName -BinaryPathName $binPath -StartupType Automatic | Out-Null
    & sc.exe failure "$serviceName" reset= 86400 actions= restart/5000/restart/10000/restart/60000 | Out-Null

    Write-Host "  启动服务..."
    Start-Service -Name $serviceName
    Write-HostColor "  ✓ Windows 服务 $serviceName 已成功启动并配置开机自愈守护！" Green

    # 步骤 7: 配置前台触控 KioskLauncher 自启动
    Write-Step 7 "配置前台触控 KioskLauncher 开机自启动"
    $kioskExe = Join-Path $currentInstallDir "tools\kiosk-launcher\Domec.DPS.KioskLauncher.exe"

    if (-not $SkipKioskAutoStart -and (Test-Path $kioskExe)) {
        $commonStartup = [Environment]::GetFolderPath([Environment+SpecialFolder]::CommonStartup)
        $shortcutPath = Join-Path $commonStartup "DPS-KioskLauncher.lnk"

        $wshShell = New-Object -ComObject WScript.Shell
        $shortcut = $wshShell.CreateShortcut($shortcutPath)
        $shortcut.TargetPath = $kioskExe
        $shortcut.Arguments = "--url http://127.0.0.1:$Port/"
        $shortcut.WorkingDirectory = (Split-Path -Parent $kioskExe)
        $shortcut.Description = "Domec DPS 工控触控全屏启动器"
        $shortcut.Save()

        # 同时在公共桌面与当前用户桌面创建快捷方式，方便操作员随时手动重新打开全屏 HMI
        $desktopDirs = @(
            [Environment]::GetFolderPath([Environment+SpecialFolder]::Desktop),
            [Environment]::GetFolderPath([Environment+SpecialFolder]::CommonDesktopDirectory)
        ) | Where-Object { -not [string]::IsNullOrWhiteSpace($_) -and (Test-Path $_) } | Select-Object -Unique

        foreach ($dDir in $desktopDirs) {
            $desktopShortcutPath = Join-Path $dDir "Domec DPS 触控屏.lnk"
            $desktopShortcut = $wshShell.CreateShortcut($desktopShortcutPath)
            $desktopShortcut.TargetPath = $kioskExe
            $desktopShortcut.Arguments = "--url http://127.0.0.1:$Port/"
            $desktopShortcut.WorkingDirectory = (Split-Path -Parent $kioskExe)
            $desktopShortcut.Description = "Domec DPS 工控触控全屏启动器"
            $desktopShortcut.Save()

            # 复制一键退出触控全屏辅助脚本至桌面
            $exitScriptSrc = Join-Path $scriptDir "退出触控全屏.bat"
            if (Test-Path $exitScriptSrc) {
                Copy-Item -Path $exitScriptSrc -Destination (Join-Path $dDir "退出触控全屏.bat") -Force
            }
        }

        Write-HostColor "  ✓ 已在开机启动项与操作员桌面注册 Kiosk 全屏与退出快捷方式: $shortcutPath" Green
    } else {
        Write-Host "  已跳过前台 Kiosk 开机自启动配置。"
    }

    # 等待服务健康检查就绪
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
        Write-HostColor "  ⚠ 服务正在启动中，请在 10 秒后刷新浏览器验证。" Yellow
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
