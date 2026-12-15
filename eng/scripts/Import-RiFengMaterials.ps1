#requires -Version 5.1
<#
.SYNOPSIS
    日丰码垛产线真实物料主数据导入与配方关联升级工具 (Import-RiFengMaterials.ps1)
.DESCRIPTION
    本脚本安全地从最新的 BOM Excel 文件（BOM(3)(1).XLSX）解析日丰码垛产线 579 种成品物料与 29 种包装纸箱，
    精准识别黄色停用物料（42 种）并将其标记为 Inactive；将 27 种真实在役纸箱及 537 种在役成品物料写入目标数据库，
    并生成配方依赖修复计划（<DatabasePath>.recipe-repair-plan.json）。

    重要：已发布配方是不可变的生产追溯事实。本脚本不再直接改写 recipe_versions 的关系列、
    definition_json、publication_json 或 content_hash；配方关联修复必须由
    backend/tools/RecipeDependencyRepair 工具以“新修订 -> 真实 RecipeCompiler 重编译 -> 发布新版本”执行。
    执行修复前请先停止后端服务，并先演练（不加 --apply），确认后再执行。
.PARAMETER DatabasePath
    目标数据库绝对或相对路径，默认 backend\src\Domec.DPS.Server\data\production.db。
.PARAMETER ExcelPath
    日丰 BOM Excel 文件路径，默认 D:\AlbertFeng-E0A02C\华为家庭存储\Workplace\Domec\Project\006_RiFeng\BOM(3)(1).XLSX。
#>
[CmdletBinding()]
param(
    [string]$DatabasePath = "backend\src\Domec.DPS.Server\data\production.db",
    [string]$ExcelPath = "D:\AlbertFeng-E0A02C\华为家庭存储\Workplace\Domec\Project\006_RiFeng\BOM(3)(1).XLSX"
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

function Write-HostColor([string]$Text, [ConsoleColor]$Color) {
    Write-Host $Text -ForegroundColor $Color
}

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Definition
$repoRoot = [System.IO.Path]::GetFullPath((Join-Path $scriptDir "..\.."))

if (-not [System.IO.Path]::IsPathRooted($DatabasePath)) {
    $DatabasePath = [System.IO.Path]::GetFullPath((Join-Path $repoRoot $DatabasePath))
}

if (-not [System.IO.Path]::IsPathRooted($ExcelPath)) {
    $ExcelPath = [System.IO.Path]::GetFullPath($ExcelPath)
}

Write-HostColor "==========================================================" Cyan
Write-HostColor "   DPS 日丰码垛产线真实物料导入与配方升级工具 (RiFeng BOM)   " Cyan
Write-HostColor "==========================================================" Cyan
Write-Host "目标数据库: $DatabasePath"
Write-Host "BOM 表格:   $ExcelPath"
Write-Host ""

if (-not (Test-Path -LiteralPath $ExcelPath)) {
    throw "未找到指定的日丰 BOM 表格: $ExcelPath"
}
if (-not (Test-Path -LiteralPath $DatabasePath)) {
    throw "未找到目标数据库: $DatabasePath"
}

# 1. 检查 Python 运行环境
$pythonCmd = Get-Command "python3", "python" -ErrorAction SilentlyContinue | Select-Object -First 1
if (-not $pythonCmd) {
    throw "未检测到可用的 Python 运行环境，无法执行 OpenXML 解析与数据注入。"
}

$importerPy = Join-Path $scriptDir "rifeng_material_importer.py"
if (-not (Test-Path -LiteralPath $importerPy)) {
    throw "未找到导入引擎核心脚本: $importerPy"
}

Write-Host "正在调用数据导入引擎..." -ForegroundColor Yellow
& $pythonCmd.Source "$importerPy" "$ExcelPath" "$DatabasePath"

if ($LASTEXITCODE -ne 0) {
    throw "物料数据导入失败，退出码: $LASTEXITCODE"
}

$planPath = "$DatabasePath.recipe-repair-plan.json"
Write-HostColor "日丰真实物料主数据导入完成。" Green
Write-Host "配方依赖修复计划: $planPath"
Write-Host "导入脚本未修改任何已发布配方的 JSON、关系列或 content_hash。"
Write-Host "如生产 Server 配置了 Recipes:SiteConstraints，请给修复命令追加 --config <对应 appsettings.json>。"
Write-Host "请停止后端服务后，使用 RecipeDependencyRepair 工具先演练、再以 --apply 执行受控修订发布："
Write-Host "  dotnet run -c Release --project backend/tools/RecipeDependencyRepair -- --db `"$DatabasePath`" --plan `"$planPath`""
Write-Host "  dotnet run -c Release --project backend/tools/RecipeDependencyRepair -- --db `"$DatabasePath`" --plan `"$planPath`" --apply"
