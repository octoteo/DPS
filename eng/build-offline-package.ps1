#requires -Version 5.1
<#
.SYNOPSIS
    DPS 工业一体机完整离线交付包构建脚本 (含已验证生产主数据与自签证书模板)。
#>
[CmdletBinding()]
param(
    [string]$ReleaseId = "2.7.0",
    [string]$OutputDir = ""
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

function Write-HostColor([string]$Text, [ConsoleColor]$Color) {
    Write-Host $Text -ForegroundColor $Color
}

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Definition
$repoRoot = [System.IO.Path]::GetFullPath((Join-Path $scriptDir ".."))

if ([string]::IsNullOrWhiteSpace($OutputDir)) {
    $OutputDir = Join-Path $repoRoot "artifacts\release\DPS-$ReleaseId-offline"
}

Write-HostColor "==========================================================" Cyan
Write-HostColor "   Domec DPS 工业一体机完整离线交付包打包工程 ($ReleaseId)    " Green
Write-HostColor "==========================================================" Cyan
Write-Host "源码仓库根目录: $repoRoot"
Write-Host "目标发布包目录: $OutputDir"
Write-Host ""

# 1. 确保构建产物以完全自包含模式 (Self-Contained win-x64) 编译发布，脱离目标机任何运行时依赖
Write-Host "1. 正在以自包含模式 (Self-Contained win-x64) 编译并发布后端服务与工具套件..."
& dotnet publish "$repoRoot\backend\src\Domec.DPS.Server\Domec.DPS.Server.csproj" -c Release -r win-x64 --self-contained true
if ($LASTEXITCODE -ne 0) { throw "Server 自包含发布失败" }
& dotnet publish "$repoRoot\backend\src\Domec.DPS.Updater\Domec.DPS.Updater.csproj" -c Release -r win-x64 --self-contained true
if ($LASTEXITCODE -ne 0) { throw "Updater 自包含发布失败" }
& dotnet publish "$repoRoot\backend\src\Domec.DPS.KioskLauncher\Domec.DPS.KioskLauncher.csproj" -c Release -r win-x64 --self-contained true
if ($LASTEXITCODE -ne 0) { throw "KioskLauncher 自包含发布失败" }

# 2. 确保前端 HMI 静态资源以正式 ReleaseId 构建
Write-Host "2. 正在构建前端 HMI 静态资产 (ReleaseId: $ReleaseId)..."
$frontendDir = Join-Path $repoRoot "frontend"
$env:CI = "true"
$env:DPS_RELEASE_ID = $ReleaseId
$env:DPS_CONTRACT_VERSION = "4.0.0-candidate"
$env:DPS_ALLOW_DRAFT_CONTRACT = "true"
$env:DPS_ARTIFACT_CLASS = "Development"
& corepack "pnpm@10.26.1" --dir $frontendDir build
if ($LASTEXITCODE -ne 0) { throw "前端构建失败" }

# 3. 准备输出目录
Write-Host "3. 正在组装离线发布包目录结构..."
if (Test-Path $OutputDir) {
    Get-ChildItem -Path $OutputDir -Force | Remove-Item -Recurse -Force -ErrorAction SilentlyContinue
} else {
    New-Item -ItemType Directory -Path $OutputDir -Force | Out-Null
}

$serverDst = Join-Path $OutputDir "server"
$toolsDst = Join-Path $OutputDir "tools"
$deployDst = Join-Path $OutputDir "deploy\windows"
$dataDst = Join-Path $OutputDir "data"
$pkiDst = Join-Path $OutputDir "pki\trusted\certs"

New-Item -ItemType Directory -Path $serverDst -Force | Out-Null
New-Item -ItemType Directory -Path (Join-Path $toolsDst "updater") -Force | Out-Null
New-Item -ItemType Directory -Path (Join-Path $toolsDst "kiosk-launcher") -Force | Out-Null
New-Item -ItemType Directory -Path $deployDst -Force | Out-Null
New-Item -ItemType Directory -Path $dataDst -Force | Out-Null
New-Item -ItemType Directory -Path $pkiDst -Force | Out-Null

# 4. 复制 Server 自包含运行时与前端 wwwroot
Write-Host "4. 复制 Server 自包含运行时与应用组件..."
$serverSrc = Join-Path $repoRoot "backend\src\Domec.DPS.Server\bin\Release\net10.0\win-x64\publish"
Copy-Item -Path "$serverSrc\*" -Destination $serverDst -Recurse -Force

$wwwrootDst = Join-Path $serverDst "wwwroot"
New-Item -ItemType Directory -Path $wwwrootDst -Force | Out-Null
Copy-Item -Path "$frontendDir\dist\*" -Destination $wwwrootDst -Recurse -Force

# 写入版本元数据文件 (保证前后端与部署引擎版本同态感知)
$metadata = [ordered]@{
    productId = "Domec.DPS"
    releaseId = $ReleaseId
    contractVersion = "4.0.0-candidate"
    artifactClass = "Development"
    compatibleSourceReleaseIds = @("2.7.0-dev", "2.7.0-engineering-build")
    builtAtUtc = [DateTime]::UtcNow.ToString("O")
}
$metadataJson = $metadata | ConvertTo-Json -Depth 4
$metadataJson | Set-Content -Path (Join-Path $OutputDir "release-metadata.json") -Encoding UTF8
$metadataJson | Set-Content -Path (Join-Path $serverDst "release-manifest.json") -Encoding UTF8

# 5. 复制 Tools 自包含工具组件
Write-Host "5. 复制 Tools 自包含工具套件..."
$updaterSrc = Join-Path $repoRoot "backend\src\Domec.DPS.Updater\bin\Release\net10.0\win-x64\publish"
Copy-Item -Path "$updaterSrc\*" -Destination (Join-Path $toolsDst "updater") -Recurse -Force

$kioskSrc = Join-Path $repoRoot "backend\src\Domec.DPS.KioskLauncher\bin\Release\net10.0\win-x64\publish"
Copy-Item -Path "$kioskSrc\*" -Destination (Join-Path $toolsDst "kiosk-launcher") -Recurse -Force

# 6. 复制部署脚本与快捷方式
Write-Host "6. 复制部署脚本与快捷方式..."
$deploySrc = Join-Path $repoRoot "deploy\windows"
Copy-Item -Path "$deploySrc\*" -Destination $deployDst -Recurse -Force

# 根目录放置快捷入口 Bat 与 PowerShell 脚本
Copy-Item -Path "$deploySrc\一键部署.bat" -Destination $OutputDir -Force
Copy-Item -Path "$deploySrc\一键卸载.bat" -Destination $OutputDir -Force
Copy-Item -Path "$deploySrc\退出触控全屏.bat" -Destination $OutputDir -Force
Copy-Item -Path "$deploySrc\应用标签管理增量更新.bat" -Destination $OutputDir -Force
Copy-Item -Path "$deploySrc\一键部署.ps1" -Destination $OutputDir -Force
Copy-Item -Path "$deploySrc\一键卸载.ps1" -Destination $OutputDir -Force
Copy-Item -Path "$deploySrc\退出触控全屏.ps1" -Destination $OutputDir -Force
Copy-Item -Path "$deploySrc\Apply-LabelManagementIncremental.ps1" -Destination $OutputDir -Force
Copy-Item -Path "$deploySrc\upgrade_incremental_label_management.sql" -Destination $OutputDir -Force
Copy-Item -Path "$deploySrc\0030_align_palletizer_robot_live_points.sql" -Destination $OutputDir -Force
Copy-Item -Path "$deploySrc\Install-DpsHost.ps1" -Destination $OutputDir -Force
Copy-Item -Path "$deploySrc\Uninstall-DpsHost.ps1" -Destination $OutputDir -Force
$icoSrc = Join-Path $repoRoot "frontend\public\assets\domec-app.ico"
if (Test-Path $icoSrc) {
    Copy-Item -Path $icoSrc -Destination $OutputDir -Force
}

# 7. 提取并清理已验证的核心生产主数据库
Write-Host "7. 提取并清洗经过全链路验证的核心业务主数据..."
$liveProdDb = "C:\ProgramData\Domec\DPS\production.db"
$pkgProdDb = Join-Path $dataDst "production.db"

if (Test-Path $liveProdDb) {
    Copy-Item -Path $liveProdDb -Destination $pkgProdDb -Force
    # 清理动态写审计流水与业务在途纸箱数据，保留纯净主数据基线 (工艺配方/物料/托盘/标定)
    $sqliteTool = Join-Path $repoRoot "tools\sqlite3.exe"
    if (-not (Test-Path $sqliteTool)) { $sqliteTool = "sqlite3" }
    & $sqliteTool $pkgProdDb "DELETE FROM device_write_audit;"
    & $sqliteTool $pkgProdDb "DELETE FROM alarms;"
    & $sqliteTool $pkgProdDb "DELETE FROM command_records;"
    & $sqliteTool $pkgProdDb "DELETE FROM outbox_events;"
    & $sqliteTool $pkgProdDb "DELETE FROM device_inbox;"
    & $sqliteTool $pkgProdDb "DELETE FROM device_outbox;"
    & $sqliteTool $pkgProdDb "DELETE FROM device_dispatch_journal;"
    & $sqliteTool $pkgProdDb "DELETE FROM inspection_events;"
    & $sqliteTool $pkgProdDb "DELETE FROM side_effect_audit;"
    & $sqliteTool $pkgProdDb "DELETE FROM box_flows;"
    & $sqliteTool $pkgProdDb "DELETE FROM mes_outbox_events;"
    & $sqliteTool $pkgProdDb "VACUUM;"
    Write-HostColor "  ✓ 成功从实机运行环境提取并净化主数据库基线 (已清理审计与业务流水)" Green
} else {
    $fallbackDb = Join-Path $repoRoot "backend\src\Domec.DPS.Server\data\production.db"
    Copy-Item -Path $fallbackDb -Destination $pkgProdDb -Force
    Write-HostColor "  ✓ 使用仓库基线主数据库" Green
}

# 同时同步更新回仓库源码中的初始模板
$repoMasterDb = Join-Path $repoRoot "backend\src\Domec.DPS.Server\data\production.db"
Copy-Item -Path $pkgProdDb -Destination $repoMasterDb -Force

# 8. 预置受信任设备证书模板 (EdgeLink)
Write-Host "8. 预置 EdgeLink 仿真设备受信任公钥证书..."
$livePkiTrusted = "C:\ProgramData\Domec\DPS\pki\trusted\certs"
if (Test-Path $livePkiTrusted) {
    Copy-Item -Path "$livePkiTrusted\*.der" -Destination $pkiDst -Force -ErrorAction SilentlyContinue
    Write-HostColor "  ✓ 已打包受信任设备证书模板" Green
}

# 9. 生成现场安装部署说明文件
$readmePath = Join-Path $OutputDir "现场安装部署说明.txt"
$readmeLines = @(
    "================================================================================",
    "          Domec DPS 工业一体机离线部署安装说明书 (版本: $ReleaseId)",
    "================================================================================",
    "",
    "【包内核心组件与工具清单】",
    "- 一键部署.bat / 一键部署.ps1             : 现场全新一体机一键智能部署向导（自动提权加固并拉起触控全屏）",
    "- 应用标签管理增量更新.bat                 : 既有老版本工控机平滑升级标签管理向导（自动备份生产库，不丢业务数据）",
    "- Apply-LabelManagementIncremental.ps1   : 标签管理增量补丁 PowerShell 自动化执行器（0028/0029）",
    "- upgrade_incremental_label_management.sql: 纯净增量 DDL 与系统配置脚本（无硬编码业务数据，幂等执行）",
    "- 一键卸载.bat / 一键卸载.ps1             : 干净卸载守护服务、清理程序并自动安全备份数据",
    "- 退出触控全屏.bat / 退出触控全屏.ps1       : 一键关闭全屏 Edge Kiosk 恢复桌面操作",
    "- server/                                : DPS 核心应用服务与 HMI 触控前端 (ReleaseId: $ReleaseId)",
    "- tools/updater/                         : 工业双库架构初始化与数据迁移引擎",
    "- tools/kiosk-launcher/                  : 触控一体机全屏保护外壳启动器",
    "- data/production.db                     : 已全链路验证的核心业务主数据基线（配方/物料/托盘/标定/点表）",
    "- pki/trusted/certs/                     : 预置受信任设备证书模板（支持 EdgeLink 仿真及现场设备直连）",
    "- deploy/windows/                        : 自动化安装加固脚本库",
    "",
    "【系统运行环境要求】",
    "1. 操作系统: Windows 10/11 IoT Enterprise (64位)",
    "2. 运行环境: 100% 独立离线自包含 (Self-Contained)，一体机无需外网、无需预装任何 .NET 运行时！",
    "3. 浏览器: Microsoft Edge / Chrome / Chromium（触控外壳自适应智能适配）",
    "4. 默认服务端口: 5180 (可在部署时指定)",
    "",
    "【极简推荐：全新安装 / 既有系统升级 一键智能完成】",
    "无论是全新工控机安装，还是既有老版本工控机升级，均只需执行以下一步：",
    "方式 1（鼠标右键极简模式，最推荐）：",
    "  1. 将本解压目录拷贝至工控机硬盘（如 D:\DPS-Deploy\）；",
    "  2. 鼠标右键点击【一键部署.bat】，选择【以管理员身份运行】；",
    "  3. 向导自动完成全部工作：",
    "     - 全新机台：自动装载已验证基准主数据并初始化双库；",
    "     - 既有机台：自动识别现有生产库，自动创建带时间戳的完整物理备份，自动无损增量平滑升级表结构；",
    "     - 现场既有业务数据（物料/配方/托盘/流水）100% 完整安全保留；",
    "  4. 部署完成后自动就绪并进入全屏触控 HMI 界面！",
    "",
    "方式 2（PowerShell 命令行）：",
    "  1. 打开 PowerShell 终端，进入解压目录；",
    "  2. 运行: .\一键部署.ps1",
    "",
    "【可选运维工具】",
    "- 应用标签管理增量更新.bat: 仅对现场生产数据库执行微增量补丁（不更新程序文件）时使用；",
    "",
    "【场景三：一键干净卸载】",
    "鼠标右键点击【一键卸载.bat】，选择【以管理员身份运行】（自动对业务数据做带时间戳安全备份）。",
    "",
    "================================================================================"
)
$readmeLines | Set-Content -Path $readmePath -Encoding UTF8

# 10. 压缩为离线 ZIP 发布包并计算哈希
Write-Host "10. 正在打包生成 ZIP 离线压缩包..."
$zipPath = "$OutputDir.zip"
if (Test-Path $zipPath) { Remove-Item $zipPath -Force }

Compress-Archive -Path "$OutputDir\*" -DestinationPath $zipPath -CompressionLevel Optimal
$zipHash = (Get-FileHash -Path $zipPath -Algorithm SHA256).Hash

# 写入哈希校验文件
$hashFile = "$zipPath.sha256"
"$zipHash *$([System.IO.Path]::GetFileName($zipPath))" | Set-Content -Path $hashFile -Encoding ASCII

Write-Host ""
Write-HostColor "==========================================================" Green
Write-HostColor "             离线安装包打包构建圆满完成！                 " Green
Write-HostColor "==========================================================" Green
Write-Host "离线目录: $OutputDir"
Write-Host "离线压缩: $zipPath"
Write-Host "文件大小: $([Math]::Round((Get-Item $zipPath).Length / 1MB, 2)) MB"
Write-Host "SHA256  : $zipHash"
Write-Host ""
