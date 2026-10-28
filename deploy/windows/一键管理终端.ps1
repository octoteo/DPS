#requires -Version 5.1
<#
.SYNOPSIS
    Domec DPS 工业一体机现场运维交互式管理终端
#>
[CmdletBinding()]
param()

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Definition
$dpsPs1 = Join-Path $scriptDir "dps.ps1"

# 检查自提权
$isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $isAdmin) {
    Start-Process powershell.exe -Verb RunAs -ArgumentList "-NoProfile -ExecutionPolicy Bypass -File `"$PSCommandPath`""
    exit 0
}

function Show-Menu {
    Clear-Host
    Write-Host "============================================================" -ForegroundColor Cyan
    Write-Host "       ★ Domec DPS 工业一体机现场运维交互式管理终端        " -ForegroundColor Green
    Write-Host "============================================================" -ForegroundColor Cyan
    Write-Host " 1. 查看后台服务状态与内存占用"
    Write-Host " 2. 执行后端服务深度健康检查 (ServiceReady)"
    Write-Host " 3. 重启后台 Windows 服务并等待就绪"
    Write-Host " 4. 治理 Edge 孤儿进程并解除 Cookies 文件锁"
    Write-Host " 5. 重置 Web 管理员密码 (安全恢复为 Domec@DPS2026!)"
    Write-Host " 6. 查看双库状态、迁移版本与生产快照"
    Write-Host " 7. 检查桌面企业品牌高清 Logo 图标"
    Write-Host " 8. 执行全套端到端真机验收测试"
    Write-Host " Q. 退出管理终端"
    Write-Host "============================================================" -ForegroundColor Cyan
    Write-Host ""
}

while ($true) {
    Show-Menu
    $choice = Read-Host "请输入操作选项 (1-8 / Q)"
    switch ($choice.Trim().ToUpperInvariant()) {
        "1" {
            & $dpsPs1 host status
            Read-Host "按回车键继续..."
        }
        "2" {
            & $dpsPs1 host health
            Read-Host "按回车键继续..."
        }
        "3" {
            & $dpsPs1 host restart
            Read-Host "按回车键继续..."
        }
        "4" {
            & $dpsPs1 kiosk clean-orphans
            Read-Host "按回车键继续..."
        }
        "5" {
            & $dpsPs1 auth reset-admin
            Read-Host "按回车键继续..."
        }
        "6" {
            & $dpsPs1 db status
            Read-Host "按回车键继续..."
        }
        "7" {
            & $dpsPs1 kiosk inspect-icons
            Read-Host "按回车键继续..."
        }
        "8" {
            & $dpsPs1 verify kiosk-remote
            Read-Host "按回车键继续..."
        }
        "Q" {
            exit 0
        }
        default {
            Write-Host "无效选项，请重新输入。" -ForegroundColor Red
            Start-Sleep -Seconds 1
        }
    }
}
