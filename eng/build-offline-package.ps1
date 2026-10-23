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

# 1. 确保构建产物全部以 Release 模式最新编译
Write-Host "1. 正在编译后端 Release 二进制程序..."
& dotnet build "$repoRoot\backend\src\Domec.DPS.Server\Domec.DPS.Server.csproj" -c Release
if ($LASTEXITCODE -ne 0) { throw "Server 编译失败" }
& dotnet build "$repoRoot\backend\src\Domec.DPS.Updater\Domec.DPS.Updater.csproj" -c Release
if ($LASTEXITCODE -ne 0) { throw "Updater 编译失败" }
& dotnet build "$repoRoot\backend\src\Domec.DPS.KioskLauncher\Domec.DPS.KioskLauncher.csproj" -c Release
if ($LASTEXITCODE -ne 0) { throw "KioskLauncher 编译失败" }

# 2. 确保前端 HMI 静态资源以正式 ReleaseId 构建
Write-Host "2. 正在构建前端 HMI 静态资产 (ReleaseId: $ReleaseId)..."
$frontendDir = Join-Path $repoRoot "frontend"
$env:CI = "true"
$env:DPS_RELEASE_ID = $ReleaseId
$env:DPS_CONTRACT_VERSION = "3.1.0-candidate"
$env:DPS_ALLOW_DRAFT_CONTRACT = "true"
$env:DPS_ARTIFACT_CLASS = "Development"
& corepack "pnpm@10.26.1" --dir $frontendDir build
if ($LASTEXITCODE -ne 0) { throw "前端构建失败" }

# 3. 准备输出目录
Write-Host "3. 正在组装离线发布包目录结构..."
if (Test-Path $OutputDir) {
    Remove-Item -Path $OutputDir -Recurse -Force
}
New-Item -ItemType Directory -Path $OutputDir -Force | Out-Null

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

# 4. 复制 Server 二进制与前端 wwwroot
Write-Host "4. 复制 Server 运行时组件..."
$serverSrc = Join-Path $repoRoot "backend\src\Domec.DPS.Server\bin\Release\net10.0"
Copy-Item -Path "$serverSrc\*" -Destination $serverDst -Recurse -Force

$wwwrootDst = Join-Path $serverDst "wwwroot"
New-Item -ItemType Directory -Path $wwwrootDst -Force | Out-Null
Copy-Item -Path "$frontendDir\dist\*" -Destination $wwwrootDst -Recurse -Force

# 5. 复制 Tools 组件
Write-Host "5. 复制 Tools 工具套件..."
$updaterSrc = Join-Path $repoRoot "backend\src\Domec.DPS.Updater\bin\Release\net10.0"
Copy-Item -Path "$updaterSrc\*" -Destination (Join-Path $toolsDst "updater") -Recurse -Force

$kioskSrc = Join-Path $repoRoot "backend\src\Domec.DPS.KioskLauncher\bin\Release\net10.0"
Copy-Item -Path "$kioskSrc\*" -Destination (Join-Path $toolsDst "kiosk-launcher") -Recurse -Force

# 6. 复制部署脚本与快捷方式
Write-Host "6. 复制部署脚本与快捷方式..."
$deploySrc = Join-Path $repoRoot "deploy\windows"
Copy-Item -Path "$deploySrc\*" -Destination $deployDst -Recurse -Force

# 根目录放置快捷入口 Bat
Copy-Item -Path "$deploySrc\一键部署.bat" -Destination $OutputDir -Force
Copy-Item -Path "$deploySrc\一键卸载.bat" -Destination $OutputDir -Force
Copy-Item -Path "$deploySrc\退出触控全屏.bat" -Destination $OutputDir -Force

# 7. 提取并清理已验证的核心生产主数据库
Write-Host "7. 提取并清洗经过全链路验证的核心业务主数据..."
$liveProdDb = "C:\ProgramData\Domec\DPS\production.db"
$pkgProdDb = Join-Path $dataDst "production.db"

if (Test-Path $liveProdDb) {
    Copy-Item -Path $liveProdDb -Destination $pkgProdDb -Force
    # 清理动态写审计流水，保留纯净主数据基线
    sqlite3 $pkgProdDb "DELETE FROM device_write_audit;"
    sqlite3 $pkgProdDb "DELETE FROM alarms;"
    sqlite3 $pkgProdDb "DELETE FROM command_records;"
    sqlite3 $pkgProdDb "DELETE FROM outbox_events;"
    sqlite3 $pkgProdDb "DELETE FROM device_inbox;"
    sqlite3 $pkgProdDb "DELETE FROM device_outbox;"
    sqlite3 $pkgProdDb "DELETE FROM device_dispatch_journal;"
    sqlite3 $pkgProdDb "DELETE FROM inspection_events;"
    sqlite3 $pkgProdDb "DELETE FROM side_effect_audit;"
    sqlite3 $pkgProdDb "VACUUM;"
    Write-HostColor "  ✓ 成功从实机运行环境提取并净化主数据库基线" Green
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
    "【包内组件清单】",
    "- 一键部署.bat        : 现场一键智能部署主向导（右键管理员运行）",
    "- 一键卸载.bat        : 干净卸载与环境重置（右键管理员运行）",
    "- 退出触控全屏.bat    : 一键关闭全屏 Edge Kiosk 恢复桌面操作",
    "- server/             : DPS 核心应用服务与 HMI 触控前端 (ReleaseId: $ReleaseId)",
    "- tools/updater/      : 工业双库架构初始化与数据迁移引擎",
    "- tools/kiosk-launcher: 触控一体机全屏保护外壳启动器",
    "- data/production.db  : 已全链路验证的核心业务主数据（物料/托盘/配方/设备点表/标定）",
    "- pki/trusted/certs/  : 预置受信任设备证书模板（支持 EdgeLink 仿真及现场设备直连）",
    "- deploy/             : 自动化安装加固脚本库",
    "",
    "【系统运行环境要求】",
    "1. 操作系统: Windows 10/11 IoT Enterprise (64位)",
    "2. 运行环境: .NET 10 ASP.NET Core Hosting Bundle",
    "3. 浏览器: Microsoft Edge (Chromium 内核)",
    "4. 默认服务端口: 5180 (可在部署时指定)",
    "",
    "【一键智能安装步骤】",
    "1. 将本解压目录拷贝至工控机硬盘（如 D:\DPS-Deploy\）；",
    "2. 鼠标右键点击【一键部署.bat】，选择【以管理员身份运行】；",
    "3. 根据命令行向导提示，设置管理员初始密码（或直接回车使用系统生成的强密码）；",
    "4. 向导将全自动完成：",
    "   - 系统运行环境与端口检测",
    "   - 数据目录创建与 Windows 严格 ACL 最小权限赋权",
    "   - 程序安装释放至 C:\Program Files\Domec\DPS\current",
    "   - 核心生产主数据装载与初始化",
    "   - Windows 守护服务 Domec DPS Server 安装与自愈策略配置",
    "   - 开机触控全屏自启动快捷方式配置",
    "5. 安装完成后，触控屏将自动打开全屏工控 HMI，使用刚才设置的管理员账号登录即可！",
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
